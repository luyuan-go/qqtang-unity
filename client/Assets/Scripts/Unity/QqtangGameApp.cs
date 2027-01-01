using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Qqtang.Core.Battle;
using Qqtang.Core.Commerce;
using Qqtang.Core.Network;
using Qqtang.Core.Protocol;
using Qqtang.Core.State;
using Qqtang.UnityClient.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Qqtang.UnityClient
{
    public enum ClientScreenState
    {
        Login,
        MainShell,
        Room,
        Battle,
        Settlement
    }

    /// <summary>
    /// Complete Unity 3D + Daoist UGUI client coordinator wired directly to the unmodified Go QQTang server.
    /// Manages Login, Lobby, Room, Inventory, Shop, Forge/Combine/BreakEgg, Pets, Friends/Kin/Marriage, and Rule-1 3D Battle.
    /// </summary>
    public sealed class QqtangGameApp : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrap()
        {
            if (FindAnyObjectByType<QqtangGameApp>() != null) return;
            var host = new GameObject("QqtangGameApp");
            DontDestroyOnLoad(host);
            host.AddComponent<QqtangGameApp>();
        }

        private QqtangSessionClient _session;
        private ClientStateStore _store;
        private StaticCatalogs _catalogs;
        private ArtAssetResolver _art;
        private AudioPlayer _audio;
        private BattleArena3DView _arenaView;
        private Rule1BattleSimulation _sim;
        // Shop, 灵石 wallet and pass (docs/COMMERCE_SERVICE.md). A release build points this at its own HTTPS address.
        private const string DefaultCommerceUrl = "http://127.0.0.1:18200";
        private CommerceClient _commerce;

        private Dictionary<uint, MapElementDef> _mapElements;
        private Dictionary<uint, string> _mapFileById;

        // UI
        private Canvas _canvas;
        private LoginPanelView _loginView;
        private LobbyAndNavView _lobbyView;
        private RoomPanelView _roomView;
        private InventoryShopCraftView _ecoView;
        private PetAndSocialView _socialView;
        private CommerceView _commerceView;
        private BattleHudAndSettlementView _battleView;
        private RectTransform _toastPanel;
        private Text _toastText;
        private float _toastTimer;

        private ClientScreenState _screen = ClientScreenState.Login;
        private MainTab _activeTab = MainTab.Lobby;
        private int _lastRenderedStateVersion = -1;
        private uint _shopCatalogVersion = 848;
        private int _chatBgCursor;

        // Battle state
        private readonly List<LegacyUdpMulticastTarget> _battlePeers = new List<LegacyUdpMulticastTarget>();
        private readonly List<(ushort playerId, LocalBattleAiBot bot)> _offlineBots = new List<(ushort, LocalBattleAiBot)>();
        private bool _isOfflineSolo;
        private bool _adventureDoorwaySent;
        private ushort _activeBattleMapId = 201;
        private float _helloTimer;
        private float _lobbyPollTimer;
        /// <summary>HELLO keep-alive period; each reply also refreshes QqtangSessionClient.LastHelloRttMs.</summary>
        private const float HelloIntervalSeconds = 15f;

        // Battle clock: the scene clock is anchored to GAME_BEGIN receipt on a monotonic wall clock, so focus loss,
        // frame hitches or arena loading never shift this client's shared scene clock against its peers.
        private readonly System.Diagnostics.Stopwatch _battleClock = new System.Diagnostics.Stopwatch();
        /// <summary>Fixed simulation update (the native FUN_005cf9b8 0x19 ms movement quantum).</summary>
        private const uint BattleFixedStepMs = 25;
        /// <summary>Catch-up cap per rendered frame; a longer stall is caught up over the following frames.</summary>
        private const int MaxBattleStepsPerFrame = 8;
        /// <summary>Upper bound for frame-time driven (non-simulation) effects.</summary>
        private const float MaxFrameDeltaSeconds = 0.1f;
        private long _battleClockLagMs;

        // Original-style 4-way input: the most recently pressed held direction wins, releasing it falls back.
        private readonly List<BattleDirection> _moveKeyStack = new List<BattleDirection>(4);
        private bool _bombPressPending;

        // Exactly-once application of QQTPPP messages (the sender repeats recent key packages for loss tolerance).
        private readonly PeerMessageDeduplicator _peerDedupe = new PeerMessageDeduplicator();
        private readonly List<(uint schemaId, byte[] body)> _framePeerEvents = new List<(uint, byte[])>();
        private readonly List<(ushort schemaId, byte[] body)> _frameTcpEvents = new List<(ushort, byte[])>();
        private bool _battleTrafficClosed = true;
        private long _lastPeerDatagramMs;

        // Judged round: the server only numbers and forwards, this client's own judge decides. Null in every other match.
        private JudgedRound _round;
        private uint _roundGameId;
        private byte[] _roundKey;

        // A stored round is on the screen instead of a match (StartRoundReplay). Null otherwise.
        private RoundReplay _replay;
        private RoundRecord _replayRecord;
        private double _replayMs;
        private float _replaySpeed;
        private bool _replayPaused;

        private void Awake()
        {
            // Two local clients side by side must both keep simulating and sending while unfocused.
            Application.runInBackground = true;
            Application.targetFrameRate = 60;

            _session = new QqtangSessionClient();
            _store = new ClientStateStore();
            _catalogs = new StaticCatalogs();
            _commerce = new CommerceClient(new CommerceHttpTransport(), PlayerPrefs.GetString("qqt_commerce_url", DefaultCommerceUrl));
            ClassicDisplay = PlayerPrefs.GetInt("qqt_classic_display", 0) != 0;
            _art = new ArtAssetResolver();
            _audio = gameObject.AddComponent<AudioPlayer>();
            _arenaView = gameObject.AddComponent<BattleArena3DView>();
            _arenaView.Initialize(_art);

            LoadCatalogsAndMaps();
            BuildUi();
            LoadSavedPreferences();
            BindStoreEvents();
            SetScreen(ClientScreenState.Login);
#if UNITY_EDITOR || UNITY_STANDALONE
            string[] args = Environment.GetCommandLineArgs();
            int file = Array.IndexOf(args, "-replay") + 1, from = Array.IndexOf(args, "-replay-from") + 1;
            if (file > 0 && file < args.Length)
                StartRoundReplay(args[file], from > 0 && from < args.Length && uint.TryParse(args[from], out uint seconds) ? seconds * 1000 : 0);
            int soloIdx = Array.IndexOf(args, "-solo-map") + 1;
            ushort previewMapId = 0;
            if (soloIdx > 0 && soloIdx < args.Length)
                ushort.TryParse(args[soloIdx], out previewMapId);
            if (previewMapId == 0)
            {
                foreach (string a in args)
                    if (a != null && a.StartsWith("soloMap=", StringComparison.OrdinalIgnoreCase))
                        ushort.TryParse(a.Substring(8), out previewMapId);
            }
            if (previewMapId > 0)
                StartOfflineSoloMatch(1, 3, OfflinePracticeMode.Classic, previewMapId);
#endif
        }

        private void LoadSavedPreferences()
        {
            string host = PlayerPrefs.GetString("qqt_host", "127.0.0.1");
            int port = PlayerPrefs.GetInt("qqt_port", 18000);
            uint uin = (uint)Mathf.Max(0, PlayerPrefs.GetInt("qqt_uin", 1000001));
            var hero = StaticCatalogs.GetRole((byte)PlayerPrefs.GetInt("qqt_role", 1));
            _hero = hero.RandomOnly ? (byte)1 : hero.RoleId;
            _loginView.ApplySavedDefaults(host, port, uin, _hero);

            float master = PlayerPrefs.GetFloat("qqt_master", 0.85f);
            float bgm = PlayerPrefs.GetFloat("qqt_bgm", 0.38f);
            float sfx = PlayerPrefs.GetFloat("qqt_sfx", 0.72f);
            bool muted = PlayerPrefs.GetInt("qqt_muted", 0) != 0;
            float zoom = PlayerPrefs.GetFloat("qqt_zoom", 1.0f);
            bool forceTouch = PlayerPrefs.GetInt("qqt_force_touch", 0) != 0;
            _lobbyView.ApplySavedSettings(master, bgm, sfx, muted, zoom, forceTouch);
            ApplySettings(master, bgm, sfx, muted, zoom, forceTouch);
        }

        private void OnDestroy()
        {
            _session?.Dispose();
        }

        private void LoadCatalogsAndMaps()
        {
            string streaming = Application.streamingAssetsPath;
            string repoServer = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "server"));
            string localMapsDir = Path.Combine(streaming, "LocalMaps");
            _catalogs.LoadFromDirectories(
                Path.Combine(streaming, "Catalogs"),
                localMapsDir,
                repoServer,
                ResolveOriginalClientRoot());

            string elemPy = Path.Combine(localMapsDir, "mapElem.py");
            string descPy = Path.Combine(localMapsDir, "mapDesc.py");
            if (File.Exists(elemPy))
            {
                try { _mapElements = MapDataLoader.LoadMapElementsPy(elemPy); } catch { }
            }
            if (File.Exists(descPy))
            {
                try { _mapFileById = MapDataLoader.LoadMapFilenamesFromMapDescPy(descPy); }
                catch { _mapFileById = new Dictionary<uint, string>(); }
            }
        }

        /// <summary>
        /// Optional local reference client, development machines only: $QQTANG_ORIG_CLIENT_DIR, else the ~/Downloads
        /// locations tools/prepare-art-cache.py probes. Null when absent, and always null on mobile / MiniGame builds.
        /// </summary>
        private static string ResolveOriginalClientRoot()
        {
#if UNITY_EDITOR || UNITY_STANDALONE
            try
            {
                string env = Environment.GetEnvironmentVariable("QQTANG_ORIG_CLIENT_DIR");
                if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) return env;
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(home))
                {
                    string downloads = Path.Combine(home, "Downloads");
                    string[] candidates =
                    {
                        Path.Combine(downloads, "ABDM", "Compressed", "QQTang-Local", "QQTang-Local", "runtime", "client-patched"),
                        Path.Combine(downloads, "QQTang-Local", "QQTang-Local", "runtime", "client-patched"),
                        Path.Combine(downloads, "QQTang-Local", "runtime", "client-patched")
                    };
                    foreach (string candidate in candidates)
                        if (Directory.Exists(candidate)) return candidate;
                }
            }
            catch (Exception)
            {
                // A locked-down profile simply has no reference client.
            }
