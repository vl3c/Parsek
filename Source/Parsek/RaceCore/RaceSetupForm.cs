using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What the creator of a race typed and picked on the Create pages (multiplayer plan R1-15). It
    /// outlives the windows, because Escape closes any popup. The type of game and the difficulty are
    /// stock objects and stay in the dialog.
    /// </summary>
    internal sealed class RaceSetupForm
    {
        private readonly string[] installed;
        private readonly List<string> counted;

        internal string RaceName = "";
        internal string DisplayName = "";
        internal string SharedFolder = "";
        internal string End = "";
        internal int Look;
        /// <summary>Off at first (owner, 2026-11-15); only stock's difficulty panel turns it on (owner, 2026-12-29).</summary>
        internal bool AlternateSites;
        internal bool NoRetakes;
        /// <summary>
        /// Whether players whose KSP differs from the game's may play without scoring (owner, 2026-12-24). Off at first
        /// (owner, 2026-12-29); a file that does not say still means on (<see cref="RaceManifest.AllowUnscoredPlay"/>).
        /// </summary>
        internal bool AllowUnscoredPlay;
        /// <summary>On at first (owner, 2026-12-26).</summary>
        internal bool AllowTeleportTest = true;

        /// <summary>The gameplay mods of this install, in the order the page lists them: the game's mods, all of them (owner, 2026-12-29).</summary>
        internal readonly List<RaceInstalledMod> Mods;

        /// <summary>The sets this install has are ticked at first (owner, 2026-12-22).</summary>
        internal RaceSetupForm(string[] installedPartSets, List<RaceInstalledMod> installedMods)
        {
            Mods = installedMods.FindAll(m => m.IsGameplay && !m.IsTestTool);
            installed = installedPartSets;
            counted = new List<string>(installedPartSets);
        }

        /// <summary>The other launch sites come with it, for everybody in the race.</summary>
        internal bool HasMakingHistory => Array.IndexOf(installed, RacePartSets.MakingHistory) >= 0;

        /// <summary>
        /// The switch is stock's, in the difficulty panel: the value it closes with is this one (design 7.2). Without the expansion the panel does not draw the switch, and its presets can
        /// still turn it on.
        /// </summary>
        internal void TakeFromPanel(bool allowOtherLaunchSites)
        {
            AlternateSites = HasMakingHistory && allowOtherLaunchSites;
        }

        internal bool Counts(string set)
        {
            return counted.Contains(set);
        }

        internal void SetCounts(string set, bool counts)
        {
            counted.Remove(set);
            if (counts)
                counted.Add(set);
        }

        /// <summary>The set's name, and what is odd about the choice: it is final.</summary>
        internal string PartSetLabel(string set)
        {
            string name = RaceSetupText.PartSet(set);
            if (Array.IndexOf(installed, set) < 0)
                return name + "\n(not installed)";
            return Counts(set) ? name : name + "\n(installed, earns no points)";
        }

        /// <summary>The mod's name, its version and its parts.</summary>
        internal static string ModLabel(RaceInstalledMod mod)
        {
            return RaceModCheck.WithVersion(mod)
                + (mod.Parts == 0 ? "" : mod.Parts == 1 ? " (1 part)" : " (" + RaceSetupText.Number(mod.Parts) + " parts)");
        }

        /// <summary>False with the line the page shows, for an end that does not read; every other check is the setup's own.</summary>
        internal bool TryRequest(out RaceCreateRequest request, out string problem)
        {
            DateTime? end;
            request = null;
            problem = RaceSetupText.TryReadEnd(End, out end) ? null : RaceSetupText.EndUnreadable;
            if (problem != null)
                return false;
            request = new RaceCreateRequest
            {
                RaceName = RaceName,
                DisplayName = DisplayName,
                Look = Look,
                SharedFolderPath = SharedFolder,
                AlternateSites = AlternateSites,
                PartSets = counted.ToArray(),
                EndRealTime = end,
                NoRetakes = NoRetakes,
                AllowUnscoredPlay = AllowUnscoredPlay,
                AllowTeleportTest = AllowTeleportTest,
            };
            return true;
        }
    }
}
