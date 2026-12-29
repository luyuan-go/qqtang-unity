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
    /// Sleek translucent Daoist Jade-Gold Battle HUD (timer, map badge, participant strip, painted pickup hotbar,
    /// mobile touch controls), ornate 9-slice Esc Pause Menu, Hidden Treasure Room, and Match Settlement overlay.
    /// </summary>
    public sealed class BattleHudAndSettlementView
    {
        private readonly UiContext _ctx;
        public readonly RectTransform HudRoot;
        public readonly BattleTouchControlsView TouchControls;
        public readonly RectTransform PauseModal;
        public readonly RectTransform SettlementRoot;
        public readonly RectTransform TreasureModal;

        private readonly Text _timerText;
        private readonly Text _pingText;
        private readonly Text _mapAndArtText;
        private readonly Text _participantsText;
        private readonly Text _localStatsText;
        private readonly Text _hotbarText;
        private readonly Text _readyBannerText;
        private readonly Text _bossTalkBanner;
        private readonly Button _nextStageBtn;

        // Zero-GC dirty-tracking state for UpdateHud (avoid per-frame string allocations & Canvas rebuilds)
        private readonly StringBuilder _hudSb = new StringBuilder(256);
        private uint _lastTotalSec = uint.MaxValue;
        private ushort _lastMapId = ushort.MaxValue;
        private uint _lastNativeRule = uint.MaxValue;
        private bool _lastOfflineFlag;
        private string _lastArtTag;
        private int _lastReadyPhase = int.MinValue;
        private bool _lastAdvCleared;
        private string _lastBossSpeech;
        private long _lastParticipantsHash = long.MinValue;
        private long _lastLocalStatsHash = long.MinValue;
        private long _lastHotbarHash = long.MinValue;
        private int _lastPingKey = int.MinValue;

        // In-battle mini chat
        private readonly RectTransform _miniChatFeed;
        private readonly RectTransform _miniChatInputRow;
        private readonly InputField _miniChatInput;
        private int _lastMiniChatRevision = -1;

        // Hidden Treasure Room overlay
        private readonly Text _treasureTitle;
        private readonly RectTransform _treasureContent;

        private readonly Text _settlementTitle;
        private readonly Image _settlementCrestImage;
        private readonly Text _settlementReturnLabel;
        private readonly RectTransform _scoreboardContent;
        private readonly RectTransform _pauseCard;
        private readonly RectTransform _pauseReportBox;
        private readonly HashSet<ushort> _reportedPids = new HashSet<ushort>();

        public bool IsPauseOpen => PauseModal.gameObject.activeSelf;
        public bool IsChatInputFocused => _miniChatInputRow.gameObject.activeSelf && _miniChatInput != null && _miniChatInput.isFocused;

        public BattleHudAndSettlementView(Transform parent, UiContext ctx)
        {
            _ctx = ctx;

            // --- HUD ROOT (non-blocking transparent overlay with SafeArea framing) ---
            HudRoot = UiFactory.CreateEmpty(parent, "BattleHud");
            UiFactory.Stretch(HudRoot);

            // Render Daoist Xuan-paper mountain margin wallpaper strictly behind the 2.5D camera board
            Sprite arenaBg = _ctx.Art?.GetBattleArenaBgSprite();
            if (arenaBg != null)
            {
                var bgSync = HudRoot.gameObject.AddComponent<BattleBackdropSync>();
                bgSync.Initialize(arenaBg);
            }

            var hudSafe = UiFactory.CreateEmpty(HudRoot, "HudSafeArea");
            UiFactory.Stretch(hudSafe);
            hudSafe.gameObject.AddComponent<SafeAreaFitter>();

            // Ornate Spring Festival Daoist Jade-Gold Top HUD bar
            var topBar = UiFactory.CreatePanel(hudSafe, "TopHudBar", UiFactory.BgHudDark, UiFactory.BorderGold);
            UiFactory.ApplyHudBarSkin(topBar);
            topBar.anchorMin = new Vector2(0f, 1f);
            topBar.anchorMax = new Vector2(1f, 1f);
            topBar.pivot = new Vector2(0.5f, 1f);
            topBar.sizeDelta = new Vector2(0f, 52f);
            UiFactory.AddHLayout(topBar.gameObject, 10f, 40, 7);

            _timerText = UiFactory.CreateText(topBar, "04:00", 22, UiFactory.GoldOnDark, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiFactory.AddTextShadow(_timerText.gameObject, new Color(0f, 0f, 0f, 0.7f));
            UiFactory.SetLayout(_timerText.gameObject, prefW: 78f, prefH: 34f);

            _pingText = UiFactory.CreateText(topBar, "延迟 --", 12, new Color(0.72f, 0.94f, 0.80f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.SetLayout(_pingText.gameObject, prefW: 86f, prefH: 34f);

            _mapAndArtText = UiFactory.CreateText(topBar, "地图 | 道风 2.5D", 13, UiFactory.TextOnDark, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiFactory.SetLayout(_mapAndArtText.gameObject, prefW: 230f, prefH: 34f);

            _participantsText = UiFactory.CreateText(topBar, "", 12, new Color(0.84f, 0.92f, 0.88f, 1f), TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_participantsText.gameObject, flexW: 1f, prefH: 34f);

            UiFactory.CreateButton(topBar, "触控", () => _ctx.App.ToggleTouchControlsPreview(), UiFactory.AccentCeladon, fontSize: 12, width: 60f, height: 30f);
            UiFactory.CreateButton(topBar, "菜单", TogglePause, UiFactory.AccentVermilion, fontSize: 12, width: 68f, height: 30f);

            // Center Ready/Go banner & Boss Speech banner
            _readyBannerText = UiFactory.CreateText(hudSafe, "", 48, UiFactory.GoldOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.AddTextShadow(_readyBannerText.gameObject, new Color(0.05f, 0.14f, 0.12f, 0.92f));
            _readyBannerText.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            _readyBannerText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            _readyBannerText.rectTransform.sizeDelta = new Vector2(460f, 80f);

            _bossTalkBanner = UiFactory.CreateText(hudSafe, "", 16, UiFactory.GoldOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.AddTextShadow(_bossTalkBanner.gameObject, new Color(0f, 0f, 0f, 0.85f));
            _bossTalkBanner.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            _bossTalkBanner.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            _bossTalkBanner.rectTransform.anchoredPosition = new Vector2(0f, -64f);
            _bossTalkBanner.rectTransform.sizeDelta = new Vector2(580f, 28f);
            _bossTalkBanner.gameObject.SetActive(false);

            _nextStageBtn = UiFactory.CreateButton(hudSafe, "进入下一关 (探险传送门)", () => _ctx.App.RequestAdventureNextMap(), UiFactory.AccentVermilion, fontSize: 15, width: 220f, height: 40f);
            var nsRt = _nextStageBtn.GetComponent<RectTransform>();
            nsRt.anchorMin = nsRt.anchorMax = new Vector2(0.5f, 1f);
            nsRt.anchoredPosition = new Vector2(0f, -104f);
            _nextStageBtn.gameObject.SetActive(false);

            // Ornate Spring Festival Daoist Jade-Gold Bottom HUD bar with painted Daoist item icons
            var botBar = UiFactory.CreatePanel(hudSafe, "BottomHudBar", UiFactory.BgHudDark, UiFactory.BorderGold);
            UiFactory.ApplyHudBarSkin(botBar);
            botBar.anchorMin = new Vector2(0f, 0f);
            botBar.anchorMax = new Vector2(1f, 0f);
            botBar.pivot = new Vector2(0.5f, 0f);
            botBar.sizeDelta = new Vector2(0f, 56f);
            UiFactory.AddHLayout(botBar.gameObject, 5f, 40, 7);

            _localStatsText = UiFactory.CreateText(botBar, "泡:2 威:2 速:4", 12, UiFactory.GoldOnDark, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiFactory.SetLayout(_localStatsText.gameObject, prefW: 205f, prefH: 36f);

            _hotbarText = UiFactory.CreateText(botBar, "", 12, UiFactory.TextOnDark);
            UiFactory.SetLayout(_hotbarText.gameObject, flexW: 1f, prefH: 36f);

            CreateIconHotbarBtn(botBar, "针1", _ctx.Art.GetPickupSprite(63, UiFactory.GoldOnDark), () => _ctx.App.TriggerBattleWorldItem(63));
            CreateIconHotbarBtn(botBar, "陷2", _ctx.Art.GetPickupSprite(41, UiFactory.GoldOnDark), () => _ctx.App.TriggerBattleWorldItem(41));
            CreateIconHotbarBtn(botBar, "蕉3", _ctx.Art.GetPickupSprite(42, UiFactory.GoldOnDark), () => _ctx.App.TriggerBattleWorldItem(42));
            CreateIconHotbarBtn(botBar, "胶4", _ctx.Art.GetPickupSprite(43, UiFactory.GoldOnDark), () => _ctx.App.TriggerBattleWorldItem(43));
            CreateIconHotbarBtn(botBar, "镖5", _ctx.Art.GetPickupSprite(44, UiFactory.GoldOnDark), () => _ctx.App.TriggerBattleProjectileItem());
            CreateIconHotbarBtn(botBar, "遥6", _ctx.Art.GetPickupSprite(64, UiFactory.GoldOnDark), () => _ctx.App.TriggerBattleWorldItem(64));
            UiFactory.CreateButton(botBar, "绝技(F)", () => _ctx.App.TriggerBattleModeSkill(), UiFactory.AccentVermilion, fontSize: 11, width: 62f, height: 32f);
            UiFactory.CreateButton(botBar, "表(E)", () => _ctx.App.TriggerBattleEmotion(1), UiFactory.AccentCeladon, fontSize: 11, width: 48f, height: 32f);

            // In-battle Mini Chat (bottom-left above bottom bar)
            var miniChatBox = UiFactory.CreateEmpty(hudSafe, "BattleMiniChat");
            miniChatBox.anchorMin = new Vector2(0f, 0f);
            miniChatBox.anchorMax = new Vector2(0f, 0f);
            miniChatBox.pivot = new Vector2(0f, 0f);
            miniChatBox.anchoredPosition = new Vector2(14f, 58f);
            miniChatBox.sizeDelta = new Vector2(360f, 146f);
            UiFactory.AddVLayout(miniChatBox.gameObject, 4f, 0, 0);

            _miniChatFeed = UiFactory.CreatePanel(miniChatBox, "Feed", new Color(0.05f, 0.11f, 0.10f, 0.64f));
            UiFactory.SetLayout(_miniChatFeed.gameObject, flexW: 1f, flexH: 1f);
            UiFactory.AddVLayout(_miniChatFeed.gameObject, 2f, 8, 4);

            _miniChatInputRow = UiFactory.CreatePanel(miniChatBox, "InputRow", UiFactory.BgSlateCard, UiFactory.BorderGold);
            UiFactory.SetLayout(_miniChatInputRow.gameObject, flexW: 1f, prefH: 36f);
            UiFactory.AddHLayout(_miniChatInputRow.gameObject, 6f, 6, 3);
            _miniChatInput = UiFactory.CreateInputField(_miniChatInputRow, "按 Enter 发送局内聊天...", "", height: 28f);
            UiFactory.CreateButton(_miniChatInputRow, "发", SendMiniChat, UiFactory.AccentCeladon, fontSize: 12, width: 46f, height: 28f);
            _miniChatInputRow.gameObject.SetActive(false);

            // Three-platform Mobile / Touch D-Pad + Drop-Bomb Overlay
            TouchControls = new BattleTouchControlsView(HudRoot, ctx);

            // --- ESC PAUSE MODAL (ornate 9-slice Daoist window_frame) ---
            PauseModal = UiFactory.CreatePanel(parent, "BattlePauseModal", UiFactory.BgModalBackdrop);
            UiFactory.Stretch(PauseModal);
            _pauseCard = UiFactory.CreateWindowFrame(PauseModal, "PauseCard");
            _pauseCard.anchorMin = _pauseCard.anchorMax = _pauseCard.pivot = new Vector2(0.5f, 0.5f);
            _pauseCard.sizeDelta = new Vector2(360f, 270f);
            UiFactory.AddVLayout(_pauseCard.gameObject, 12f, 30, 24);
            UiFactory.CreateTitlePlaque(_pauseCard, "对 局 菜 单", 18, 40f);
            UiFactory.CreateButton(_pauseCard, "继续对局", () => PauseModal.gameObject.SetActive(false), UiFactory.AccentCeladon, fontSize: 15, height: 42f);
            UiFactory.CreateButton(_pauseCard, "切换移动端触控摇杆", () => _ctx.App.ToggleTouchControlsPreview(), UiFactory.AccentMuted, fontSize: 13, height: 36f);
            _pauseReportBox = UiFactory.CreateEmpty(_pauseCard, "PauseReportBox");
            UiFactory.AddVLayout(_pauseReportBox.gameObject, 6f, 0, 0);
            _pauseReportBox.gameObject.SetActive(false);
            UiFactory.CreateButton(_pauseCard, "放弃本局并返回", () =>
            {
                PauseModal.gameObject.SetActive(false);
                _ctx.App.RequestLeaveRoom();
            }, UiFactory.AccentDanger, fontSize: 14, height: 42f);
            PauseModal.gameObject.SetActive(false);

            // --- SETTLEMENT OVERLAY (Spring Festival Daoist window shell + crest) ---
            SettlementRoot = UiFactory.CreatePanel(parent, "SettlementOverlay", UiFactory.BgModalBackdrop);
            UiFactory.Stretch(SettlementRoot);
            var sCard = UiFactory.CreateSpringShellFrame(SettlementRoot, "SettlementCard", new Vector2(760f, 520f), "对 局 结 算", out _);
            UiFactory.AddVLayout(sCard.gameObject, 8f, 12, 8);

            var crestGo = new GameObject("ResultCrest", typeof(RectTransform), typeof(Image));
            crestGo.transform.SetParent(sCard, false);
            _settlementCrestImage = crestGo.GetComponent<Image>();
            _settlementCrestImage.preserveAspect = true;
            UiFactory.SetLayout(crestGo, prefH: 92f);
            crestGo.SetActive(false);

            _settlementTitle = UiFactory.CreateText(sCard, "对 局 结 算", 28, UiFactory.AccentGold, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.SetLayout(_settlementTitle.gameObject, prefH: 38f);

            var sbScroll = UiFactory.CreateScrollView(sCard, "Scoreboard", out _scoreboardContent, spacing: 6f);
            UiFactory.SetLayout(sbScroll.gameObject, flexW: 1f, flexH: 1f);

            var retBtn = UiFactory.CreateButton(sCard, "返回等待房间", () => _ctx.App.ReturnToRoomAfterSettlement(), UiFactory.AccentVermilion, fontSize: 17, height: 46f);
            _settlementReturnLabel = retBtn.GetComponentInChildren<Text>();

            // --- HIDDEN TREASURE ROOM MODAL ---
            TreasureModal = UiFactory.CreatePanel(parent, "TreasureRoomModal", UiFactory.BgModalBackdrop);
            UiFactory.Stretch(TreasureModal);
            var tCard = UiFactory.CreateWindowFrame(TreasureModal, "TreasureCard");
            tCard.anchorMin = tCard.anchorMax = tCard.pivot = new Vector2(0.5f, 0.5f);
            tCard.sizeDelta = new Vector2(540f, 440f);
            UiFactory.AddVLayout(tCard.gameObject, 10f, 30, 24);

            _treasureTitle = UiFactory.CreateText(tCard, "隐藏藏宝室", 22, UiFactory.AccentGold, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.SetLayout(_treasureTitle.gameObject, prefH: 34f);

            var tScroll = UiFactory.CreateScrollView(tCard, "TreasureScroll", out _treasureContent, spacing: 6f);
            UiFactory.SetLayout(tScroll.gameObject, flexW: 1f, flexH: 1f);

            UiFactory.CreateButton(tCard, "离开藏宝室", () => _ctx.App.RequestLeaveTreasureRoom(), UiFactory.AccentMuted, fontSize: 15, height: 40f);
            TreasureModal.gameObject.SetActive(false);

            HudRoot.gameObject.SetActive(false);
            SettlementRoot.gameObject.SetActive(false);
        }

        private static void CreateIconHotbarBtn(Transform parent, string label, Sprite icon, Action onClick)
        {
            var go = new GameObject("Hotbar_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = new Color(0.14f, 0.34f, 0.29f, 0.92f);
            var outline = go.AddComponent<Outline>();
            outline.effectColor = UiFactory.BorderGold;
            outline.effectDistance = new Vector2(1f, -1f);

            var btn = go.GetComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());

            UiFactory.AddHLayout(go, 2f, 4, 2, TextAnchor.MiddleCenter);
            if (icon != null)
            {
                var iGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iGo.transform.SetParent(go.transform, false);
                var iImg = iGo.GetComponent<Image>();
                iImg.sprite = icon;
                iImg.preserveAspect = true;
                iImg.raycastTarget = false;
                UiFactory.SetLayout(iGo, prefW: 22f, prefH: 22f);
            }
            var txt = UiFactory.CreateText(go.transform, label, 11, UiFactory.TextOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.SetLayout(txt.gameObject, prefW: 24f, prefH: 24f);
            UiFactory.SetLayout(go, prefW: 54f, prefH: 32f);
        }

        public void SetHudVisible(bool visible)
        {
            HudRoot.gameObject.SetActive(visible);
            if (!visible)
            {
                PauseModal.gameObject.SetActive(false);
                _miniChatInputRow.gameObject.SetActive(false);
                TouchControls.ResetInput();
            }
            else
            {
                _lastTotalSec = uint.MaxValue;
                _lastMapId = ushort.MaxValue;
                _lastNativeRule = uint.MaxValue;
                _lastArtTag = null;
                _lastReadyPhase = int.MinValue;
                _lastBossSpeech = null;
                _lastParticipantsHash = long.MinValue;
                _lastLocalStatsHash = long.MinValue;
                _lastHotbarHash = long.MinValue;
                _lastPingKey = int.MinValue;
                _reportedPids.Clear();
                TouchControls.RefreshVisibility();
            }
        }

        public void TogglePause()
        {
            if (!HudRoot.gameObject.activeSelf) return;
            bool next = !PauseModal.gameObject.activeSelf;
            if (next) RefreshPauseReportButtons();
            PauseModal.gameObject.SetActive(next);
            if (next) TouchControls.ResetInput();
        }

        private void RefreshPauseReportButtons()
        {
            UiFactory.ClearChildren(_pauseReportBox);
            int count = 0;
            if (_ctx.App.CanReportPlayers)
            {
                ushort myPid = _ctx.Store.PlayerId;
                foreach (var m in _ctx.Store.RoomMembers)
                {
                    if (m.PlayerId == 0 || m.PlayerId == myPid) continue;
                    ushort pid = m.PlayerId;
                    bool already = _reportedPids.Contains(pid);
                    string nick = string.IsNullOrEmpty(m.Nickname) ? $"玩家 #{pid}" : m.Nickname;
                    Button btn = null;
                    btn = UiFactory.CreateButton(_pauseReportBox, already ? $"已举报 {nick}" : $"举报 {nick}", () =>
                    {
                        if (!_reportedPids.Add(pid)) return;
                        _ctx.App.RequestReportPlayer(pid);
                        if (btn != null)
                        {
                            btn.interactable = false;
                            var lbl = btn.GetComponentInChildren<Text>();
                            if (lbl != null) lbl.text = $"已举报 {nick}";
                        }
                    }, UiFactory.AccentMuted, fontSize: 13, height: 32f);
                    if (already) btn.interactable = false;
                    count++;
                }
            }
            _pauseReportBox.gameObject.SetActive(count > 0);
            _pauseCard.sizeDelta = new Vector2(360f, 270f + (count > 0 ? count * 38f + 6f : 0f));
        }

        public void ToggleBattleChat()
        {
            if (!HudRoot.gameObject.activeSelf || IsPauseOpen) return;
            if (!_miniChatInputRow.gameObject.activeSelf)
            {
                _miniChatInputRow.gameObject.SetActive(true);
                _miniChatInput.text = string.Empty;
                _miniChatInput.ActivateInputField();
                _miniChatInput.Select();
            }
            else
            {
                SendMiniChat();
            }
        }

        private void SendMiniChat()
        {
            string txt = (_miniChatInput.text ?? string.Empty).Trim();
            _miniChatInput.text = string.Empty;
            _miniChatInputRow.gameObject.SetActive(false);
            if (!string.IsNullOrEmpty(txt))
                _ctx.App.RequestSendRoomChat(txt);
        }

        public void ShowTreasureRoom(TreasureRoomResponseData data)
        {
            if (data == null) return;
            TreasureModal.gameObject.SetActive(true);
            _treasureTitle.text = $"隐藏藏宝室 (地图 #{data.MapId} · {data.Items.Count} 件宝物)";
            UiFactory.ClearChildren(_treasureContent);
            if (data.Items.Count == 0)
            {
                var empty = UiFactory.CreateText(_treasureContent, "宝物已全部拾取完毕！", 14, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
                UiFactory.SetLayout(empty.gameObject, prefH: 48f);
                return;
            }
            foreach (var it in data.Items)
            {
                var row = UiFactory.CreatePanel(_treasureContent, $"Tr_{it.ItemId}", UiFactory.BgSlateLight);
                UiFactory.SetLayout(row.gameObject, prefH: 42f);
                UiFactory.AddHLayout(row.gameObject, 8f, 10, 4);
                var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(row, false);
                var img = iconGo.GetComponent<Image>();
                img.sprite = _ctx.Art.GetItemIconSprite(it.ItemId);
                img.preserveAspect = true;
                UiFactory.SetLayout(iconGo, prefW: 28f, prefH: 28f);

                var lbl = UiFactory.CreateText(row, $"#{it.ItemId} {_ctx.Catalogs.GetItemName(it.ItemId)} ×{it.Quantity}", 13, UiFactory.AccentGold, FontStyle.Bold);
                UiFactory.SetLayout(lbl.gameObject, flexW: 1f, prefH: 28f);
                uint capturedId = it.ItemId;
                UiFactory.CreateButton(row, "拾取", () => _ctx.App.RequestGetTreasureItem(capturedId), UiFactory.AccentVermilion, fontSize: 12, width: 64f, height: 28f);
            }
        }

        public void HideTreasureRoom() => TreasureModal.gameObject.SetActive(false);

        public void UpdateHud(Rule1BattleSimulation sim, ushort mapId)
        {
            if (sim == null) return;

            // 1. Timer (dirty-checked by integer second -> ZERO per-frame allocation)
            uint remainMs = sim.RoundDurationMs > sim.ElapsedMs ? sim.RoundDurationMs - sim.ElapsedMs : 0;
            uint totalSec = remainMs / 1000;
            if (totalSec != _lastTotalSec)
            {
                _lastTotalSec = totalSec;
                _hudSb.Clear();
                uint mins = totalSec / 60;
                uint secs = totalSec % 60;
                if (mins < 10) _hudSb.Append('0');
                _hudSb.Append(mins).Append(':');
                if (secs < 10) _hudSb.Append('0');
                _hudSb.Append(secs);
                _timerText.text = _hudSb.ToString();
            }

            // 2. Live Network RTT / Peer Clock Lead telemetry (dirty-checked -> ZERO per-frame allocation)
            int rttMs = sim.IsOfflineSoloMode ? -2 : (_ctx.Session != null ? _ctx.Session.LastHelloRttMs : -1);
            int leadRounded = int.MinValue;
            if (!sim.IsOfflineSoloMode)
            {
                for (int i = 0; i < sim.Actors.Count; i++)
                {
                    var a = sim.Actors[i];
                    if (!a.IsLocal && sim.TryGetPeerClockLeadMs(a.PlayerId, out float leadMs))
                    {
                        leadRounded = Mathf.RoundToInt(leadMs);
                        break;
                    }
                }
            }
            int pingKey = (rttMs * 10007) ^ (leadRounded == int.MinValue ? 0x55AA : leadRounded);
            if (pingKey != _lastPingKey && _pingText != null)
            {
                _lastPingKey = pingKey;
                if (sim.IsOfflineSoloMode)
                {
                    _pingText.text = "单机演武";
                    _pingText.color = new Color(0.62f, 0.94f, 0.80f, 1f);
                }
                else if (rttMs < 0)
                {
                    _pingText.text = leadRounded != int.MinValue ? $"同步 {leadRounded:+#;-#;0}ms" : "延迟 --";
                    _pingText.color = new Color(0.84f, 0.92f, 0.88f, 1f);
                }
                else
                {
                    _hudSb.Clear();
                    _hudSb.Append(rttMs).Append("ms");
                    if (leadRounded != int.MinValue)
                    {
                        _hudSb.Append(' ');
                        if (leadRounded >= 0) _hudSb.Append('+');
                        _hudSb.Append(leadRounded);
                    }
                    _pingText.text = _hudSb.ToString();
                    _pingText.color = rttMs <= 60
                        ? new Color(0.48f, 0.96f, 0.68f, 1f)
                        : (rttMs <= 140 ? UiFactory.GoldOnDark : new Color(1.00f, 0.50f, 0.44f, 1f));
                }
            }

            // 3. Map & Art badge (dirty-checked)
            string artTag = _ctx.Art.GetResolvedSource("characters/role_0_S");
            if (mapId != _lastMapId || sim.NativeRule != _lastNativeRule || sim.IsOfflineSoloMode != _lastOfflineFlag || artTag != _lastArtTag)
            {
                _lastMapId = mapId;
                _lastNativeRule = sim.NativeRule;
                _lastOfflineFlag = sim.IsOfflineSoloMode;
                _lastArtTag = artTag;
                string artLabel = artTag == "daoist" ? "道风 2.5D" : (artTag == "original" ? "原版兜底" : "程序渲染");
                string modePrefix = sim.IsOfflineSoloMode ? "[演武] " : $"[{RuleDisplayName(sim.NativeRule)}] ";
                _mapAndArtText.text = $"{modePrefix}{_ctx.Catalogs.GetMapName(mapId)} ({mapId}) · {artLabel}";
            }

            // 4. Ready/Go countdown banner (dirty-checked by discrete phase)
            int readyPhase;
            if (sim.ElapsedMs < Rule1BattleSimulation.RoundStartClockMs)
                readyPhase = (int)((Rule1BattleSimulation.RoundStartClockMs - sim.ElapsedMs + 999) / 1000);
            else if (sim.ElapsedMs < Rule1BattleSimulation.RoundStartClockMs + 800)
                readyPhase = 0;
            else
                readyPhase = -1;

            if (readyPhase != _lastReadyPhase)
            {
                _lastReadyPhase = readyPhase;
                if (readyPhase > 0)
                {
                    _readyBannerText.text = $"准备 {readyPhase}";
                    _readyBannerText.gameObject.SetActive(true);
                }
                else if (readyPhase == 0)
                {
                    _readyBannerText.text = "开 战 !";
                    _readyBannerText.gameObject.SetActive(true);
                }
                else
                {
                    _readyBannerText.gameObject.SetActive(false);
                }
            }

            // 5. Participants + Boss + Bun + Tank Base summary (dirty-hash checked before building string)
            long partHash = 17L;
            for (int i = 0; i < sim.Actors.Count; i++)
            {
                var a = sim.Actors[i];
                partHash = partHash * 31 + a.TeamId;
                partHash = partHash * 31 + a.PlayerId;
                partHash = partHash * 31 + (int)a.State;
            }
            string bossSpeech = string.Empty;
            for (int i = 0; i < sim.Bosses.Count; i++)
            {
                var boss = sim.Bosses[i];
                partHash = partHash * 31 + (boss.Alive ? 1 : 0);
                if (boss.Alive)
                {
                    partHash = partHash * 31 + boss.Hp;
                    partHash = partHash * 31 + boss.MaxHp;
                    if (!string.IsNullOrEmpty(boss.SpeechText) && sim.ElapsedMs < boss.SpeechExpireMs)
                        bossSpeech = boss.SpeechText;
                }
            }
            partHash = partHash * 31 + sim.BunCarrierPlayerId;
            foreach (var kv in sim.TeamBunScores)
                partHash = partHash * 31 + (kv.Key * 1009 + kv.Value);
            foreach (var kv in sim.TankBaseHpByTeam)
                partHash = partHash * 31 + (kv.Key * 2027 + kv.Value);
            if (sim.NativeRule == 5)
            {
                partHash = partHash * 31 + 5;
                for (int i = 0; i < sim.Actors.Count; i++)
                    partHash = partHash * 31 + (int)sim.Actors[i].TreasureScore;
            }

            bool advCleared = !sim.IsOfflineSoloMode && _ctx.Store.GameType == RoomGameType.Adventure && sim.AllBossesDefeated;
            if (advCleared && string.IsNullOrEmpty(bossSpeech))
                bossSpeech = "【探险清怪完成】走进金色传送门或点击下方按钮进入下一关（尾关将在 10 秒拾取保护后自动结算）";

            if (bossSpeech != _lastBossSpeech || advCleared != _lastAdvCleared)
            {
                _lastBossSpeech = bossSpeech;
                _lastAdvCleared = advCleared;
                bool hasSpeech = !string.IsNullOrEmpty(bossSpeech);
                if (hasSpeech)
                    _bossTalkBanner.text = bossSpeech.StartsWith("【") ? bossSpeech : $"[BOSS] {bossSpeech}";
                _bossTalkBanner.gameObject.SetActive(hasSpeech);
                _nextStageBtn.gameObject.SetActive(advCleared);
            }

            if (partHash != _lastParticipantsHash)
            {
                _lastParticipantsHash = partHash;
                _hudSb.Clear();
                for (int i = 0; i < sim.Actors.Count; i++)
                {
                    var a = sim.Actors[i];
                    _hudSb.Append("[队").Append(a.TeamId).Append(" P").Append(a.PlayerId).Append(':')
                          .Append(a.State == ActorLifeState.Active ? '战' : (a.State == ActorLifeState.Trapped ? '泡' : '亡'))
                          .Append("] ");
                }
                for (int i = 0; i < sim.Bosses.Count; i++)
                {
                    var boss = sim.Bosses[i];
                    if (boss.Alive)
                        _hudSb.Append("| BOSS:").Append(boss.Hp).Append('/').Append(boss.MaxHp).Append(' ');
                }
                if (sim.BunCarrierPlayerId > 0)
                {
                    _hudSb.Append("| 包子携带:P").Append(sim.BunCarrierPlayerId).Append(' ');
                }
                else if (sim.TeamBunScores.Count > 0)
                {
                    _hudSb.Append("| 包子得分:");
                    foreach (var kv in sim.TeamBunScores)
                        _hudSb.Append('队').Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
                }
                if (sim.TankBaseHpByTeam.Count > 0)
                {
                    _hudSb.Append("| 基地HP:");
                    foreach (var kv in sim.TankBaseHpByTeam)
                        _hudSb.Append('队').Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
                }
                if (sim.NativeRule == 5)
                {
                    _hudSb.Append("| 夺宝:");
                    uint seenTeamMask = 0;
                    for (int i = 0; i < sim.Actors.Count; i++)
                    {
                        byte tid = sim.Actors[i].TeamId;
                        uint bit = 1u << (tid & 31);
                        if ((seenTeamMask & bit) != 0) continue;
                        seenTeamMask |= bit;
                        _hudSb.Append('队').Append(tid).Append('=')
                              .Append(sim.GetTeamTreasureScore(tid)).Append('/')
                              .Append(sim.GetTeamTreasureTarget(tid)).Append(' ');
                    }
                    var localPlayer = sim.LocalActor;
                    if (localPlayer != null)
                        _hudSb.Append("(自:").Append(localPlayer.TreasureScore).Append(") ");
                }
                _participantsText.text = _hudSb.ToString();
            }

            // 6. Local stats & hotbar (dirty-hash checked -> ZERO per-frame allocation)
            var local = sim.LocalActor;
            if (local != null)
            {
                bool invuln = local.IsInvulnerable(sim.ElapsedMs);
                uint transRemS = local.TransformationSceneId != 0 && local.TransformationExpiresAtMs > sim.ElapsedMs
                    ? (local.TransformationExpiresAtMs - sim.ElapsedMs + 999) / 1000
                    : 0u;
                long statsHash = 17L;
                statsHash = statsHash * 31 + local.BombCapacity;
                statsHash = statsHash * 31 + local.MaxBombCapacity;
                statsHash = statsHash * 31 + local.BombPower;
                statsHash = statsHash * 31 + local.SpeedRate;
                statsHash = statsHash * 31 + local.NativeHitPoints;
                statsHash = statsHash * 31 + local.MaxNativeHitPoints;
                statsHash = statsHash * 31 + (invuln ? 1 : 0);
                statsHash = statsHash * 31 + (int)local.PassiveEffects;
                statsHash = statsHash * 31 + (int)local.MovementStatus;
                statsHash = statsHash * 31 + (long)local.TransformationSceneId;
                statsHash = statsHash * 31 + transRemS;

                if (statsHash != _lastLocalStatsHash)
                {
                    _lastLocalStatsHash = statsHash;
                    _hudSb.Clear();
                    _hudSb.Append("泡:").Append(local.BombCapacity).Append('/').Append(local.MaxBombCapacity)
                          .Append(" 威:").Append(local.BombPower)
                          .Append(" 速:").Append(local.SpeedRate);
                    if (local.MaxNativeHitPoints > 0)
                        _hudSb.Append(" 命:").Append(local.NativeHitPoints).Append('/').Append(local.MaxNativeHitPoints);
                    if (invuln) _hudSb.Append(" [护盾]");
                    if ((local.PassiveEffects & PassiveFunctionEffectMask.Lightning) != 0) _hudSb.Append(" [雷电]");
                    if ((local.PassiveEffects & PassiveFunctionEffectMask.SwordArc) != 0) _hudSb.Append(" [剑气]");
                    if ((local.PassiveEffects & PassiveFunctionEffectMask.KickImpact) != 0) _hudSb.Append(" [少林踢]");
                    if (local.MovementStatus == MovementStatusKind.ForcedSlide) _hudSb.Append(" [冰滑]");
                    else if (local.MovementStatus == MovementStatusKind.Slow) _hudSb.Append(" [胶水减速]");
                    else if (local.MovementStatus == MovementStatusKind.Fast) _hudSb.Append(" [极速]");
                    if (Rule1BattleSimulation.TryGetTransformation(local.TransformationSceneId, out var td))
                        _hudSb.Append(" [").Append(td.DisplayName).Append(' ').Append(transRemS).Append("s]");
                    _localStatsText.text = _hudSb.ToString();
                }

                int projCount = local.AxeCount > 0 ? local.AxeCount : local.DartCount;
                bool isAxe = local.AxeCount > 0;
                long hotbarHash = 17L;
                hotbarHash = hotbarHash * 31 + local.NeedleCount;
                hotbarHash = hotbarHash * 31 + local.TrapCount;
                hotbarHash = hotbarHash * 31 + local.BananaCount;
                hotbarHash = hotbarHash * 31 + local.GlueCount;
                hotbarHash = hotbarHash * 31 + projCount;
                hotbarHash = hotbarHash * 31 + (isAxe ? 1 : 0);
                hotbarHash = hotbarHash * 31 + local.RemoteDetonatorCount;
                hotbarHash = hotbarHash * 31 + local.KillCount;
                hotbarHash = hotbarHash * 31 + local.RescueCount;
                hotbarHash = hotbarHash * 31 + local.MatchSugar;

                if (hotbarHash != _lastHotbarHash)
                {
                    _lastHotbarHash = hotbarHash;
                    _hudSb.Clear();
                    _hudSb.Append("针×").Append(local.NeedleCount)
                          .Append(" 陷×").Append(local.TrapCount)
                          .Append(" 蕉×").Append(local.BananaCount)
                          .Append(" 胶×").Append(local.GlueCount)
                          .Append(' ').Append(isAxe ? '斧' : '镖').Append('×').Append(projCount)
                          .Append(" 遥×").Append(local.RemoteDetonatorCount)
                          .Append(" | 杀:").Append(local.KillCount)
                          .Append(" 救:").Append(local.RescueCount)
                          .Append(" 糖:").Append(local.MatchSugar);
                    _hotbarText.text = _hudSb.ToString();
                }
            }

            // 7. Refresh mini chat feed only when revision changes (avoids 120-cap stall)
            var chat = _ctx.Store.RoomChat;
            int chatRev = _ctx.Store.RoomChatRevision;
            if (!sim.IsOfflineSoloMode && chatRev != _lastMiniChatRevision)
            {
                _lastMiniChatRevision = chatRev;
                UiFactory.ClearChildren(_miniChatFeed);
                int start = Math.Max(0, chat.Count - 5);
                for (int i = start; i < chat.Count; i++)
                {
                    var m = chat[i];
                    var t = UiFactory.CreateText(_miniChatFeed, $"{m.Sender}: {m.Content}", 12, m.Highlight ? UiFactory.GoldOnDark : UiFactory.TextOnDark);
                    UiFactory.SetLayout(t.gameObject, prefH: 18f);
                }
            }
            bool showMiniChat = !sim.IsOfflineSoloMode && chat.Count > 0;
            if (_miniChatFeed.gameObject.activeSelf != showMiniChat)
                _miniChatFeed.gameObject.SetActive(showMiniChat);
        }

        public void ShowSettlement(GameOverData over, bool isOfflineSolo = false)
        {
            SetHudVisible(false);
            SettlementRoot.gameObject.SetActive(true);
            if (_settlementReturnLabel != null)
                _settlementReturnLabel.text = isOfflineSolo ? "返回登录界面" : "返回等待房间";
            UiFactory.ClearChildren(_scoreboardContent);

            ushort myPid = isOfflineSolo ? (ushort)1 : _ctx.Store.PlayerId;
            var myRes = over?.Results.Find(r => r.PlayerId == myPid);
            if (myRes != null)
            {
                _settlementTitle.text = myRes.Result == GameResultCode.Win ? "大 获 全 胜"
                    : (myRes.Result == GameResultCode.Draw ? "平 分 秋 色" : "再 接 再 厉");
                _settlementTitle.color = myRes.Result == GameResultCode.Win ? UiFactory.AccentGold
                    : (myRes.Result == GameResultCode.Draw ? UiFactory.AccentCeladon : UiFactory.AccentVermilion);
                string crestKey = myRes.Result == GameResultCode.Win ? "victory" : (myRes.Result == GameResultCode.Draw ? "draw" : "defeat");
                Sprite crest = _ctx.Art.GetResultCrestSprite(crestKey);
                _settlementCrestImage.sprite = crest;
                _settlementCrestImage.gameObject.SetActive(crest != null);
            }
            else
            {
                _settlementTitle.text = "对 局 结 算";
                _settlementCrestImage.gameObject.SetActive(false);
            }

            if (over != null)
            {
                foreach (var r in over.Results)
                {
                    string name;
                    if (isOfflineSolo)
                    {
                        name = r.PlayerId == 1 ? "道长 (你)" : $"离线道友 AI #{r.PlayerId - 1}";
                    }
                    else
                    {
                        var member = _ctx.Store.RoomMembers.Find(m => m.PlayerId == r.PlayerId);
                        name = member != null ? member.Nickname : $"玩家 #{r.PlayerId}";
                    }
                    string outcome = r.Result == GameResultCode.Win ? "胜利" : (r.Result == GameResultCode.Draw ? "平局" : "失败");

                    var row = UiFactory.CreatePanel(_scoreboardContent, $"Res_{r.PlayerId}", UiFactory.BgSlateLight,
                        r.PlayerId == myPid ? UiFactory.AccentGold : UiFactory.BorderSubtle);
                    UiFactory.SetLayout(row.gameObject, prefH: 44f);
                    UiFactory.AddHLayout(row.gameObject, 10f, 14, 6);

                    var nTxt = UiFactory.CreateText(row, $"{name} (P{r.PlayerId})", 15, UiFactory.TextLight, FontStyle.Bold);
                    UiFactory.SetLayout(nTxt.gameObject, flexW: 1f, prefH: 32f);
                    var oTxt = UiFactory.CreateText(row, outcome, 15,
                        r.Result == GameResultCode.Win ? UiFactory.AccentGold : UiFactory.TextSubtle, TextAnchor.MiddleCenter, FontStyle.Bold);
                    UiFactory.SetLayout(oTxt.gameObject, prefW: 80f, prefH: 32f);
                    string detail = $"积分 +{r.Point}  战绩:{r.Remark}";
                    if (r.Fields.Count >= 3)
                        detail = $"积分+{r.Point} | 杀:{r.Fields[0].count} 救:{r.Fields[1].count} 奖:{r.Fields[2].score}";
                    var pTxt = UiFactory.CreateText(row, detail, 12, UiFactory.AccentCeladon, TextAnchor.MiddleRight, FontStyle.Bold);
                    UiFactory.SetLayout(pTxt.gameObject, prefW: 220f, prefH: 32f);

                    if (_ctx.App.CanReportPlayers && r.PlayerId != myPid)
                    {
                        ushort pid = r.PlayerId;
                        bool already = _reportedPids.Contains(pid);
                        Button rptBtn = null;
                        rptBtn = UiFactory.CreateButton(row, already ? "已举报" : "举报", () =>
                        {
                            if (!_reportedPids.Add(pid)) return;
                            _ctx.App.RequestReportPlayer(pid);
                            if (rptBtn != null)
                            {
                                rptBtn.interactable = false;
                                var lbl = rptBtn.GetComponentInChildren<Text>();
                                if (lbl != null) lbl.text = "已举报";
                            }
                        }, UiFactory.AccentMuted, fontSize: 12, width: 64f, height: 30f);
                        if (already) rptBtn.interactable = false;
                    }
                }
            }
        }

        public void HideSettlement() => SettlementRoot.gameObject.SetActive(false);

        private static string RuleDisplayName(uint rule)
        {
            switch (rule)
            {
                case 2: return "踢泡";
                case 3: return "抢包山";
                case 4: return "比武";
                case 5: return "夺宝";
                case 6: return "雕像";
                case 7: return "机械";
                case 8: return "推箱";
                case 13: return "坦克";
                default: return "竞技";
            }
        }
    }

    /// <summary>
    /// Keeps a ScreenSpaceCamera backdrop canvas active behind the 2.5D BattleArena3DView board (z=+10)
    /// whenever the battle HUD is visible, replacing the plain dark camera clear color with Daoist margin art.
    /// </summary>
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

            var scaler = _backdropGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1536f, 1024f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            var imgGo = new GameObject("BgImage", typeof(RectTransform), typeof(Image));
            imgGo.transform.SetParent(_backdropGo.transform, false);
            var rt = imgGo.GetComponent<RectTransform>();
            UiFactory.Stretch(rt);
            var img = imgGo.GetComponent<Image>();
            img.sprite = bgSprite;
            img.preserveAspect = false;
            img.color = Color.white;
            img.raycastTarget = false;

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
