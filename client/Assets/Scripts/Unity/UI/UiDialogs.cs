using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>The short questions every screen asks: sure or not, type something, pick one of these.</summary>
    public static class UiDialogs
    {
        /// <summary>onNo is for questions of somebody else, who waits for the answer. Closing the window is a no as well.</summary>
        public static void Confirm(Component from, string title, string question, string yes, Action onYes, bool danger = false, string no = "取消", Action onNo = null)
        {
            Action close = Open(from, title, 470f, 276f, out RectTransform body, onNo);
            var text = UiFactory.CreateText(body, question, 18, align: TextAnchor.MiddleCenter);
            UiFactory.SetLayout(text.gameObject, flexW: 1f, flexH: 1f);
            AddButtons(body, () => { close(); onNo?.Invoke(); }, yes, () => { close(); onYes(); }, danger, no);
        }

        public static void Prompt(Component from, string title, string note, string placeholder, string ok, Action<string> onOk,
            string initial = "", bool password = false, bool number = false, bool mayBeEmpty = false)
        {
            Action close = Open(from, title, 470f, string.IsNullOrEmpty(note) ? 236f : 278f, out RectTransform body);
            if (!string.IsNullOrEmpty(note))
            {
                var text = UiFactory.CreateText(body, note, 16, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
                UiFactory.SetLayout(text.gameObject, flexW: 1f, flexH: 1f);
            }
            var input = UiFactory.CreateInputField(body, placeholder, initial, height: 46f, password: password);
            if (number) input.contentType = InputField.ContentType.IntegerNumber;
            AddButtons(body, close, ok, () =>
            {
                string typed = input.text.Trim();
                if (typed.Length == 0 && !mayBeEmpty) return;
                close();
                onOk(typed);
            });
        }

        /// <summary>A field of cards to pick one from. Nothing to pick: it says why, in the words of the caller.</summary>
        public static void Pick(Component from, string title, string nothing, List<(Sprite picture, string name, string note, Action onPick)> choices)
        {
            int rows = Mathf.Clamp(Mathf.CeilToInt(choices.Count / 5f), 1, 3), columns = Mathf.Clamp(choices.Count, 3, 5);
            Action close = Open(from, title, 104f + columns * 128f, 104f + rows * 156f, out RectTransform body);
            if (choices.Count == 0)
            {
                UiFactory.SetLayout(UiFactory.CreateEmptyNote(body, nothing).gameObject, flexH: 1f);
                return;
            }
            var grid = UiFactory.CreateCardGrid(body, "Choices", out RectTransform cards, 118f, 146f, 10f);
            UiFactory.SetLayout(grid.gameObject, flexW: 1f, flexH: 1f);
            foreach (var c in choices)
                UiFactory.CreateItemCard(cards, c.picture, c.name, c.note, () => { close(); c.onPick(); });
        }

        /// <summary>A short menu, one button under the other. What cannot be taken back is written in red.</summary>
        public static void Menu(Component from, string title, string note, List<(string label, bool danger, Action onPick)> choices)
        {
            Action close = Open(from, title, 380f, 94f + (string.IsNullOrEmpty(note) ? 0f : 40f) + choices.Count * 56f, out RectTransform body);
            if (!string.IsNullOrEmpty(note))
                UiFactory.SetLayout(UiFactory.CreateLabel(body, note, 16, UiFactory.TextSubtle, TextAnchor.MiddleCenter, FontStyle.Normal).gameObject, prefH: 28f);
            foreach (var c in choices)
            {
                var button = UiFactory.CreateButton(body, c.label, () => { close(); c.onPick(); }, c.danger ? UiFactory.AccentDanger : UiFactory.AccentMuted, fontSize: 19, height: 44f);
                UiFactory.SetLayout(button.gameObject, flexW: 1f);
            }
        }

        /// <summary>Questions and the two big windows hang on the canvas, not on the page that opened them. True when one was open.</summary>
        public static bool CloseAll()
        {
            bool any = false;
            foreach (Transform window in UiFactory.RootCanvas.transform)
            {
                if (!window.gameObject.activeSelf || window.name is not ("Dialog" or "HeroGallery" or "Activity")) continue;
                window.gameObject.SetActive(false);
                if (window.name == "Dialog") UnityEngine.Object.Destroy(window.gameObject);
                any = true;
            }
            return any;
        }

        private static Action Open(Component from, string title, float width, float height, out RectTransform body, Action onLeave = null)
        {
            RectTransform root = null;
            Action close = () => UnityEngine.Object.Destroy(root.gameObject);
            root = UiFactory.CreateModal(from.GetComponentInParent<Canvas>(true).rootCanvas.transform, "Dialog", title, width, height, out body, () => { close(); onLeave?.Invoke(); });
            UiFactory.AddVLayout(body.gameObject, 12f, 6, 2);
            root.gameObject.SetActive(true);
            return close;
        }

        private static void AddButtons(RectTransform body, Action close, string ok, Action onOk, bool danger = false, string no = "取消")
        {
            var row = UiFactory.CreateRow(body, "Buttons", 46f, 18f, TextAnchor.MiddleCenter);
            UiFactory.CreateButton(row, no, close, UiFactory.AccentMuted, width: 140f, height: 46f);
            UiFactory.CreateButton(row, ok, onOk, danger ? UiFactory.AccentVermilion : UiFactory.AccentCeladon, width: 160f, height: 46f);
        }
    }
}
