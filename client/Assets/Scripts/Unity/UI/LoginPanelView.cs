using System;
using System.Collections.Generic;
using System.Linq;
using Qqtang.Core.Battle;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>The title screen: the account at the top left (the top right stays free for the button of a mini-game platform), four heroes to start with, and the two ways to play.</summary>
    public sealed class LoginPanelView
    {
        // A mode with a kind of map of its own brings its first map along; the others are played on any map.
        private static readonly (string name, string note, string cover, OfflinePracticeMode mode, int rivals, string maps, ushort map)[] SoloModes =
        {
            ("单挑", "一对一过招", "match", OfflinePracticeMode.Classic, 1, null, 0),
            ("混战", "一个对三个", "town", OfflinePracticeMode.Classic, 3, null, 0),
            ("讨伐妖王", "单人打败妖王", "pve", OfflinePracticeMode.BossRaid, 0, null, 0),
            ("抢包山", "把包子搬回自己家", "bun", OfflinePracticeMode.BunCapture, 1, "bun", 801),
            ("雕塑攻防", "护住自己的雕塑", "sculpture", OfflinePracticeMode.SculptureDefense, 1, "sculpture", 1201),
            ("踢泡大战", "糖泡可以踢着走", "bomb", OfflinePracticeMode.KickBomb, 1, "bomb", 701),
            ("机械世界", "当心传送带和机关", "machine", OfflinePracticeMode.MachineDodge, 1, "machine", 1301),
            ("推箱大战", "箱子都能推着走", "box", OfflinePracticeMode.BoxPush, 1, "box", 1402)
        };

        private sealed class HeroCard
        {
            public byte Role;
            public string Skin; // the slug of a mythology look, empty for the role itself
            public Image Card, Picture;
            public Text Name, Note;
            public GameObject Check;
        }

        private readonly UiContext _ctx;
        public readonly RectTransform Root;
        private readonly HeroCard[] _heroes = new HeroCard[4];
        private byte _role = 1;

        private readonly Text _accountText, _statusText;
        private readonly Button _loginButton;
        private readonly RectTransform _accountModal, _testAccounts;
        private readonly InputField _hostInput, _portInput, _uinInput, _pwdInput;

        private readonly RectTransform _soloModal;
        private readonly MapPickerDialog _mapPicker;
        private readonly List<(Image card, GameObject check)> _modeCards = new List<(Image, GameObject)>();
        private readonly CoverPicture _mapPicture;
        private readonly Text _mapName, _mapFamily;
        private int _mode = 1;
        private ushort _anyMap = 201;
        private readonly ushort[] _modeMaps = Array.ConvertAll(SoloModes, m => m.map);

        public LoginPanelView(Transform parent, UiContext ctx)
        {
            _ctx = ctx;
            Root = UiFactory.CreatePanel(parent, "LoginPanel", UiFactory.BgInkDeep);
            UiFactory.Stretch(Root);
            UiFactory.AttachBackdropImage(Root, _ctx.Art.GetLoginBgSprite());
            var safe = UiFactory.CreateEmpty(Root, "SafeWrap");
            UiFactory.Stretch(safe);
            safe.gameObject.AddComponent<SafeAreaFitter>();

            var logo = UiFactory.CreatePicture(safe, "Logo", _ctx.Art.GetLogoSprite());
            logo.rectTransform.anchorMin = new Vector2(0.28f, 1f);
            logo.rectTransform.anchorMax = new Vector2(0.72f, 1f);
            logo.rectTransform.offsetMin = new Vector2(0f, -248f);
            logo.rectTransform.offsetMax = new Vector2(0f, -8f);
            var motto = UiFactory.CreateSkinned(safe, "Motto", "plaque", UiFactory.AccentCeladon);
            UiFactory.Place(motto, 0.5f, 1f, 0f, -252f, 440f, 48f);
            UiFactory.Stretch(UiFactory.CreateTitle(motto, "经典泡泡对战 · 公平竞技", 23).rectTransform, 40f, 4f, 40f, 4f);

            var account = UiFactory.CreateButton(safe, string.Empty, () => _accountModal.gameObject.SetActive(true), UiFactory.AccentCeladon, fontSize: 18, height: 46f);
            UiFactory.Place(account, 0f, 1f, 16f, -14f, 300f, 46f);
            _accountText = account.GetComponentInChildren<Text>();
            _accountText.alignment = TextAnchor.MiddleLeft;
            UiFactory.Stretch(_accountText.rectTransform, 24f, 1f, 50f, 1f);
            UiFactory.Place(UiFactory.CreatePicture(account.transform, "Gear", UiFactory.Icon("gear")), 1f, 0.5f, -20f, 0f, 28f, 28f);

            var status = UiFactory.CreateSkinned(safe, "Status", "capsule_dark", UiFactory.BgHudDark);
            UiFactory.Place(status, 0.5f, 0f, 0f, 334f, 560f, 38f);
            _statusText = UiFactory.CreateLabel(status, string.Empty, 18, UiFactory.GoldOnDark, TextAnchor.MiddleCenter);
            UiFactory.Stretch(_statusText.rectTransform, 24f, 2f, 24f, 2f);

            // The dock with the heroes and the two ways to play
            var wrap = UiFactory.CreateEmpty(safe, "DockWrap");
            wrap.anchorMin = Vector2.zero;
            wrap.anchorMax = new Vector2(1f, 0f);
            wrap.pivot = new Vector2(0.5f, 0f);
            wrap.sizeDelta = new Vector2(0f, 330f);
            var dock = UiFactory.CreateSkinned(wrap, "Dock", "window", UiFactory.BgSlateCard, blocksClicks: true);
            UiFactory.Stretch(dock, 0f, 6f, 0f, 0f);
            var fit = wrap.gameObject.AddComponent<PageFit>();
            fit.Page = dock;
            fit.MaxWidth = 900f;
            fit.Fit();
            var body = UiFactory.CreateEmpty(dock, "Body");
            UiFactory.Stretch(body, 34f, 24f, 34f, 20f);
            UiFactory.AddVLayout(body.gameObject, 7f, 0, 0);

            var head = UiFactory.CreateRow(body, "Head", 42f, 10f);
            head.GetComponent<HorizontalLayoutGroup>().padding = new RectOffset(22, 20, 0, 0); // beside the carved corners
            UiFactory.SetLayout(UiFactory.CreateLabel(head, "出战英雄", 25, UiFactory.AccentCeladon).gameObject, prefH: 40f, flexW: 1f);
            UiFactory.CreateButton(head, "庆典活动", () => ActivityWorkshopModalView.Open(_ctx, inRoom: false, OpenHeroGallery), UiFactory.AccentGold, fontSize: 18, width: 150f, height: 42f);
            UiFactory.CreateButton(head, $"全部 {StaticCatalogs.Roles.Count(r => !r.RandomOnly) + StaticCatalogs.MythHeroes.Length} 位英雄", OpenHeroGallery, fontSize: 18, width: 190f, height: 42f);

            var cards = UiFactory.CreateRow(body, "Heroes", 164f, 10f);
            cards.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = true;
            for (int i = 0; i < _heroes.Length; i++) _heroes[i] = BuildHero(cards, i);
            SetHero(0, 1, string.Empty);
            SetHero(1, 2, string.Empty);
            SetHero(2, 0, "wukong");
            SetHero(3, 0, "guanyu");

            var play = UiFactory.CreateRow(body, "Play", 64f, 14f);
            _loginButton = UiFactory.CreateCta(play, "联机对战", TriggerLogin, 28);
            UiFactory.SetLayout(_loginButton.gameObject, prefH: 64f, flexW: 1f);
            UiFactory.SetLayout(UiFactory.CreateCta(play, "单人演武", OpenSoloModal, 28, "cta_jade").gameObject, prefH: 64f, flexW: 1f);

            // The account
            _accountModal = UiFactory.CreateModal(Root, "Account", "登录账号", 560f, 394f, out body);
            UiFactory.AddVLayout(body.gameObject, 9f, 4, 0);
            _uinInput = AddField(body, "账号", "数字账号", "1000001");
            _uinInput.contentType = InputField.ContentType.IntegerNumber;
            _pwdInput = AddField(body, "密码", "密码", "123456", password: true);
            _hostInput = AddField(body, "服务器", "服务器地址", "127.0.0.1");
            _portInput = UiFactory.CreateInputField(_hostInput.transform.parent, "端口", "18000", width: 96f, height: 46f);
            _portInput.contentType = InputField.ContentType.IntegerNumber;
            _testAccounts = UiFactory.CreateRow(body, "TestAccounts", 42f, 10f, TextAnchor.MiddleCenter);
            UiFactory.CreateButton(_testAccounts, "测试一号", () => UseTestAccount("1000001", 0), UiFactory.AccentMuted, fontSize: 17, width: 150f, height: 42f);
            UiFactory.CreateButton(_testAccounts, "测试二号", () => UseTestAccount("1000002", 1), UiFactory.AccentMuted, fontSize: 17, width: 150f, height: 42f);
            _hostInput.onValueChanged.AddListener(_ => ShowAccount());
            _uinInput.onValueChanged.AddListener(_ => ShowAccount());
            var row = UiFactory.CreateRow(body, "Login", 64f, 0f, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(UiFactory.CreateCta(row, "登录", () =>
            {
                _accountModal.gameObject.SetActive(false);
                TriggerLogin();
            }, 27).gameObject, prefW: 280f, prefH: 64f);

            // The solo practice
            _soloModal = UiFactory.CreateModal(Root, "Solo", "单人演武", 1120f, 590f, out body, big: true);
            UiFactory.Stretch(body, 34f, 30f, 34f, 64f);
            UiFactory.AddHLayout(body.gameObject, 12f, 0, 0).childForceExpandHeight = true;
            var grid = UiFactory.CreateCardGrid(body, "Modes", out RectTransform modes, 166f, 222f, 10f);
            UiFactory.SetLayout(grid.gameObject, flexW: 1f, flexH: 1f);
            for (int i = 0; i < SoloModes.Length; i++) _modeCards.Add(BuildMode(modes, i));
            var side = UiFactory.CreateSkinned(body, "Map", "card", UiFactory.BgSlateLight);
            UiFactory.SetLayout(side.gameObject, prefW: 306f, minW: 244f);
            UiFactory.AddVLayout(side.gameObject, 8f, 16, 16, TextAnchor.UpperCenter);
            _mapPicture = UiFactory.CreateFramedPicture(side, "Picture", null);
            UiFactory.SetLayout(_mapPicture.transform.parent.gameObject, prefH: 234f);
            _mapName = UiFactory.CreateLabel(side, string.Empty, 26, UiFactory.AccentCeladon, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_mapName.gameObject, prefH: 36f);
            _mapFamily = UiFactory.CreateTag(UiFactory.CreateRow(side, "Kind", 30f, 0f, TextAnchor.MiddleCenter), string.Empty, UiFactory.TagGreen, 17, 130f, 30f);
            UiFactory.SetLayout(UiFactory.CreateEmpty(side, "Space").gameObject, flexH: 1f);
            UiFactory.CreateButton(side, "换一张地图", PickSoloMap, UiFactory.AccentMuted, fontSize: 20, height: 46f);
            UiFactory.SetLayout(UiFactory.CreateCta(side, "开始演武", StartSolo, 27).gameObject, prefH: 64f);
            _mapPicker = new MapPickerDialog(Root, ctx);

            SetStatus(string.Empty);
            PickHero(1, _ctx.Art.LocalHeroSkinSlug);
            ShowAccount();
            ShowMode(_mode);
#if UNITY_EDITOR || UNITY_STANDALONE
            // Dev-only 1:1 screenshot check of the hero gallery: -open-gallery
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-open-gallery") >= 0)
                DelayedAction.After(2f, OpenHeroGallery);
#endif
        }

        // ---------------------------------------------------------------- heroes

        private HeroCard BuildHero(Transform row, int index)
        {
            var card = UiFactory.CreateSkinned(row, $"Hero_{index}", "card", UiFactory.BgSlateLight, blocksClicks: true);
            UiFactory.SetLayout(card.gameObject, prefW: 0f, flexW: 1f);
            UiFactory.MakeClickable(card, () => ChooseHero(_heroes[index].Role, _heroes[index].Skin));
            var hero = new HeroCard { Card = card.GetComponent<Image>(), Picture = UiFactory.CreateBust(card, null) };
            UiFactory.Stretch((RectTransform)hero.Picture.transform.parent, 9f, 50f, 9f, 9f);
            UiFactory.CreateNamePlate(card, 54f);
            hero.Name = UiFactory.CreateLabel(card, string.Empty, 21, align: TextAnchor.MiddleCenter);
            UiFactory.FootLine(hero.Name, 29f, 25f);
            hero.Note = UiFactory.CreateLabel(card, string.Empty, 15, UiFactory.TextSubtle, TextAnchor.MiddleCenter, FontStyle.Normal);
            UiFactory.FootLine(hero.Note, 10f, 20f);
            var check = UiFactory.CreatePicture(card, "Check", UiFactory.Skin("disc_check"));
            UiFactory.Place(check, 1f, 1f, 4f, 4f, 36f, 36f);
            hero.Check = check.gameObject;
            return hero;
        }

        private void SetHero(int index, byte role, string skin)
        {
            var hero = _heroes[index];
            var myth = StaticCatalogs.GetMythHero(skin);
            hero.Role = myth?.BaseRoleId ?? role;
            hero.Skin = myth?.Slug ?? string.Empty;
            var info = StaticCatalogs.GetRole(hero.Role);
            hero.Name.text = myth?.Name ?? info.DaoistName;
            hero.Note.text = myth != null ? $"{myth.Series} · 纯外观" : $"速度{info.BaseSpeed} 糖泡{info.BaseBombs} 威力{info.BasePower}";
            UiFactory.SetPicture(hero.Picture, (myth == null ? null : _ctx.Art.GetMythPortraitSprite(myth.Slug, Color.white)) ?? _ctx.Art.GetRolePortraitSprite(hero.Role, Color.white));
        }

        /// <summary>Picks a hero. One that is not in the dock yet takes the first place there.</summary>
        private void PickHero(byte role, string skin)
        {
            skin = StaticCatalogs.GetMythHero(skin)?.Slug ?? string.Empty;
            int at = Array.FindIndex(_heroes, h => h.Skin == skin && (skin.Length > 0 || h.Role == role));
            if (at < 0) SetHero(at = 0, role, skin);
            _role = _heroes[at].Role;
            _ctx.Art.LocalHeroSkinSlug = skin;
            for (int i = 0; i < _heroes.Length; i++)
            {
                UiFactory.SetCard(_heroes[i].Card, i == at);
                _heroes[i].Check.SetActive(i == at);
            }
        }

        private void ChooseHero(byte role, string skin)
        {
            PickHero(role, skin);
            _ctx.App.ChooseHero(_role);
        }

        public void OpenHeroGallery() => HeroGalleryModalView.Open(_ctx, _role, ChooseHero);

        // ---------------------------------------------------------------- account

        private static InputField AddField(Transform body, string label, string hint, string initial, bool password = false)
        {
            var row = UiFactory.CreateRow(body, label, 46f, 10f);
            UiFactory.SetLayout(UiFactory.CreateLabel(row, label, 20).gameObject, prefW: 66f, prefH: 40f);
            var input = UiFactory.CreateInputField(row, hint, initial, height: 46f, password: password);
            return input;
        }

        private bool IsLocalServer() => _hostInput.text.Trim() is "" or "127.0.0.1" or "localhost";

        private void ShowAccount()
        {
            _testAccounts.gameObject.SetActive(IsLocalServer()); // these two exist on a test server only
            _accountText.text = $"道友 {_uinInput.text.Trim()} · {(IsLocalServer() ? "本机" : _hostInput.text.Trim())}";
        }

        private void UseTestAccount(string uin, int hero)
        {
            _uinInput.text = uin;
            _pwdInput.text = "123456";
            PickHero(_heroes[hero].Role, _heroes[hero].Skin);
        }

        public void ApplySavedDefaults(string host, int port, uint uin, byte roleId)
        {
            if (!string.IsNullOrEmpty(host)) _hostInput.text = host;
            if (port > 0) _portInput.text = port.ToString();
            if (uin > 0) _uinInput.text = uin.ToString();
            if (roleId >= 1) PickHero(roleId, _ctx.Art.LocalHeroSkinSlug);
            ShowAccount();
        }

        private void TriggerLogin()
        {
            if (!int.TryParse(_portInput.text.Trim(), out int port)) port = 18000;
            if (!uint.TryParse(_uinInput.text.Trim(), out uint uin) || uin == 0)
            {
                _accountModal.gameObject.SetActive(true);
                SetStatus("请先填好数字账号");
                return;
            }
            _ctx.App.RequestLogin(_hostInput.text.Trim(), port, uin, _pwdInput.text, _role);
        }

        public void SetStatus(string msg, bool busy = false)
        {
            _statusText.text = msg ?? string.Empty;
            _statusText.transform.parent.gameObject.SetActive(!string.IsNullOrEmpty(msg));
            _loginButton.interactable = !busy;
        }

        public void SetVisible(bool visible) => Root.gameObject.SetActive(visible);

        // ---------------------------------------------------------------- solo practice

        private (Image, GameObject) BuildMode(Transform grid, int index)
        {
            var mode = SoloModes[index];
            var card = UiFactory.CreateSkinned(grid, $"Mode_{index}", "card", UiFactory.BgSlateLight, blocksClicks: true);
            UiFactory.MakeClickable(card, () => ShowMode(index));
            var cover = UiFactory.CreateFramedPicture(card, "Cover", _ctx.Art.GetMapFamilySprite(mode.cover), trim: 0.03f);
            UiFactory.Stretch((RectTransform)cover.transform.parent, 10f, 62f, 10f, 10f);
            UiFactory.FootLine(UiFactory.CreateLabel(card, mode.name, 22, align: TextAnchor.MiddleCenter), 32f, 28f);
            UiFactory.FootLine(UiFactory.CreateLabel(card, mode.note, 15, UiFactory.TextSubtle, TextAnchor.MiddleCenter, FontStyle.Normal), 11f, 21f);
            var check = UiFactory.CreatePicture(card, "Check", UiFactory.Skin("disc_check"));
            UiFactory.Place(check, 1f, 1f, 4f, 4f, 36f, 36f);
            return (card.GetComponent<Image>(), check.gameObject);
        }

        private void OpenSoloModal() => _soloModal.gameObject.SetActive(true);

        private ushort SoloMap => SoloModes[_mode].maps == null ? _anyMap : _modeMaps[_mode];

        private void ShowMode(int index)
        {
            _mode = index;
            for (int i = 0; i < _modeCards.Count; i++)
            {
                UiFactory.SetCard(_modeCards[i].card, i == index);
                _modeCards[i].check.SetActive(i == index);
            }
            _ctx.Catalogs.MapsById.TryGetValue(SoloMap, out var map);
            _mapPicture.Show(_ctx.Art.GetMapThumbSprite(SoloMap, big: true));
            _mapName.text = UiFactory.MapName(_ctx.Catalogs, SoloMap);
            _mapFamily.text = StaticCatalogs.GetFamilyLabel(map?.Family);
        }

        private void PickSoloMap() => _mapPicker.OpenSolo(SoloModes[_mode].maps, SoloMap, id =>
        {
            if (SoloModes[_mode].maps == null) _anyMap = id;
            else _modeMaps[_mode] = id;
            ShowMode(_mode);
        });

        private void StartSolo()
        {
            var mode = SoloModes[_mode];
            _soloModal.gameObject.SetActive(false);
            SoloReplayMemory.Remember(_role, mode.rivals, mode.mode, SoloMap);
            _ctx.App.StartOfflineSoloMatch(_role, mode.rivals, mode.mode, SoloMap);
        }
    }

    /// <summary>The last offline practice started from a menu, so the result screen can offer "one more round" with the same setup.</summary>
    public static class SoloReplayMemory
    {
        private static bool _has;
        private static byte _role = 1;
        private static int _bots = 3;
        private static OfflinePracticeMode _mode = OfflinePracticeMode.Classic;
        private static ushort _map = 201;

        public static void Remember(byte role, int bots, OfflinePracticeMode mode, ushort map)
        {
            _has = true; _role = role; _bots = bots; _mode = mode; _map = map;
        }

        public static void Replay(UiContext ctx)
        {
            if (_has) ctx.App.StartOfflineSoloMatch(_role, _bots, _mode, _map);
        }
    }
}
