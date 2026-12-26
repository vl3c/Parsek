using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>What one look at KSP's cheat switches and six of its game settings found.</summary>
    internal sealed class CheatOptionsLook
    {
        /// <summary>The switches that are on, of <see cref="CheatOptionsWatch.Switches"/>.</summary>
        internal readonly HashSet<string> On = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>By <see cref="CheatOptionsWatch.Settings"/>; null without a game.</summary>
        internal bool[] Values;
        /// <summary>Whose settings they are: another load of the game has others.</summary>
        internal object Game;
    }

    /// <summary>
    /// The stock cheat switches a race flight is marked by, and the settings that the debug menu's Difficulty page
    /// can change (multiplayer design 7.12, plan R3E-09). None of them has an event or an entry point of its own
    /// that spike S9 found, so they are looked at once a second while a flight is recorded.
    ///
    /// <para>Five of the six settings are in stock's own settings window too, where a player may change them: that
    /// is a difficulty difference and no tool. So a change counts only while that window is closed.</para>
    /// </summary>
    internal sealed class CheatOptionsWatch
    {
        internal const double SecondsBetweenLooks = 1.0;
        internal const string SettingDetailPrefix = "difficulty-";

        /// <summary>
        /// Fields of <c>CheatOptions</c>. A multiplayer game keeps them off (<see cref="ParsekRaceCheatHold"/>), but
        /// not a test game or the teleport test mode, so a flight can still be marked by one.
        /// </summary>
        internal static readonly string[] Switches =
        {
            "InfinitePropellant", "InfiniteElectricity", "NoCrashDamage", "UnbreakableJoints", "IgnoreMaxTemperature",
            "IgnoreEVAConstructionMassLimit", "IgnoreKerbalInventoryLimits", "MiddleMouseClickSetPosition", "IgnoreAgencyMindsetOnContracts",
        };

        /// <summary>The other fields: a rival gains nothing by them, so they stay the player's.</summary>
        internal static readonly string[] Free =
        {
            "AllowPartClipping", "NonStrictAttachmentOrientation", "BiomesVisible", "PauseOnVesselUnpack",
        };

        internal static readonly string[] Settings =
        {
            "AllowStockVessels", "MissingCrewsRespawn", "CanRestart", "CanLeaveToEditor", "CanQuickSave", "CanQuickLoad",
        };

        /// <summary>Replaces KSP's own values.</summary>
        internal static Func<CheatOptionsLook> ReadForTesting;

        private CheatOptionsLook last;
        // Stock's settings window is open, or was since the last look.
        private bool settingsWindowOpen, settingsWindowSeen;
        private double nextLook = double.NegativeInfinity;

        /// <summary>
        /// Stock's settings window opened or closed. What it showed or changed is the new state to compare with.
        /// </summary>
        internal void NoteSettingsWindow(bool open)
        {
            settingsWindowOpen = open;
            settingsWindowSeen = true;
        }

        internal bool IsDue(double realTime)
        {
            if (realTime < nextLook)
                return false;
            nextLook = realTime + SecondsBetweenLooks;
            return true;
        }

        /// <summary>A recording starts: what is on now is on from its start, and no setting has changed yet.</summary>
        internal List<KeyValuePair<ToolKind, string>> Begin()
        {
            last = null;
            settingsWindowOpen = false;
            return Look();
        }

        /// <summary>The tools whose use shows since the last look, each kind with its detail.</summary>
        internal List<KeyValuePair<ToolKind, string>> Look()
        {
            CheatOptionsLook now = ReadForTesting != null ? ReadForTesting() : Read();
            var used = new List<KeyValuePair<ToolKind, string>>();
            foreach (string name in Diff(last?.On, now.On))
                used.Add(new KeyValuePair<ToolKind, string>(ToolKind.CheatOption, name));
            if (last != null && !settingsWindowSeen && ReferenceEquals(last.Game, now.Game))
            {
                foreach (string name in Changed(last.Values, now.Values))
                    used.Add(new KeyValuePair<ToolKind, string>(ToolKind.DebugAction, SettingDetailPrefix + name));
            }
            settingsWindowSeen = settingsWindowOpen;
            last = now;
            return used;
        }

        /// <summary>Pure: the switches that are on now and were not, in the order of <see cref="Switches"/>.</summary>
        internal static List<string> Diff(ICollection<string> previous, ICollection<string> current)
        {
            var on = new List<string>();
            foreach (string name in Switches)
            {
                if (current.Contains(name) && (previous == null || !previous.Contains(name)))
                    on.Add(name);
            }
            return on;
        }

        private static List<string> Changed(bool[] before, bool[] now)
        {
            var changed = new List<string>();
            for (int i = 0; before != null && now != null && i < Settings.Length; i++)
            {
                if (before[i] != now[i])
                    changed.Add(Settings[i]);
            }
            return changed;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static CheatOptionsLook Read()
        {
            var look = new CheatOptionsLook();
            bool[] on =
            {
                CheatOptions.InfinitePropellant, CheatOptions.InfiniteElectricity, CheatOptions.NoCrashDamage, CheatOptions.UnbreakableJoints,
                CheatOptions.IgnoreMaxTemperature, CheatOptions.IgnoreEVAConstructionMassLimit, CheatOptions.IgnoreKerbalInventoryLimits,
                CheatOptions.MiddleMouseClickSetPosition, CheatOptions.IgnoreAgencyMindsetOnContracts,
            };
            for (int i = 0; i < Switches.Length; i++)
            {
                if (on[i])
                    look.On.Add(Switches[i]);
            }
            GameParameters parameters = HighLogic.CurrentGame?.Parameters;
            if (parameters == null)
                return look;
            look.Game = parameters;
            look.Values = new[]
            {
                parameters.Difficulty.AllowStockVessels, parameters.Difficulty.MissingCrewsRespawn, parameters.Flight.CanRestart,
                parameters.Flight.CanLeaveToEditor, parameters.Flight.CanQuickSave, parameters.Flight.CanQuickLoad,
            };
            return look;
        }

        internal static void ResetForTesting()
        {
            ReadForTesting = null;
        }
    }
}