#endif
            return null;
        }

        private void BuildUi()
        {
            UiFactory.Art = _art;
            _canvas = UiFactory.CreateRootCanvas("QqtangDaoistCanvas");
            DontDestroyOnLoad(_canvas.gameObject);

            var ctx = new UiContext
            {
                App = this,
                Session = _session,
                Store = _store,
                Catalogs = _catalogs,
                Art = _art
            };

            _loginView = new LoginPanelView(_canvas.transform, ctx);
            _lobbyView = new LobbyAndNavView(_canvas.transform, ctx);
            _ecoView = new InventoryShopCraftView(_lobbyView.ContentArea, ctx);
            _socialView = new PetAndSocialView(_lobbyView.ContentArea, ctx, (uin, name) => { SelectMainTab(MainTab.Lobby); _lobbyView.SetWhisper(uin, name); });
            _commerceView = new CommerceView(_lobbyView.ContentArea, _lobbyView.ShellRoot, ctx, _ecoView);
            _roomView = new RoomPanelView(_canvas.transform, ctx);
            _battleView = new BattleHudAndSettlementView(_canvas.transform, ctx);

            _lobbyView.OnTabSelected = SelectMainTab;

            // Short messages, over everything else at the top of the screen
            _toastPanel = UiFactory.CreateToast(_canvas.transform, out _toastText);
        }

        private void BindStoreEvents()
        {
            _store.OnToastRequested += ShowToast;
            _store.OnGameBeginReceived += StartBattle;
            _store.OnNextMapStageReceived += StartBattle;
            _store.OnGameOverReceived += over =>
            {
                // No gameplay packet may follow the authoritative GAME_OVER (server: room_fast_packet_rejected).
                CloseBattleTraffic();
                if (_sim != null) _sim.ApplyRemoteMessage(0, GameEventSchemas.NotifyGameOver, Array.Empty<byte>());
                PlaySettlementAudio(over, _store.PlayerId);
                SetScreen(ClientScreenState.Settlement);
                _battleView.ShowSettlement(over, isOfflineSolo: false);
                RequestCommerceRefresh(); // the settled match moved the pass forward
            };
            _store.OnBattleGameEventReceived += ev =>
            {
                if (ev.Schema == JudgedRound.StartSchema)
                {
                    var start = new BigEndianReader(ev.Body);
                    _roundGameId = start.ReadUInt32();
                    _roundKey = start.ReadBytes(JudgedRound.KeyLength);
                }
                else if (_round != null)
                {
                    // Whatever else the server has to say about a judged round is in the numbered stream as well.
                    if (ev.Schema == JudgedRound.DatagramSchema) _round.OnDatagram(ev.Body);
                }
                else if (_sim != null) _sim.ApplyRemoteMessage(0, ev.Schema, ev.Body);
            };
        }

        private void PlaySettlementAudio(GameOverData over, ushort localPid)
        {
            var res = over?.Results.Find(r => r.PlayerId == localPid);
            if (res == null || res.Result == GameResultCode.Win) _audio.PlaySfx("victory");
            else if (res.Result == GameResultCode.Draw) _audio.PlaySfx("draw");
            else _audio.PlaySfx("defeat");
        }

        private void SetScreen(ClientScreenState screen)
        {
            // Leaving the login screen: send the first HELLO on the next frame instead of a full period later,
            // so the ping readout is populated as soon as the lobby opens.
            if (_screen == ClientScreenState.Login && screen != ClientScreenState.Login)
                _helloTimer = HelloIntervalSeconds;
            _screen = screen;
            UiDialogs.CloseAll();
            if (screen != ClientScreenState.Battle && _canvas.transform.Find("Hint") is Transform hint) hint.gameObject.SetActive(false);
            // In a round the keys steer the hero: Space must not press the button that was clicked last as well.
            if (EventSystem.current != null) EventSystem.current.sendNavigationEvents = screen != ClientScreenState.Battle;
            _loginView.SetVisible(screen == ClientScreenState.Login);
            _lobbyView.SetShellVisible(screen == ClientScreenState.MainShell);
            _roomView.SetVisible(screen == ClientScreenState.Room);
            _battleView.SetHudVisible(screen == ClientScreenState.Battle);
            if (screen != ClientScreenState.Settlement) _battleView.HideSettlement();

            if (screen == ClientScreenState.Battle)
            {
                _audio.PlayBgm("music-battle");
            }
            else if (screen == ClientScreenState.MainShell || screen == ClientScreenState.Room || screen == ClientScreenState.Login)
            {
                _audio.PlayBgm("music-lobby");
            }

            if (screen == ClientScreenState.MainShell)
            {
                _arenaView.ClearArena();
                SelectMainTab(_activeTab);
            }
            else if (screen == ClientScreenState.Room)
            {
                _arenaView.ClearArena();
                _roomView.Refresh();
            }
            else if (screen == ClientScreenState.Login)
            {
                _arenaView.ClearArena();
            }
        }

        private void SelectMainTab(MainTab tab)
        {
            _activeTab = tab;
            _lobbyView.SetActiveTabHighlight(tab);
            _ecoView.SetActiveView(tab);
            _socialView.SetActiveView(tab);

            if (tab == MainTab.Lobby) RequestRefreshLobby();
            else if (tab == MainTab.Pets) RequestRefreshPets();
            else if (tab == MainTab.Social) RequestRefreshSocial();
            else if (tab == MainTab.Shop) _ecoView.RefreshShop();
            else if (tab == MainTab.Inventory) _ecoView.RefreshInventory();
            _commerceView.SetActiveView(tab); // last: it decides which page of the 商城 tab shows
        }

        /// <summary>A short line for the player, for a view that has done something by itself.</summary>
        public void ShowNotice(string message) => ShowToast(message);

        private void ShowToast(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            UiFactory.ShowToast(_toastPanel, _toastText, message);
            _toastTimer = 3.2f;
        }

        private void Update()
        {
            DrainNetworkQueues();

            if (_toastTimer > 0f)
            {
                _toastTimer -= Mathf.Min(Time.deltaTime, MaxFrameDeltaSeconds);
                if (_toastTimer <= 0f) _toastPanel.gameObject.SetActive(false);
            }

            if (_session.IsConnected && _screen != ClientScreenState.Login)
            {
                _helloTimer += Mathf.Min(Time.deltaTime, MaxFrameDeltaSeconds);
                if (_helloTimer >= HelloIntervalSeconds)
                {
                    _helloTimer = 0f;
                    _ = _session.SendHelloAsync();
                }

                if (_screen == ClientScreenState.MainShell && _activeTab == MainTab.Lobby)
                {
                    _lobbyPollTimer += Mathf.Min(Time.deltaTime, MaxFrameDeltaSeconds);
                    if (_lobbyPollTimer >= 6f)
                    {
                        _lobbyPollTimer = 0f;
                        RequestRefreshLobby();
                    }
                }
            }

            // Detect unexpected server disconnect in online screens -> cleanly return to Login
            if (!_isOfflineSolo && _screen != ClientScreenState.Login && !_session.IsConnected)
            {
                CloseBattleTraffic();
                _commerce.SignOut();
                _store.ResetAll();
                _sim = null;
                SetScreen(ClientScreenState.Login);
                _loginView.SetStatus("和服务器的连接断开了，请重新登录");
                ShowToast("和服务器的连接断开了");
                return;
            }

            // Detect kicked-out transition back to Lobby
            if (_screen == ClientScreenState.Room && !_store.InRoom)
                SetScreen(ClientScreenState.MainShell);

            // Re-render active UI panel only when store version advances
            if (_lastRenderedStateVersion != _store.StateVersion)
            {
                _lastRenderedStateVersion = _store.StateVersion;
                RefreshVisibleScreen();
            }

            if (_screen == ClientScreenState.Battle && _sim != null)
            {
                StepBattleFrame();
            }
        }

        private void RefreshVisibleScreen()
        {
            if (_store.ActiveTreasureRoom == null && _battleView.TreasureModal.gameObject.activeSelf)
                _battleView.HideTreasureRoom();
            if (_screen == ClientScreenState.MainShell)
            {
                _lobbyView.Refresh();
                _ecoView.RefreshAllVisible();
                _socialView.RefreshAllVisible();
                _commerceView.RefreshAllVisible();
            }
            else if (_screen == ClientScreenState.Room)
            {
                _roomView.Refresh();
            }
        }

        private void DrainNetworkQueues()
        {
            // After a stall the messages that piled up are applied before the scene clock has caught up.
            if (_sim != null) _sim.ClockBehindMs = (uint)Math.Max(0L, _battleClock.ElapsedMilliseconds - _sim.ElapsedMs);

            while (_session.TryDequeueDiagnostic(out string diag))
                Debug.LogWarning(diag);

            while (_session.TryDequeueTcpPacket(out var pkt))
                _store.ApplyServerPacket(pkt);

            while (_session.TryDequeueUdpBatch(out var batch))
            {
                if (_screen == ClientScreenState.Battle && _sim != null && _round == null && batch.GameId == _sim.GameId)
                {
                    foreach (var entry in batch.Entries)
                    {
                        if (entry.Package == null || entry.Package.GameId != _sim.GameId) continue;
                        foreach (var msg in entry.Package.Messages)
                        {
                            if (_peerDedupe.TryAccept(entry.Package.PlayerId, msg.Sequence))
                                _sim.ApplyRemoteMessage(entry.Package.PlayerId, msg.DataId, msg.Data);
                        }
                    }
                }
            }

            while (_session.TryDequeueRoundDatagram(out byte[] datagram)) _round?.OnDatagram(datagram);
            if (_screen == ClientScreenState.Battle) _round?.Pump(_battleClock.ElapsedMilliseconds);
        }

        private void ResetBattleInputAndTraffic()
        {
            _moveKeyStack.Clear();
            _bombPressPending = false;
            _battleClockLagMs = 0;
            _lastPeerDatagramMs = 0;
            _round = null;
            _replay = null;
            _peerDedupe.Reset();
            _framePeerEvents.Clear();
            _frameTcpEvents.Clear();
            _session?.ResetGameplayRedundancy();
        }

        private void CloseBattleTraffic()
        {
            _battleTrafficClosed = true;
            _round = null;
            _framePeerEvents.Clear();
            _frameTcpEvents.Clear();
            _session?.ResetGameplayRedundancy();
        }

        private void StepBattleFrame()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
                _battleView.TogglePause();
            if (_replay != null)
            {
                StepReplayFrame();
                return;
            }
            if (!_isOfflineSolo && Input.GetKeyDown(KeyCode.Return))
                _battleView.ToggleBattleChat();

            bool blockControls = _battleView.IsPauseOpen || _battleView.IsChatInputFocused;
            UpdateMoveKeyStack(blockControls);
            BattleDirection kbMove = _moveKeyStack.Count > 0 ? _moveKeyStack[_moveKeyStack.Count - 1] : BattleDirection.None;
            BattleDirection touchMove = blockControls ? BattleDirection.None : _battleView.TouchControls.ActiveDirection;
            BattleDirection moveInput = kbMove != BattleDirection.None ? kbMove : touchMove;
            bool touchBomb = !blockControls && _battleView.TouchControls.ConsumeBombPressed();
            // A press is latched until the next simulation update consumes it, so a key-down landing in a frame
            // without a fixed step is never swallowed. Several presses inside one update collapse to one, like the
            // native per-frame key sample.
            if (!blockControls && (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.J) || touchBomb))
                _bombPressPending = true;

            if (!blockControls)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1)) TriggerBattleWorldItem(63); // Needle
                if (Input.GetKeyDown(KeyCode.Alpha2)) TriggerBattleWorldItem(41); // Trap
                if (Input.GetKeyDown(KeyCode.Alpha3)) TriggerBattleWorldItem(42); // Banana Peel
                if (Input.GetKeyDown(KeyCode.Alpha4)) TriggerBattleWorldItem(43); // Slow Glue
                if (Input.GetKeyDown(KeyCode.Alpha5)) TriggerBattleProjectileItem(); // Dart (44) or Axe (46)
                if (Input.GetKeyDown(KeyCode.Alpha6)) TriggerBattleWorldItem(64); // Remote Detonator
                if (Input.GetKeyDown(KeyCode.F)) TriggerBattleModeSkill();        // Mode Skill / Prepared Prop
                if (Input.GetKeyDown(KeyCode.C)) TriggerCancelPreparedProp();     // Cancel Prepared Prop
                if (Input.GetKeyDown(KeyCode.E)) TriggerBattleEmotion(1);
            }

            // Arbitrator relays (e.g. 0x0FAC -> 0x0FAD, bun get/put) produced while applying this frame's network
            // messages must reach the outbox before the next Step starts a fresh one.
            CollectSimOutgoing();

            // Wall-clock anchored fixed step: the scene clock never drifts with deltaTime clamps or hitches; a stall is
            // caught up at most MaxBattleStepsPerFrame updates per rendered frame.
            long targetMs = _battleClock.ElapsedMilliseconds + (_round?.ClockLeadMs ?? 0);
            int steps = 0;
            while (_sim.ElapsedMs + BattleFixedStepMs <= targetMs && steps < MaxBattleStepsPerFrame)
            {
                steps++;
                if (_isOfflineSolo)
                {
                    foreach (var entry in _offlineBots)
                    {
                        var (bMove, bBomb) = entry.bot.Decide(_sim);
                        _sim.StepOfflineBot(entry.playerId, BattleFixedStepMs, bMove, bBomb);
                    }
                }
                bool placeBomb = _bombPressPending;
                _bombPressPending = false;
                _sim.Step(BattleFixedStepMs, moveInput, placeBomb);
                CollectSimOutgoing();
                PlayBattleAudioCues(_sim.ConsumeAudioCues());

                if (!_isOfflineSolo && _store.GameType == RoomGameType.Adventure && _sim.AdventureDoorwayTriggered && !_adventureDoorwaySent)
                {
                    _adventureDoorwaySent = true;
                    RequestAdventureNextMap();
                }

                if (_isOfflineSolo && _sim.IsFinished && _sim.OfflineSettlement != null)
                {
                    PlaySettlementAudio(_sim.OfflineSettlement, 1);
                    SetScreen(ClientScreenState.Settlement);
                    _battleView.ShowSettlement(_sim.OfflineSettlement, isOfflineSolo: true);
                    return;
                }
                if (_sim.IsFinished) break;
            }
            _battleClockLagMs = Math.Max(0L, targetMs - _sim.ElapsedMs);
            // One QQTPPP datagram per rendered frame carries every event produced by this frame's updates
            // (offline matches and closed battles discard the outbox inside FlushOutgoingBattleEvents).
            FlushOutgoingBattleEvents();

            var activePet = !_isOfflineSolo ? _store.Pets.Find(p => p.IsActive) : null;
            _arenaView.HasActivePet = activePet != null;
            _arenaView.ActivePetTypeId = activePet != null ? activePet.PetTypeId : 0u;
            float interpAlpha = Mathf.Clamp01((float)Math.Min(_battleClockLagMs, BattleFixedStepMs) / BattleFixedStepMs);
            _arenaView.SyncView(_sim, interpAlpha);
            _battleView.UpdateHud(_sim, _activeBattleMapId);
        }

        /// <summary>
        /// Native-style last-pressed direction stack (WASD and arrow keys share it): a newly pressed direction takes
        /// over immediately, releasing it falls back to the still-held previous direction.
        /// </summary>
        private void UpdateMoveKeyStack(bool blockControls)
        {
            if (blockControls)
            {
                _moveKeyStack.Clear();
                return;
            }
            TrackDirectionKey(BattleDirection.Up, KeyCode.W, KeyCode.UpArrow);
            TrackDirectionKey(BattleDirection.Down, KeyCode.S, KeyCode.DownArrow);
            TrackDirectionKey(BattleDirection.Left, KeyCode.A, KeyCode.LeftArrow);
            TrackDirectionKey(BattleDirection.Right, KeyCode.D, KeyCode.RightArrow);
        }

        private void TrackDirectionKey(BattleDirection dir, KeyCode primary, KeyCode secondary)
        {
            bool held = Input.GetKey(primary) || Input.GetKey(secondary);
            bool pressed = Input.GetKeyDown(primary) || Input.GetKeyDown(secondary);
            int index = _moveKeyStack.IndexOf(dir);
            if (!held)
            {
                if (index >= 0) _moveKeyStack.RemoveAt(index);
                return;
            }
            if (pressed || index < 0)
            {
                if (index >= 0) _moveKeyStack.RemoveAt(index);
                _moveKeyStack.Add(dir);
            }
        }

        /// <summary>
        /// Cosmetics per player for this match (bubble skin, afterimage, footprints, entrance): the local player
        /// from the live inventory (fresh after an in-room change) plus their running try-ons, everyone else from
        /// the room snapshot the server sent. Offline bots keep the default look, and so does everyone under
        /// 「经典显示」.
        /// </summary>
        private void AssignBattleCosmetics(List<PlayerGameInfoData> players)
        {
            _arenaView.NamesByPlayer.Clear();
            foreach (var p in players)
            {
                string name = _battleView.NameOf(p.PlayerId, _isOfflineSolo);
                _arenaView.NamesByPlayer[p.PlayerId] = name.Length > 7 ? name.Substring(0, 6) + "…" : name;
            }
            _arenaView.CosmeticsByPlayer.Clear();
            if (ClassicDisplay) return;
            foreach (var p in players)
            {
                bool local = p.PlayerId == _sim.LocalPlayerId;
                List<ItemInfoData> items = local ? _store.Inventory
                    : _isOfflineSolo ? null : _store.RoomMembers.Find(m => m.PlayerId == p.PlayerId)?.Items;
                if (items == null) continue;
                BattleCosmetics worn = _catalogs.EquippedBattleCosmetics(items, p.RoleId);
                if (local && _store.CommerceMe != null)
                    worn = _catalogs.WithTryOns(worn, _store.CommerceMe.TryOns, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                _arenaView.CosmeticsByPlayer[p.PlayerId] = worn;
            }
        }

        private void PlayBattleAudioCues(BattleAudioCue cues)
        {
            if (cues == BattleAudioCue.None) return;
            if ((cues & BattleAudioCue.BombPlace) != 0) _audio.PlaySfx("bubble-place", 0.55f);
            if ((cues & BattleAudioCue.BombExplode) != 0) { _audio.PlaySfx("bubble-burst", 0.7f); _arenaView.TriggerShake(0.14f, 0.16f); }
            if ((cues & BattleAudioCue.WoodBreak) != 0) _audio.PlaySfx("wood-break", 0.55f);
            if ((cues & BattleAudioCue.WoodPush) != 0) _audio.PlaySfx("wood-push", 0.65f);
            if ((cues & BattleAudioCue.BombKick) != 0) _audio.PlaySfx("bubble-kick", 0.7f);
            if ((cues & BattleAudioCue.Pickup) != 0) _audio.PlaySfx("pickup", 0.65f);
            if ((cues & BattleAudioCue.Trapped) != 0) _audio.PlaySfx("trapped", 0.75f);
            if ((cues & BattleAudioCue.Rescued) != 0) _audio.PlaySfx("rescued", 0.75f);
            if ((cues & BattleAudioCue.Eliminated) != 0) _audio.PlaySfx("eliminated", 0.8f);
            if ((cues & BattleAudioCue.BunDelivery) != 0) _audio.PlaySfx("bun-delivery", 0.85f);
            if ((cues & BattleAudioCue.Damage) != 0) _audio.PlaySfx("damage", 0.7f);
            if ((cues & BattleAudioCue.Respawn) != 0) _audio.PlaySfx("respawn", 0.75f);
            if ((cues & BattleAudioCue.Wave) != 0) _audio.PlaySfx("wave", 0.65f);
        }

        /// <summary>Moves the simulation's pending wire events into this frame's outbox exactly once.</summary>
        private void CollectSimOutgoing()
        {
            if (_sim == null) return;
            if (_sim.OutgoingPeerEvents.Count > 0)
            {
                _framePeerEvents.AddRange(_sim.OutgoingPeerEvents);
                _sim.OutgoingPeerEvents.Clear();
            }
            if (_sim.OutgoingTcpEvents.Count > 0)
            {
                _frameTcpEvents.AddRange(_sim.OutgoingTcpEvents);
                _sim.OutgoingTcpEvents.Clear();
            }
        }

        private bool CanSendBattleTraffic() =>
            !_isOfflineSolo && !_battleTrafficClosed && _sim != null && _screen == ClientScreenState.Battle &&
            _session.IsConnected && _store.InRoom;

        private void FlushOutgoingBattleEvents()
        {
            CollectSimOutgoing();
            if (!CanSendBattleTraffic())
            {
                _framePeerEvents.Clear();
                _frameTcpEvents.Clear();
                return;
            }
            if (_round != null)
            {
                FlushJudgedRound();
                return;
            }
            if (_framePeerEvents.Count > 0 && _battlePeers.Count > 0)
            {
                var copy = new List<(uint, byte[])>(_framePeerEvents);
                bool mirrorTcp = false;
                foreach (var ev in copy)
                    if (ev.Item1 != GameEventSchemas.PlayerMove) { mirrorTcp = true; break; }
                _lastPeerDatagramMs = _battleClock.ElapsedMilliseconds;
                _ = _session.SendPeerGameplayAsync(_sim.GameId, _sim.ElapsedMs, _battlePeers, copy, mirrorTcp);
            }
            else if (_battlePeers.Count > 0 && _session.HasPendingGameplayRepeats &&
                     _battleClock.ElapsedMilliseconds - _lastPeerDatagramMs >= Rule1BattleSimulation.MovementHeartbeatMs)
            {
                // Nothing new to send (a defeated player produces no PLAYER_MOVE heartbeat): the last key package,
                // e.g. the local 0x0FA7, still gets its repeats at the heartbeat cadence instead of riding one datagram.
                _lastPeerDatagramMs = _battleClock.ElapsedMilliseconds;
                _ = _session.FlushGameplayRepeatsAsync(_sim.GameId, _battlePeers);
            }
            for (int i = 0; i < _frameTcpEvents.Count; i++)
                _ = _session.SendGameEventTcpAsync(_store.RoomId, _frameTcpEvents[i].schemaId, _frameTcpEvents[i].body);
            _framePeerEvents.Clear();
            _frameTcpEvents.Clear();
        }

        /// <summary>
        /// What this player did goes into the numbered stream, what only the server can answer (using an item, ...) to it by
        /// TCP as always, and so does what this client's judge decided, for the server's accounts.
        /// </summary>
        private void FlushJudgedRound()
        {
            foreach (var (schema, body) in _framePeerEvents) _round.Say(schema, body);
            foreach (var (schema, body) in _frameTcpEvents)
                if (!BattleJudge.IsStatement(schema)) _ = _session.SendGameEventTcpAsync(_store.RoomId, schema, body);
            foreach (var (schema, body) in _round.Facts) _ = _session.SendGameEventTcpAsync(_store.RoomId, schema, body);
            _framePeerEvents.Clear();
            _frameTcpEvents.Clear();
            _round.Facts.Clear();
            if (!_round.HasNews && _battleClock.ElapsedMilliseconds - _lastPeerDatagramMs < JudgedRound.SendEveryMs) return;
            _lastPeerDatagramMs = _battleClock.ElapsedMilliseconds;
            _ = _session.SendRoundDatagramAsync(_store.RoomId, _round.BuildDatagram(), _round.UdpIsDead);
        }

        private void StartBattle(GameBeginData begin)
        {
            // Anchor the shared scene clock at GAME_BEGIN receipt, before map parsing and arena construction.
            _battleClock.Restart();
            ResetBattleInputAndTraffic();
            _battleTrafficClosed = false;
            _isOfflineSolo = false;
            _adventureDoorwaySent = false;
            _offlineBots.Clear();
            _activeBattleMapId = (ushort)begin.MapId;
            _battlePeers.Clear();
            foreach (var member in _store.RoomMembers)
            {
                if (member.PlayerId != _session.PlayerId)
                    _battlePeers.Add(new LegacyUdpMulticastTarget { PlayerId = member.PlayerId, Uin = member.Uin });
            }
            foreach (var peer in _battlePeers)
                _ = _session.SendUdpOkAsync(peer.PlayerId, peer.Uin, true);

            LoadedMapData map = LoadBattleMap(begin.MapId);
            // Competitive rounds run on the native rule clock; only adventure stages take GAME_BEGIN.GameTime as-is.
            _sim = new Rule1BattleSimulation { IsAdventureMatch = _store.GameType == RoomGameType.Adventure };
            bool freeRule = (_store.RoomFlag & (byte)RoomPropertyFlag.FreeRule) != 0;
            bool judged = _roundKey != null && _roundGameId == begin.GameId;
            if (!judged) _roundGameId = 0;
            _sim.Initialize(begin, map, _session.PlayerId, freeRule, judged);
            if (judged) _round = new JudgedRound(begin, map, freeRule, _sim, _roundKey);
            foreach (var m in _store.RoomMembers)
                _sim.RegisterParticipantUin(m.Uin, m.PlayerId);

            AssignBattleCosmetics(begin.Players);
            _arenaView.BuildArena(_sim);
            SetScreen(ClientScreenState.Battle);
            ShowToast($"对局开始 · {UiFactory.MapName(_catalogs, (ushort)begin.MapId)}");
        }

        public void StartOfflineSoloMatch(byte playerRoleId, int botCount, OfflinePracticeMode mode = OfflinePracticeMode.Classic, ushort mapId = 201)
        {
            _audio.PlaySfx("ui-click", 0.6f);
            _battleClock.Restart();
            _isOfflineSolo = true;
            _battlePeers.Clear();
            _offlineBots.Clear();
            _activeBattleMapId = mapId;

            int bots = mode == OfflinePracticeMode.BossRaid ? 0 : Mathf.Clamp(botCount, 1, 3);
            int seed = Environment.TickCount;
            var begin = new GameBeginData
            {
                GameId = (uint)(seed & 0x7FFFFFFF),
                MapId = _activeBattleMapId,
                SpawnSeed = (uint)seed,
                ItemSeed = (uint)(seed ^ 0x5A5A5A5A),
                GameTimeMs = 180_000,
                ArbitratorPlayerId = 1
            };
            begin.NewItems.Add(new GameItemTypeData { ItemId = 1, Quantity = 6 });   // Bomb capacity
            begin.NewItems.Add(new GameItemTypeData { ItemId = 2, Quantity = 6 });   // Bomb power
            begin.NewItems.Add(new GameItemTypeData { ItemId = 3, Quantity = 4 });   // Speed
            begin.NewItems.Add(new GameItemTypeData { ItemId = 21, Quantity = 2 });  // Capture Trap (41)
            begin.NewItems.Add(new GameItemTypeData { ItemId = 23, Quantity = 2 });  // Banana Peel (42)
            begin.NewItems.Add(new GameItemTypeData { ItemId = 24, Quantity = 2 });  // Needle (63)
            begin.NewItems.Add(new GameItemTypeData { ItemId = 25, Quantity = 2 });  // Glue (43 x3)
            begin.NewItems.Add(new GameItemTypeData { ItemId = 27, Quantity = 2 });  // Dart (44 x2)
            begin.NewItems.Add(new GameItemTypeData { ItemId = 28, Quantity = 2 });  // Remote Detonator (64)
            begin.NewItems.Add(new GameItemTypeData { ItemId = 109, Quantity = 1 }); // Panda Transformation
            begin.NewItems.Add(new GameItemTypeData { ItemId = 115, Quantity = 1 }); // Axe-Gang Transformation
            begin.NewItems.Add(new GameItemTypeData { ItemId = 82, Quantity = 3 });  // Sugar Coin +100
            begin.Players.Add(new PlayerGameInfoData { PlayerId = 1, RoleId = playerRoleId, TeamId = 1 });
            for (int i = 0; i < bots; i++)
            {
                ushort botPid = (ushort)(i + 2);
                byte botRole = (byte)((playerRoleId + i) % 4 + 1);
                begin.Players.Add(new PlayerGameInfoData { PlayerId = botPid, RoleId = botRole, TeamId = (byte)(i + 2) });
                _offlineBots.Add((botPid, new LocalBattleAiBot(botPid, seed + i * 31)));
            }

            LoadedMapData map = LoadBattleMap(_activeBattleMapId);
            _sim = new Rule1BattleSimulation { IsOfflineSoloMode = true };
            _sim.Initialize(begin, map, localPlayerId: 1, usesFreeRule: false);
            _sim.ConfigureOfflineScenario(mode);
            ResetBattleInputAndTraffic();
            _battleTrafficClosed = true;

            AssignBattleCosmetics(begin.Players);
            _arenaView.BuildArena(_sim);
            SetScreen(ClientScreenState.Battle);
            string modeName;
            switch (mode)
            {
                case OfflinePracticeMode.BossRaid: modeName = "单人 BOSS 挑战"; break;
                case OfflinePracticeMode.BunCapture: modeName = "抢包山"; break;
                case OfflinePracticeMode.SculptureDefense: modeName = "雕塑攻防"; break;
                case OfflinePracticeMode.KickBomb: modeName = "踢泡大战"; break;
                case OfflinePracticeMode.MachineDodge: modeName = "机械世界"; break;
                case OfflinePracticeMode.BoxPush: modeName = "推箱大战"; break;
                default: modeName = $"1v{bots} 演武"; break;
            }
            ShowToast($"{modeName}开始 · {UiFactory.MapName(_catalogs, mapId)}");
        }

        /// <summary>
        /// Shows a stored round, for whoever reviews it. Nobody has to log in. From the command line:
        /// QqtangDaoistClient.exe -replay round.qrr [-replay-from seconds]
        /// </summary>
        public void StartRoundReplay(string file, uint fromMs)
        {
            try { _replayRecord = RoundRecord.Parse(File.ReadAllBytes(file)); }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)
            {
                ShowToast("战报打不开：" + e.Message);
                return;
            }
            if (_replayRecord.RulesVersion != BattleJudge.RulesVersion)
            {
                ShowToast($"战报是判定规则第 {_replayRecord.RulesVersion} 版的，本客户端是第 {BattleJudge.RulesVersion} 版，请用当时的客户端看");
                return;
            }
            _isOfflineSolo = true; // no server; leaving goes back to the login screen
            _battlePeers.Clear();
            _offlineBots.Clear();
            ResetBattleInputAndTraffic();
            _battleTrafficClosed = true;
            _replayMs = fromMs;
            _replaySpeed = 1f;
            _replayPaused = false;
            RewindReplay();
            SetScreen(ClientScreenState.Battle);
        }

        public bool IsReplay => _replay != null;

        private void RewindReplay()
        {
            _activeBattleMapId = (ushort)_replayRecord.Begin.MapId;
            _replay = new RoundReplay(_replayRecord, LoadBattleMap(_replayRecord.Begin.MapId));
            _sim = _replay.Screen;
            AssignBattleCosmetics(_replayRecord.Begin.Players);
            _arenaView.BuildArena(_sim);
        }

        private void StepReplayFrame()
        {
            double before = _replayMs;
            if (Input.GetKeyDown(KeyCode.Space)) _replayPaused = !_replayPaused;
            if (Input.GetKeyDown(KeyCode.UpArrow)) _replaySpeed = Mathf.Min(8f, _replaySpeed * 2f);
            if (Input.GetKeyDown(KeyCode.DownArrow)) _replaySpeed = Mathf.Max(0.25f, _replaySpeed / 2f);
            if (Input.GetKeyDown(KeyCode.RightArrow)) _replayMs += 5000;
            if (Input.GetKeyDown(KeyCode.LeftArrow)) _replayMs -= 5000;
            bool jumped = _replayMs != before;
            if (!_replayPaused && !_battleView.IsPauseOpen) _replayMs += Mathf.Min(Time.deltaTime, MaxFrameDeltaSeconds) * 1000f * _replaySpeed;
            _replayMs = Math.Max(0, Math.Min(_replayMs, _replayRecord.LengthMs));
            if (_replayMs < _sim.ElapsedMs) RewindReplay();
            _replay.AdvanceTo((uint)_replayMs);
            BattleAudioCue cues = _sim.ConsumeAudioCues();
            if (!jumped) PlayBattleAudioCues(cues);

            _arenaView.HasActivePet = false;
            _arenaView.SyncView(_sim, Mathf.Clamp01((float)(_replayMs - _sim.ElapsedMs) / BattleFixedStepMs));
            _battleView.UpdateHud(_sim, _activeBattleMapId);
            string Clock(double ms) => $"{(int)ms / 60000}:{(int)ms / 1000 % 60:00}";
            ShowToast($"录像 {Clock(_replayMs)} / {Clock(_replayRecord.LengthMs)}  {(_replayPaused ? "暂停" : _replaySpeed + " 倍")}（空格暂停，←→ 跳 5 秒，↑↓ 快慢）");
        }

        private bool _forceTouchControls;

        public void ApplySettings(float master, float bgm, float sfx, bool muted, float zoom, bool forceTouch = false)
        {
            _forceTouchControls = forceTouch;
            _audio.MasterVolume = master;
            _audio.BgmVolume = bgm;
            _audio.SfxVolume = sfx;
            _audio.Muted = muted;
            _audio.ApplyVolumeSettings();
            _arenaView.CameraZoom = zoom;
            if (_battleView != null)
                _battleView.TouchControls.SetMode(forceTouch ? 1 : 0);
            PlayerPrefs.SetFloat("qqt_master", master);
            PlayerPrefs.SetFloat("qqt_bgm", bgm);
            PlayerPrefs.SetFloat("qqt_sfx", sfx);
            PlayerPrefs.SetInt("qqt_muted", muted ? 1 : 0);
            PlayerPrefs.SetFloat("qqt_zoom", zoom);
            PlayerPrefs.SetInt("qqt_force_touch", forceTouch ? 1 : 0);
            PlayerPrefs.Save();
        }

        public void ToggleTouchControlsPreview()
        {
            _forceTouchControls = !_battleView.TouchControls.Root.gameObject.activeSelf; // on a phone they show without being forced
            if (_battleView != null)
                _battleView.TouchControls.SetMode(_forceTouchControls ? 1 : 2);
            PlayerPrefs.SetInt("qqt_force_touch", _forceTouchControls ? 1 : 0);
            PlayerPrefs.Save();
            ShowToast(_forceTouchControls ? "已显示触屏摇杆和按键" : "已隐藏触屏摇杆和按键");
        }

        private LoadedMapData LoadBattleMap(uint mapId)
        {
            string localMapsDir = Path.Combine(Application.streamingAssetsPath, "LocalMaps");
            if (_mapElements != null && Directory.Exists(localMapsDir))
            {
                string fileName = null;
                if (_mapFileById != null && _mapFileById.TryGetValue(mapId, out var mapped)) fileName = mapped;
                else if (mapId <= ushort.MaxValue && _catalogs.MapsById.TryGetValue((ushort)mapId, out var entry) && !string.IsNullOrEmpty(entry.FileName)) fileName = entry.FileName;
                else if (mapId == 201) fileName = "town01_4.map";
                if (!string.IsNullOrEmpty(fileName))
                {
                    string full = Path.Combine(localMapsDir, fileName);
                    if (File.Exists(full))
                    {
                        try { return MapDataLoader.ParseMapBytes(mapId, File.ReadAllBytes(full), _mapElements); }
                        catch { }
                    }
                }
            }
            return MapDataLoader.BuildFallbackArena(mapId);
        }

        // --- Public UI Action Handlers ---

        public void TriggerBattleWorldItem(uint itemId)
        {
            if (_sim == null) return;
            if (_sim.TryUseWorldItem(itemId))
            {
                if (itemId == 63) _audio.PlaySfx("needle", 0.75f);
                else if (itemId == 44 || itemId == 46) _audio.PlaySfx("wave", 0.75f);
                else _audio.PlaySfx("ui-click", 0.6f);
                if (!_isOfflineSolo) FlushOutgoingBattleEvents();
            }
            else
            {
                ShowToast(itemId == 63 ? "被困住并且有针才能自救" : "现在用不了这个道具");
            }
        }

        public void TriggerBattleProjectileItem()
        {
            if (_sim?.LocalActor == null) return;
            uint actionId = _sim.LocalActor.AxeCount > 0 ? 46u : 44u;
            TriggerBattleWorldItem(actionId);
        }

        public void TriggerBattleModeSkill()
        {
            if (_sim == null) return;
            uint preparedPropId = 0;
            if (!_isOfflineSolo)
            {
                // Auto-pick first carried Adventure/Item-field prepared consumable (Revive card 20100 / Medkit 20050 / Stamina potion 20043/20044)
                ushort[] candidates = { 20100, 20050, 20043, 20044 };
                foreach (ushort cid in candidates)
                {
                    if (_store.OwnsItem(cid)) { preparedPropId = cid; break; }
                }
            }
            if (_sim.TryTriggerModeSkill(preparedPropId))
            {
                _audio.PlaySfx("wave", 0.72f);
                if (!_isOfflineSolo) FlushOutgoingBattleEvents();
            }
            else
            {
                ShowToast("现在没有可用的绝技，也没有带上对局道具");
            }
        }

        public void TriggerCancelPreparedProp()
        {
            if (_sim == null) return;
            if (_sim.TryCancelPreparedProp())
            {
                if (!_isOfflineSolo) FlushOutgoingBattleEvents();
                ShowToast("已取消");
            }
        }

        /// <summary>The running or last round has a record on the server, so somebody in it can be reported.</summary>
        public bool CanReportPlayers => _roundGameId != 0 && !_isOfflineSolo;

        /// <summary>Reports a player of the running or last round. The server notes it for that round's record.</summary>
        public async void RequestReportPlayer(ushort playerId)
        {
            await RunSafeAsync(async () =>
            {
                if (!CanReportPlayers)
                {
                    ShowToast("这一局没有战报，不能举报");
                    return;
                }
                await _session.SendGameEventTcpAsync(_store.RoomId, JudgedRound.ReportSchema, JudgedRound.BuildReport(_roundGameId, playerId, _sim?.ElapsedMs ?? 0));
                ShowToast("已举报，客服会查看这一局的录像");
            });
        }

        public async void RequestAdventureNextMap()
        {
            await RunSafeAsync(async () =>
            {
                if (_sim == null || !_store.InRoom) return;
                uint continueId = _store.CurrentGameBegin != null
                    ? unchecked((uint)_store.CurrentGameBegin.ContinueId)
                    : 0xFFFFFFFFu;
                await _session.SendAdventureNextMapAsync(_store.RoomId, continueId, 0, _sim.ElapsedMs);
                ShowToast("走进传送门，前往下一关");
            });
        }

        public void TriggerBattleEmotion(uint emotionId)
        {
            if (_sim == null) return;
            _sim.TriggerLocalEmotion(_isOfflineSolo ? 0u : _store.Uin, emotionId);
            if (!_isOfflineSolo) FlushOutgoingBattleEvents();
        }

        /// <summary>A solo round starts from the title or, after the login, from the lobby. Back to where the player came from.</summary>
        private void LeaveSoloRound()
        {
            _isOfflineSolo = false;
            _offlineBots.Clear();
            _sim = null;
            SetScreen(!_store.IsLoggedIn ? ClientScreenState.Login : _store.InRoom ? ClientScreenState.Room : ClientScreenState.MainShell);
        }

        public void ReturnToRoomAfterSettlement()
        {
            _audio.PlaySfx("ui-click", 0.5f);
            if (_isOfflineSolo)
            {
                LeaveSoloRound();
                return;
            }
            CloseBattleTraffic();
            _store.ExitBattleToRoom();
            SetScreen(_store.InRoom ? ClientScreenState.Room : ClientScreenState.MainShell);
        }

        public async void RequestLogin(string host, int port, uint uin, string password, byte roleId)
        {
            _loginView.SetStatus("正在进入灵葫堂…", busy: true);
            try
            {
                var login = await _session.ConnectAndLoginAsync(host, port, uin, password, roleId);
                PlayerPrefs.SetString("qqt_host", host);
                PlayerPrefs.SetInt("qqt_port", port);
                PlayerPrefs.SetInt("qqt_uin", unchecked((int)uin));
                PlayerPrefs.SetInt("qqt_role", _hero = roleId);
                PlayerPrefs.Save();
                _store.ApplyLogin(login, uin, _session.Nickname, _session.Gender);
                _roundGameId = 0; // the server takes a report only over the connection the round was played on
                _loginView.SetStatus(string.Empty);
                SetScreen(ClientScreenState.MainShell);
                ShowToast($"欢迎回到灵葫堂，{_session.Nickname}！");
                RequestRefreshLobby();
                RequestRefreshPets();
                RequestRefreshSocial();
                _ = _session.CheckConfigFilesAsync();
                if (_commerce.Uin != uin) _commerce.SignOut(); // a shop session left over from another account
                _ = StartCommerceAsync();
            }
            catch (Exception ex)
            {
                Debug.LogWarning(ex);
                _loginView.SetStatus(ex is InvalidOperationException ? ServerWords(ex.Message) : "连不上服务器，请检查网络后再试");
            }
        }

        public async void RequestLogout()
        {
            await RunSafeAsync(async () =>
            {
                if (_store.InRoom) await _session.LeaveRoomAsync(_store.RoomId);
                await _session.LogoutAsync();
                _commerce.SignOut();
                _store.ResetAll();
                SetScreen(ClientScreenState.Login);
                _loginView.SetStatus("已退出账号");
            });
        }

        public async void RequestRefreshLobby()
        {
            await RunSafeAsync(async () =>
            {
                var rooms = await _session.RefreshRoomListAsync();
                _store.ApplyRoomList(rooms);
                var players = await _session.RefreshPlayerListAsync();
                _store.ApplyPlayerList(players);
            }, silent: true);
        }

        public async void RequestRefreshMoney()
        {
            await RunSafeAsync(async () =>
            {
                var m = await _session.GetGameMoneyAsync();
                if (m.ResultId == 0) _store.UpdateMoney(m.Money);
                ShowToast($"糖币余额 {UiFactory.Number(m.Money)}");
            });
        }

        public async void RequestCreateRoom(string name, RoomPropertyFlag flag, RoomGameType gameType, string password)
        {
            await RunSafeAsync(async () =>
            {
                ushort rid = await _session.CreateRoomAsync(name, flag, gameType, password);
                var enter = await _session.EnterRoomAsync(rid, _hero, password);
                _store.ApplyEnterRoom(enter, name);
                if (gameType == RoomGameType.CompetitiveNoItem || gameType == RoomGameType.CompetitiveItem)
                {
                    uint myPoints = _store.GameInfo != null ? _store.GameInfo.Point : 0u;
                    bool hasVip = _store.OwnsItem(StaticCatalogs.VipCardItemId);
                    ushort defaultMap = _catalogs.GetDefaultMapIdForRoomType(gameType, myPoints, hasVip);
                    await _session.SelectMapAsync(rid, defaultMap, gameType);
                    _store.ApplyLocalMapSelected(defaultMap);
                }
                SetScreen(ClientScreenState.Room);
                await SeatMyHeroAsync(rid, enter.Players);
            });
        }

        public async void RequestEnterRoom(ushort roomId, string roomName, string password)
        {
            await RunSafeAsync(async () =>
            {
                var enter = await _session.EnterRoomAsync(roomId, _hero, password);
                if (enter.ResultId != 0)
                {
                    ShowToast("进不去这个房间：可能满员、已开局，或者密码不对");
                    return;
                }
                _store.ApplyEnterRoom(enter, roomName);
                SetScreen(ClientScreenState.Room);
            });
        }

        public async void RequestQuickJoin(RoomGameType gameType)
        {
            await RunSafeAsync(async () =>
            {
                var join = await _session.QuickJoinRoomAsync(gameType);
                if (join.ResultId != 0)
                {
                    ShowToast("现在没有等人的房间，自己开一间吧");
                    return;
                }
                _store.ApplyJoinRoom(join);
                SetScreen(ClientScreenState.Room);
                await SeatMyHeroAsync(join.RoomId, join.Players);
            });
        }

        /// <summary>Whoever makes a room or joins quickly is seated by the server with the hero it knew before.</summary>
        private async Task SeatMyHeroAsync(ushort roomId, List<RoomMemberData> players)
        {
            var me = players.Find(p => p.PlayerId == _store.PlayerId);
            if (me?.GameInfo != null && me.GameInfo.RoleId != _hero) await _session.ChangeRoleAsync(roomId, _hero);
        }

        public async void RequestLeaveRoom()
        {
            if (_isOfflineSolo)
            {
                LeaveSoloRound();
                return;
            }
            CloseBattleTraffic();
            await RunSafeAsync(async () =>
            {
                if (_store.InRoom) await _session.LeaveRoomAsync(_store.RoomId);
                _store.ClearRoom();
                SetScreen(ClientScreenState.MainShell);
                RequestRefreshLobby();
            });
        }

        public async void RequestSelectMap(ushort mapId)
        {
            await RunSafeAsync(async () =>
            {
                uint myPoints = _store.GameInfo != null ? _store.GameInfo.Point : 0u;
                bool hasVip = _store.OwnsItem(StaticCatalogs.VipCardItemId);
                if (!_catalogs.ValidateCompetitiveMapSelection(mapId, _store.GameType, _store.RoomMembers.Count, myPoints, hasVip, out string rejectReason))
                {
                    ShowToast(rejectReason);
                    return;
                }
                await _session.SelectMapAsync(_store.RoomId, mapId, _store.GameType);
                // Server broadcasts 0x0079 only to peers (excluding room owner), so confirm locally after 0x0078 succeeds.
                _store.ApplyLocalMapSelected(mapId);
                ShowToast($"地图换成了「{UiFactory.MapName(_catalogs, mapId)}」");
            });
        }

        public async void RequestChangeRoomType(RoomGameType next)
        {
            await RunSafeAsync(async () =>
            {
                await _session.ChangeRoomTypeAsync(_store.RoomId, next);
                // Server broadcasts 0x0077 only to peers, so confirm locally after 0x0076 succeeds.
                _store.ApplyLocalRoomTypeChanged(next);
                if (next == RoomGameType.CompetitiveNoItem || next == RoomGameType.CompetitiveItem)
                {
                    uint myPoints = _store.GameInfo != null ? _store.GameInfo.Point : 0u;
                    bool hasVip = _store.OwnsItem(StaticCatalogs.VipCardItemId);
                    ushort defaultMap = _catalogs.GetDefaultMapIdForRoomType(next, myPoints, hasVip);
                    await _session.SelectMapAsync(_store.RoomId, defaultMap, next);
                    _store.ApplyLocalMapSelected(defaultMap);
                }
                ShowToast($"模式换成了「{LobbyAndNavView.ModeLabel(next)}」");
            });
        }

        public async void RequestModifyRoom(string name, RoomPropertyFlag flag, string password)
        {
            await RunSafeAsync(async () =>
            {
                await _session.ModifyRoomAsync(_store.RoomId, name, flag, password, _store.GameType, true, !string.IsNullOrEmpty(password));
                _store.ApplyLocalRoomModified(name, flag);
                ShowToast("房间设置已保存");
            });
        }

        public async void RequestSetSeatStatus(byte seatId, bool locked)
        {
            await RunSafeAsync(async () =>
            {
                await _session.SetSeatStatusAsync(_store.RoomId, seatId, locked);
            });
        }

        public async void RequestKickPlayer(ushort playerId, uint uin)
        {
            await RunSafeAsync(async () =>
            {
                ushort res = await _session.KickOffPlayerAsync(_store.RoomId, playerId, uin);
                if (res != 0) ShowToast("请不走这位玩家，可能带着防踢卡");
            });
        }

        public async void RequestChangeTeam(byte teamId)
        {
            await RunSafeAsync(async () => await _session.ChangeTeamAsync(_store.RoomId, teamId));
        }

        private byte _hero = 1;

        /// <summary>The player's hero from now on: remembered for the next start, taken into the next room, changed at once in the present one.</summary>
        public void ChooseHero(byte roleId)
        {
            _hero = roleId;
            PlayerPrefs.SetInt("qqt_role", roleId);
            _loginView.ApplySavedDefaults(null, 0, 0, roleId); // the title page signs in with the hero it shows
            if (_store.InRoom) RequestChangeRole(roleId);
            else _store.GameInfo.RoleId = roleId;
        }

        public async void RequestChangeRole(byte roleId)
        {
            await RunSafeAsync(async () => await _session.ChangeRoleAsync(_store.RoomId, roleId));
        }

        public async void RequestSetReady(bool ready)
        {
            await RunSafeAsync(async () => await _session.SetReadyAsync(_store.RoomId, ready));
        }

        public async void RequestToggleSpecialCard(ushort itemId)
        {
            await RunSafeAsync(async () =>
            {
                byte next = (byte)(_store.HasActiveItem(itemId) ? 2 : 0); // the card counts unless it lies in the cabinet
                await _session.SetItemStatusAsync(itemId, next);
                _store.SetInventoryItemStatusLocal(itemId, next, 0);
                ShowToast(next == 0 ? $"已启用 {_catalogs.GetItemName(itemId)}" : $"已停用 {_catalogs.GetItemName(itemId)}，收进了收藏柜");
            });
        }

        public async void RequestCycleChatBackground()
        {
            await RunSafeAsync(async () =>
            {
                var list = await _session.GetBackgroundListAsync();
                if (list.BackgroundIds.Count == 0) return;
                _chatBgCursor = (_chatBgCursor + 1) % list.BackgroundIds.Count;
                uint bgId = list.BackgroundIds[_chatBgCursor];
                await _session.UseBackgroundAsync(_store.RoomId, bgId);
                ShowToast("聊天室换了新背景");
            });
        }

        public async void RequestStartGame()
        {
            await RunSafeAsync(async () =>
            {
                ushort res = await _session.StartGameAsync(_store.RoomId);
                if (res == 0) return;
                bool adventure = _store.GameType == RoomGameType.Adventure;
                ShowToast(res switch // StartGameResult… of the server
                {
                    0xF002 => "还有道友没准备好",
                    0xF003 => "队伍不对：至少要两队，每队人数一样",
                    0xF004 when adventure => "一个人探险要有「单人探险卡」，商城里有",
                    0xF004 when _store.HasActiveItem(SpecialItemIds.CompetitiveAiCard) => "一个人还不能开始，等道友进来吧", // no computer players on this server
                    0xF004 => "一个人还不能开始：等道友进来，或者用「AI 对战卡」",
                    _ => "现在还不能开始"
                });
            });
        }

        public async void RequestSendLobbyChat(string text, bool smallBugle)
        {
            await RunSafeAsync(async () =>
            {
                ushort res = await _session.SendSectionChatAsync(text, smallBugle);
                if (res != 0) ShowToast("消息没有发出去");
            });
        }

        public async void RequestSendAcrossSectionChat(uint targetUin, string text)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.SendAcrossSectionChatAsync(text, targetUin);
                if (res.ResultId != 0)
                {
                    ShowToast("私聊没有发出去，对方可能不在线");
                }
                else
                {
                    _store.AppendLocalLobbyChat($"[私聊->{targetUin}]", text, highlight: true);
                    _lobbyView.Refresh();
                }
            });
        }

        public async void RequestSendRoomChat(string text)
        {
            await RunSafeAsync(async () =>
            {
                ushort res = await _session.SendRoomChatAsync(_store.RoomId, text);
                if (res != 0) ShowToast("消息没有发出去");
            });
        }

        public async void RequestSetItemStatus(ushort itemId, byte newStatus)
        {
            await RunSafeAsync(async () =>
            {
                string targetSlot = _catalogs.GetEquipmentSlot(itemId);
                byte hero = string.IsNullOrEmpty(targetSlot) ? (byte)0 : _hero; // clothes belong to one hero, a potion goes with all of them
                await _session.SetItemStatusAsync(itemId, newStatus, hero);
                if (newStatus == 1)
                {
                    // Server keeps one item per (uin, role_id, slot) via player_loadouts ON CONFLICT:
                    // clear any prior local item sharing the same slot on this role.
                    if (!string.IsNullOrEmpty(targetSlot))
                    {
                        for (int i = _store.Inventory.Count - 1; i >= 0; i--)
                        {
                            var other = _store.Inventory[i];
                            if (other.Status == 1 && other.RoleId == _hero && other.ItemId != itemId &&
                                _catalogs.GetEquipmentSlot(other.ItemId) == targetSlot)
                            {
                                _store.SetInventoryItemStatusLocal(other.ItemId, 0, 0);
                            }
                        }
                    }
                }
                _store.SetInventoryItemStatusLocal(itemId, newStatus, hero);
                ShowToast(newStatus == 1 ? hero == 0 ? "下一局会带上它" : "已装备" : newStatus == 2 ? "已收进收藏柜" : "已放回背包");
            });
        }

        public async void RequestQueryShopCatalog()
        {
            await RunSafeAsync(async () =>
            {
                var resp = await _session.QueryShopListAsync(_shopCatalogVersion);
                if (resp.LatestShopListVersion > 0) _shopCatalogVersion = resp.LatestShopListVersion;
                ShowToast("商城已刷新");
            });
        }

        public async void RequestBuyCommodity(uint commodityId, string name)
        {
            await RunSafeAsync(async () =>
            {
                var resp = await _session.BuyCommodityAsync(commodityId, ShopPaymentMethod.GameMoney, _shopCatalogVersion);
                if (resp.ResultId == 0)
                {
                    _store.UpdateMoney(resp.TicketLeft);
                    ShowToast($"买到了「{name}」，剩余 {UiFactory.Number(resp.TicketLeft)} 糖币");
                }
                else
                {
                    ShowToast($"没有买成：{ServerWords(resp.ResultString)}");
                }
            });
        }

        public async void RequestBreakEgg(uint hammerId, uint eggId, Action<BreakEggResponseData> onDone)
        {
            await RunSafeAsync(async () =>
            {
                var resp = await _session.BreakEggAsync(hammerId, eggId);
                onDone?.Invoke(resp);
                ShowToast(resp.ResultId == 0 ? $"砸出了「{_catalogs.GetItemName((ushort)resp.ShowItemId)}」！" : $"没有砸成：{ServerWords(resp.AttachInfo)}");
            });
        }

        public async void RequestCombineForge(uint productItemId, uint bookItemId, List<uint> materialIds)
        {
            await RunSafeAsync(async () =>
            {
                var resp = await _session.CombineForgeAsync(0, productItemId, bookItemId, materialIds);
                ShowToast(resp.ResultId == 0 ? $"合成了「{_catalogs.GetItemName((ushort)productItemId)}」" : $"没有合成：{ServerWords(resp.Reason)}");
            });
        }

        public async void RequestForgeAvatar(uint itemId, uint materialId, Action<ForgeResponseData> onDone)
        {
            await RunSafeAsync(async () =>
            {
                var resp = await _session.ForgeAvatarAsync(1, itemId, materialId); // 1 = apply; the server knows 1, 3 and 4 and refuses the rest
                onDone?.Invoke(resp);
                ShowToast(resp.ResultId == 0 ? "锻造成功！" : resp.Reason == "锻造失败" ? "这次没有成功，再试一颗水晶吧" : $"没有锻造：{ServerWords(resp.Reason)}");
            });
        }

        public async void RequestRefreshPets()
        {
            await RunSafeAsync(async () =>
            {
                var pets = await _session.RefreshPetsAsync();
                _store.ApplyPets(pets);
            }, silent: true);
        }

        public async void RequestHandlePet(PetEventId eventId, uint petId, string param = "")
        {
            await RunSafeAsync(async () =>
            {
                var resp = await _session.HandlePetAsync(eventId, petId, param ?? string.Empty);
                if (resp.ResultId == 0 && resp.Pet != null)
                    _store.ApplySinglePetUpdate(resp.Pet, eventId);
                ShowToast(resp.ResultId == 0 ? PetDone(eventId) : $"没有成功：{ServerWords(resp.Reason)}");
            });
        }

        public async void RequestRefreshSocial()
        {
            await RunSafeAsync(async () =>
            {
                var fl = await _session.RefreshFriendsAsync();
                _store.ApplyFriendList(fl);
                var m = await _session.GetMarriageInfoAsync();
                _store.ApplyMarriageInfo(m);
                if (_store.KinIndex > 0)
                {
                    var kb = await _session.FetchKinBaseAsync(_store.KinIndex);
                    _store.ApplyKinBase(kb);
                    var km = await _session.FetchKinMembersAsync(_store.KinIndex, kb.ListUpdate);
                    _store.ApplyKinMembers(km);
                }
            }, silent: true);
        }

        public async void RequestAddFriend(uint targetUin, string word)
        {
            await RunSafeAsync(async () =>
            {
                await _session.AddFriendAsync(targetUin, word);
                ShowToast("好友申请已发出");
            });
        }

        public async void RequestFindFriend(uint targetUin)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.FindFriendAsync(targetUin);
                _store.LastFindFriend = res;
                _socialView.RefreshSocial();
            });
        }

        public async void RequestAnswerFriend(uint requesterUin, bool accepted)
        {
            await RunSafeAsync(async () =>
            {
                await _session.AnswerFriendAsync(requesterUin, accepted);
                _store.PendingFriendRequests.RemoveAll(r => r.RequesterUin == requesterUin);
                var fl = await _session.RefreshFriendsAsync();
                _store.ApplyFriendList(fl);
            });
        }

        public async void RequestRemoveFriend(uint targetUin)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.RemoveFriendAsync(targetUin);
                if (res.ResultId == 0)
                {
                    _store.FriendUins.Remove(targetUin);
                    _store.FriendDetails.Remove(targetUin);
                    _socialView.RefreshSocial();
                    ShowToast("已移除好友");
                }
            });
        }

        public async void RequestCreateKin(string name, string declaration)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.CreateKinAsync(name, declaration);
                if (res.ErrorNo == 0 && res.KinIndex > 0)
                {
                    var kb = await _session.FetchKinBaseAsync(res.KinIndex);
                    _store.ApplyKinBase(kb);
                    var km = await _session.FetchKinMembersAsync(res.KinIndex);
                    _store.ApplyKinMembers(km);
                    ShowToast($"家族「{name}」创建好了！");
                }
                else
                {
                    ShowToast($"家族没有建成：{ServerWords(res.Reason)}");
                }
            });
        }

        public async void RequestInviteKin(uint targetUin)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.InviteToKinAsync(_store.KinIndex, targetUin);
                ShowToast(string.IsNullOrEmpty(res.Reason) ? "家族邀请已发出" : ServerWords(res.Reason));
            });
        }

        public async void RequestAnswerKinInvite(uint inviterUin, uint kinIndex, bool accepted)
        {
            await RunSafeAsync(async () =>
            {
                await _session.AnswerKinInviteAsync(inviterUin, kinIndex, accepted);
                _store.PendingKinInvites.RemoveAll(x => x.KinIndex == kinIndex && x.InviterUin == inviterUin);
                if (accepted && kinIndex > 0)
                {
                    await Task.Delay(120);
                    var kb = await _session.FetchKinBaseAsync(kinIndex);
                    _store.ApplyKinBase(kb);
                    var km = await _session.FetchKinMembersAsync(kinIndex, kb.ListUpdate);
                    _store.ApplyKinMembers(km);
                    ShowToast($"已加入家族「{kb.Name}」！");
                }
                _socialView.RefreshSocial();
            });
        }

        public async void RequestSendKinChat(string message)
        {
            await RunSafeAsync(async () => await _session.SendKinChatAsync(_store.KinIndex, message));
        }

        public async void RequestSetKinNotification(string notice)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.SetKinNotificationAsync(_store.KinIndex, notice);
                if (res.Result == 0)
                {
                    var kb = await _session.FetchKinBaseAsync(_store.KinIndex);
                    _store.ApplyKinBase(kb);
                    ShowToast("家族公告已更新");
                }
                else ShowToast($"公告没有改成：{ServerWords(res.Reason)}");
            });
        }

        public async void RequestSetKinDeclaration(string decl)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.SetKinDeclarationAsync(_store.KinIndex, decl);
                if (res.Result == 0)
                {
                    var kb = await _session.FetchKinBaseAsync(_store.KinIndex);
                    _store.ApplyKinBase(kb);
                    ShowToast("家族宣言已更新");
                }
                else ShowToast($"宣言没有改成：{ServerWords(res.Reason)}");
            });
        }

        public async void RequestUpdateKinTitle(string title)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.UpdateKinTitleAsync(_store.KinIndex, title);
                if (res.Result == 0)
                {
                    var kb = await _session.FetchKinBaseAsync(_store.KinIndex);
                    _store.ApplyKinBase(kb);
                    ShowToast("家族称号已更新");
                }
                else ShowToast($"称号没有改成：{ServerWords(res.Reason)}");
            });
        }

        public async void RequestSetKinBadge(uint badgeId)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.SetKinBadgeAsync(_store.KinIndex, badgeId);
                if (res.Result == 0)
                {
                    var kb = await _session.FetchKinBaseAsync(_store.KinIndex);
                    _store.ApplyKinBase(kb);
                    ShowToast("家族徽章已更换");
                }
                else ShowToast("徽章没有换成，可能没有权限或还没有这枚徽章");
            });
        }

        public async void RequestAssignKinAuthority(uint dstUin, uint authorityId)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.AssignKinAuthorityAsync(_store.KinIndex, dstUin, authorityId);
                if (res.Result == 0)
                {
                    var km = await _session.FetchKinMembersAsync(_store.KinIndex);
                    _store.ApplyKinMembers(km);
                    ShowToast("成员职级已调整");
                }
                else ShowToast($"职级没有调整：{ServerWords(res.Reason)}");
            });
        }

        public async void RequestRefreshKinTop()
        {
            await RunSafeAsync(async () =>
            {
                var top = await _session.FetchKinTopAsync(_store.KinIndex);
                _store.ApplyKinTop(top);
            });
        }

        public async void RequestKickKinMember(uint targetUin)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.KickKinMemberAsync(_store.KinIndex, targetUin);
                if (res.Result == 0)
                {
                    var km = await _session.FetchKinMembersAsync(_store.KinIndex);
                    _store.ApplyKinMembers(km);
                    ShowToast("已请出这位成员");
                }
                else ShowToast($"没有请出：{ServerWords(res.Reason)}");
            });
        }

        public async void RequestExitKin()
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.ExitKinAsync(_store.KinIndex);
                if (res.Result == 0) { _store.ClearKin(); ShowToast("已退出家族"); }
                else ShowToast($"没有退出：{ServerWords(res.Reason)}");
            });
        }

        public async void RequestDismissKin()
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.DismissKinAsync(_store.KinIndex);
                if (res.Result == 0) { _store.ClearKin(); ShowToast("家族已解散"); }
                else ShowToast($"没有解散：{ServerWords(res.Reason)}");
            });
        }

        public async void RequestSpark(uint targetUin, string word)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.RequestSparkAsync(targetUin, word);
                ShowToast(res.Result == 0 ? "求婚已送出，等对方回应！" : "求婚没有送出，对方可能不在线");
            });
        }

        public async void RequestAnswerSpark(uint proposerUin, bool accepted)
        {
            await RunSafeAsync(async () =>
            {
                await _session.AnswerSparkAsync(proposerUin, accepted);
                _store.PendingSparks.RemoveAll(s => s.ProposerUin == proposerUin);
                var m = await _session.GetMarriageInfoAsync();
                _store.ApplyMarriageInfo(m);
            });
        }

        public async void RequestModifyLoveWord(string loveWord)
        {
            await RunSafeAsync(async () =>
            {
                if (_store.Marriage == null || !_store.Marriage.IsMarried) { ShowToast("还没有结为道侣"); return; }
                var res = await _session.ModifyLoveWordAsync(_store.Marriage.MarriageUin, loveWord);
                if (res.Result == 0)
                {
                    var m = await _session.GetMarriageInfoAsync();
                    _store.ApplyMarriageInfo(m);
                    ShowToast("爱情宣言已更新");
                }
            });
        }

        public async void RequestDivorce()
        {
            await RunSafeAsync(async () =>
            {
                if (_store.Marriage == null || !_store.Marriage.IsMarried) { ShowToast("还没有结为道侣"); return; }
                var res = await _session.DivorceAsync(_store.Marriage.MarriageUin);
                if (res.Result == 0)
                {
                    _store.ApplyMarriageInfo(null);
                    ShowToast("已解除道侣关系");
                }
            });
        }

        public async void RequestStartWedding(ushort weddingModeId)
        {
            await RunSafeAsync(async () =>
            {
                if (_store.Marriage == null || !_store.Marriage.IsMarried) { ShowToast("先结为道侣，才能办婚礼"); return; }
                var res = await _session.StartWeddingAsync(_store.Marriage.MarriageUin, weddingModeId);
                ShowToast(res.Result == 0
                    ? $"已向 {_store.Marriage.SpouseNickname} 发起{(weddingModeId == 1 ? "中式" : "西式")}婚礼！"
                    : res.Word == "操作失败" ? "婚礼没有办成：道侣要在房间里，一个房间只能办一场"
                    : $"婚礼没有办成：{ServerWords(res.Word)}");
            });
        }

        public async void RequestAnswerWedding(uint proposerUin, bool accepted)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.AnswerWeddingAsync(proposerUin, accepted);
                _store.PendingWeddings.RemoveAll(w => w.ProposerUin == proposerUin);
                _socialView.RefreshSocial();
                ShowToast(res.Result == 0
                    ? (accepted ? "婚礼礼成！百年好合！" : "已婉拒婚礼邀请")
                    : $"没有回应成：{ServerWords(res.Word)}");
            });
        }

        public async void RequestChangeWeddingMode(ushort weddingModeId)
        {
            await RunSafeAsync(async () =>
            {
                var res = await _session.ChangeWeddingModeAsync(weddingModeId);
                ShowToast(res.Result == 0
                    ? $"婚礼礼堂已切换为{(weddingModeId == 1 ? "中式礼堂" : "西式教堂")}"
                    : $"礼堂没有换成：{ServerWords(res.Word)}");
            });
        }

        public async void RequestUseItemInRoom(ushort itemId)
        {
            await RunSafeAsync(async () =>
            {
                // In the lobby as well: what the server takes here is the learning of a recipe book.
                ushort res = await _session.UseItemInRoomAsync(_store.InRoom ? _store.RoomId : ushort.MaxValue, itemId);
                ShowToast(res == 0 ? $"学会了「{_catalogs.GetItemName(itemId)}」" : "现在用不了这个道具");
            });
        }

        public async void RequestEnterTreasureRoom()
        {
            await RunSafeAsync(async () =>
            {
                var resp = await _session.EnterTreasureRoomAsync();
                if (resp.ResultId == 0)
                {
                    _store.ActiveTreasureRoom = resp;
                    _battleView.ShowTreasureRoom(resp);
                    _audio.PlaySfx("pickup", 0.7f);
                }
                else
                {
                    ShowToast("还没有拿到藏宝室的资格");
                }
            });
        }

        public async void RequestGetTreasureItem(uint itemId)
        {
            await RunSafeAsync(async () =>
            {
                ushort res = await _session.GetTreasureItemAsync(itemId);
                if (res == 0)
                {
                    _audio.PlaySfx("pickup", 0.8f);
                    if (_store.ActiveTreasureRoom != null)
                    {
                        _store.ActiveTreasureRoom.Items.RemoveAll(it => it.ItemId == itemId);
                        _battleView.ShowTreasureRoom(_store.ActiveTreasureRoom);
                    }
                    ShowToast($"捡到了「{_catalogs.GetItemName((ushort)itemId)}」");
                }
                else
                {
                    ShowToast("没有捡到，可能被别人先拿走了");
                }
            });
        }

        public async void RequestLeaveTreasureRoom()
        {
            await RunSafeAsync(async () =>
            {
                await _session.LeaveTreasureRoomAsync();
                _store.ActiveTreasureRoom = null;
                _battleView.HideTreasureRoom();
            });
        }

        // --- Commerce: shop, 灵石 wallet, gifts, pass and try-ons. The views read ClientStateStore.CommerceCatalog,
        // CommerceMe and CommercePass, which stay null (shop hidden) while the commerce service is not reachable.

        /// <summary>「经典显示」: everyone shows the default look in battle, with no skins, trails or entrances. Applies from the next match.</summary>
        public bool ClassicDisplay { get; private set; }

        public void SetClassicDisplay(bool on)
        {
            ClassicDisplay = on;
            PlayerPrefs.SetInt("qqt_classic_display", on ? 1 : 0);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// Shows one rewarded video and reports whether the player watched it to the end. A mini-game platform
        /// layer sets it while a video is loaded and clears it otherwise; while it is null the ad entry stays hidden.
        /// </summary>
        public Func<Task<bool>> ShowRewardedAd { get; set; }

        /// <summary>The ad try-on entry may be shown only while this is true: ads are switched on, a video is loaded and this week's count is not used up.</summary>
        public bool CanShowRewardedAd => ShowRewardedAd != null && _store.CommerceCatalog != null && _store.CommerceCatalog.AdsEnabled &&
                                         _store.CommerceMe != null && _store.CommerceMe.AdsLeftThisWeek > 0;

        /// <summary>The payment provider this build pays through: "dev" for local tests; a platform layer sets its own.</summary>
        public string PaymentProvider { get; set; } = "dev";

        /// <summary>
        /// Pays a top-up order in the platform's payment SDK and reports whether the player completed it.
        /// The platform layer sets it together with <see cref="PaymentProvider"/>; "dev" needs none.
        /// </summary>
        public Func<CommerceOrder, Task<bool>> PayOrder { get; set; }

        /// <summary>The top-up entry may be shown only while this is true: there is something to buy, and both the service and this build can take the payment.</summary>
        public bool CanTopUp => _store.CommerceCatalog != null && _store.CommerceCatalog.TopUps.Count > 0 &&
                                _store.CommerceCatalog.PaymentProviders.Contains(PaymentProvider) && (PaymentProvider == "dev" || PayOrder != null);

        /// <summary>
        /// Platform sign-in (WeChat, Douyin, Steam, ...). The commerce service checks the platform credential, owns
        /// the game account behind it and returns a one-time game password, which then logs in to the game server.
        /// </summary>
        public async void RequestPlatformLogin(string provider, string credential, string host, int port, byte roleId)
        {
            _loginView.SetStatus("正在登录…", busy: true);
            try
            {
                CommerceSession session = await _commerce.LoginAsync(provider, credential);
                RequestLogin(host, port, session.Uin, session.GamePassword, roleId);
            }
            catch (CommerceException ex)
            {
                _loginView.SetStatus(ex.Kind == CommerceException.Network ? "连不上服务器，请检查网络后再试" : ServerWords(ex.Message));
            }
        }

        /// <summary>
        /// Reloads the wallet, owned items and pass. Call it when the shop or the pass page opens. It also looks for
        /// the service again when that did not answer at login, so a restart does not hide the shop until the next login.
        /// </summary>
        public async void RequestCommerceRefresh()
        {
            if (_store.CommerceCatalog == null) await StartCommerceAsync();
            else await RunCommerceAsync(RefreshCommerceAsync, silent: true);
        }

        /// <summary>Buys 灵石 with real money: productId is a CommerceCatalog.TopUps entry.</summary>
        public async void RequestTopUp(string productId)
        {
            if (!CanTopUp) return;
            ShowToast("正在下单…");
            await RunCommerceAsync(async () =>
            {
                CommerceOrder order = await _commerce.CreateOrderAsync(productId, PaymentProvider);
                if (PaymentProvider == "dev") order = await _commerce.DevPayOrderAsync(order.Id);
                else if (!await PayOrder(order))
                {
                    ShowToast("支付未完成");
                    return;
                }
                // The provider reports the payment to the service on its own; wait for that to land.
                uint uin = _commerce.Uin;
                for (int attempt = 0; attempt < 10 && order.State != "paid"; attempt++)
                {
                    await Awaitable.WaitForSecondsAsync(1f); // Task.Delay needs a timer thread, which a WebGL mini-game lacks
                    if (_commerce.Uin != uin) return;        // logged out or switched account while waiting
                    order = await _commerce.GetOrderAsync(order.Id);
                }
                await RefreshCommerceAsync();
                ShowToast(order.State == "paid" ? $"充值成功，到账 {order.Spirit} 灵石" : "支付处理中，到账后会自动显示");
            });
        }

        /// <summary>
        /// Buys a CommerceCatalog SKU with 灵石: a cosmetic, the rest of a series or a pass volume's premium track.
        /// price is the one the player was shown and agreed to. A non-zero recipientUin gifts a cosmetic.
        /// </summary>
        public async void RequestCommercePurchase(string sku, long price, uint recipientUin = 0)
        {
            if (_store.CommerceCatalog == null) return;
            ShowToast("正在购买…");
            await RunCommerceAsync(async () =>
            {
                CommercePurchase bought;
                try
                {
                    // One request id per click: if the answer is lost the client asks again with the same id, so the player pays once.
                    bought = await _commerce.PurchaseAsync(CommerceClient.NewRequestId(), sku, price, recipientUin);
                }
                catch (CommerceException ex) when (ex.Kind == CommerceException.PriceChanged)
                {
                    await StartCommerceAsync(); // show the new price, so the player can decide again
                    throw;
                }
                string done = recipientUin != 0 ? $"已送给 {(_store.FriendDetails.TryGetValue(recipientUin, out var friend) ? friend.Nickname : recipientUin.ToString())}"
                    : bought.PassVolume != 0 ? "典藏轨已解锁" : "购买成功，到账后在背包里穿上";
                ShowToast($"{done}！剩余灵石 {bought.Balance}");
                await RefreshUntilDeliveredAsync();
            });
        }

        /// <summary>Claims every reward reached in a pass volume, on both tracks.</summary>
        public async void RequestPassClaim(int volume)
        {
            if (_store.CommerceCatalog == null) return;
            ShowToast("正在领取…");
            await RunCommerceAsync(async () =>
            {
                _store.ApplyCommercePass(await _commerce.ClaimPassAsync(volume));
                ShowToast("奖励已领取，到账后在背包里查看");
                await RefreshUntilDeliveredAsync();
            });
        }

        /// <summary>Plays a rewarded video, then lets the player see a shop cosmetic on their own screen for an hour.</summary>
        public async void RequestAdTryOn(ushort itemId)
        {
            if (!CanShowRewardedAd) return;
            await RunCommerceAsync(async () =>
            {
                if (!await ShowRewardedAd()) return; // closed early: no reward, and nothing is counted
                await _commerce.RewardAdAsync(CommerceClient.NewRequestId(), itemId);
                await RefreshCommerceAsync();
                ShowToast($"试穿 1 小时：{_catalogs.GetItemName(itemId)}（仅自己可见）");
            });
        }

        // Runs after a game login. When no commerce service answers, the catalog stays null and the shop stays hidden.
        private Task StartCommerceAsync() => RunCommerceAsync(async () =>
        {
            _store.ApplyCommerceCatalog(await _commerce.GetCatalogAsync());
            await RefreshCommerceAsync();
        }, silent: true);

        private async Task RefreshCommerceAsync()
        {
            _store.ApplyCommerceMe(await _commerce.GetMeAsync());
            AnnounceGifts();
            _store.ApplyCommercePass(await _commerce.GetPassAsync());
        }

        // Says once per device who sent the player something. The list on the 灵石商城 page keeps it.
        private void AnnounceGifts()
        {
            var gifts = _store.CommerceMe.GiftsReceived;
            string key = "qqt_gift_seen_" + _store.Uin;
            long.TryParse(PlayerPrefs.GetString(key), out long seen);
            int fresh = gifts.FindAll(gift => gift.Id > seen).Count;
            if (fresh == 0) return;
            ShowToast($"{gifts[0].FromName} 送了你「{_catalogs.GetItemName(gifts[0].ItemId)}」{(fresh > 1 ? $"，一共收到 {fresh} 件礼物" : "")}");
            PlayerPrefs.SetString(key, gifts[0].Id.ToString());
            PlayerPrefs.Save();
        }

        // A bought or claimed item reaches the game inventory a second or two later. ApplyCommerceMe then adds
        // it to the local inventory; one that takes longer appears on a later refresh.
        private async Task RefreshUntilDeliveredAsync()
        {
            uint uin = _commerce.Uin;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                await RefreshCommerceAsync();
                if (_store.CommerceMe.Items.TrueForAll(item => item.Delivered)) return;
                await Awaitable.WaitForSecondsAsync(1f);
                if (_commerce.Uin != uin) return; // logged out or switched account while waiting
            }
        }

        private async Task RunCommerceAsync(Func<Task> action, bool silent = false)
        {
            if (!_store.IsLoggedIn) return;
            try
            {
                // A commerce session lasts 12 hours. The local test sign-in (by UIN) is simply repeated here; a
                // production service refuses it, and the player signs in again through the platform.
                if (!_commerce.SignedIn) await _commerce.LoginAsync("dev", _store.Uin.ToString());
                await action();
            }
            catch (CommerceException ex)
            {
                if (!silent && _store.IsLoggedIn) ShowToast(CommerceErrorText(ex)); // after a logout there is nobody to tell
            }
        }

        private string CommerceErrorText(CommerceException ex)
        {
            if (ex.Kind == CommerceException.Network) return "商城暂时连不上，请稍后再试";
            if (!_commerce.SignedIn) return "商城登录已过期，请重新登录";
            switch (ex.Kind)
            {
                case "insufficient_funds": return "灵石不足";
                case "already_owned": return "已经有这件了，没有扣灵石";
                case "inventory_full": return "收货的背包放不下了（最多 500 种），没有扣灵石，奖励也没有丢";
                case CommerceException.PriceChanged: return "价格刚刚有变动，没有扣灵石，请看过新价格再买";
                case "not_found": return "没有找到这位玩家或这件商品";
                case "limit_reached": return "本周次数已用完（赠礼还需账号满 7 天）";
                case "disabled": return "暂未开放";
                default: return $"操作失败：{ex.Message}";
            }
        }

        private async Task RunSafeAsync(Func<Task> action, bool silent = false)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                Debug.LogWarning(ex);
                if (!silent) ShowToast(ex is TimeoutException || ex is OperationCanceledException ? "服务器没有回应，请稍后再试" : ServerWords(ex.Message));
            }
        }

        /// <summary>What the server or an error says, if that is meant for players: the rest of its words are for developers.</summary>
        private static string ServerWords(string words)
        {
            if (words != null)
                foreach (char c in words)
                    if (c >= 0x4E00 && c <= 0x9FFF) return words;
            return "没有成功，请稍后再试";
        }

        private static string PetDone(PetEventId what)
        {
            switch (what)
            {
                case PetEventId.Feed: return "喂好了，灵宠很开心";
                case PetEventId.Activate: return "灵宠出战了";
                case PetEventId.Deactivate: return "灵宠回去休息了";
                case PetEventId.Release: return "灵宠已放生";
                case PetEventId.Rename: return "灵宠有新名字了";
                case PetEventId.LearnSkill: return "灵宠学会了新技能";
                default: return "领到了新灵宠";
            }
        }
    }
}
