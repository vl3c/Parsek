using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Keeps a Parsek dialog in front of the Parsek windows.
    ///
    /// <para>Every Parsek confirm and message dialog is a stock <see cref="PopupDialog"/>,
    /// which lives on KSP's uGUI canvas. Every Parsek window is IMGUI, and Unity draws
    /// IMGUI after the canvas, so a window always paints over a dialog: there is no draw
    /// order that puts a uGUI dialog in front of an IMGUI window. The Parsek windows
    /// therefore step aside while a Parsek dialog stands, the same way they do for the
    /// stock pause menu (<see cref="PauseMenuGate"/>), and come back the frame it
    /// closes.</para>
    ///
    /// <para>"Parsek dialog" is a live, active popup whose <see cref="MultiOptionDialog"/>
    /// name starts with <see cref="ParsekDialogNamePrefix"/>, which every Parsek spawn
    /// site carries (<c>ParsekDialogNamePrefixSourceGateTests</c>). The small ghost
    /// context menus opened at the cursor (<see cref="CursorMenuDialogNames"/>) are not
    /// dialogs: they close on any click elsewhere, and hiding every window for one would
    /// read as the windows vanishing on a map click.</para>
    ///
    /// <para>The answer is computed once per frame, so the Layout and Repaint passes of
    /// one frame always agree.</para>
    /// </summary>
    internal static class ParsekDialogGate
    {
        internal const string Tag = "UI";

        /// <summary>The prefix every Parsek-owned <see cref="MultiOptionDialog"/> name
        /// carries.</summary>
        internal const string ParsekDialogNamePrefix = "Parsek";

        /// <summary>The Parsek popups that are cursor-anchored context menus, not dialogs.
        /// Each is a literal at its spawn site (<c>ParsekDialogGateTests</c> pins
        /// that).</summary>
        internal static readonly string[] CursorMenuDialogNames =
        {
            "ParsekFlightGhostMarkerMenu",
            "ParsekGhostIconMenu",
            "ParsekTrackingStationGhostMenu",
        };

        /// <summary>Test-only override for the live popup scan: returns the names of the
        /// popups standing now. Production leaves it null.</summary>
        internal static Func<IList<string>> OpenPopupNamesProbeForTesting;

        /// <summary>Test-only override for the frame clock. Production leaves it
        /// null.</summary>
        internal static Func<int> FrameProbeForTesting;

        private static int cachedFrame = -1;
        private static string cachedDialogName;
        private static string lastLoggedDialogName;

        /// <summary>True when a live dialog's name belongs to Parsek.</summary>
        internal static bool IsParsekDialogName(string name)
            => !string.IsNullOrEmpty(name)
               && name.StartsWith(ParsekDialogNamePrefix, StringComparison.Ordinal);

        /// <summary>True when a Parsek dialog (not a cursor menu) with this name should
        /// keep the Parsek windows hidden.</summary>
        internal static bool HidesParsekWindows(string name)
        {
            if (!IsParsekDialogName(name))
                return false;
            for (int i = 0; i < CursorMenuDialogNames.Length; i++)
            {
                if (string.Equals(CursorMenuDialogNames[i], name, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        /// <summary>The first popup name in <paramref name="openNames"/> that hides the
        /// Parsek windows, or null.</summary>
        internal static string FindHidingDialog(IList<string> openNames)
        {
            if (openNames == null)
                return null;
            for (int i = 0; i < openNames.Count; i++)
            {
                if (HidesParsekWindows(openNames[i]))
                    return openNames[i];
            }
            return null;
        }

        /// <summary>
        /// True while a Parsek dialog stands, so the Parsek windows are not drawn this
        /// frame. Logs once when the windows step aside and once when they return.
        /// </summary>
        internal static bool IsParsekDialogOpen()
        {
            int frame = ReadFrame();
            if (frame != cachedFrame)
            {
                cachedFrame = frame;
                cachedDialogName = FindHidingDialog(ReadOpenPopupNames());
                LogTransition(cachedDialogName);
            }
            return cachedDialogName != null;
        }

        private static void LogTransition(string dialogName)
        {
            if (string.Equals(dialogName, lastLoggedDialogName, StringComparison.Ordinal))
                return;
            if (dialogName != null)
                ParsekLog.Info(Tag, "Parsek windows hidden while a Parsek dialog is open: dialog=" + dialogName);
            else
                ParsekLog.Info(Tag, "Parsek windows shown again: dialog closed=" + lastLoggedDialogName);
            lastLoggedDialogName = dialogName;
        }

        private static int ReadFrame()
        {
            Func<int> probe = FrameProbeForTesting;
            return probe != null ? probe() : ReadUnityFrameCountCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadUnityFrameCountCore()
        {
            return Time.frameCount;
        }

        private static IList<string> ReadOpenPopupNames()
        {
            Func<IList<string>> probe = OpenPopupNamesProbeForTesting;
            if (probe != null)
                return probe();
            try
            {
                return ReadLivePopupNamesCore();
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited(Tag, "dialog-gate-probe-failure",
                    "PopupDialog scan failed: " + ex.GetType().Name + ": " + ex.Message, 5.0);
                return null;
            }
        }

        /// <summary>
        /// The names of the live, active popups in stock's own popup list (the list
        /// <see cref="PopupDialog.CheckForOpenDialogs"/> walks, with the same alive and
        /// active test).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IList<string> ReadLivePopupNamesCore()
        {
            FieldInfo field = typeof(PopupDialog).GetField("instantiatedPopUps",
                BindingFlags.NonPublic | BindingFlags.Static);
            var popups = field != null ? field.GetValue(null) as List<PopupDialog> : null;
            if (popups == null || popups.Count == 0)
                return null;
            List<string> names = null;
            for (int i = 0; i < popups.Count; i++)
            {
                PopupDialog popup = popups[i];
                if (popup == null || !popup.gameObject.activeInHierarchy)
                    continue;
                MultiOptionDialog dialog = popup.dialogToDisplay;
                if (dialog == null)
                    continue;
                if (names == null) names = new List<string>();
                names.Add(dialog.name);
            }
            return names;
        }

        internal static void ResetForTesting()
        {
            OpenPopupNamesProbeForTesting = null;
            FrameProbeForTesting = null;
            cachedFrame = -1;
            cachedDialogName = null;
            lastLoggedDialogName = null;
        }
    }
}
