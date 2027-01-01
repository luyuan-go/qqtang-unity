using System;
using Qqtang.Core.Battle;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>The controls for playing by touch: the pad on the left, the round buttons on the right. Shown on phones, or on a PC from the battle menu.</summary>
    public sealed class BattleTouchControlsView
    {
        public readonly RectTransform Root;

        /// <summary>As much room beside the board as the widest arrangement of the controls takes.</summary>
        public const float WideSide = 232f;

        private readonly DaoistTouchPad _pad;
        private readonly Transform _bomb, _skill, _smile;
        private bool _bombQueued;
        private int _mode; // 0 = Auto (mobile/touch), 1 = Always On, 2 = Always Off

        public BattleDirection ActiveDirection =>
            Root.gameObject.activeInHierarchy && _pad != null ? _pad.CurrentDirection : BattleDirection.None;

        public bool ConsumeBombPressed()
        {
            bool v = _bombQueued;
            _bombQueued = false;
            return v;
        }

        public BattleTouchControlsView(Transform parent, UiContext ctx)
        {
            Root = UiFactory.CreateEmpty(parent, "MobileTouchControls");
            UiFactory.Stretch(Root);
            Root.gameObject.AddComponent<SafeAreaFitter>();

            // Lower left: the pad for the left thumb. Its place and size decide how walking by touch feels; they are not a matter of looks.
            var pad = UiFactory.CreatePicture(Root, "TouchDPad", UiFactory.Skin("tier_on"));
            pad.raycastTarget = true;
            pad.color = new Color(1f, 1f, 1f, 0.50f);
            UiFactory.KeepSolid(pad, UiFactory.BgHudDark);
            UiFactory.Place(pad, 0f, 0f, 0f, 0f, 186f, 186f);
            var up = CreateArrow(pad, "up", 0f, 62f);
            var down = CreateArrow(pad, "down", 0f, -62f);
            var left = CreateArrow(pad, "left", -62f, 0f);
            var right = CreateArrow(pad, "right", 62f, 0f);
            var knob = UiFactory.CreatePicture(pad.transform, "Knob", UiFactory.Skin("knob"));
            UiFactory.Place(knob, 0.5f, 0.5f, 0f, 0f, 62f, 62f);
            _pad = pad.gameObject.AddComponent<DaoistTouchPad>();
            _pad.Configure(knob.rectTransform, up, down, left, right);

            // Lower right: the bubble under the right thumb, skill and smile around it. The items stand above them, put there by the HUD.
            _bomb = CreateRoundButton("skill_jade", 124f, ctx.Art.GetAnimatedBubbleSprite(0, 0), "放泡", () => _bombQueued = true);
            _skill = CreateRoundButton("skill_red", 80f, UiFactory.Icon("swords"), "绝技", () => ctx.App.TriggerBattleModeSkill());
            _smile = CreateRoundButton("skill_jade", 70f, UiFactory.Icon("smile"), "表情", () => ctx.App.TriggerBattleEmotion(1));

            SetMode(0);
        }

        private static Image CreateArrow(Image pad, string side, float x, float y)
        {
            var arrow = UiFactory.CreatePicture(pad.transform, "Arrow_" + side, UiFactory.Art.GetUiIconSprite("ui/touch/" + side));
            UiFactory.Place(arrow, 0.5f, 0.5f, x, y, 50f, 50f);
            return arrow;
        }

        /// <summary>Beside the board where there is room for it. On a squarer screen everything moves together and gets a little smaller, so that the corners of the board stay free.</summary>
        public void Arrange(float side)
        {
            bool wide = side >= WideSide;
            Put(_pad.transform, wide ? 26f : 3f, 74f, wide ? 1f : Mathf.Clamp((side - 6f) / 186f, 0.7f, 1f));
            Put(_bomb, wide ? -20f : -10f, 74f, 1f);
            Put(_skill, wide ? -152f : -76f, wide ? 70f : 208f, wide ? 1f : 0.82f);
            Put(_smile, wide ? -140f : -8f, wide ? 158f : 208f, wide ? 1f : 0.92f);
        }

        private static void Put(Transform control, float x, float y, float scale)
        {
            ((RectTransform)control).anchoredPosition = new Vector2(x, y);
            control.localScale = Vector3.one * scale;
        }

        private Transform CreateRoundButton(string skin, float size, Sprite icon, string label, Action onPress)
        {
            var button = UiFactory.CreatePicture(Root, label, UiFactory.Skin(skin));
            button.raycastTarget = true;
            button.color = new Color(1f, 1f, 1f, 0.92f);
            UiFactory.KeepSolid(button, UiFactory.BgHudDark);
            UiFactory.Place(button, 1f, 0f, 0f, 0f, size, size);
            button.gameObject.AddComponent<DaoistTouchButton>().OnPress = onPress;
            UiFactory.Place(UiFactory.CreatePicture(button.transform, "Icon", icon), 0.5f, 0.5f, 0f, size * 0.09f, size * 0.46f, size * 0.46f);
            var text = UiFactory.CreateText(button.transform, label, size > 100f ? 21 : 15, UiFactory.TextOnDark, TextAnchor.LowerCenter, FontStyle.Bold);
            UiFactory.AddTextOutlineAndShadow(text, UiFactory.TextInk, UiFactory.TextInk);
            UiFactory.Stretch(text.rectTransform, 0f, size * 0.14f, 0f, 0f);
            return button.transform;
        }

        public void SetMode(int mode)
        {
            _mode = Mathf.Clamp(mode, 0, 2);
            RefreshVisibility();
        }

        public void RefreshVisibility()
        {
            bool show;
            if (_mode == 1) show = true;
            else if (_mode == 2) show = false;
#if UNITY_STANDALONE
            else show = false;
#else
            else show = Application.isMobilePlatform || Input.touchSupported;
#endif
            Root.gameObject.SetActive(show);
        }

        public void ResetInput()
        {
            _bombQueued = false;
            if (_pad != null) _pad.ResetState();
        }
    }
}
