using System;
using System.Collections.Generic;
using System.Text;
using Qqtang.Core.Battle;
using Qqtang.Core.Protocol;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>
    /// What is on the screen during a round and after it: the bar with the players and the clock, the bar with the own
    /// abilities and items, the chat, the menu, the hidden treasure room and the result. What UpdateHud shows is compared
    /// with what was shown last, so that a frame in which nothing happens costs no memory.
    /// </summary>
    public sealed class BattleHudAndSettlementView
    {
        private const int MaxPlayers = 8;

        private sealed class Badge
        {
            public GameObject Root, Pearls;
            public Image Face, Team;
            public readonly Image[] Pearl = new Image[3];
        }

        private sealed class ItemSlot
        {
            public Image Frame, Icon;
            public GameObject Key;
            public Text Count;
            public int Shown = -1;
        }

        private readonly UiContext _ctx;
        public readonly RectTransform HudRoot;
        public readonly BattleTouchControlsView TouchControls;
        public readonly RectTransform PauseModal;
        public readonly RectTransform SettlementRoot;
        public readonly RectTransform TreasureModal;
        private readonly RectTransform _safe;

        // the upper bar and what hangs under it
        private RectTransform _rightRow, _mapPlate, _goal, _banner;
        private Text _timerText, _mapText, _pingText, _goalText, _bannerText, _readyText;
        private Button _nextStage;
        private readonly Badge[] _badges = new Badge[MaxPlayers]; // four on the left, four on the right
        private readonly List<BattleActor> _order = new List<BattleActor>();
        private readonly Comparison<BattleActor> _byTeam;
        private byte _myTeam;

        // the lower bar
        private RectTransform _bottomBar, _slotRow, _skills;
        private GameObject[] _gaps;
        private Text _bubbles, _power, _speed, _score;
        private readonly ItemSlot[] _slots = new ItemSlot[6];
        private Sprite _dartIcon, _axeIcon, _slotFull, _slotEmpty;

        // chat
        private RectTransform _chatFeed, _chatText, _chatBar;
        private Button _chatButton;
        private InputField _chatInput;
        private float _chatHideAt;
        private int _chatLines = 4;

        // what is shown at the moment
        private readonly StringBuilder _sb = new StringBuilder(256);
        private float _width;
        private bool _touch, _words;
        private uint _lastSecond = uint.MaxValue, _lastRule = uint.MaxValue;
        private ushort _lastMap = ushort.MaxValue;
        private bool _lastSolo, _lastCleared;
        private int _lastReady = int.MinValue, _lastPing = int.MinValue, _lastChat = -1;
        private string _lastSpeech;
        private long _lastPlayers = long.MinValue, _lastStats = long.MinValue, _lastItems = long.MinValue;

        private RectTransform _pauseWindow, _pauseReports, _treasures, _rows;
        private Text _touchLabel, _treasureNote;
        private Image _resultPlaque, _resultFigure;
        private Text _resultTitle, _resultHonour, _resultHero, _resultPoints, _backLabel;
        private bool _resultSolo;
        private readonly Dictionary<ushort, byte> _roles = new Dictionary<ushort, byte>();
        private readonly Dictionary<ushort, string> _names = new Dictionary<ushort, string>(); // who has left the room keeps the name
        private readonly HashSet<ushort> _reported = new HashSet<ushort>();

        public bool IsPauseOpen => PauseModal.gameObject.activeSelf;
        public bool IsChatInputFocused => _chatBar.gameObject.activeSelf && _chatInput.isFocused;

        public BattleHudAndSettlementView(Transform parent, UiContext ctx)
        {
            _ctx = ctx;
            _byTeam = CompareForBar;

            HudRoot = UiFactory.CreateEmpty(parent, "BattleHud");
            UiFactory.Stretch(HudRoot);
            HudRoot.gameObject.AddComponent<BattleBackdropSync>().Initialize(ctx.Art.GetBattleArenaBgSprite());
            _safe = UiFactory.CreateEmpty(HudRoot, "HudSafeArea");
            UiFactory.Stretch(_safe);
            _safe.gameObject.AddComponent<SafeAreaFitter>();
            TouchControls = new BattleTouchControlsView(HudRoot, ctx);
            BuildTopBar();
            BuildBottomBar();
            BuildChat();
            HudRoot.gameObject.SetActive(false);

            PauseModal = BuildPauseMenu(parent);
            SettlementRoot = BuildSettlement(parent);
            TreasureModal = BuildTreasureRoom(parent);
#if UNITY_EDITOR || UNITY_STANDALONE
            // Dev-only check of the result screen: -preview-settlement
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-preview-settlement") >= 0)
                new GameObject("SettlementPreviewHook").AddComponent<SettlementPreviewHook>().View = this;
#endif
        }

        // ---------------------------------------------------------------- building the round

        private static RectTransform AddBar(Transform parent, string skin, float anchorY, float height)
        {
            var bar = UiFactory.CreateSkinned(parent, skin, skin, UiFactory.BgHudDark);
            bar.anchorMin = new Vector2(0f, anchorY);
            bar.anchorMax = new Vector2(1f, anchorY);
            bar.pivot = new Vector2(0.5f, anchorY);
            bar.sizeDelta = new Vector2(0f, height);
            return bar;
        }

        private void BuildTopBar()
        {
            var bar = AddBar(_safe, "top_bar", 1f, 50f);
            var left = UiFactory.CreateRow(bar, "Left", 46f, 8f);
            UiFactory.Place(left, 0f, 0.5f, 54f, 0f, 300f, 46f);
            _rightRow = UiFactory.CreateRow(bar, "Right", 46f, 8f, TextAnchor.MiddleRight);
            UiFactory.Place(_rightRow, 1f, 0.5f, -104f - UiFactory.CornerRoom, 0f, 364f, 46f); // three with pearls: a row that is too full runs over to the right, under the menu
            for (int i = 0; i < MaxPlayers; i++) _badges[i] = BuildBadge(i < 4 ? left : _rightRow);
            UiFactory.Place(UiFactory.CreateDisc(bar, "disc_menu", TogglePause), 1f, 0.5f, -50f - UiFactory.CornerRoom, 0f, 46f, 46f);

            _mapPlate = UiFactory.CreateSkinned(bar, "Map", "scroll", UiFactory.BgSlateCard);
            _mapText = UiFactory.OneLine(UiFactory.CreateLabel(_mapPlate, string.Empty, 17, align: TextAnchor.MiddleCenter));
            UiFactory.Stretch(_mapText.rectTransform, 28f, 2f, 28f, 2f);

            var timer = UiFactory.CreatePicture(bar, "Timer", UiFactory.Skin("timer"));
            UiFactory.Place(timer, 0.5f, 1f, 0f, 3f, 208f, 64f);
            _timerText = UiFactory.CreateText(timer.transform, string.Empty, 26, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            _timerText.gameObject.AddComponent<GoldLetters>();
            UiFactory.Stretch(_timerText.rectTransform, 30f, 4f, 30f, 25f);

            _pingText = UiFactory.CreateText(_safe, string.Empty, 15, UiFactory.TextOnDark, TextAnchor.MiddleRight, FontStyle.Bold);
            UiFactory.AddTextShadow(_pingText.gameObject, new Color(0f, 0f, 0f, 0.85f));
            UiFactory.Place(_pingText, 1f, 1f, -14f - UiFactory.CornerRoom, -52f, 100f, 22f);

            _goal = UiFactory.CreateSkinned(_safe, "Goal", "chat", UiFactory.BgHudDark);
            _goalText = UiFactory.CreateText(_goal, string.Empty, 17, UiFactory.TextOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
            _goalText.supportRichText = true;
            _goalText.lineSpacing = 1.1f;
            UiFactory.Stretch(_goalText.rectTransform, 12f, 10f, 12f, 10f);
            _goal.gameObject.SetActive(false);

            _banner = UiFactory.CreateSkinned(_safe, "Banner", "capsule_dark", UiFactory.BgHudDark);
            UiFactory.Place(_banner, 0.5f, 1f, 0f, -70f, 640f, 44f);
            _bannerText = UiFactory.CreateLabel(_banner, string.Empty, 18, UiFactory.GoldOnDark, TextAnchor.MiddleCenter);
            UiFactory.Stretch(_bannerText.rectTransform, 26f, 2f, 26f, 2f);
            _banner.gameObject.SetActive(false);
            _nextStage = UiFactory.CreateButton(_safe, "去下一关", () => _ctx.App.RequestAdventureNextMap(), UiFactory.AccentVermilion, fontSize: 21);
            UiFactory.Place(_nextStage, 0.5f, 1f, 0f, -120f, 190f, 50f);
            _nextStage.gameObject.SetActive(false);

            _readyText = UiFactory.CreateTitle(_safe, string.Empty, 130, onRed: true);
            _readyText.GetComponent<Outline>().effectDistance = new Vector2(4f, -4f);
            UiFactory.Place(_readyText, 0.5f, 0.5f, 0f, 20f, 700f, 200f);
            _readyText.gameObject.SetActive(false);
        }

        private Badge BuildBadge(Transform side)
        {
            var root = UiFactory.CreateEmpty(side, "Player");
            UiFactory.AddHLayout(root.gameObject, 3f, 0, 0);
            var badge = new Badge { Root = root.gameObject, Face = UiFactory.CreateAvatar(root, (Sprite)null, 45f) };
            badge.Team = UiFactory.CreatePicture(badge.Face.transform.parent, "Team", UiFactory.Skin("pearl_white"));
            UiFactory.Place(badge.Team, 1f, 0f, 3f, -1f, 18f, 18f);
            var pearls = UiFactory.CreateSkinned(root, "Pearls", "capsule_dark", UiFactory.BgHudDark);
            UiFactory.SetLayout(pearls.gameObject, 68f, 25f);
            for (int i = 0; i < 3; i++)
            {
                badge.Pearl[i] = UiFactory.CreatePicture(pearls, "Pearl", UiFactory.Skin("pearl_white"));
                UiFactory.Place(badge.Pearl[i], 0f, 0.5f, 8f + i * 18f, 0f, 16f, 16f);
            }
            badge.Pearls = pearls.gameObject;
            return badge;
        }

        private void BuildBottomBar()
        {
            var art = _ctx.Art;
            _bottomBar = AddBar(_safe, "bottom_bar", 0f, 58f);
            UiFactory.AddHLayout(_bottomBar.gameObject, 6f, 44, 5, TextAnchor.MiddleCenter);
            _bubbles = AddPill(art.GetAnimatedBubbleSprite(0, 0));
            _power = AddPill(art.GetUiIconSprite("ui/v6/icons/flame"));
            _speed = AddPill(art.GetUiIconSprite("ui/v6/icons/speed"));
            _score = AddPill(null);
            _gaps = new[] { AddGap(), null };

            _slotRow = UiFactory.CreateEmpty(_bottomBar, "Items");
            var grid = _slotRow.gameObject.AddComponent<GridLayoutGroup>();
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.childAlignment = TextAnchor.LowerRight;
            grid.spacing = new Vector2(6f, 6f);
            _slotFull = UiFactory.Skin("slot");
            _slotEmpty = UiFactory.Skin("slot_empty");
            _dartIcon = art.GetUiIconSprite("ui/v6/icons/dart");
            _axeIcon = art.GetPickupSprite(46, Color.white);
            uint[] items = { 63, 41, 42, 43, 0, 64 }; // 0 = what is thrown, a dart or an axe
            string[] icons = { "needle", "trap", "banana", "glue", "dart", "remote" };
            for (int i = 0; i < _slots.Length; i++)
            {
                uint item = items[i];
                _slots[i] = BuildSlot(i + 1, art.GetUiIconSprite("ui/v6/icons/" + icons[i]), () =>
                {
                    if (item == 0) _ctx.App.TriggerBattleProjectileItem();
                    else _ctx.App.TriggerBattleWorldItem(item);
                });
            }
            _gaps[1] = AddGap();

            _skills = UiFactory.CreateRow(_bottomBar, "Skills", 46f, 6f);
            UiFactory.CreateButton(_skills, "绝技 F", () => _ctx.App.TriggerBattleModeSkill(), UiFactory.AccentVermilion, fontSize: 18, width: 112f, height: 46f);
            UiFactory.CreateButton(_skills, "表情 E", () => _ctx.App.TriggerBattleEmotion(1), fontSize: 18, width: 112f, height: 46f);
        }

        private GameObject AddGap()
        {
            var gap = UiFactory.CreateEmpty(_bottomBar, "Gap").gameObject;
            UiFactory.SetLayout(gap, flexW: 1f);
            return gap;
        }

        private Text AddPill(Sprite icon)
        {
            var pill = UiFactory.CreateSkinned(_bottomBar, "Pill", "stat_pill", UiFactory.AccentMuted);
            UiFactory.SetLayout(pill.gameObject, 120f, 46f);
            if (icon == null)
            {
                var label = UiFactory.CreateLabel(pill, string.Empty, 18, align: TextAnchor.MiddleCenter);
                UiFactory.Stretch(label.rectTransform, 23f, 10f, 23f, 10f);
                return label;
            }
            UiFactory.Place(UiFactory.CreatePicture(pill, "Icon", icon), 0f, 0.5f, 15f, 0f, 30f, 30f);
            var text = UiFactory.CreateText(pill, string.Empty, 18, align: TextAnchor.MiddleCenter, style: FontStyle.Bold);
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            UiFactory.Stretch(text.rectTransform, 45f, 1f, 22f, 1f);
            return text;
        }

        private ItemSlot BuildSlot(int key, Sprite icon, Action use)
        {
            var slot = new ItemSlot { Frame = UiFactory.CreatePicture(_slotRow, "Item_" + key, _slotEmpty) };
            slot.Frame.raycastTarget = true;
            UiFactory.KeepSolid(slot.Frame, UiFactory.BgHudDark);
            slot.Frame.gameObject.AddComponent<DaoistTouchButton>().OnPress = use;
            var inside = slot.Frame.rectTransform;
            slot.Icon = UiFactory.CreatePicture(inside, "Icon", icon);
            slot.Icon.rectTransform.anchorMin = new Vector2(0.16f, 0.16f);
            slot.Icon.rectTransform.anchorMax = new Vector2(0.84f, 0.84f);
            slot.Icon.rectTransform.offsetMin = slot.Icon.rectTransform.offsetMax = Vector2.zero;
            slot.Count = UiFactory.CreateText(inside, string.Empty, 17, align: TextAnchor.LowerRight, style: FontStyle.Bold);
            slot.Count.gameObject.AddComponent<Outline>().effectColor = UiFactory.BgSlateCard;
            UiFactory.Stretch(slot.Count.rectTransform, 0f, 3f, 6f, 0f);
            var pearl = UiFactory.CreatePicture(inside, "Key", UiFactory.Skin("pearl_gold"));
            UiFactory.Place(pearl, 0f, 1f, -3f, 4f, 20f, 20f);
            UiFactory.Stretch(UiFactory.CreateText(pearl.transform, key.ToString(), 14, align: TextAnchor.MiddleCenter, style: FontStyle.Bold).rectTransform);
            slot.Key = pearl.gameObject;
            return slot;
        }

        private void BuildChat()
        {
            _chatFeed = UiFactory.CreateEmpty(_safe, "ChatFeed");
            UiFactory.AddVLayout(_chatFeed.gameObject, 0f, 0, 0);
            var back = UiFactory.CreateSkinned(_chatFeed, "Back", "chat", UiFactory.BgHudDark, new Color(1f, 1f, 1f, 0.86f));
            back.gameObject.AddComponent<LayoutElement>().ignoreLayout = true; // as high as the text, not as its picture would like
            UiFactory.Stretch(back);
            _chatText = UiFactory.CreateEmpty(_chatFeed, "Text");
            UiFactory.AddVLayout(_chatText.gameObject, 3f, 15, 13);
            _chatFeed.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _chatFeed.gameObject.SetActive(false);

            _chatButton = UiFactory.CreateIconButton(_safe, "chat", ToggleBattleChat, 46f);
            _chatBar = UiFactory.CreateRow(_safe, "ChatBar", 46f, 6f);
            _chatInput = UiFactory.CreateInputField(_chatBar, "说点什么，回车发送", height: 44f);
            UiFactory.CreateDisc(_chatBar, "disc_send", SendChat);
            _chatBar.gameObject.SetActive(false);
        }

        /// <summary>Where things stand depends on the width of the screen and on whether it is played by touch: then the items come to the right thumb.</summary>
        private void Arrange()
        {
            _width = HudRoot.rect.width;
            _touch = TouchControls.Root.gameObject.activeSelf;
            _words = _width >= 1270f || _touch;
            float side = Mathf.Max(0f, (_width - 666f) / 2f); // beside the board

            foreach (var (text, wide, narrow) in new[] { (_bubbles, 148f, 98f), (_power, 130f, 80f), (_speed, 130f, 80f), (_score, 180f, 100f) })
                UiFactory.SetLayout(text.transform.parent.gameObject, prefW: _words ? wide : narrow);
            foreach (Transform button in _skills) UiFactory.SetLayout(button.gameObject, prefW: _words ? 108f : 98f);
            _skills.gameObject.SetActive(!_touch);
            foreach (var gap in _gaps) gap.SetActive(!_touch);
            foreach (var slot in _slots) slot.Key.SetActive(!_touch);

            var grid = _slotRow.GetComponent<GridLayoutGroup>();
            bool wideSides = side >= BattleTouchControlsView.WideSide;
            float cell = _touch ? 64f : _words ? 49f : 42f;
            grid.cellSize = new Vector2(cell, cell);
            grid.spacing = new Vector2(_words ? 6f : 4f, 6f);
            grid.constraintCount = !_touch ? 6 : wideSides ? 3 : 2;
            _slotRow.SetParent(_touch ? TouchControls.Root : _bottomBar, false);
            if (_touch) UiFactory.Place(_slotRow, 1f, 0f, wideSides ? -18f : -6f, wideSides ? 250f : 282f, 210f, 210f);
            else _slotRow.SetSiblingIndex(_gaps[1].transform.GetSiblingIndex());
            TouchControls.Arrange(side);
            _chatLines = wideSides ? 4 : 2;

            float foot = _touch ? 272f : 68f, wideChat = Mathf.Clamp(side - 24f, 230f, 330f);
            UiFactory.Place(_chatButton, 0f, 0f, 12f, foot, 46f, 46f);
            UiFactory.Place(_chatBar, 0f, 0f, 12f, foot, wideChat, 46f);
            UiFactory.Place(_chatFeed, 0f, 0f, 12f, foot + 54f, wideChat, _chatFeed.sizeDelta.y);

            _lastPlayers = _lastStats = long.MinValue;
        }

        // ---------------------------------------------------------------- the round

        public void SetHudVisible(bool visible)
        {
            HudRoot.gameObject.SetActive(visible);
            if (!visible)
            {
                PauseModal.gameObject.SetActive(false);
                _chatBar.gameObject.SetActive(false);
                _chatFeed.gameObject.SetActive(false);
                TouchControls.ResetInput();
                return;
            }
            _lastSecond = _lastRule = uint.MaxValue;
            _lastMap = ushort.MaxValue;
            _lastReady = _lastPing = int.MinValue;
            _lastSpeech = null;
            _lastPlayers = _lastStats = _lastItems = long.MinValue;
            _lastChat = _ctx.Store.RoomChatRevision; // what was said before this round is not repeated here
            UiFactory.ClearChildren(_chatText);
            _chatHideAt = 0f;
            _reported.Clear();
            TouchControls.RefreshVisibility();
            Arrange();
        }

        public void UpdateHud(Rule1BattleSimulation sim, ushort mapId)
        {
            if (sim == null) return;
            if (!Mathf.Approximately(_width, HudRoot.rect.width) || _touch != TouchControls.Root.gameObject.activeSelf) Arrange();

            uint second = sim.RoundDurationMs > sim.ElapsedMs ? (sim.RoundDurationMs - sim.ElapsedMs) / 1000 : 0;
            if (second != _lastSecond)
            {
                _lastSecond = second;
                _sb.Clear();
                if (second < 600) _sb.Append('0');
                _sb.Append(second / 60).Append(':');
                if (second % 60 < 10) _sb.Append('0');
                _timerText.text = _sb.Append(second % 60).ToString();
            }

            int ping = sim.IsOfflineSoloMode ? -1 : _ctx.Session.LastHelloRttMs;
            if (ping != _lastPing)
            {
                _lastPing = ping;
                _pingText.text = ping < 0 ? string.Empty : ping + " ms";
                _pingText.color = ping <= 60 ? new Color(0.62f, 1f, 0.72f, 1f) : ping <= 140 ? UiFactory.GoldOnDark : new Color(1f, 0.62f, 0.54f, 1f);
            }

            if (mapId != _lastMap || sim.NativeRule != _lastRule || sim.IsOfflineSoloMode != _lastSolo)
            {
                _lastMap = mapId;
                _lastRule = sim.NativeRule;
                _lastSolo = sim.IsOfflineSoloMode;
                _mapText.text = $"{UiFactory.MapName(_ctx.Catalogs, mapId)} · {(sim.IsOfflineSoloMode && sim.Bosses.Count > 0 ? "讨伐妖王" : RuleName(sim.NativeRule))}";
            }

            int ready = sim.ElapsedMs < Rule1BattleSimulation.RoundStartClockMs ? (int)((Rule1BattleSimulation.RoundStartClockMs - sim.ElapsedMs + 999) / 1000)
                : sim.ElapsedMs < Rule1BattleSimulation.RoundStartClockMs + 800 ? 0 : -1;
            if (ready != _lastReady)
            {
                _lastReady = ready;
                _readyText.text = ready > 0 ? ready.ToString() : "开战！";
                _readyText.gameObject.SetActive(ready >= 0);
            }

            UpdateSpeech(sim);
            long players = HashPlayers(sim);
            if (players != _lastPlayers)
            {
                _lastPlayers = players;
                ShowPlayers(sim);
                ShowGoal(sim);
            }
            if (sim.LocalActor != null) UpdateOwnBar(sim, sim.LocalActor);
            UpdateChat(sim.IsOfflineSoloMode);
        }

        private void UpdateSpeech(Rule1BattleSimulation sim)
        {
            string speech = string.Empty;
            for (int i = 0; i < sim.Bosses.Count; i++)
            {
                var boss = sim.Bosses[i];
                if (boss.Alive && !string.IsNullOrEmpty(boss.SpeechText) && sim.ElapsedMs < boss.SpeechExpireMs) speech = boss.SpeechText;
            }
            bool cleared = !sim.IsOfflineSoloMode && _ctx.Store.GameType == RoomGameType.Adventure && sim.AllBossesDefeated;
            if (cleared) speech = "妖怪都打跑了！走进传送门去下一关，最后一关会自己结算";
            if (speech == _lastSpeech && cleared == _lastCleared) return;
            _lastSpeech = speech;
            _lastCleared = cleared;
            _bannerText.text = cleared || speech.Length == 0 ? speech : "妖王：" + speech;
            _banner.sizeDelta = new Vector2(Mathf.Clamp(_bannerText.preferredWidth + 76f, 220f, 640f), 44f);
            _banner.gameObject.SetActive(speech.Length > 0);
            _nextStage.gameObject.SetActive(cleared);
        }

        private static long HashPlayers(Rule1BattleSimulation sim)
        {
            long hash = 17L;
            for (int i = 0; i < sim.Actors.Count; i++)
            {
                var a = sim.Actors[i];
                hash = hash * 31 + a.TeamId;
                hash = hash * 31 + a.PlayerId;
                hash = hash * 31 + a.RoleId;
                hash = hash * 31 + (int)a.State;
                if (sim.NativeRule == 5) hash = hash * 31 + a.TreasureScore;
            }
            for (int i = 0; i < sim.Bosses.Count; i++)
            {
                var boss = sim.Bosses[i];
                hash = hash * 31 + (boss.Alive ? 1 : 0);
                hash = hash * 31 + boss.Hp;
                hash = hash * 31 + boss.MaxHp;
            }
            hash = hash * 31 + sim.BunCarrierPlayerId;
            foreach (var kv in sim.TeamBunScores) hash = hash * 31 + (kv.Key * 1009 + kv.Value);
            foreach (var kv in sim.TankBaseHpByTeam) hash = hash * 31 + (kv.Key * 2027 + kv.Value);
            return hash;
        }

        /// <summary>The player first, then the own team, then the others.</summary>
        private int CompareForBar(BattleActor a, BattleActor b)
        {
            if (a.IsLocal != b.IsLocal) return a.IsLocal ? -1 : 1;
            if ((a.TeamId == _myTeam) != (b.TeamId == _myTeam)) return a.TeamId == _myTeam ? -1 : 1;
            return a.TeamId != b.TeamId ? a.TeamId.CompareTo(b.TeamId) : a.PlayerId.CompareTo(b.PlayerId);
        }

        private void ShowPlayers(Rule1BattleSimulation sim)
        {
            _order.Clear();
            _order.AddRange(sim.Actors);
            _myTeam = sim.LocalActor?.TeamId ?? 0;
            _order.Sort(_byTeam);
            int count = Mathf.Min(_order.Count, MaxPlayers), left = 0;
            while (left < count && _order[left].TeamId == _myTeam) left++;
            bool twoSides = left > 0 && left <= 4 && count - left is > 0 and <= 4 && _order[left].TeamId == _order[count - 1].TeamId;
            if (!twoSides) left = (count + 1) / 2;

            // Nobody may end up behind the clock. From it to the menu; on the left there is always more room than that.
            int onRight = count - left;
            float beside = _safe.rect.width / 2f - 208f - UiFactory.CornerRoom;
            bool pearls = count <= 4 && Mathf.Max(left, onRight) * 124f - 8f <= beside; // not three to a side on a tablet
            float row = onRight * (pearls ? 124f : 53f) - 8f;
            _rightRow.localScale = Vector3.one * Mathf.Min(1f, beside / Mathf.Max(1f, row)); // the mini games on a tablet: too narrow for three

            for (int i = 0; i < MaxPlayers; i++)
            {
                var badge = _badges[i];
                int at = i < 4 ? i : left + i - 4;
                bool used = i < 4 ? i < left : at < count;
                badge.Root.SetActive(used);
                if (!used) continue;

                var actor = _order[at];
                _roles[actor.PlayerId] = actor.RoleId;
                badge.Pearls.SetActive(pearls);
                badge.Team.gameObject.SetActive(!pearls);
                bool free = actor.State == ActorLifeState.Active, trapped = actor.State == ActorLifeState.Trapped;
                UiFactory.SetPicture(badge.Face, actor.IsLocal ? UiFactory.MyFace(actor.RoleId) : _ctx.Art.GetRoleAvatarSprite(actor.RoleId));
                badge.Face.color = free ? Color.white : trapped ? new Color(0.50f, 0.82f, 1f, 1f) : new Color(0.42f, 0.42f, 0.42f, 1f);
                Color team = Color.Lerp(UiFactory.TeamBadgeColor(actor.TeamId), Color.white, 0.15f);
                badge.Team.color = team;
                for (int p = 0; p < 3; p++) badge.Pearl[p].color = p < (free ? 3 : trapped ? 1 : 0) ? team : new Color(0.25f, 0.35f, 0.30f, 0.60f);
            }

            float room = beside - row - 30f;
            _mapPlate.gameObject.SetActive(room >= 130f);
            UiFactory.Place(_mapPlate, 0.5f, 0.5f, 0f, 0f, Mathf.Min(room, 270f), 40f);
            _mapPlate.anchoredPosition = new Vector2(112f + Mathf.Min(room, 270f) / 2f, 0f);
        }

        /// <summary>The state of play in the modes that are not about the last one standing.</summary>
        private void ShowGoal(Rule1BattleSimulation sim)
        {
            _sb.Clear();
            for (int i = 0; i < sim.Bosses.Count; i++)
                if (sim.Bosses[i].Alive) _sb.Append("妖王 ").Append(sim.Bosses[i].Hp).Append('/').Append(sim.Bosses[i].MaxHp).Append('\n');
            if (sim.TeamBunScores.Count > 0)
            {
                _sb.Append("抢到的包子\n");
                foreach (var kv in sim.TeamBunScores) AppendTeam(kv.Key).Append(kv.Value).Append('\n');
                if (sim.BunCarrierPlayerId > 0) _sb.Append("包子在").Append(UiFactory.Plain(NameOf(sim.BunCarrierPlayerId, sim.IsOfflineSoloMode))).Append("手里\n");
            }
            if (sim.TankBaseHpByTeam.Count > 0)
            {
                _sb.Append("基地耐久\n");
                foreach (var kv in sim.TankBaseHpByTeam) AppendTeam(kv.Key).Append(kv.Value).Append('\n');
            }
            if (sim.NativeRule == 5)
            {
                _sb.Append("夺宝积分\n");
                byte shown = 0;
                foreach (var actor in _order) // sorted by team
                {
                    if (actor.TeamId == shown) continue;
                    shown = actor.TeamId;
                    AppendTeam(shown).Append(sim.GetTeamTreasureScore(shown)).Append('/').Append(sim.GetTeamTreasureTarget(shown)).Append('\n');
                }
            }
            _goal.gameObject.SetActive(_sb.Length > 0);
            if (_sb.Length == 0) return;
            _sb.Length--;
            _goalText.text = _sb.ToString();
            UiFactory.Place(_goal, 0f, 1f, 10f, -58f, 142f, _goalText.preferredHeight + 26f);
        }

        private StringBuilder AppendTeam(byte team) =>
            _sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(Color.Lerp(UiFactory.TeamBadgeColor(team), Color.white, 0.45f))).Append('>').Append(UiFactory.TeamName(team)).Append("</color> ");

        private void UpdateOwnBar(Rule1BattleSimulation sim, BattleActor me)
        {
            uint changed = me.TransformationSceneId != 0 && me.TransformationExpiresAtMs > sim.ElapsedMs ? (me.TransformationExpiresAtMs - sim.ElapsedMs + 999) / 1000 : 0u;
            long stats = 17L;
            stats = stats * 31 + me.BombCapacity;
            stats = stats * 31 + me.MaxBombCapacity;
            stats = stats * 31 + me.BombPower;
            stats = stats * 31 + me.SpeedRate;
            stats = stats * 31 + me.KillCount;
            stats = stats * 31 + me.RescueCount;
            stats = stats * 31 + me.NativeHitPoints;
            stats = stats * 31 + me.MaxNativeHitPoints;
            stats = stats * 31 + me.TransformationSceneId;
            stats = stats * 31 + changed;
            if (stats != _lastStats)
            {
                _lastStats = stats;
                _sb.Clear();
                _bubbles.text = _sb.Append(_words ? "糖泡 " : "").Append(me.BombCapacity).Append('/').Append(me.MaxBombCapacity).ToString();
                _sb.Clear();
                _power.text = _sb.Append(_words ? "威力 " : "").Append(me.BombPower).ToString();
                _sb.Clear();
                _speed.text = _sb.Append(_words ? "速度 " : "").Append(me.SpeedRate).ToString();
                _sb.Clear();
                if (Rule1BattleSimulation.TryGetTransformation(me.TransformationSceneId, out var form)) _sb.Append(form.DisplayName).Append(' ').Append(changed).Append(" 秒");
                else if (me.MaxNativeHitPoints > 0) _sb.Append("生命 ").Append(me.NativeHitPoints).Append('/').Append(me.MaxNativeHitPoints);
                else
                {
                    _sb.Append("击倒 ").Append(me.KillCount);
                    if (_words) _sb.Append(" · 救援 ").Append(me.RescueCount);
                }
                _score.text = _sb.ToString();
            }

            bool axe = me.AxeCount > 0;
            int thrown = axe ? me.AxeCount : me.DartCount;
            long items = 17L;
            items = items * 31 + me.NeedleCount;
            items = items * 31 + me.TrapCount;
            items = items * 31 + me.BananaCount;
            items = items * 31 + me.GlueCount;
            items = items * 31 + (axe ? 1000 + thrown : thrown);
            items = items * 31 + me.RemoteDetonatorCount;
            if (items == _lastItems) return;
            _lastItems = items;
            _slots[4].Icon.sprite = axe ? _axeIcon : _dartIcon;
            ShowSlot(_slots[0], me.NeedleCount);
            ShowSlot(_slots[1], me.TrapCount);
            ShowSlot(_slots[2], me.BananaCount);
            ShowSlot(_slots[3], me.GlueCount);
            ShowSlot(_slots[4], thrown);
            ShowSlot(_slots[5], me.RemoteDetonatorCount);
        }

        private void ShowSlot(ItemSlot slot, int count)
        {
            if (slot.Shown == count) return;
            slot.Shown = count;
            slot.Frame.sprite = count > 0 ? _slotFull : _slotEmpty;
            slot.Icon.color = count > 0 ? Color.white : new Color(1f, 1f, 1f, 0.45f);
            _sb.Clear();
            slot.Count.text = count > 0 ? _sb.Append('×').Append(count).ToString() : string.Empty;
        }

        // ---------------------------------------------------------------- chat, menu, treasure room

        private void UpdateChat(bool solo)
        {
            bool typing = _chatBar.gameObject.activeSelf;
            if (_chatButton.gameObject.activeSelf != (!solo && !typing)) _chatButton.gameObject.SetActive(!solo && !typing);
            if (solo) return;
            if (_lastChat != _ctx.Store.RoomChatRevision)
            {
                _lastChat = _ctx.Store.RoomChatRevision;
                _chatHideAt = Time.unscaledTime + 8f;
                UiFactory.ClearChildren(_chatText);
                var chat = _ctx.Store.RoomChat;
                for (int i = Math.Max(0, chat.Count - _chatLines); i < chat.Count; i++)
                {
                    var line = UiFactory.CreateText(_chatText, $"<color=#FFE085>{UiFactory.Plain(chat[i].Sender)}：</color>{UiFactory.Plain(chat[i].Content)}", 16, UiFactory.TextOnDark);
                    line.supportRichText = true;
                    line.verticalOverflow = VerticalWrapMode.Overflow;
                }
            }
            bool show = (typing || Time.unscaledTime < _chatHideAt) && _chatText.childCount > 0;
            if (_chatFeed.gameObject.activeSelf != show) _chatFeed.gameObject.SetActive(show);
        }

        /// <summary>Opens the line to type into; when it is open already, sends what is in it and closes it.</summary>
        public void ToggleBattleChat()
        {
            if (!HudRoot.gameObject.activeSelf || IsPauseOpen) return;
            if (_chatBar.gameObject.activeSelf)
            {
                SendChat();
                return;
            }
            _chatBar.gameObject.SetActive(true);
            _chatInput.text = string.Empty;
            _chatInput.ActivateInputField();
            _chatInput.Select();
        }

        private void SendChat()
        {
            string typed = _chatInput.text.Trim();
            _chatInput.text = string.Empty;
            _chatBar.gameObject.SetActive(false);
            if (typed.Length > 0) _ctx.App.RequestSendRoomChat(typed);
        }

        private RectTransform BuildPauseMenu(Transform parent)
        {
            var root = UiFactory.CreateModal(parent, "PauseMenu", "对局菜单", 440f, 300f, out RectTransform body);
            _pauseWindow = (RectTransform)body.parent;
            UiFactory.AddVLayout(body.gameObject, 10f, 14, 4);
            UiFactory.CreateButton(body, "继续对局", TogglePause, fontSize: 22, height: 54f);
            var touch = UiFactory.CreateButton(body, string.Empty, () =>
            {
                _ctx.App.ToggleTouchControlsPreview();
                _touchLabel.text = TouchControls.Root.gameObject.activeSelf ? "隐藏触屏按键" : "显示触屏按键";
            }, UiFactory.AccentMuted, fontSize: 19, height: 46f);
            _touchLabel = touch.GetComponentInChildren<Text>();
            _pauseReports = UiFactory.CreateEmpty(body, "Reports");
            var grid = _pauseReports.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(169f, 42f);
            grid.spacing = new Vector2(8f, 6f);
            UiFactory.CreateButton(body, "退出这一局", () => UiDialogs.Confirm(_pauseWindow, "退出这一局", "现在退出，这一局就不算你的成绩了。确定退出吗？", "退出", () =>
            {
                PauseModal.gameObject.SetActive(false);
                _ctx.App.RequestLeaveRoom();
            }, danger: true), UiFactory.AccentDanger, fontSize: 19, height: 46f);
            return root;
        }

        public void TogglePause()
        {
            if (!HudRoot.gameObject.activeSelf || UiDialogs.CloseAll()) return; // one step back at a time
            bool open = !IsPauseOpen;
            PauseModal.gameObject.SetActive(open);
            if (!open) return;
            TouchControls.ResetInput();
            _touchLabel.text = TouchControls.Root.gameObject.activeSelf ? "隐藏触屏按键" : "显示触屏按键";

            UiFactory.ClearChildren(_pauseReports);
            int others = 0;
            if (_ctx.App.CanReportPlayers)
                foreach (var member in _ctx.Store.RoomMembers)
                {
                    if (member.PlayerId == 0 || member.PlayerId == _ctx.Store.PlayerId) continue;
                    CreateReportButton(_pauseReports, member.PlayerId, " " + NameOf(member.PlayerId, false), 169f, 42f);
                    others++;
                }
            int lines = (others + 1) / 2;
            _pauseReports.gameObject.SetActive(lines > 0);
            _pauseWindow.sizeDelta = new Vector2(_pauseWindow.sizeDelta.x, 268f + lines * 48f + (lines > 0 ? 4f : 0f));
        }

        private Button CreateReportButton(Transform parent, ushort playerId, string who, float width, float height)
        {
            Button button = null;
            void ShowState()
            {
                bool done = _reported.Contains(playerId);
                button.interactable = !done;
                button.GetComponentInChildren<Text>().text = (done ? "已举报" : "举报") + who;
            }
            button = UiFactory.CreateButton(parent, string.Empty, () =>
            {
                if (!_reported.Add(playerId)) return;
                _ctx.App.RequestReportPlayer(playerId);
                ShowState();
            }, UiFactory.AccentMuted, fontSize: 16, width: width, height: height);
            ShowState();
            return button;
        }

        private RectTransform BuildTreasureRoom(Transform parent)
        {
            var root = UiFactory.CreateModal(parent, "TreasureRoom", "隐藏藏宝室", 780f, 520f, out RectTransform body, () => _ctx.App.RequestLeaveTreasureRoom());
            UiFactory.AddVLayout(body.gameObject, 10f, 0, 0);
            _treasureNote = UiFactory.CreateLabel(body, string.Empty, 18, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_treasureNote.gameObject, prefH: 28f);
            var grid = UiFactory.CreateCardGrid(body, "Treasures", out _treasures, 150f, 158f);
            UiFactory.SetLayout(grid.gameObject, flexW: 1f, flexH: 1f);
            var foot = UiFactory.CreateRow(body, "Foot", 50f, 0f, TextAnchor.MiddleCenter);
            UiFactory.CreateButton(foot, "离开藏宝室", () => _ctx.App.RequestLeaveTreasureRoom(), UiFactory.AccentMuted, fontSize: 20, width: 210f, height: 50f);
            return root;
        }

        public void ShowTreasureRoom(TreasureRoomResponseData data)
        {
            if (data == null) return;
            TreasureModal.gameObject.SetActive(true);
            _treasureNote.text = data.Items.Count > 0 ? $"还有 {data.Items.Count} 件宝物，点一下就拿走" : "宝物都拿完了";
            UiFactory.ClearChildren(_treasures);
            foreach (var item in data.Items)
            {
                ushort id = item.ItemId;
                UiFactory.CreateItemCard(_treasures, _ctx.Art.GetItemIconSprite(id), _ctx.Catalogs.GetItemName(id), $"×{item.Quantity}", () => _ctx.App.RequestGetTreasureItem(id));
            }
        }

        public void HideTreasureRoom() => TreasureModal.gameObject.SetActive(false);

        // ---------------------------------------------------------------- the result

        private RectTransform BuildSettlement(Transform parent)
        {
            var root = UiFactory.CreatePanel(parent, "Settlement", new Color(0.03f, 0.08f, 0.08f, 0.74f));
            UiFactory.Stretch(root);
            var window = UiFactory.CreateSkinned(root, "Window", "window", UiFactory.BgSlateCard, blocksClicks: true);
            window.anchorMin = new Vector2(0f, 0.5f);
            window.anchorMax = new Vector2(1f, 0.5f);
            window.sizeDelta = new Vector2(0f, 580f);
            window.anchoredPosition = new Vector2(0f, -38f);
            var fit = root.gameObject.AddComponent<PageFit>();
            fit.Page = window;
            fit.MaxWidth = 1140f;
            fit.Fit();
            UiFactory.Place(UiFactory.CreatePicture(window, "Tassel", UiFactory.Skin("tassel")), 0f, 1f, 3.5f, -58f, 17f, 50f);
            UiFactory.Place(UiFactory.CreatePicture(window, "Tassel", UiFactory.Skin("tassel")), 1f, 1f, -3.5f, -58f, 17f, 50f);
            _resultPlaque = UiFactory.CreatePicture(window, "Title", null);
            UiFactory.Place(_resultPlaque, 0.5f, 1f, 0f, 92f, 740f, 164f);
            _resultTitle = UiFactory.CreateTitle(_resultPlaque.transform, string.Empty, 58);
            UiFactory.Stretch(_resultTitle.rectTransform, 190f, 22f, 190f, 52f);

            var body = UiFactory.CreateEmpty(window, "Body");
            UiFactory.Stretch(body, 32f, 28f, 32f, 74f);
            UiFactory.AddHLayout(body.gameObject, 12f, 0, 0).childForceExpandHeight = true;

            var hero = UiFactory.CreateSkinned(body, "Hero", "card", UiFactory.BgSlateLight);
            UiFactory.SetLayout(hero.gameObject, prefW: 330f, minW: 262f);
            UiFactory.AddVLayout(hero.gameObject, 5f, 16, 14, TextAnchor.UpperCenter);
            var honour = UiFactory.CreateSkinned(UiFactory.CreateRow(hero, "Honour", 50f, 0f, TextAnchor.MiddleCenter), "Plate", "mvp", UiFactory.GoldOnDark);
            UiFactory.SetLayout(honour.gameObject, 244f, 50f);
            _resultHonour = UiFactory.CreateLabel(honour, string.Empty, 21, align: TextAnchor.MiddleCenter);
            UiFactory.Stretch(_resultHonour.rectTransform, 46f, 2f, 46f, 2f);
            _resultHero = UiFactory.CreateLabel(hero, string.Empty, 26, UiFactory.AccentCeladon, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_resultHero.gameObject, prefH: 36f);
            var stage = UiFactory.CreateEmpty(hero, "Stage");
            UiFactory.SetLayout(stage.gameObject, flexW: 1f, flexH: 1f);
            UiFactory.Place(UiFactory.CreatePicture(stage, "Pedestal", UiFactory.Skin("pedestal")), 0.5f, 0f, 0f, 0f, 240f, 94f);
            _resultFigure = UiFactory.CreatePicture(stage, "Figure", null);
            UiFactory.Stretch(_resultFigure.rectTransform, 0f, 36f, 0f, 0f);
            _resultPoints = UiFactory.CreateCapsule(UiFactory.CreateRow(hero, "Points", 46f, 0f, TextAnchor.MiddleCenter), "trophy", string.Empty, 214f, 40f);

            var right = UiFactory.CreateEmpty(body, "Right");
            UiFactory.SetLayout(right.gameObject, flexW: 1f);
            UiFactory.AddVLayout(right.gameObject, 10f, 0, 0);
            _rows = UiFactory.CreateEmpty(right, "Rows");
            UiFactory.SetLayout(_rows.gameObject, flexH: 1f);
            UiFactory.AddVLayout(_rows.gameObject, 6f, 0, 0);
            var foot = UiFactory.CreateRow(right, "Foot", 64f, 12f);
            UiFactory.SetLayout(UiFactory.CreateCta(foot, "再来一局", PlayAgain, 28, "cta_jade").gameObject, prefH: 64f, flexW: 1f);
            var back = UiFactory.CreateCta(foot, string.Empty, () => _ctx.App.ReturnToRoomAfterSettlement(), 28);
            UiFactory.SetLayout(back.gameObject, prefH: 64f, flexW: 1f);
            _backLabel = back.GetComponentInChildren<Text>();
            root.gameObject.SetActive(false);
            return root;
        }

        public void ShowSettlement(GameOverData over, bool isOfflineSolo = false)
        {
            SetHudVisible(false);
            SettlementRoot.gameObject.SetActive(true);
            _resultSolo = isOfflineSolo;
            _backLabel.text = isOfflineSolo ? "返回" : "返回房间";

            ushort myId = isOfflineSolo ? (ushort)1 : _ctx.Store.PlayerId;
            var results = over != null ? new List<GameResultEntry>(over.Results) : new List<GameResultEntry>();
            var mine = results.Find(r => r.PlayerId == myId);

            // The best player: the winner with most knock-outs, then most points (only shown, no reward attached).
            GameResultEntry best = null;
            foreach (var r in results)
                if (r.Result == GameResultCode.Win && (best == null || Count(r, 0) > Count(best, 0) || (Count(r, 0) == Count(best, 0) && r.Point > best.Point))) best = r;
            results.Sort((x, y) => x == y ? 0 : x == best ? -1 : y == best ? 1 : Place(x) != Place(y) ? Place(x).CompareTo(Place(y)) : y.Point.CompareTo(x.Point));

            bool won = mine == null || mine.Result == GameResultCode.Win, draw = mine?.Result == GameResultCode.Draw;
            UiFactory.SetPicture(_resultPlaque, UiFactory.Skin(won ? "title_win" : "title_lose"));
            _resultTitle.text = mine == null ? "对局结算" : won ? "大获全胜" : draw ? "平分秋色" : "再接再厉";
            _resultHonour.text = mine != null && mine == best ? "全场最佳" : mine == null ? "出战英雄" : won ? "本局获胜" : draw ? "势均力敌" : "虽败犹荣";
            _resultPoints.text = $"本局积分 +{mine?.Point ?? 0}";
            byte role = RoleOf(myId, isOfflineSolo);
            string skin = _ctx.Art.LocalHeroSkinSlug;
            _resultHero.text = HeroGalleryModalView.FullName(role, skin);
            UiFactory.SetPicture(_resultFigure, (string.IsNullOrEmpty(skin) ? null : _ctx.Art.GetMythFigureSprite(skin)) ?? _ctx.Art.GetRoleFigureSprite(role));

            UiFactory.ClearChildren(_rows);
            float height = Mathf.Clamp((404f - 6f * (results.Count - 1)) / Mathf.Max(1, results.Count), 45f, 82f);
            foreach (var r in results) AddResult(r, r == best, r.PlayerId == myId, height);
        }

        private void AddResult(GameResultEntry r, bool best, bool me, float height)
        {
            var row = UiFactory.CreateSkinned(_rows, "Result", best ? "row_on" : "row", best ? UiFactory.BgHudDark : UiFactory.BgSlateLight);
            UiFactory.SetLayout(row.gameObject, prefH: height);
            byte role = RoleOf(r.PlayerId, _resultSolo);
            float face = height - 8f;
            UiFactory.Place(UiFactory.CreateAvatar(row, me ? UiFactory.MyFace(role) : _ctx.Art.GetRoleAvatarSprite(role), face).transform.parent, 0f, 0.5f, 16f, 0f, face, face);

            bool won = r.Result == GameResultCode.Win, draw = r.Result == GameResultCode.Draw;
            float right = 18f;
            if (best)
            {
                var plate = UiFactory.CreateSkinned(row, "Best", "mvp", UiFactory.GoldOnDark);
                float plateHeight = Mathf.Min(height - 6f, 46f);
                UiFactory.Place(plate, 1f, 0.5f, -right, 0f, 176f, plateHeight);
                UiFactory.Stretch(UiFactory.CreateLabel(plate, "全场最佳", 19, align: TextAnchor.MiddleCenter).rectTransform, 40f, 2f, 40f, 2f);
                right += 184f;
            }
            else
            {
                var tag = UiFactory.CreateTag(row, won ? "获胜" : draw ? "平局" : "惜败", won ? UiFactory.TagGreen : draw ? UiFactory.TagBlue : UiFactory.TagGrey, 17, 88f, 32f);
                UiFactory.Place(tag.transform.parent, 1f, 0.5f, -right, 0f, 88f, 32f);
                right += 96f;
            }
            if (!_resultSolo && !me && _ctx.App.CanReportPlayers)
            {
                UiFactory.Place(CreateReportButton(row, r.PlayerId, string.Empty, 84f, 34f), 1f, 0.5f, -right, 0f, 84f, 34f);
                right += 92f;
            }

            float left = face + 30f;
            var name = UiFactory.CreateLabel(row, NameOf(r.PlayerId, _resultSolo) + (me && !_resultSolo ? "（我）" : string.Empty), 22, best ? UiFactory.GoldOnDark : UiFactory.AccentCeladon, TextAnchor.LowerLeft);
            UiFactory.Stretch(name.rectTransform, left, height * 0.48f, right, 2f);
            var what = UiFactory.CreateLabel(row, r.Fields.Count >= 2 ? $"击倒 {Count(r, 0)} · 救援 {Count(r, 1)} · 积分 +{r.Point}" : $"积分 +{r.Point}", 17, best ? UiFactory.TextOnDark : UiFactory.TextInk, TextAnchor.UpperLeft, FontStyle.Normal);
            UiFactory.Stretch(what.rectTransform, left, 3f, right, height * 0.52f);
        }

        private static uint Count(GameResultEntry r, int field) => r.Fields.Count > field ? r.Fields[field].count : 0u;

        private static int Place(GameResultEntry r) => r.Result == GameResultCode.Win ? 0 : r.Result == GameResultCode.Draw ? 1 : 2;

        private byte RoleOf(ushort playerId, bool solo)
        {
            var info = solo ? null : _ctx.Store.RoomMembers.Find(m => m.PlayerId == playerId)?.GameInfo;
            return info != null ? info.RoleId : _roles.TryGetValue(playerId, out byte role) && role > 0 ? role : (byte)1;
        }

        public string NameOf(ushort playerId, bool solo)
        {
            if (_ctx.App.IsReplay) return $"P{playerId}"; // as the review tool calls them
            if (solo) return playerId == 1 ? "我" : $"对手 {playerId - 1}";
            string name = _ctx.Store.RoomMembers.Find(m => m.PlayerId == playerId)?.Nickname;
            if (!string.IsNullOrEmpty(name)) return _names[playerId] = name;
            return _names.TryGetValue(playerId, out name) ? name : $"玩家 {playerId}";
        }

        private void PlayAgain()
        {
            _ctx.App.ReturnToRoomAfterSettlement();
            if (_resultSolo)
            {
                SoloReplayMemory.Replay(_ctx);
                return;
            }
            if (!_ctx.Store.InRoom || _ctx.Store.IsRoomOwner) return;
            var me = _ctx.Store.RoomMembers.Find(m => m.PlayerId == _ctx.Store.PlayerId);
            if (me == null || me.Status != 1) _ctx.App.RequestSetReady(true);
        }

        public void HideSettlement() => SettlementRoot.gameObject.SetActive(false);

        private static string RuleName(uint rule) => rule switch
        {
            2 => "踢泡大战", 3 => "抢包山", 4 => "英雄擂台", 5 => "夺宝", 6 => "雕塑攻防", 7 => "机械世界", 8 => "推箱大战", 13 => "坦克大战", _ => "经典竞技"
        };
    }

    /// <summary>Dev-only: shows the result screen with sample results a moment after start-up, for 1:1 screenshot checks.</summary>
    internal sealed class SettlementPreviewHook : MonoBehaviour
    {
        [NonSerialized] public BattleHudAndSettlementView View;
        private float _t;

        private void Update()
        {
            _t += Time.unscaledDeltaTime;
            if (_t < 2f || View == null) return;
            var over = new GameOverData();
            (ushort pid, GameResultCode res, uint k, uint r, uint pt)[] rows =
            {
                (1, GameResultCode.Win, 4, 1, 120), (2, GameResultCode.Win, 2, 2, 95),
                (3, GameResultCode.Loss, 1, 1, 40), (4, GameResultCode.Loss, 0, 1, 30),
            };
            foreach (var row in rows)
            {
                var e = new GameResultEntry { PlayerId = row.pid, Result = row.res, Point = row.pt };
                e.Fields.Add((row.k, 0u));
                e.Fields.Add((row.r, 0u));
                over.Results.Add(e);
            }
            View.ShowSettlement(over, isOfflineSolo: true);
            Destroy(gameObject);
        }
    }

    /// <summary>The scenery behind the board: its own canvas at the far end of the battle camera, on and off with the HUD.</summary>
    internal sealed class BattleBackdropSync : MonoBehaviour
    {
        private Canvas _canvas;
        private GameObject _backdropGo;

        public void Initialize(Sprite bgSprite)
        {
            if (bgSprite == null) return;
            _backdropGo = new GameObject("BattleArenaBackdropCanvas", typeof(Canvas), typeof(CanvasScaler));
            _canvas = _backdropGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceCamera;
            _canvas.worldCamera = Camera.main;
            _canvas.planeDistance = 20f;
            _canvas.sortingOrder = -10000;
            UiFactory.AttachBackdropImage((RectTransform)_backdropGo.transform, bgSprite);
            _backdropGo.SetActive(gameObject.activeInHierarchy);
        }

        private void OnEnable()
        {
            if (_backdropGo == null) return;
            if (_canvas != null && _canvas.worldCamera == null)
                _canvas.worldCamera = Camera.main;
            _backdropGo.SetActive(true);
        }

        private void LateUpdate()
        {
            if (_canvas != null && _canvas.worldCamera == null)
            {
                var cam = Camera.main;
                if (cam != null) _canvas.worldCamera = cam;
            }
        }

        private void OnDisable()
        {
            if (_backdropGo != null) _backdropGo.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_backdropGo != null) Destroy(_backdropGo);
        }
    }
}
