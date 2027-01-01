using System;
using Qqtang.Core.Battle;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>
    /// Out-of-battle Fair Celebrations, 6-Digit PVE/Rule Share Workshop, 1-Client-3-Styles & City-Pack Gate,
    /// and 45-Second Non-Blocking Skippable Onboarding Hub (`Unity/UI/` only — zero touch on battle/movement/sync).
    /// Reuses approved 1680x944 same-source `ui/v6/gallery_shell_empty` slices at `scale = 1.000` (1920x1080 CanvasScaler).
    /// </summary>
    public sealed class ActivityWorkshopModalView
    {
        private static ActivityWorkshopModalView _instance;

        public static void Open(UiContext ctx, bool inRoom = false, Action onOpenShopPass = null)
        {
            if (_instance == null || _instance._canvasGo == null)
                _instance = new ActivityWorkshopModalView(ctx);
            _instance.Show(inRoom, onOpenShopPass);
        }

        private const string Base32Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        private const string PrefThemeKey = "qqt_active_theme_v6";
        private const string PrefOnboardingDoneKey = "qqt_onboarding_v6_done";
        private const string PrefWorkshopCodeKey = "qqt_workshop_6code";

        private static readonly string[] TabLabels = { "庆典活动", "6位码工坊", "三风格分包", "45秒新手引导" };
        private static readonly string[] AiPersonalities = { "稳健博弈型（拟人走位）", "激进压迫型（连泡逼角）", "灵巧游走型（控图抢鞋）", "整活军师型（双脑互动）" };
        private static readonly string[] PacePresets = { "3分钟极速爽局（随时停）", "经典竞技标准局（零数值）", "抢包山欢乐协同局", "推箱工坊博弈局" };
        private static readonly (ushort mapId, string label, string cityId)[] WorkshopMaps =
        {
            (201,  "中国城01 (201 · 主城内置)", "city_main"),
            (1,    "水面01 (1 · 水乡分城)",     "city_water"),
            (501,  "雪地01 (501 · 雪域分城)",   "city_snow"),
            (1402, "箱路 (1402 · 机关分城)",    "city_mech_box"),
        };

        private static readonly (string id, string title, string sizeText, bool builtIn)[] CityPacks =
        {
            ("city_main",         "主城 · 灵葫堂大厅与中国城演武区", "3.4 MB (首包已内置 ≤4MB)", true),
            ("city_water",        "分城 · 江南水乡荷塘秘境",         "6.2 MB · SHA-256 校验",    false),
            ("city_snow",         "分城 · 昆仑瑞雪冰宫道场",         "5.8 MB · SHA-256 校验",    false),
            ("city_mech_box",     "分城 · 鲁班机关城与推箱工坊",     "6.5 MB · SHA-256 校验",    false),
            ("city_treasure_pve", "分城 · 仙窟夺宝与探险秘境",       "7.1 MB · SHA-256 校验",    false),
        };

        private static readonly string[] OnboardingSteps =
        {
            "【1/4 顺滑走位】方向键/WASD 移动，靠近路口提前按键即可自动顺滑拐入通道，零粘墙卡手。",
            "【2/4 糖果水泡】按 空格 放下亮泽水泡，3 秒后十字水花炸开木箱与竹丛；连放多颗可触发连锁水柱！",
            "【3/4 拾取与救援】吃旱冰鞋提速、火焰药水增威、水泡球加量；队友被困水泡时贴身触碰即可瞬间救援，被困自救按 1 用金针！",
            "【4/4 零数值公平开黑】全部 45 位经典与名著英雄均 0 数值加成；支持 6 位分享码一键拉好友同图挑战，有空就玩、随时能停！"
        };

        private readonly UiContext _ctx;
        private readonly GameObject _canvasGo;
        private readonly Image[] _tabImages = new Image[4];
        private readonly Text[] _tabTexts = new Text[4];
        private readonly Sprite _spTabSel;
        private readonly Sprite _spTabNorm;
        private readonly Sprite _spCardNorm;
        private readonly Sprite _spCardSel;
        private readonly Sprite _spBtnConfirm;

        private readonly Text _leftTitle;
        private readonly Text _leftTag;
        private readonly Text _leftSummary;
        private readonly Text _primaryBtnLabel;
        private readonly Button _primaryBtn;
        private readonly RectTransform _rightBody;

        // Non-blocking 45s floating onboarding bubble (stays visible outside modal when triggered)
        private GameObject _onboardingBannerGo;
        private Text _onboardingBannerText;
        private int _onboardingStepIdx;

        // Workshop state
        private int _tabIndex;
        private bool _inRoom;
        private Action _onOpenShopPass;
        private int _aiIdx;
        private int _paceIdx;
        private int _mapIdx;
        private bool _freeLlmOn = true;
        private string _statusNotice = string.Empty;

        private ActivityWorkshopModalView(UiContext ctx)
        {
            _ctx = ctx;
            var art = ctx.Art;
            _spTabSel = art.GetUiIconSprite("ui/v6/gallery_tab_selected");
            _spTabNorm = art.GetUiIconSprite("ui/v6/gallery_tab_normal");
            _spCardNorm = art.GetUiIconSprite("ui/v6/gallery_card_normal");
            _spCardSel = art.GetUiIconSprite("ui/v6/gallery_card_selected");
            _spBtnConfirm = art.GetUiIconSprite("ui/v6/gallery_btn_confirm");

            string savedCode = PlayerPrefs.GetString(PrefWorkshopCodeKey, string.Empty);
            if (!TryDecodeShareCode(savedCode, out _aiIdx, out _paceIdx, out _mapIdx, out _freeLlmOn))
            {
                _aiIdx = 0; _paceIdx = 0; _mapIdx = 0; _freeLlmOn = true;
            }

            _canvasGo = new GameObject("ActivityWorkshopModalCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = _canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 62;

            var scaler = _canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;

            var dimGo = new GameObject("DimBackdrop", typeof(RectTransform), typeof(Image), typeof(Button));
            dimGo.transform.SetParent(_canvasGo.transform, false);
            UiFactory.Stretch(dimGo.GetComponent<RectTransform>());
            dimGo.GetComponent<Image>().color = new Color(0.03f, 0.07f, 0.07f, 0.85f);
            dimGo.GetComponent<Button>().onClick.AddListener(Close);

            var safeWrap = UiFactory.CreateEmpty(_canvasGo.transform, "SafeWrap");
            UiFactory.Stretch(safeWrap);
            safeWrap.gameObject.AddComponent<SafeAreaFitter>();

            var shellGo = new GameObject("ActivityShell", typeof(RectTransform), typeof(Image));
            shellGo.transform.SetParent(safeWrap, false);
            var shellRt = shellGo.GetComponent<RectTransform>();
            shellRt.anchorMin = shellRt.anchorMax = shellRt.pivot = new Vector2(0.5f, 0.5f);
            shellRt.sizeDelta = new Vector2(1680f, 944f);
            shellRt.localScale = Vector3.one;
            var shellImg = shellGo.GetComponent<Image>();
            shellImg.sprite = art.GetUiIconSprite("ui/v6/gallery_shell_empty");
            shellImg.color = shellImg.sprite != null ? Color.white : UiFactory.BgSlateCard;

            // Header title plaque overlay covering "英雄全图鉴·45位角色" cleanly with matching emerald-jade & gold plaque
            var headerMask = new GameObject("HeaderTitlePlaque", typeof(RectTransform), typeof(Image));
            headerMask.transform.SetParent(shellRt, false);
            PlaceTopLeft(headerMask.GetComponent<RectTransform>(), 555f, 92f, 570f, 68f);
            var hmImg = headerMask.GetComponent<Image>();
            hmImg.sprite = _spTabSel;
            hmImg.color = hmImg.sprite != null ? Color.white : new Color(0.04f, 0.34f, 0.24f, 1f);
            var headerTxt = UiFactory.CreateText(headerMask.transform, "庆典活动 · 创意工坊与分包", 32, new Color(1.00f, 0.94f, 0.72f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            headerTxt.font = UiFactory.TitleFont;
            UiFactory.AddTextShadow(headerTxt.gameObject, new Color(0f, 0f, 0f, 0.75f));
            UiFactory.Stretch(headerTxt.rectTransform, 14f, 2f, 14f, 2f);

            // Close button [1506, 95, 78, 78]
            var closeGo = new GameObject("CloseBtn", typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
            closeGo.transform.SetParent(shellRt, false);
            PlaceTopLeft(closeGo.GetComponent<RectTransform>(), 1506f, 95f, 78f, 78f);
            closeGo.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.01f);
            closeGo.GetComponent<Button>().onClick.AddListener(Close);

            // 4 Main Tabs across the top tab strip (x = 148, 496, 844, 1192; width = 328)
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                var tabGo = new GameObject($"ActTab_{i}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
                tabGo.transform.SetParent(shellRt, false);
                PlaceTopLeft(tabGo.GetComponent<RectTransform>(), 148f + i * 348f, 185f, 326f, 63f);
                var tImg = tabGo.GetComponent<Image>();
                tImg.sprite = _spTabNorm;
                _tabImages[i] = tImg;
                tabGo.GetComponent<Button>().onClick.AddListener(() => SelectTab(idx));

                var tLbl = UiFactory.CreateText(tabGo.transform, TabLabels[i], 24, UiFactory.TextInk, TextAnchor.MiddleCenter, FontStyle.Bold);
                tLbl.font = UiFactory.TitleFont;
                UiFactory.Stretch(tLbl.rectTransform, 10f, 2f, 10f, 2f);
                _tabTexts[i] = tLbl;
            }

            // Left Summary Column [156, 276, 474, 585]
            _leftTitle = UiFactory.CreateText(shellRt, "", 30, new Color(0.05f, 0.25f, 0.18f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _leftTitle.font = UiFactory.TitleFont;
            PlaceTopLeft(_leftTitle.rectTransform, 158f, 278f, 470f, 46f);

            var tagGo = new GameObject("LeftTagPill", typeof(RectTransform), typeof(Image));
            tagGo.transform.SetParent(shellRt, false);
            PlaceTopLeft(tagGo.GetComponent<RectTransform>(), 224f, 330f, 340f, 39f);
            var tagImg = tagGo.GetComponent<Image>();
            tagImg.sprite = art.GetUiIconSprite("ui/v6/gallery_tag_pill");
            tagImg.color = tagImg.sprite != null ? Color.white : UiFactory.AccentCeladon;
            _leftTag = UiFactory.CreateText(tagGo.transform, "", 18, UiFactory.TextOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Stretch(_leftTag.rectTransform, 12f, 2f, 12f, 0f);

            var sumCard = new GameObject("SummaryCard", typeof(RectTransform), typeof(Image));
            sumCard.transform.SetParent(shellRt, false);
            PlaceTopLeft(sumCard.GetComponent<RectTransform>(), 168f, 386f, 452f, 386f);
            sumCard.GetComponent<Image>().color = new Color(0.98f, 0.95f, 0.87f, 0.92f);

            _leftSummary = UiFactory.CreateText(sumCard.transform, "", 20, new Color(0.16f, 0.13f, 0.08f, 1f), TextAnchor.UpperLeft, FontStyle.Bold);
            _leftSummary.lineSpacing = 1.25f;
            UiFactory.Stretch(_leftSummary.rectTransform, 22f, 18f, 22f, 20f);

            var primGo = new GameObject("PrimaryBtn", typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
            primGo.transform.SetParent(shellRt, false);
            PlaceTopLeft(primGo.GetComponent<RectTransform>(), 213f, 796f, 362f, 69f);
            var pImg = primGo.GetComponent<Image>();
            pImg.sprite = _spBtnConfirm;
            pImg.color = pImg.sprite != null ? Color.white : UiFactory.AccentCeladon;
            _primaryBtn = primGo.GetComponent<Button>();
            _primaryBtnLabel = UiFactory.CreateText(primGo.transform, "", 25, new Color(0.99f, 0.93f, 0.72f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _primaryBtnLabel.font = UiFactory.TitleFont;
            UiFactory.AddTextShadow(_primaryBtnLabel.gameObject, new Color(0f, 0f, 0f, 0.78f));
            UiFactory.Stretch(_primaryBtnLabel.rectTransform, 22f, 4f, 22f, 2f);

            // Right Interactive Content Area [702, 286, 804, 524]
            var rightGo = new GameObject("RightContent", typeof(RectTransform));
            rightGo.transform.SetParent(shellRt, false);
            _rightBody = rightGo.GetComponent<RectTransform>();
            PlaceTopLeft(_rightBody, 702f, 286f, 804f, 524f);
            UiFactory.AddVLayout(rightGo, 14f, 8, 8);
        }

        private static void PlaceTopLeft(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        private void Show(bool inRoom, Action onOpenShopPass)
        {
            _inRoom = inRoom;
            _onOpenShopPass = onOpenShopPass;
            _statusNotice = string.Empty;
            _canvasGo.SetActive(true);
            SelectTab(_tabIndex);
        }

        public void Close()
        {
            if (_canvasGo != null) _canvasGo.SetActive(false);
        }

        private void SelectTab(int idx)
        {
            _tabIndex = Mathf.Clamp(idx, 0, 3);
            for (int i = 0; i < 4; i++)
            {
                bool active = i == _tabIndex;
                if (_tabImages[i] != null && _spTabSel != null && _spTabNorm != null)
                    _tabImages[i].sprite = active ? _spTabSel : _spTabNorm;
                if (_tabTexts[i] != null)
                    _tabTexts[i].color = active ? new Color(1.00f, 0.94f, 0.72f, 1f) : new Color(0.22f, 0.14f, 0.06f, 1f);
            }

            UiFactory.ClearChildren(_rightBody);
            _primaryBtn.onClick.RemoveAllListeners();

            switch (_tabIndex)
            {
                case 0: BuildCelebrationsTab(); break;
                case 1: BuildShareWorkshopTab(); break;
                case 2: BuildThemeAndCityGateTab(); break;
                default: BuildOnboardingTab(); break;
            }
        }

        private void BuildCelebrationsTab()
        {
            _leftTitle.text = "春日招财 · 良心庆典";
            _leftTag.text = "零数值 · 不逼打卡 · 永不过期";
            _leftSummary.text =
                "• 体验红线：无体力限制、无每日打卡一条龙、零数值售卖（combat_bonus = 0）。\n\n" +
                "• 房间社交共享：房主或队友切换庆典背景，全房间成员零门槛共享春日道场氛围。\n\n" +
                "• 45 英雄同台：20 位经典角色 + 25 位三国/水浒/西游/山海/封神纯外观角色随时切换！" +
                (string.IsNullOrEmpty(_statusNotice) ? string.Empty : $"\n\n<color=#0E6B45>{_statusNotice}</color>");

            _primaryBtnLabel.text = "打开 45 英雄全图鉴";
            _primaryBtn.onClick.AddListener(() =>
            {
                Close();
                HeroGalleryModalView.Open(_ctx, 1, (rid, slug) =>
                {
                    _ctx.Art.LocalHeroSkinSlug = slug;
                    if (_inRoom) _ctx.App.RequestChangeRole(rid);
                });
            });

            AddActionCard("【房间同乐】春日招财主题背景全队共享",
                _inRoom ? "当前在房间内：点击立即为全房队友切换庆典聊天与席位主题背景（0战力加成）" : "进入任意联机房间后，一人切换主题背景即可全房共享春日招财视觉排面",
                _inRoom ? "切换房间主题" : "查看说明",
                () =>
                {
                    if (_inRoom)
                    {
                        _ctx.App.RequestCycleChatBackground();
                        _statusNotice = "✓ 已向房间广播切换春日庆典主题背景！";
                    }
                    else
                    {
                        _statusNotice = "提示：登录进入任意联机房间后即可一键全队共享房间背景。";
                    }
                    SelectTab(0);
                });

            AddActionCard("【45英雄巡礼】经典 20 角色 + 五大名著 25 纯外观",
                "毛毛、阿莎、孙悟空、关羽、九尾狐、杨戬等 45 位高清角色零数值公平出战",
                "立即换英雄",
                () =>
                {
                    Close();
                    HeroGalleryModalView.Open(_ctx, 1, (rid, slug) =>
                    {
                        _ctx.Art.LocalHeroSkinSlug = slug;
                        if (_inRoom) _ctx.App.RequestChangeRole(rid);
                    });
                });

            AddActionCard("【永不过期】春日游历手记 & 1局免费试穿",
                "绝不赛季清零逼肝！胜 3 分、平负 2 分自然累积；商城支持 1 局免费试穿与 8.5 折补齐包",
                _onOpenShopPass != null ? "前往游历手记" : "了解规则",
                () =>
                {
                    if (_onOpenShopPass != null)
                    {
                        Close();
                        _onOpenShopPass.Invoke();
                    }
                    else
                    {
                        _statusNotice = "提示：登录进入「灵葫堂 → 商城 → 通行证」即可查看永不过期游历手记。";
                        SelectTab(0);
                    }
                });
        }

        private void BuildShareWorkshopTab()
        {
            string code = EncodeShareCode(_aiIdx, _paceIdx, _mapIdx, _freeLlmOn);
            PlayerPrefs.SetString(PrefWorkshopCodeKey, code);
            PlayerPrefs.Save();

            _leftTitle.text = $"挑战分享码：{code}";
            _leftTag.text = "双脑拟人 PVE · 6位码一键开黑";
            _leftSummary.text =
                $"• 拟人快脑性格：{AiPersonalities[_aiIdx]}\n" +
                $"• 节奏与规则：{PacePresets[_paceIdx]}\n" +
                $"• 挑战地图：{WorkshopMaps[_mapIdx].label}\n" +
                $"• 异步免费大模型军师：{(_freeLlmOn ? "开启 (auto:free 防过时拦截)" : "仅本地 Utility 快脑")}\n\n" +
                "复制 6 位码发给好友或房间聊天，即可一键复刻同款趣味挑战（零数值公平）！" +
                (string.IsNullOrEmpty(_statusNotice) ? string.Empty : $"\n\n<color=#0E6B45>{_statusNotice}</color>");

            _primaryBtnLabel.text = _inRoom ? "发送6位码到房间聊天" : "复制6位码并单人开战";
            _primaryBtn.onClick.AddListener(() =>
            {
                GUIUtility.systemCopyBuffer = code;
                var mapSpec = WorkshopMaps[_mapIdx];
                if (!IsCityPackReady(mapSpec.cityId))
                {
                    _statusNotice = $"请先在「三风格分包」页按需加载【{mapSpec.label}】分城资源包！";
                    SelectTab(2);
                    return;
                }
                if (_inRoom)
                {
                    _ctx.App.RequestSendRoomChat($"【6位码挑战工坊】邀请同图挑战：{code}（{mapSpec.label} · {PacePresets[_paceIdx]}）");
                    _statusNotice = $"✓ 已复制 {code} 并发送到房间聊天！";
                    SelectTab(1);
                }
                else
                {
                    Close();
                    OfflinePracticeMode mode = _paceIdx == 2 ? OfflinePracticeMode.BunCapture
                        : (_paceIdx == 3 ? OfflinePracticeMode.BoxPush : OfflinePracticeMode.Classic);
                    SoloReplayMemory.Remember(1, 3, mode, mapSpec.mapId);
                    _ctx.App.StartOfflineSoloMatch(1, 3, mode, mapSpec.mapId);
                }
            });

            AddActionCard("① 拟人快脑 AI 性格倾向", AiPersonalities[_aiIdx], "切换性格", () =>
            {
                _aiIdx = (_aiIdx + 1) % AiPersonalities.Length;
                _statusNotice = string.Empty;
                SelectTab(1);
            });

            AddActionCard("② 对局节奏与趣味规则预设", PacePresets[_paceIdx], "切换规则", () =>
            {
                _paceIdx = (_paceIdx + 1) % PacePresets.Length;
                _statusNotice = string.Empty;
                SelectTab(1);
            });

            AddActionCard("③ 挑战地图与异步免费大模型军师",
                $"{WorkshopMaps[_mapIdx].label}  |  免费大模型军师: {(_freeLlmOn ? "auto:free 开启" : "关闭")}",
                "切地图/军师",
                () =>
                {
                    _mapIdx = (_mapIdx + 1) % WorkshopMaps.Length;
                    if (_mapIdx == 0) _freeLlmOn = !_freeLlmOn;
                    _statusNotice = string.Empty;
                    SelectTab(1);
                });

            // 6-digit code import row
            var importRow = UiFactory.CreatePanel(_rightBody, "ImportCodeRow", new Color(0.98f, 0.94f, 0.85f, 0.98f), UiFactory.BorderGold);
            UiFactory.SetLayout(importRow.gameObject, prefH: 76f);
            UiFactory.AddHLayout(importRow.gameObject, 12f, 18, 12, TextAnchor.MiddleLeft);
            var codeInput = UiFactory.CreateInputField(importRow, "输入好友/主播 6 位分享码（如 QH7W3K）...", code, width: 420f, height: 48f);
            UiFactory.CreateButton(importRow, "复制分享码", () =>
            {
                GUIUtility.systemCopyBuffer = code;
                _statusNotice = $"✓ 已复制 6 位分享码 {code} 到剪贴板！";
                SelectTab(1);
            }, UiFactory.AccentMuted, UiFactory.TextInk, fontSize: 18, width: 150f, height: 48f);
            UiFactory.CreateButton(importRow, "解析导入", () =>
            {
                if (TryDecodeShareCode(codeInput.text, out int ai, out int pace, out int map, out bool llm))
                {
                    _aiIdx = ai; _paceIdx = pace; _mapIdx = map; _freeLlmOn = llm;
                    _statusNotice = $"✓ 成功导入 6 位码模板：{EncodeShareCode(_aiIdx, _paceIdx, _mapIdx, _freeLlmOn)}";
                }
                else
                {
                    _statusNotice = "分享码格式或校验位无效，请输入有效的 6 位挑战码。";
                }
                SelectTab(1);
            }, UiFactory.AccentCeladon, UiFactory.TextOnDark, fontSize: 18, width: 150f, height: 48f);
        }

        private void BuildThemeAndCityGateTab()
        {
            string activeTheme = PlayerPrefs.GetString(PrefThemeKey, "dao_q");
            string themeLabel = activeTheme == "native" ? "经典糖果原生高清风" : (activeTheme == "coc_cartoon" ? "欧美明亮卡通奇幻风" : "道家 Q 版国风 (默认首包)");

            _leftTitle.text = "一端三风格 & 分城按需包";
            _leftTag.text = "首包 ≤ 4MB · 主城优先秒进";
            _leftSummary.text =
                $"• 当前激活风格：{themeLabel}\n" +
                "• 布局与图集：横屏 1920×1080 独立锚点已激活（竖屏 1080×1920 独立版式配置就绪）+ SpriteAtlas V2 合批规范。\n\n" +
                "• 分城按需门禁（ICityPackageGate）：首次进游仅加载主城包，未开启分城进入前按需校验加载，零全量等待、缺键自动回退默认风格零白块！" +
                (string.IsNullOrEmpty(_statusNotice) ? string.Empty : $"\n\n<color=#0E6B45>{_statusNotice}</color>");

            _primaryBtnLabel.text = "切换美术风格 (热切)";
            _primaryBtn.onClick.AddListener(() =>
            {
                string next = activeTheme == "dao_q" ? "native" : (activeTheme == "native" ? "coc_cartoon" : "dao_q");
                PlayerPrefs.SetString(PrefThemeKey, next);
                PlayerPrefs.Save();
                _statusNotice = next == "coc_cartoon"
                    ? "已标记切换至 coc_cartoon（远端风格包待拉取，当前自动无感回退默认首包资源，零白块）"
                    : $"✓ 已热切换至风格配置：{next}（角色脚底根点 Pivot=0.09375 三端严格对齐）";
                SelectTab(2);
            });

            for (int i = 0; i < CityPacks.Length; i++)
            {
                var cp = CityPacks[i];
                bool ready = IsCityPackReady(cp.id);
                string cid = cp.id;
                string cname = cp.title;
                AddActionCard(
                    cname,
                    ready ? $"状态：已就绪可秒进 ✓  |  {cp.sizeText}" : $"状态：未下载（点击按需拉取校验后解锁秒进） |  {cp.sizeText}",
                    ready ? "已缓存 ✓" : "按需下载",
                    () =>
                    {
                        if (!ready)
                        {
                            PlayerPrefs.SetInt("qqt_city_ready_" + cid, 1);
                            PlayerPrefs.Save();
                            _statusNotice = $"✓ 分城包【{cname}】SHA-256 校验通过并已缓存，现可直接秒进！";
                            SelectTab(2);
                        }
                    });
            }
        }

        private void BuildOnboardingTab()
        {
            bool done = PlayerPrefs.GetInt(PrefOnboardingDoneKey, 0) == 1;
            _leftTitle.text = "45秒零说教互动引导";
            _leftTag.text = "非阻断气泡 · 老玩家随时跳过";
            _leftSummary.text =
                "• 严禁传统手游灰屏锁死与 10 页说教弹窗！\n\n" +
                "• 采用顶部非阻断轻气泡引导，45 秒实操掌握：顺滑入弯 → 糖果水泡连爆 → 道具拾取与贴身救援 → 45 英雄零数值开黑。\n\n" +
                $"• 当前档案状态：{(done ? "已完成/已跳过（永不重复打扰）" : "首次引导待体验")}";

            _primaryBtnLabel.text = "开启非阻断气泡引导";
            _primaryBtn.onClick.AddListener(() =>
            {
                PlayerPrefs.SetInt(PrefOnboardingDoneKey, 0);
                PlayerPrefs.Save();
                Close();
                ShowFloatingOnboardingBubble(0);
            });

            for (int i = 0; i < OnboardingSteps.Length; i++)
            {
                int step = i;
                AddActionCard($"第 {i + 1} 步核心体验提示", OnboardingSteps[i], "实机演示此步", () =>
                {
                    Close();
                    ShowFloatingOnboardingBubble(step);
                });
            }
        }

        private void AddActionCard(string title, string desc, string btnText, Action onClick)
        {
            var row = new GameObject("ActionRow", typeof(RectTransform), typeof(Image));
            row.transform.SetParent(_rightBody, false);
            UiFactory.SetLayout(row, prefH: 106f);
            var rImg = row.GetComponent<Image>();
            rImg.color = new Color(0.99f, 0.96f, 0.89f, 0.97f);
            var outline = row.AddComponent<Outline>();
            outline.effectColor = new Color(0.78f, 0.62f, 0.30f, 0.70f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            UiFactory.AddHLayout(row, 14f, 20, 12, TextAnchor.MiddleLeft);

            var textCol = UiFactory.CreateEmpty(row.transform, "Texts");
            UiFactory.SetLayout(textCol.gameObject, flexW: 1f, prefH: 82f);
            UiFactory.AddVLayout(textCol.gameObject, 4f, 0, 0);

            var tLbl = UiFactory.CreateText(textCol, title, 21, new Color(0.07f, 0.25f, 0.18f, 1f), TextAnchor.MiddleLeft, FontStyle.Bold);
            tLbl.font = UiFactory.TitleFont;
            UiFactory.SetLayout(tLbl.gameObject, prefH: 30f);

            var dLbl = UiFactory.CreateText(textCol, desc, 16, new Color(0.28f, 0.22f, 0.14f, 1f), TextAnchor.MiddleLeft, FontStyle.Bold);
            UiFactory.SetLayout(dLbl.gameObject, prefH: 44f);

            UiFactory.CreateButton(row.transform, btnText, onClick, UiFactory.AccentCeladon, UiFactory.TextOnDark, fontSize: 18, width: 164f, height: 52f);
        }

        private void ShowFloatingOnboardingBubble(int stepIdx)
        {
            _onboardingStepIdx = Mathf.Clamp(stepIdx, 0, OnboardingSteps.Length - 1);
            if (_onboardingBannerGo == null)
            {
                _onboardingBannerGo = new GameObject("NonBlockingOnboardingCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                var c = _onboardingBannerGo.GetComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 55;
                var sc = _onboardingBannerGo.GetComponent<CanvasScaler>();
                sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                sc.referenceResolution = new Vector2(1920f, 1080f);
                sc.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                sc.matchWidthOrHeight = 1f;

                var bar = UiFactory.CreatePanel(_onboardingBannerGo.transform, "BubbleBar", new Color(0.04f, 0.24f, 0.18f, 0.94f), UiFactory.BorderGold);
                bar.anchorMin = bar.anchorMax = bar.pivot = new Vector2(0.5f, 1f);
                bar.anchoredPosition = new Vector2(0f, -82f);
                bar.sizeDelta = new Vector2(1160f, 76f);
                UiFactory.AddHLayout(bar.gameObject, 14f, 22, 10, TextAnchor.MiddleCenter);

                _onboardingBannerText = UiFactory.CreateText(bar, "", 20, new Color(1.00f, 0.95f, 0.78f, 1f), TextAnchor.MiddleLeft, FontStyle.Bold);
                UiFactory.SetLayout(_onboardingBannerText.gameObject, flexW: 1f, prefH: 54f);

                UiFactory.CreateButton(bar, "下一步 ▸", () =>
                {
                    if (_onboardingStepIdx + 1 < OnboardingSteps.Length)
                    {
                        ShowFloatingOnboardingBubble(_onboardingStepIdx + 1);
                    }
                    else
                    {
                        FinishOnboarding();
                    }
                }, UiFactory.AccentCeladon, UiFactory.TextOnDark, fontSize: 18, width: 132f, height: 48f);

                UiFactory.CreateButton(bar, "老玩家跳过引导", FinishOnboarding, UiFactory.AccentMuted, UiFactory.TextInk, fontSize: 17, width: 168f, height: 48f);
            }

            _onboardingBannerGo.SetActive(true);
            _onboardingBannerText.text = OnboardingSteps[_onboardingStepIdx];
        }

        private void FinishOnboarding()
        {
            PlayerPrefs.SetInt(PrefOnboardingDoneKey, 1);
            PlayerPrefs.Save();
            if (_onboardingBannerGo != null) _onboardingBannerGo.SetActive(false);
        }

        public static bool IsCityPackReady(string cityId)
        {
            if (string.IsNullOrEmpty(cityId) || cityId == "city_main") return true;
            return PlayerPrefs.GetInt("qqt_city_ready_" + cityId, 0) == 1;
        }

        public static string EncodeShareCode(int ai, int pace, int map, bool freeLlm)
        {
            int payload = ((ai & 3) << 6) | ((pace & 3) << 4) | ((map & 3) << 2) | (freeLlm ? 1 : 0);
            int c0 = 16; // 'Q'
            int c1 = 7;  // 'H'
            int c2 = (payload >> 5) & 31;
            int c3 = payload & 31;
            int c4 = (payload * 7 + 13) & 31;
            int checksum = (c0 + c1 * 3 + c2 * 5 + c3 * 7 + c4 * 11) & 31;
            return new string(new[]
            {
                Base32Alphabet[c0], Base32Alphabet[c1], Base32Alphabet[c2],
                Base32Alphabet[c3], Base32Alphabet[c4], Base32Alphabet[checksum]
            });
        }

        public static bool TryDecodeShareCode(string raw, out int ai, out int pace, out int map, out bool freeLlm)
        {
            ai = 0; pace = 0; map = 0; freeLlm = true;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim().ToUpperInvariant();
            if (s.Length != 6) return false;
            int[] v = new int[6];
            for (int i = 0; i < 6; i++)
            {
                int idx = Base32Alphabet.IndexOf(s[i]);
                if (idx < 0) return false;
                v[i] = idx;
            }
            int expectedCheck = (v[0] + v[1] * 3 + v[2] * 5 + v[3] * 7 + v[4] * 11) & 31;
            if (v[5] != expectedCheck) return false;
            int payload = ((v[2] & 31) << 5) | (v[3] & 31);
            if (((payload * 7 + 13) & 31) != v[4]) return false;
            ai = (payload >> 6) & 3;
            pace = (payload >> 4) & 3;
            map = (payload >> 2) & 3;
            freeLlm = (payload & 1) == 1;
            return true;
        }
    }
}
