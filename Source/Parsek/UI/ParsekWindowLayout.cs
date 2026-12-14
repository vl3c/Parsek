using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Parsek
{
    /// <summary>What a window was showing when its layout was remembered: a Mission Log, a
    /// Route History or a Mission Profile names its mission or route; every other window
    /// carries <see cref="None"/>.</summary>
    internal struct WindowLayoutTarget
    {
        /// <summary>"Mission", "Route", or null for a window with no target.</summary>
        internal string Kind;
        /// <summary>The tree id (a mission) or the route id.</summary>
        internal string TargetId;
        /// <summary>The mission id of a mission target, null otherwise.</summary>
        internal string MissionId;
        /// <summary>The window title's target name when it was remembered.</summary>
        internal string Title;

        internal static WindowLayoutTarget None => default(WindowLayoutTarget);

        internal bool HasTarget => !string.IsNullOrEmpty(Kind) && !string.IsNullOrEmpty(TargetId);

        internal bool SameTargetAs(WindowLayoutTarget other)
        {
            return string.Equals(Kind, other.Kind, StringComparison.Ordinal)
                && string.Equals(TargetId, other.TargetId, StringComparison.Ordinal)
                && string.Equals(MissionId, other.MissionId, StringComparison.Ordinal);
        }
    }

    /// <summary>One remembered window: its name in the window table, its rect (when it had
    /// been drawn) and its target.</summary>
    internal struct WindowLayoutEntry
    {
        internal string Name;
        internal bool HasRect;
        internal Rect Rect;
        internal WindowLayoutTarget Target;
    }

    /// <summary>The Parsek windows as they stood when the player hid them.</summary>
    internal sealed class WindowLayoutSnapshot
    {
        internal bool HasMainPosition;
        internal Vector2 MainPosition;
        internal readonly List<WindowLayoutEntry> Windows = new List<WindowLayoutEntry>();
    }

    /// <summary>How a remembered window comes back on show.</summary>
    internal enum WindowLayoutReopen
    {
        /// <summary>Raise the window as it is (it still shows what it showed).</summary>
        ShowAsIs,
        /// <summary>Open it again on its remembered target (a new scene's window has none).</summary>
        Reopen,
        /// <summary>It had a target and no longer shows one it can be opened on.</summary>
        SkipNoTarget,
        /// <summary>Its mission or route is gone.</summary>
        SkipTargetGone,
    }

    /// <summary>
    /// One Parsek sub-window as the layout memory sees it: whether it is open, its rect,
    /// what it shows and how it opens again. Built by <c>ParsekWindowSet</c>; the main
    /// window is the scene host's and is not in the table.
    /// </summary>
    internal sealed class LayoutWindow
    {
        internal readonly string Name;
        internal readonly Func<bool> IsOpen;
        internal readonly Func<Rect> ReadRect;
        internal readonly Action<Rect> WriteRect;
        internal readonly Func<WindowLayoutTarget> CaptureTarget;
        /// <summary>Opens the window on a remembered target (<see cref="WindowLayoutTarget.None"/>
        /// for a window with none): null when it opened, else the reason it stays closed.</summary>
        internal readonly Func<WindowLayoutTarget, string> Open;

        internal LayoutWindow(string name, Func<bool> isOpen, Func<Rect> readRect, Action<Rect> writeRect,
            Func<string> open)
            : this(name, isOpen, readRect, writeRect, null, _ => open())
        {
        }

        internal LayoutWindow(string name, Func<bool> isOpen, Func<Rect> readRect, Action<Rect> writeRect,
            Func<WindowLayoutTarget> captureTarget, Func<WindowLayoutTarget, string> open)
        {
            Name = name;
            IsOpen = isOpen;
            ReadRect = readRect;
            WriteRect = writeRect;
            CaptureTarget = captureTarget;
            Open = open;
        }
    }

    /// <summary>
    /// The Parsek window layout memory (player rule): hiding the Parsek windows with the
    /// toolbar button or the Parsek menus key remembers which windows were open and where
    /// they stood, and showing them again the same way reopens exactly those windows at
    /// those places. The Space Center and the flight scene (map view included) each keep
    /// their own layout, and it lasts across scene changes for the whole game session; a
    /// show uses it up, so a show after the main window's own Close (or Esc) opens the
    /// main window alone, as before. A window whose mission or route is gone stays closed,
    /// and the Trim / Create Route form and the round-trip link picker are never reopened
    /// (hiding cancels them, as it always did). Starting a Mission Rewatch hides the
    /// windows the same way, so they do not stand frozen on screen while it loads.
    /// </summary>
    internal static class ParsekWindowLayout
    {
        internal const string Tag = "UI";

        /// <summary>Windows a hide closes for good: a half-filled form and a picker.</summary>
        internal static readonly string[] NeverReopened = { "route-trim", "link-picker" };

        // Per scene host: the layout the last hide remembered, until a show uses it.
        private static readonly Dictionary<UIMode, WindowLayoutSnapshot> remembered =
            new Dictionary<UIMode, WindowLayoutSnapshot>();

        internal static bool IsReopenable(string name)
        {
            return Array.IndexOf(NeverReopened, name) < 0;
        }

        /// <summary>Pure: the open, reopenable windows of <paramref name="windows"/> with
        /// their rects and targets, and the main window's position.</summary>
        internal static WindowLayoutSnapshot Capture(IList<LayoutWindow> windows, Rect mainWindowRect)
        {
            var snapshot = new WindowLayoutSnapshot
            {
                HasMainPosition = true,
                MainPosition = new Vector2(mainWindowRect.x, mainWindowRect.y),
            };
            if (windows == null)
                return snapshot;
            for (int i = 0; i < windows.Count; i++)
            {
                LayoutWindow w = windows[i];
                if (w == null || !IsReopenable(w.Name))
                    continue;
                bool open;
                try { open = w.IsOpen(); }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, $"Window layout: open read threw for window={w.Name}: {ex.GetType().Name}: {ex.Message}");
                    continue;
                }
                if (!open)
                    continue;
                var entry = new WindowLayoutEntry { Name = w.Name, Target = WindowLayoutTarget.None };
                try
                {
                    Rect r = w.ReadRect != null ? w.ReadRect() : default(Rect);
                    // A window never drawn has a zero rect: its first draw places it.
                    if (r.width >= 1f && r.height >= 1f)
                    {
                        entry.HasRect = true;
                        entry.Rect = r;
                    }
                    if (w.CaptureTarget != null)
                        entry.Target = w.CaptureTarget();
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, $"Window layout: capture threw for window={w.Name}: {ex.GetType().Name}: {ex.Message}");
                }
                snapshot.Windows.Add(entry);
            }
            return snapshot;
        }

        /// <summary>
        /// Pure: how a remembered window with <paramref name="remembered"/> as its target comes
        /// back, given what the live window shows now and whether the target still exists.
        /// </summary>
        internal static WindowLayoutReopen DecideReopen(WindowLayoutTarget remembered, WindowLayoutTarget current,
            bool targetExists)
        {
            if (!remembered.HasTarget)
                return string.IsNullOrEmpty(remembered.Kind) ? WindowLayoutReopen.ShowAsIs : WindowLayoutReopen.SkipNoTarget;
            if (!targetExists)
                return WindowLayoutReopen.SkipTargetGone;
            return remembered.SameTargetAs(current) ? WindowLayoutReopen.ShowAsIs : WindowLayoutReopen.Reopen;
        }

        /// <summary>
        /// A target window's reopen (the Mission Log, Route History and Profile): decides with
        /// <see cref="DecideReopen"/>, then raises the window as it is or opens it again on
        /// the remembered target. Null when it opened, else the reason it stays closed.
        /// </summary>
        internal static string ApplyReopen(WindowLayoutTarget remembered, WindowLayoutTarget current,
            bool targetExists, Action raiseAsIs, Action openOnRemembered)
        {
            switch (DecideReopen(remembered, current, targetExists))
            {
                case WindowLayoutReopen.ShowAsIs:
                    raiseAsIs();
                    return null;
                case WindowLayoutReopen.Reopen:
                    openOnRemembered();
                    return null;
                case WindowLayoutReopen.SkipTargetGone:
                    return "target-gone";
                default:
                    return "no-target";
            }
        }

        /// <summary>Remembers <paramref name="snapshot"/> as the layout of <paramref name="mode"/>'s
        /// windows, replacing an older one.</summary>
        internal static void Remember(UIMode mode, WindowLayoutSnapshot snapshot)
        {
            if (snapshot == null)
                return;
            remembered[mode] = snapshot;
        }

        /// <summary>Takes the remembered layout of <paramref name="mode"/>: a show uses it up.</summary>
        internal static bool TryTake(UIMode mode, out WindowLayoutSnapshot snapshot)
        {
            if (remembered.TryGetValue(mode, out snapshot) && snapshot != null)
            {
                remembered.Remove(mode);
                return true;
            }
            snapshot = null;
            return false;
        }

        internal static bool HasRemembered(UIMode mode) => remembered.ContainsKey(mode);

        /// <summary>
        /// Pure over the table: reopens every remembered window at its rect. Returns how many
        /// came back; <paramref name="restored"/> and <paramref name="skipped"/> name them for
        /// the log (a skip as <c>name:reason</c>).
        /// </summary>
        internal static int Restore(WindowLayoutSnapshot snapshot, IList<LayoutWindow> windows,
            List<string> restored, List<string> skipped)
        {
            int count = 0;
            if (snapshot == null || windows == null)
                return 0;
            for (int i = 0; i < snapshot.Windows.Count; i++)
            {
                WindowLayoutEntry entry = snapshot.Windows[i];
                LayoutWindow w = Find(windows, entry.Name);
                if (w == null)
                {
                    skipped?.Add(entry.Name + ":not-in-scene");
                    continue;
                }
                if (!IsReopenable(w.Name))
                {
                    skipped?.Add(entry.Name + ":never-reopened");
                    continue;
                }
                string refusal;
                try
                {
                    refusal = w.Open(entry.Target);
                    if (refusal == null && entry.HasRect && w.WriteRect != null)
                        w.WriteRect(entry.Rect);
                }
                catch (Exception ex)
                {
                    refusal = "threw-" + ex.GetType().Name;
                    ParsekLog.Warn(Tag, $"Window layout: reopen threw for window={entry.Name}: {ex.GetType().Name}: {ex.Message}");
                }
                if (refusal != null)
                {
                    skipped?.Add(entry.Name + ":" + refusal);
                    continue;
                }
                restored?.Add(entry.Name + (entry.HasRect ? "@" + FormatRect(entry.Rect) : ""));
                count++;
            }
            return count;
        }

        private static LayoutWindow Find(IList<LayoutWindow> windows, string name)
        {
            for (int i = 0; i < windows.Count; i++)
                if (windows[i] != null && string.Equals(windows[i].Name, name, StringComparison.Ordinal))
                    return windows[i];
            return null;
        }

        /// <summary>The remembered windows for the log: <c>name@x,y,w,h</c> each, or <c>-</c>.</summary>
        internal static string FormatWindows(WindowLayoutSnapshot snapshot)
        {
            if (snapshot == null || snapshot.Windows.Count == 0)
                return "-";
            var sb = new StringBuilder();
            for (int i = 0; i < snapshot.Windows.Count; i++)
            {
                WindowLayoutEntry e = snapshot.Windows[i];
                if (i > 0) sb.Append(';');
                sb.Append(e.Name);
                if (e.HasRect)
                    sb.Append('@').Append(FormatRect(e.Rect));
                if (e.Target.HasTarget)
                    sb.Append('[').Append(e.Target.Kind).Append(' ').Append(e.Target.TargetId).Append(']');
            }
            return sb.ToString();
        }

        internal static string FormatList(List<string> names)
        {
            return names == null || names.Count == 0 ? "-" : string.Join(";", names.ToArray());
        }

        internal static string FormatRect(Rect r)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return r.x.ToString("F0", ic) + "," + r.y.ToString("F0", ic) + ","
                + r.width.ToString("F0", ic) + "," + r.height.ToString("F0", ic);
        }

        internal static string FormatPosition(Vector2 p)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return p.x.ToString("F0", ic) + "," + p.y.ToString("F0", ic);
        }

        internal static void ResetForTesting()
        {
            remembered.Clear();
        }
    }
}
