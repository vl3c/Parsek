using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Parsek.InGameTests.Spikes.S6
{
    // R0 spike branch only. The hand and the eye of the spike: presses a control only when the
    // game's own raycast says that control is what a click at that place would hit, then sends the
    // events Unity's input module sends. Needs neither the mouse nor the window's focus.
    internal static class SpikeS6Ui
    {
        // ---- finding ----

        internal static PopupDialog Find(string dialogName) =>
            UnityEngine.Object.FindObjectsOfType<PopupDialog>()
                .FirstOrDefault(p => p.dialogToDisplay != null && p.dialogToDisplay.name == dialogName);

        internal static int OpenCount() =>
            UnityEngine.Object.FindObjectsOfType<PopupDialog>().Count(p => p.dialogToDisplay != null);

        /// <summary>Every part of a dialog, in the order it was built.</summary>
        internal static List<DialogGUIBase> Parts(PopupDialog dialog)
        {
            var all = new List<DialogGUIBase>();
            if (dialog != null && dialog.dialogToDisplay != null)
                foreach (DialogGUIBase part in dialog.dialogToDisplay.Options) Walk(part, all);
            return all;
        }

        private static void Walk(DialogGUIBase part, List<DialogGUIBase> all)
        {
            if (part == null || all.Contains(part)) return;
            all.Add(part);
            foreach (DialogGUIBase child in part.children) Walk(child, all);
            var scroll = part as DialogGUIScrollList;
            if (scroll != null) Walk(scroll.layout, all);
        }

        private static string TextOf(DialogGUIBase part)
        {
            var button = part as DialogGUIButton;
            if (button != null) return (button.GetString != null ? button.GetString() : button.OptionText) ?? "";
            var toggle = part as DialogGUIToggle;
            if (toggle != null) return (toggle.setLabel != null ? toggle.setLabel() : toggle.label) ?? "";
            var label = part as DialogGUILabel;
            if (label != null) return (label.GetString != null ? label.GetString() : label.OptionText) ?? "";
            return "";
        }

        internal static GameObject Button(PopupDialog dialog, string text) =>
            Parts(dialog).OfType<DialogGUIButton>().FirstOrDefault(b => TextOf(b).Contains(text))?.uiItem;

        internal static DialogGUIToggle Toggle(PopupDialog dialog, string text) =>
            Parts(dialog).OfType<DialogGUIToggle>().FirstOrDefault(t => TextOf(t).Contains(text));

        /// <summary>The slider under the label that starts with this text (stock builds them in pairs).</summary>
        internal static Slider SliderAfter(PopupDialog dialog, string labelStart)
        {
            List<DialogGUIBase> parts = Parts(dialog);
            int i = parts.FindIndex(p => p is DialogGUILabel && TextOf(p).StartsWith(labelStart, StringComparison.Ordinal));
            var slider = i < 0 ? null : parts.Skip(i + 1).OfType<DialogGUISlider>().FirstOrDefault();
            return slider?.slider;
        }

        // ---- pressing ----

        private static Vector2 Centre(GameObject go)
        {
            var corners = new Vector3[4];
            ((RectTransform)go.transform).GetWorldCorners(corners);
            return RectTransformUtility.WorldToScreenPoint(CameraOf(go), (corners[0] + corners[2]) / 2f);
        }

        private static Camera CameraOf(GameObject go)
        {
            Canvas canvas = go.GetComponentInParent<Canvas>().rootCanvas;
            return canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        }

        /// <summary>Null when a click at the control's centre reaches it, else what is in the way.</summary>
        internal static string InTheWay(GameObject go)
        {
            if (go == null) return "not found";
            if (!go.activeInHierarchy) return "not shown";
            var data = new PointerEventData(EventSystem.current) { position = Centre(go) };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            if (hits.Count == 0) return "nothing answers at " + data.position;
            GameObject handler = ExecuteEvents.GetEventHandler<IPointerDownHandler>(hits[0].gameObject)
                ?? ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject);
            return handler != null && (handler == go || handler.transform.IsChildOf(go.transform)) ? null
                : "behind " + hits[0].gameObject.name;
        }

        /// <summary>A left click as the input module makes it. Null when it was delivered.</summary>
        internal static string Click(GameObject go)
        {
            string blocked = InTheWay(go);
            if (blocked != null) return blocked;
            var data = new PointerEventData(EventSystem.current)
            {
                position = Centre(go), button = PointerEventData.InputButton.Left, clickCount = 1, eligibleForClick = true,
            };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            data.pointerCurrentRaycast = data.pointerPressRaycast = hits[0];
            GameObject down = ExecuteEvents.GetEventHandler<IPointerDownHandler>(hits[0].gameObject);
            GameObject click = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject);
            data.pointerPress = click ?? down;
            // The press takes the selection away from whatever had it: that is what ends a text field.
            if (ExecuteEvents.GetEventHandler<ISelectHandler>(hits[0].gameObject) != EventSystem.current.currentSelectedGameObject)
                EventSystem.current.SetSelectedGameObject(null);
            if (down != null) ExecuteEvents.Execute(down, data, ExecuteEvents.pointerDownHandler);
            if (down != null) ExecuteEvents.Execute(down, data, ExecuteEvents.pointerUpHandler);
            if (click == null) return "nothing takes a click";
            ExecuteEvents.Execute(click, data, ExecuteEvents.pointerClickHandler);
            return null;
        }

        /// <summary>Hover, press and release of a 3D menu button; stock runs the tap in a coroutine.</summary>
        internal static IEnumerator Tap(TextProButton3D button)
        {
            button.OnMouseEnter();
            yield return null;
            button.OnMouseDown();
            yield return null;
            button.OnMouseUp();
            for (int i = 0; i < 4; i++) yield return null;
        }

        // ---- keyboard ----

        internal static GameObject Selected => EventSystem.current.currentSelectedGameObject;

        private static readonly MoveDirection[] Ways = { MoveDirection.Down, MoveDirection.Up, MoveDirection.Right, MoveDirection.Left };

        private static Selectable Step(Selectable from, MoveDirection way)
        {
            switch (way)
            {
                case MoveDirection.Down: return from.FindSelectableOnDown();
                case MoveDirection.Up: return from.FindSelectableOnUp();
                case MoveDirection.Right: return from.FindSelectableOnRight();
                default: return from.FindSelectableOnLeft();
            }
        }

        /// <summary>For each control the arrow keys can reach, the presses that lead to it.</summary>
        internal static Dictionary<Selectable, List<MoveDirection>> Reach(Selectable first, Transform inside)
        {
            var paths = new Dictionary<Selectable, List<MoveDirection>> { { first, new List<MoveDirection>() } };
            var queue = new Queue<Selectable>();
            queue.Enqueue(first);
            while (queue.Count > 0)
            {
                Selectable at = queue.Dequeue();
                foreach (MoveDirection way in Ways)
                {
                    Selectable to = Step(at, way);
                    if (to == null || paths.ContainsKey(to) || !to.transform.IsChildOf(inside)) continue;
                    paths[to] = new List<MoveDirection>(paths[at]) { way };
                    queue.Enqueue(to);
                }
            }
            return paths;
        }

        internal static void Arrow(MoveDirection way)
        {
            var data = new AxisEventData(EventSystem.current) { moveDir = way };
            ExecuteEvents.Execute(Selected, data, ExecuteEvents.moveHandler);
        }

        /// <summary>
        /// Enter: the submit event the input module sends, then the key itself in the next frame,
        /// which stock's MenuNavigation passes on to the main menu behind the window.
        /// </summary>
        internal static void Enter()
        {
            GameObject at = Selected;
            SpikeS6Keys.Press(KeyCode.Return);
            if (at != null) ExecuteEvents.Execute(at, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
        }

        /// <summary>Ctrl+V into a text field. The owner's clipboard is put back.</summary>
        internal static void Paste(object field, string text)
        {
            string mine = GUIUtility.systemCopyBuffer;
            try
            {
                GUIUtility.systemCopyBuffer = text;
                Type t = field.GetType();
                t.GetMethod("ActivateInputField", Type.EmptyTypes).Invoke(field, null);
                t.GetMethod("SelectAll", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null)?.Invoke(field, null);
                t.GetMethod("ProcessEvent", new[] { typeof(Event) }).Invoke(field, new object[] { Event.KeyboardEvent("^v") });
                t.GetMethod("ForceLabelUpdate", Type.EmptyTypes)?.Invoke(field, null);
            }
            finally
            {
                GUIUtility.systemCopyBuffer = mine;
            }
        }

        // ---- looking ----

        /// <summary>The window's rectangle in screen pixels.</summary>
        internal static Rect PixelRect(PopupDialog dialog)
        {
            var corners = new Vector3[4];
            ((RectTransform)dialog.popupWindow.transform).GetWorldCorners(corners);
            Camera cam = CameraOf(dialog.gameObject);
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            return new Rect(a.x, a.y, b.x - a.x, b.y - a.y);
        }

        internal static bool OnScreen(Rect r) => r.xMin >= -1f && r.yMin >= -1f && r.xMax <= Screen.width + 1f && r.yMax <= Screen.height + 1f;

        /// <summary>Sprite names a dialog is drawn with, and its fonts with their sizes and colours.</summary>
        internal static HashSet<string> Look(PopupDialog dialog)
        {
            var look = new HashSet<string>();
            foreach (Image i in dialog.GetComponentsInChildren<Image>())
                if (i.sprite != null) look.Add("sprite:" + i.sprite.name);
            // TMPro is not among Parsek's references: its texts are Graphics with a font property.
            foreach (Graphic g in dialog.GetComponentsInChildren<Graphic>())
            {
                object font = g.GetType().GetProperty("font")?.GetValue(g, null);
                if (font == null) continue;
                object size = g.GetType().GetProperty("fontSize")?.GetValue(g, null);
                look.Add("font:" + ((UnityEngine.Object)font).name + "@" + SpikeCsv.FormatField(size));
            }
            return look;
        }

        internal static List<TextProButton3D> MenuButtons(MainMenu menu) =>
            typeof(MainMenu).GetFields(BindingFlags.Instance | BindingFlags.Public)
                .Where(f => f.FieldType == typeof(TextProButton3D))
                .Select(f => (TextProButton3D)f.GetValue(menu)).Where(b => b != null).ToList();

        internal static string Locks() =>
            string.Join("+", InputLockManager.lockStack.Keys.Where(k => k != "MenuNavigation").OrderBy(k => k, StringComparer.Ordinal).ToArray());
    }
}
