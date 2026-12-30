using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Whether a KRASH practice flight runs in the loaded game (design-teleport-test-mode.md
    /// section 14). KRASH writes its own save, flies the ship in the player's real game and loads
    /// that save back when the practice ends; its scenario module keeps a flag in every save made
    /// meanwhile. Parsek reads the flag from the loaded game's stored scenario data, never from
    /// the mod's live objects: stock keeps the data of a module whose mod was removed, so a save
    /// made in a practice still answers for itself, and no reference to the mod is needed.
    /// Read from KRASH 0.5.34.2 (<c>KRASHPersistent.cs</c>).
    /// </summary>
    internal static class KrashPractice
    {
        internal const string ModName = "KRASH";
        internal const string AssemblyName = "KRASH";
        internal const string ScenarioModuleName = "KRASHPersistent";
        internal const string ScenarioTypeName = "KRASH.KRASHPersistent";
        internal const string ActiveKey = "shelterSimulationActive";

        /// <summary>Pure: whether the stored scenario data hold a running practice flight.</summary>
        internal static bool IsRunning(IList<ProtoScenarioModule> scenarios)
        {
            if (scenarios == null)
                return false;
            for (int i = 0; i < scenarios.Count; i++)
            {
                ProtoScenarioModule proto = scenarios[i];
                if (proto != null && string.Equals(proto.moduleName, ScenarioModuleName, StringComparison.Ordinal))
                    return IsRunning(proto.GetData());
            }
            return false;
        }

        /// <summary>Pure: whether KRASH's own scenario node says a practice flight runs.</summary>
        internal static bool IsRunning(ConfigNode krashNode)
        {
            string value = krashNode != null ? krashNode.GetValue(ActiveKey) : null;
            bool running;
            return value != null && bool.TryParse(value.Trim(), out running) && running;
        }

        /// <summary>
        /// Whether a practice flight runs in the game being loaded. A read that throws answers
        /// false, so a changed KRASH never keeps Parsek off.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsRunningInLoadedGame()
        {
            try
            {
                return IsRunning(HighLogic.CurrentGame != null ? HighLogic.CurrentGame.scenarios : null);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(OffTimelineMode.Tag, "KRASH practice flag read threw " + ex.GetType().Name + ": "
                    + ex.Message + "; treated as no practice flight");
                return false;
            }
        }

        /// <summary>
        /// Pure: the clock to put back in a scene that keeps the last flight's (the editor), or
        /// NaN when it stands. Stock dates the loaded game by its flight state, but the editor
        /// never sets the clock from it (<c>Game.Load</c> loads the flight state only where
        /// <c>HighLogic.LoadedSceneHasPlanetarium</c>), so after a practice or stock's Revert to VAB / SPH
        /// the clock would still read the end of that flight, in the editor and in the OnLoad of the Space
        /// Center after it (todo EDITOR-CLOCK-LATE-AFTER-REVERT).
        /// </summary>
        internal static double ResolveEditorClock(GameScenes scene, double loadedSaveUT, double clockUT)
        {
            if (scene != GameScenes.EDITOR || double.IsNaN(loadedSaveUT) || double.IsInfinity(loadedSaveUT)
                || loadedSaveUT < 0.0 || loadedSaveUT == clockUT)
                return double.NaN;
            return loadedSaveUT;
        }

        // The clock runs on between the save made on the way into the editor and its load: not worth a line.
        private const double QuietClockStepSeconds = 1.0;

        /// <summary>Puts the loaded save's clock back (<see cref="ResolveEditorClock"/>), on every load into the
        /// editor.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RestoreEditorClock(GameScenes scene, double loadedSaveUT)
        {
            // The field, not GetUniversalTime: KSPCommunityFixes makes that answer from the loaded
            // save in the editor, which hides the clock the Space Center's OnLoad still reads.
            Planetarium planetarium = Planetarium.fetch;
            if (planetarium == null)
                return;
            double before = planetarium.time;
            double target = ResolveEditorClock(scene, loadedSaveUT, before);
            if (double.IsNaN(target))
                return;
            Planetarium.SetUniversalTime(target);
            var ic = CultureInfo.InvariantCulture;
            string line = "Editor clock put back to the loaded save's: "
                + before.ToString("F2", ic) + " -> " + target.ToString("F2", ic);
            if (Math.Abs(before - target) < QuietClockStepSeconds)
                ParsekLog.Verbose(OffTimelineMode.Tag, line);
            else
                ParsekLog.Info(OffTimelineMode.Tag, line);
        }
    }
}
