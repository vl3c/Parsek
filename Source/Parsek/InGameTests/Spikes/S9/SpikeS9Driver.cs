using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar;
using KSP.UI.Screens.DebugToolbar.Screens;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Parsek.InGameTests.Spikes
{
    // R0 spike branch only. The hand of S9: opens stock's own Alt+F12 window on a page and sends the
    // control the click event Unity's input module sends, so the press runs through the real Button
    // or Toggle and its listener. When the control does not take a click (hidden or greyed out) the
    // press calls the method the listener calls, and says so (route=method).
    internal static class SpikeS9Driver
    {
        private const string Id = SpikeS9Format.SpikeId;
        private const float SettleSeconds = 0.25f;
        private const float PollSeconds = 3f;

        private static string Tag => SpikeS9Cheats.Tag;
        private static readonly string[] ToolHeader = { "session", "tool", "group", "class", "verdict", "measured", "limit", "note" };

        // ---- the window ----

        /// <summary>The page last opened; null when it could not be.</summary>
        internal static Component Page { get; private set; }

        private static DebugScreen Window
            => DebugScreenSpawner.Instance == null ? null
                : (DebugScreen)AccessTools.Field(typeof(DebugScreenSpawner), "screen").GetValue(DebugScreenSpawner.Instance);

        internal static bool IsLive(Component c) => c != null && c.gameObject.activeInHierarchy;

        private static Component Live(DebugScreen window, Type page, Func<Component, bool> pick)
            => window.contentTransform.GetComponentsInChildren(page, true).FirstOrDefault(c => IsLive(c) && (pick == null || pick(c)));

        /// <summary>
        /// Shows the window and the page that holds a component of this type, the way stock's
        /// DebugScreenSpawner.ShowTab does. Sets <see cref="Page"/>.
        /// </summary>
        internal static IEnumerator Open(Type page, Func<Component, bool> pick = null)
        {
            Page = null;
            DebugScreen window = Window;
            if (window == null)
            {
                ParsekLog.Warn(Tag, "no stock debug window in this scene");
                yield break;
            }
            if (!window.isShown)
            {
                DebugScreenSpawner.ShowDebugScreen();
                yield return null;
            }
            Page = Live(window, page, pick);
            if (Page != null) yield break;

            var pages = ((AddDebugScreens)AccessTools.Field(typeof(DebugScreenSpawner), "debugScreens").GetValue(DebugScreenSpawner.Instance)).screens;
            AddDebugScreens.ScreenWrapper entry = pages.FirstOrDefault(w => w.screen != null
                && w.screen.GetComponentsInChildren(page, true).Any(c => pick == null || pick(c)));
            // A list builds its rows live, so its prefab holds none: the caller opens the list first.
            if (entry == null)
            {
                ParsekLog.Warn(Tag, "no debug page holds " + page.Name);
                yield break;
            }
            ParsekLog.Info(Tag, "page " + entry.parentName + "/" + entry.name + " opened for " + page.Name);
            AccessTools.Method(typeof(DebugScreen), "SelectItem", new[] { typeof(string), typeof(string), typeof(RectTransform) })
                .Invoke(window, new object[] { entry.text, entry.parentName + "/" + entry.name, entry.screen });
            float deadline = Time.realtimeSinceStartup + 5f;
            while (Page == null && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                Page = Live(window, page, pick);
            }
            for (int i = 0; i < 5; i++) yield return null; // Start adds the listeners, Update the greyed out state
        }

        internal static void Close()
        {
            DebugScreen window = Window;
            if (window != null) window.Hide();
        }

        // ---- one press ----

        internal static object Get(object target, string field) => AccessTools.Field(target.GetType(), field).GetValue(target);

        /// <summary>The object that takes the click: the control's own, or the page's when it has no control field.</summary>
        private static Component Control(SpikeS9Tool tool, Component page)
        {
            if (tool.Control == null) return page;
            object value = Get(page, tool.Control);
            return value is DebugScreenToggle t ? t.toggle : (Component)value;
        }

        private static bool Takes(Component control)
            => IsLive(control) && (!(control is Selectable s) || s.IsInteractable());

        private static void SetConsoleLine(Component console, string line)
        {
            object field = Get(console, "inputField"); // a TMP_InputField: Parsek does not reference TextMeshPro
            field.GetType().GetProperty("text").SetValue(field, line, null);
        }

        /// <summary>Null when a mouse click at the control's centre would reach it, else what is there.</summary>
        private static string Blocked(Component control)
        {
            if (!IsLive(control)) return "hidden";
            var corners = new Vector3[4];
            ((RectTransform)control.transform).GetWorldCorners(corners);
            Canvas canvas = control.GetComponentInParent<Canvas>().rootCanvas;
            Camera cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var data = new PointerEventData(EventSystem.current)
                { position = RectTransformUtility.WorldToScreenPoint(cam, (corners[0] + corners[2]) / 2f) };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            if (hits.Count == 0) return "nothing (scrolled away or off screen)";
            GameObject handler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject);
            return handler != null && handler.transform.IsChildOf(control.transform) ? null : hits[0].gameObject.name;
        }

        private static void PressNow(SpikeS9Tool tool, Component page, SpikeS9Press press, float? slider)
        {
            try
            {
                Component control = Control(tool, page);
                try { press.Blocked = Blocked(control); }
                catch (Exception ex) { press.Blocked = "unknown (" + ex.GetType().Name + ")"; }
                if (tool.Command != null) SetConsoleLine(page, tool.Command);
                if (control is Slider s && slider.HasValue)
                {
                    // A drag sets the slider's value; so does this. The mouse half is not covered.
                    press.Route = SpikeS9Press.Value;
                    s.value = slider.Value;
                }
                else if (Takes(control))
                {
                    var data = new PointerEventData(EventSystem.current)
                    {
                        button = tool.RightClick ? PointerEventData.InputButton.Right : PointerEventData.InputButton.Left,
                        clickCount = 1, eligibleForClick = true,
                    };
                    press.Route = SpikeS9Press.Click;
                    ExecuteEvents.Execute(control.gameObject, data, ExecuteEvents.pointerClickHandler);
                }
                else if (tool.Handler != null)
                {
                    MethodInfo m = AccessTools.Method(page.GetType(), tool.Handler);
                    object[] args = m.GetParameters().Length == 0 ? null : new object[] { !((Toggle)control).isOn };
                    press.Route = SpikeS9Press.Method;
                    m.Invoke(page, args);
                }
                else press.Note = "the control is hidden or greyed out and its listener has no name";
            }
            catch (Exception ex)
            {
                // The press itself ran: what stock threw is part of the answer.
                press.Note = "threw " + (ex.InnerException ?? ex).GetType().Name + ": " + (ex.InnerException ?? ex).Message;
            }
        }

        private static void Announce(SpikeS9Tool tool, int number, SpikeS9Press press)
            => SpikeS9Cheats.Emit(SpikeS9Format.KindPress, tool.Id, "driver", tool.Id, SpikeS9Format.NoScope, 0,
                "press=" + number.ToString(CultureInfo.InvariantCulture) + " route=" + press.Route
                + " mouse=" + SpikeS9Format.Token(press.Blocked ?? "reaches") + (press.Note == null ? "" : " note=" + press.Note));

        /// <summary>
        /// Presses one control tool.Presses times. <paramref name="page"/> gives the live page before
        /// each press (a contract row is rebuilt after every one); null: the page found by Open.
        /// </summary>
        internal static IEnumerator Run(SpikeS9Tool tool, List<SpikeS9Press> presses, Func<int, Component> page = null,
            Func<int, SpikeS9Tool> variant = null, Func<int, float> slider = null, Action<SpikeS9Press> after = null)
        {
            Component opened = null;
            if (page == null)
            {
                yield return Open(tool.Page);
                opened = Page;
            }
            for (int i = 0; i < tool.Presses; i++)
            {
                var press = new SpikeS9Press();
                presses.Add(press);
                SpikeS9Tool now = variant == null ? tool : variant(i);
                Component at = page == null ? opened : page(i);
                if (at == null)
                {
                    press.Note = "no such control on the page";
                    Announce(tool, i + 1, press);
                    continue;
                }
                float deadline = Time.realtimeSinceStartup + tool.ReadySeconds;
                while (at != null && !(Control(now, at) is Slider) && !Takes(Control(now, at)) && Time.realtimeSinceStartup < deadline
                    && Control(now, at) != null && IsLive(at))
                    yield return null;
                if (at == null)
                {
                    press.Note = "the page went away";
                    Announce(tool, i + 1, press);
                    continue;
                }
                int from = SpikeS9Cheats.Lines.Count;
                PressNow(now, at, press, slider == null ? (float?)null : slider(i));
                if (after != null) after(press);
                yield return new WaitForSecondsRealtime(SettleSeconds);
                press.Lines.AddRange(SpikeS9Cheats.Lines.Skip(from));
                Announce(tool, i + 1, press);
            }
        }

        /// <summary>
        /// Presses every switch once per round, then waits for the 1 Hz poll to report them all, so the
        /// poll sees each click by itself and its delay can be measured.
        /// </summary>
        internal static IEnumerator RunSwitches(IList<SpikeS9Tool> tools)
        {
            var presses = tools.Select(_ => new List<SpikeS9Press>()).ToList();
            for (int round = 0; round < SpikeS9Table.Clicks; round++)
            {
                var pressedAt = new float[tools.Count];
                int roundStart = SpikeS9Cheats.Lines.Count;
                for (int t = 0; t < tools.Count; t++)
                {
                    var press = new SpikeS9Press();
                    presses[t].Add(press);
                    yield return Open(tools[t].Page);
                    if (Page == null) press.Note = "no such page";
                    else
                    {
                        int from = SpikeS9Cheats.Lines.Count;
                        pressedAt[t] = Time.realtimeSinceStartup;
                        PressNow(tools[t], Page, press, null);
                        press.Lines.AddRange(SpikeS9Cheats.Lines.Skip(from));
                    }
                    Announce(tools[t], round + 1, press);
                }
                float deadline = Time.realtimeSinceStartup + PollSeconds;
                Func<int, List<SpikeS9Line>> polls = t => SpikeS9Cheats.Lines.Skip(roundStart)
                    .Where(l => l.Kind == SpikeS9Format.KindPoll && tools[t].Wants.Any(w => w.Kind == l.Kind && w.Name == l.Tool)).ToList();
                var waiting = Enumerable.Range(0, tools.Count).Where(t => tools[t].Wants.Any(w => w.Kind == SpikeS9Format.KindPoll)).ToList();
                while (waiting.Any(t => polls(t).Count == 0) && Time.realtimeSinceStartup < deadline) yield return null;
                foreach (int t in waiting)
                {
                    List<SpikeS9Line> seen = polls(t);
                    presses[t][round].Lines.AddRange(seen);
                    if (seen.Count > 0) presses[t][round].PollDelay = seen[0].Realtime - pressedAt[t];
                }
            }
            for (int t = 0; t < tools.Count; t++) Report(tools[t], presses[t]);
        }

        // ---- the answer ----

        private static readonly List<string> unmeasured = new List<string>();

        internal static SpikeS9Result Report(SpikeS9Tool tool, IList<SpikeS9Press> presses)
        {
            SpikeS9Result r = SpikeS9Tally.Judge(tool, presses);
            if (r.Verdict == SpikeVerdict.NotMeasured) unmeasured.Add(tool.Id);
            SpikeCheck.Write(Id, tool.Group, "s9.press." + tool.Id, r.Verdict, r.Measured, r.Limit, "class=" + r.Class + "; " + r.Note);
            SpikeCsv.AppendRow(Id, "tools", ToolHeader, SpikeS9Cheats.Session, tool.Id, tool.Group, r.Class,
                SpikeCheck.VerdictText(r.Verdict), r.Measured, r.Limit, r.Note);
            return r;
        }

        /// <summary>Red only for a control that could not be pressed: a wrong count is an answer.</summary>
        internal static void AssertMeasured()
        {
            string missing = string.Join(", ", unmeasured);
            unmeasured.Clear();
            InGameAssert.IsTrue(missing == "", "not measured: " + missing);
        }
    }
}
