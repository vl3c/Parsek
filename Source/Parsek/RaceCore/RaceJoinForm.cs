using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// The Join pages (multiplayer plan R1-17): what the player typed and picked, and what the shared
    /// folder showed when it was last read. The join reads the folder again and decides by that.
    /// Every text of another player is cleaned, and shown as typed (<see cref="RaceText.TypedName"/>).
    /// </summary>
    internal sealed class RaceJoinForm
    {
        private RaceJoinView view;
        private RaceModDiff mods;
        private string[] missingPartSets, uncountedPartSets;
        private List<string> otherModVersions, missingMods, extraMods;
        private List<PlayerManifest> settled;

        internal string SharedFolder = "";
        internal string DisplayName = "";
        internal int Look { get; private set; }
        internal bool JoinAnyway;

        /// <summary>The mods of the game that the rules name; a table can list a thousand.</summary>
        internal const int ModsNamed = 60;

        /// <summary>The players who can be started over as, in the order they joined.</summary>
        internal List<PlayerManifest> Players { get; private set; }

        internal void Show(RaceJoinView read, RaceInstall install)
        {
            // Another game, or the missing player is there now: the answer was for what he saw.
            if (view == null || view.Race.RaceId != read.Race.RaceId || !read.Folders.StillArriving)
                JoinAnyway = false;
            view = read;
            mods = RaceModDiff.Compare(read.Race.ModList, install.ModList);
            otherModVersions = RaceModCheck.OtherVersions(read.Mods, install.Mods);
            missingMods = RaceModCheck.Missing(read.Mods, install.Mods);
            extraMods = RaceModCheck.Extra(read.Mods, install.Mods);
            missingPartSets = Array.FindAll(read.Race.PartSets, set => Array.IndexOf(install.PartSets, set) < 0);
            uncountedPartSets = Array.FindAll(install.PartSets, set => Array.IndexOf(read.Race.PartSets, set) < 0);
            List<PlayerManifest> ignored;
            Players = RaceSlots.RacePlayers(read.Folders.Players, out ignored);
            // As the join sees them, so the page never offers what the join refuses.
            settled = RaceSlots.Settle(read.Folders.Players);
            if (WhoHasLook(Look) != null)
                Look = Math.Max(0, RaceSlots.FirstFreeLook(settled));
        }

        internal string GameName => view.Race.TitleOf(RaceText.TypedGameName(view.Race.Name));

        internal bool IsFull => view.Folders.IsFull;

        /// <summary>Somebody's seat, color and suit are not known yet; he may join all the same.</summary>
        internal bool StillArriving => !IsFull && view.Folders.StillArriving;

        internal bool CanJoin => !IsFull && (!StillArriving || JoinAnyway);

        internal int PlayersFound => view.Folders.Players.Count;

        /// <summary>A look somebody has is never picked, whatever the page's tiles say.</summary>
        internal void Pick(int look)
        {
            if (WhoHasLook(look) == null)
                Look = look;
        }

        /// <summary>The name of the player with this look; null when it is free.</summary>
        internal string WhoHasLook(int look)
        {
            PlayerManifest player = settled.Find(p => p.Look == look);
            return player == null ? null : RaceText.TypedName(player.DisplayName);
        }

        /// <summary>The type of game and when it ends, the rules, the game's mods, the parts that count, and what changing them does.</summary>
        internal string Rules(Func<string, string> modeText)
        {
            RaceManifest race = view.Race;
            string rules = modeText(race.GameMode) + ". " + RaceSetupText.Ends(view.EndRealTime);
            if (race.NoRetakes)
                rules += " No retakes.";
            rules += race.AllowTeleportTest ? " " + RaceSetupText.TeleportAllowed : " " + RaceSetupText.TeleportOff;
            if (race.AlternateSites)
                rules += " With the other launch sites.";
            var sets = new List<string> { "the base game" };
            foreach (string set in race.PartSets)
                sets.Add(RaceSetupText.PartSet(set));
            if (view.Mods.Count > 0)
            {
                sets.Add("the mods of this game");
                rules += "\nMods of this game: " + RaceSetupText.Few(view.Mods.Select(RaceModCheck.WithVersion).ToArray(), ModsNamed) + ".";
            }
            return rules + "\nParts that count: " + string.Join(", ", sets.ToArray()) + ".\n" + (race.AllowUnscoredPlay
                ? "A KSP with other gameplay mods, another tech tree or changed parts can play, without scoring."
                : "A KSP with other gameplay mods, another tech tree or changed parts cannot play.");
        }

        /// <summary>What a joiner should know before he does.</summary>
        internal List<string> Notes()
        {
            var notes = new List<string>();
            if (missingMods.Count + extraMods.Count > 0)
                notes.Add((view.Race.AllowUnscoredPlay ? "You will not score." : "You cannot join.")
                    + (missingMods.Count > 0 ? " Gameplay mods of this game that you do not have: " + RaceSetupText.Few(missingMods) + "." : "")
                    + (extraMods.Count > 0 ? " Gameplay mods of yours that are not in it: " + RaceSetupText.Few(extraMods) + "." : ""));
            else
                notes.Add("You have exactly the gameplay mods of this game.");
            foreach (string set in missingPartSets)
                notes.Add(RaceSetupText.PartSet(set) + " counts in this game and you do not have it: you can still join, with fewer parts.");
            foreach (string set in uncountedPartSets)
                notes.Add(RaceSetupText.PartSet(set) + " does not count in this game and you have it: a ship with one of its parts on board earns no points.");
            if (view.Race.NoRetakes && Players.Exists(p => p.HasShared))
                notes.Add("The others may have flown already, and there are no retakes: you can be 1st only where nobody has been yet.");
            if (otherModVersions.Count > 0)
                notes.Add("Other versions of this game's mods: " + RaceSetupText.Few(otherModVersions)
                    + ". You can play; parts with other values do not score.");
            if (mods.Missing.Count > 0)
                notes.Add("Mods you do not have: " + RaceSetupText.Few(mods.Missing) + ".");
            if (mods.Extra.Count > 0)
                notes.Add("Mods only you have: " + RaceSetupText.Few(mods.Extra) + ".");
            if (mods.Changed.Count > 0)
                notes.Add("Mods in another version: " + RaceSetupText.Few(mods.Changed) + ".");
            return notes;
        }

        /// <summary>
        /// Where the player will be. Not a promise: somebody who joins at the same moment can take it,
        /// and then the join, or later the rule for two players at one site, gives him the next.
        /// </summary>
        internal string Site()
        {
            int slot = RaceSlots.FirstFreeSlot(settled);
            return IsFull || slot < 0 ? RaceSetupText.Reasons[RaceSetupReasons.RaceFull] + " You can only start over as one of these players."
                : "You will have " + RaceSetupText.PlaceOfSlot(slot) + ".";
        }

        internal RaceJoinRequest Request()
        {
            return new RaceJoinRequest
            {
                SharedFolderPath = SharedFolder,
                DisplayName = DisplayName,
                Look = Look,
                JoinAnyway = JoinAnyway,
            };
        }

        internal RaceJoinRequest StartOverRequest(PlayerManifest player)
        {
            return new RaceJoinRequest { SharedFolderPath = SharedFolder, StartOverPlayerId = player.PlayerId };
        }

        /// <summary>What starting over as the player costs, for the question before it (design 7.2).</summary>
        internal static string StartOverWarning(PlayerManifest player)
        {
            string name = RaceText.TypedName(player.DisplayName);
            return "You get a new save with the space center, color and suit of " + name + ".\n\n"
                + (player.HasShared
                    ? "Everything " + name + " has flown so far leaves the game, for every player. To go on with the old save instead, use Continue a game."
                    : name + " has not synced a flight yet, so nothing is lost.");
        }
    }
}
