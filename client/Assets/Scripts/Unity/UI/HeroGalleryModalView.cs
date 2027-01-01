using System;
using System.Collections;
using System.Collections.Generic;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>All heroes: the one being looked at large on the left, everybody else as cards on the right.</summary>
    public sealed class HeroGalleryModalView
    {
        private const string Classic = "经典";

        private static readonly Dictionary<string, string> Epithets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["guanyu"] = "武圣", ["zhaoyun"] = "常山子龙", ["zhugeliang"] = "卧龙先生", ["lvbu"] = "无双飞将", ["diaochan"] = "闭月",
            ["wusong"] = "打虎行者", ["luzhishen"] = "花和尚", ["linchong"] = "豹子头", ["likui"] = "黑旋风", ["husanniang"] = "一丈青",
            ["wukong"] = "齐天大圣", ["bajie"] = "天蓬元帅", ["wujing"] = "卷帘大将", ["tangseng"] = "圣僧", ["tieshan"] = "芭蕉罗刹",
            ["jiuwei"] = "青丘瑞兽", ["baize"] = "通晓万物", ["jingwei"] = "沧海灵禽", ["xingtian"] = "干戚战神", ["yinglong"] = "云渊神龙",
            ["jiangziya"] = "太公望", ["yangjian"] = "清源妙道", ["lotus_nezha"] = "三坛海会", ["daji"] = "倾城灵狐", ["leizhenzi"] = "风雷双翼"
        };

        private static HeroGalleryModalView _instance;

        public static void Open(UiContext ctx, byte currentRoleId, Action<byte, string> onConfirmed)
        {
            if (_instance == null || _instance._root == null) _instance = new HeroGalleryModalView(ctx);
            _instance.Show(currentRoleId, ctx.Art.LocalHeroSkinSlug, onConfirmed);
        }

        /// <summary>The name of a hero with its title, as in 齐天大圣 · 孙悟空. An empty skin is the classic hero of that role.</summary>
        public static string FullName(byte role, string skin)
        {
            var myth = StaticCatalogs.GetMythHero(skin);
            if (myth == null) return StaticCatalogs.GetRole(role).DaoistName;
            return Epithets.TryGetValue(myth.Slug, out string epithet) ? $"{epithet} · {myth.Name}" : myth.Name;
        }

        private sealed class Hero
        {
            public byte Role;
            public string Skin, Name, Series; // Skin is empty for a classic hero
            public Image Card, Portrait;
            public GameObject Check;
        }

        private readonly UiContext _ctx;
        private readonly RectTransform _root;
        private readonly List<Hero> _heroes = new List<Hero>();
        private readonly List<(Button chip, string series)> _chips = new List<(Button, string)>();
        private readonly Text _name, _tag, _speed, _bombs, _power, _useText;
        private readonly Image _figure;
        private Hero _shown, _current;
        private Action<byte, string> _onConfirmed;

        private HeroGalleryModalView(UiContext ctx)
        {
            _ctx = ctx;
            _root = UiFactory.CreateModal(UiFactory.RootCanvas.transform, "HeroGallery", "英雄图鉴", 1190f, 640f, out RectTransform body, big: true);
            UiFactory.Stretch(body, 32f, 28f, 32f, 62f);
            UiFactory.AddHLayout(body.gameObject, 12f, 0, 0).childForceExpandHeight = true;

            var side = UiFactory.CreateSkinned(body, "Shown", "card", UiFactory.BgSlateLight);
            UiFactory.SetLayout(side.gameObject, prefW: 360f, minW: 286f);
            UiFactory.AddVLayout(side.gameObject, 8f, 16, 14, TextAnchor.UpperCenter);
            _name = UiFactory.CreateLabel(side, string.Empty, 29, UiFactory.AccentCeladon, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_name.gameObject, prefH: 42f);
            _tag = UiFactory.CreateTag(UiFactory.CreateRow(side, "Tag", 32f, 0f, TextAnchor.MiddleCenter), string.Empty, UiFactory.TagGreen, 17, 190f, 32f);
            var stage = UiFactory.CreateEmpty(side, "Stage");
            UiFactory.SetLayout(stage.gameObject, flexW: 1f, flexH: 1f);
            UiFactory.Place(UiFactory.CreatePicture(stage, "Pedestal", UiFactory.Skin("pedestal")), 0.5f, 0f, 0f, 0f, 262f, 104f);
            _figure = UiFactory.CreatePicture(stage, "Figure", null);
            UiFactory.Stretch(_figure.rectTransform, 0f, 40f, 0f, 0f);
            var stats = UiFactory.CreateRow(side, "Stats", 46f, 6f);
            _speed = AddStat(stats, "speed", "速度");
            _bombs = AddStat(stats, "bomb", "糖泡");
            _power = AddStat(stats, "flame", "威力");
            var use = UiFactory.CreateCta(side, "设为出战", Use, 27);
            UiFactory.SetLayout(use.gameObject, prefH: 64f);
            _useText = use.GetComponentInChildren<Text>();

            var right = UiFactory.CreateEmpty(body, "Heroes");
            UiFactory.SetLayout(right.gameObject, flexW: 1f);
            UiFactory.AddVLayout(right.gameObject, 8f, 0, 0);
            var strip = UiFactory.CreateRow(right, "Series", 42f, 5f);
            var grid = UiFactory.CreateCardGrid(right, "Cards", out RectTransform cards, 130f, 150f, 8f);
            UiFactory.SetLayout(grid.gameObject, flexW: 1f, flexH: 1f);

            AddChip(strip, "全部", null);
            AddChip(strip, Classic, Classic);
            foreach (var r in StaticCatalogs.Roles)
                if (!r.RandomOnly) _heroes.Add(BuildCard(cards, new Hero { Role = r.RoleId, Skin = string.Empty, Name = r.DaoistName, Series = Classic }));
            foreach (var m in StaticCatalogs.MythHeroes)
            {
                if (!_chips.Exists(c => c.series == m.Series)) AddChip(strip, m.Series, m.Series);
                _heroes.Add(BuildCard(cards, new Hero { Role = m.BaseRoleId, Skin = m.Slug, Name = m.Name, Series = m.Series }));
            }
            Filter(null);
        }

        private static Text AddStat(Transform row, string icon, string heading)
        {
            var pill = UiFactory.CreateSkinned(row, heading, "stat_pill", UiFactory.AccentMuted);
            UiFactory.SetLayout(pill.gameObject, prefW: 0f, prefH: 46f, flexW: 1f);
            UiFactory.Place(UiFactory.CreatePicture(pill, "Icon", UiFactory.Icon(icon)), 0f, 0.5f, 9f, 0f, 25f, 25f);
            var text = UiFactory.CreateText(pill, heading, 17, align: TextAnchor.MiddleCenter, style: FontStyle.Bold);
            UiFactory.Stretch(text.rectTransform, 34f, 1f, 18f, 1f);
            return text;
        }

        private void AddChip(Transform strip, string label, string series)
        {
            var chip = UiFactory.CreateChip(strip, label, () => Filter(series), 100f, 42f, 19);
            UiFactory.SetLayout(chip.gameObject, prefW: 0f, prefH: 42f, flexW: label.Length > 2 ? 1.3f : 1f);
            _chips.Add((chip, series));
        }

        private Hero BuildCard(Transform grid, Hero hero)
        {
            var card = UiFactory.CreateSkinned(grid, "Hero_" + hero.Name, "card", UiFactory.BgSlateLight, blocksClicks: true);
            UiFactory.MakeClickable(card, () => Look(hero));
            hero.Portrait = UiFactory.CreateBust(card, null);
            UiFactory.Stretch((RectTransform)hero.Portrait.transform.parent, 8f, 34f, 8f, 8f);
            var plate = UiFactory.CreateNamePlate(card, 38f);
            UiFactory.Stretch(UiFactory.CreateLabel(plate, hero.Name, 18, align: TextAnchor.MiddleCenter).rectTransform, 8f, 2f, 8f, 2f);
            var check = UiFactory.CreatePicture(card, "Check", UiFactory.Skin("disc_check"));
            UiFactory.Place(check, 1f, 1f, 3f, 3f, 32f, 32f);
            hero.Card = card.GetComponent<Image>();
            hero.Check = check.gameObject;
            return hero;
        }

        /// <summary>Three portraits per frame: all of them at once would hold the game for the better part of a second.</summary>
        private IEnumerator LoadPortraits()
        {
            int loaded = 0;
            foreach (var hero in _heroes)
            {
                if (hero.Portrait.sprite != null) continue;
                UiFactory.SetPicture(hero.Portrait, (hero.Skin.Length == 0 ? null : _ctx.Art.GetMythPortraitSprite(hero.Skin, Color.white)) ?? _ctx.Art.GetRolePortraitSprite(hero.Role, Color.white));
                if (++loaded % 3 == 0) yield return null;
            }
        }

        private void Show(byte role, string skin, Action<byte, string> onConfirmed)
        {
            _onConfirmed = onConfirmed;
            _current = (string.IsNullOrEmpty(skin) ? null : _heroes.Find(h => string.Equals(h.Skin, skin, StringComparison.OrdinalIgnoreCase)))
                ?? _heroes.Find(h => h.Skin.Length == 0 && h.Role == role) ?? _heroes[0];
            _root.SetAsLastSibling();
            _root.gameObject.SetActive(true);
            _figure.StartCoroutine(LoadPortraits());
            Look(_current);
        }

        private void Filter(string series)
        {
            foreach (var (chip, its) in _chips) UiFactory.SetChip(chip, its == series);
            foreach (var hero in _heroes) hero.Card.gameObject.SetActive(series == null || hero.Series == series);
        }

        private void Look(Hero hero)
        {
            _shown = hero;
            foreach (var h in _heroes)
            {
                UiFactory.SetCard(h.Card, h == hero);
                h.Check.SetActive(h == hero);
            }
            var role = StaticCatalogs.GetRole(hero.Role);
            _name.text = FullName(hero.Role, hero.Skin);
            _tag.text = hero.Skin.Length == 0 ? "经典英雄" : $"{hero.Series} · 纯外观";
            UiFactory.SetPicture(_figure, (hero.Skin.Length == 0 ? null : _ctx.Art.GetMythFigureSprite(hero.Skin)) ?? _ctx.Art.GetRoleFigureSprite(hero.Role));
            _speed.text = $"速度{role.BaseSpeed}";
            _bombs.text = $"糖泡{role.BaseBombs}";
            _power.text = $"威力{role.BasePower}";
            _useText.text = hero == _current ? "正在出战" : "设为出战";
        }

        private void Use()
        {
            _root.gameObject.SetActive(false);
            _ctx.Art.LocalHeroSkinSlug = _shown.Skin;
            _onConfirmed?.Invoke(_shown.Role, _shown.Skin);
        }
    }
}
