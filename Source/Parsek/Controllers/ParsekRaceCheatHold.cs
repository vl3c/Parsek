using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using KSP.UI.Screens.DebugToolbar.Screens;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using KSP.UI.Screens.DebugToolbar.Screens.Resources;

namespace Parsek
{
    /// <summary>
    /// KSP's cheats are off in a multiplayer game (design 7.12, plan R7-03, owner 2026-12-26). Every scene of the
    /// save switches off what is on (<see cref="Sweep"/>), and the debug menu's controls are refused there
    /// (<c>RaceCheatBlockPatches</c>). By <see cref="RaceGate.HasRaceMark"/>: a save whose Parsek is off after a
    /// failed load is still played on and shared later.
    ///
    /// <para>Two kinds of game keep the cheats: a test game, whose lanes need them, and the teleport test mode,
    /// which plays a copy that is thrown away and puts the switches back at its end
    /// (<see cref="CheatSwitchMemory"/>).</para>
    ///
    /// <para>What is switched off stays off: <c>CheatOptions</c> are plain static fields that no load resets, so
    /// a single-player save opened afterwards finds them off, and its own debug menu switches them on again.</para>
    /// </summary>
    internal static class ParsekRaceCheatHold
    {
        private const string Tag = "Race";

        internal const string RefusedMessage = "KSP's cheats are off in a multiplayer game.";
        internal const string SwitchedOffMessage = "KSP's cheats were on. They are off in this multiplayer game.";
        private const float MessageSeconds = 5f;

        /// <summary>A dragged slider asks every frame.</summary>
        private const long SameControlMilliseconds = 2000;

        /// <summary>Replaces the race file's answer: the in-game cell runs in a test game.</summary>
        internal static bool? TestGameForTesting;

        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static string lastControl;
        private static long lastRefusal;

        /// <summary>The current game keeps KSP's cheats off. A race file that does not read counts as a normal game's.</summary>
        internal static bool Applies => RaceGate.HasRaceMark && !IsTestGame && !ParsekGameModeGate.IsOffTimelineForCurrentSave(out _);

        private static bool IsTestGame => TestGameForTesting ?? RaceSession.Current?.Manifest?.TestGame ?? false;

        /// <summary>
        /// Switches off every blocked switch that is on, disarms the object thrower and switches the heat of
        /// drills and converters back on, and says so once. Returns the names of what it changed.
        /// </summary>
        internal static List<string> Sweep(string site)
        {
            var changed = new List<string>();
            if (!Applies)
                return changed;
            foreach (string name in CheatOptionsWatch.Switches)
            {
                FieldInfo field = typeof(CheatOptions).GetField(name);
                if (!(bool)field.GetValue(null))
                    continue;
                field.SetValue(null, false);
                changed.Add(name);
            }
            if (DebugActions.ThrowerArmed && Try("object thrower", DisarmThrower))
                changed.Add(DebugActions.ObjectThrower);
            if (DebugActions.HeatOff)
            {
                DebugActions.ForgetHeatPress(false);
                Try("heat switch", () => CheatSwitchMemory.WriteHeat(true));
                changed.Add(DebugActions.HeatGeneration);
            }
            if (changed.Count == 0)
                return changed;
            Try("debug menu", ShowSwitchesAsTheyAre);
            ParsekLog.Info(Tag, "Cheats switched off: names=" + string.Join(",", changed) + " at=" + site);
            ParsekLog.ScreenMessage(SwitchedOffMessage, MessageSeconds);
            return changed;
        }

        /// <summary>Tells the player and the log that a control did nothing.</summary>
        internal static void Refuse(string control)
        {
            long now = Clock.ElapsedMilliseconds;
            bool repeated = control == lastControl && now - lastRefusal < SameControlMilliseconds;
            lastControl = control;
            lastRefusal = now;
            if (repeated)
                return;
            ParsekLog.Info(Tag, "Cheat refused: control=" + control);
            ParsekLog.ScreenMessage(RefusedMessage, MessageSeconds);
        }

        /// <summary>The game's creator switched the teleport test mode off. It holds in a test game too.</summary>
        internal static bool TeleportIsOff => RaceGate.HasRaceMark && !RaceGate.CurrentLink.AllowTeleportTest;

        /// <summary>A multiplayer game Parsek is off in: a teleport could not leave it for a copy.</summary>
        internal static bool RaceWithoutParsek => RaceGate.HasRaceMark && ParsekGameModeGate.IsInertForCurrentGame;

        private static bool Try(string what, Action action)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception ex)
            {
                // Headless there is no widget to find.
                ParsekLog.Verbose(Tag, "Cheats: " + what + " not reached: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        // The debug menu keeps its pages while it is closed, so inactive ones are looked for too.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DisarmThrower()
        {
            foreach (CheatsObjectThrower thrower in UnityEngine.Resources.FindObjectsOfTypeAll<CheatsObjectThrower>())
                // Stock's own handler disarms it and tells DebugActions.
                if (thrower.armedToggle != null && thrower.armedToggle.isOn)
                    thrower.armedToggle.isOn = false;
        }

        /// <summary>A stock switch reads its value once, when its page is made (decompiled <c>DebugScreenToggle.Awake</c>).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ShowSwitchesAsTheyAre()
        {
            foreach (DebugScreenToggle shown in UnityEngine.Resources.FindObjectsOfTypeAll<DebugScreenToggle>())
                if (shown.toggle != null && Array.IndexOf(CheatOptionsWatch.Switches, shown.GetType().Name) >= 0)
                    shown.toggle.SetIsOnWithoutNotify(false);
            if (ResourceSetup.Instance == null)
                return;
            foreach (ScreenResources page in UnityEngine.Resources.FindObjectsOfTypeAll<ScreenResources>())
                if (page.heatGenerationToggle != null)
                    page.heatGenerationToggle.SetIsOnWithoutNotify(ResourceSetup.Instance.ResConfig.HeatEnabled);
        }

        internal static void ResetForTesting()
        {
            TestGameForTesting = null;
            lastControl = null;
        }
    }
}
