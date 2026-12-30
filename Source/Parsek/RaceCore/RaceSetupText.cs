using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The words of the Create and Join pages (multiplayer plan R1-15, R1-17), as a player reads them.
    /// A stock popup shows no hover text, so each stands on the page itself.
    /// </summary>
    internal static class RaceSetupText
    {
        /// <summary>
        /// The first lines of the Create and the Join page (owner, 2026-12-26: "we need to explain it clearly in the
        /// first lines"; shorter since 2026-12-29). A folder no program shares looks like any other, so this is said and nothing is refused.
        /// </summary>
        internal const string ConnectCreate = "Every player needs the same folder, synced by a program such as Dropbox, OneDrive, Google Drive or Syncthing.";
        internal const string ConnectJoin = ConnectCreate + " The creator of the game shares it with you in that program.";
        /// <summary>Short enough for one line of a page.</summary>
        internal const string HowToWin = "First to a milestone is the earliest by game date: rewind and fly earlier to win.";
        internal const string StayOnThisPc = "Set this folder to always stay on this PC.";
        internal const string FolderReady = "This folder is ready.";
        internal const string PlayWithoutAMod = "To play without one, remove it from GameData before you create the game.";
        internal const string NoGameplayMods = "This KSP has no gameplay mods, so only players without gameplay mods score.";
        internal const string NeverListed = "Mods that only change looks or show information are not listed: everyone may have them.";
        /// <summary>The two answers to who can play (owner, 2026-12-24), the strict one first (owner, 2026-12-29).</summary>
        /// <summary>What "No retakes" does, as it is set (owner, 2026-12-29).</summary>
        internal static string NoRetakesMeans(bool on)
        {
            return on
                ? "Once your rival hits a milestone or achievement first, it is theirs! Rewinding and flying earlier cannot take back first place. "
                    + "Players who join later can only be first where nobody has been yet."
                : "Once your rival hits a milestone or achievement first, rewinding and flying earlier can take back first place! "
                    + "This allows players who joined later to compete.";
        }

        internal const string OthersRefused = "Only players with exactly these mods can play";
        internal const string OthersUnscored = "Others can play too, but do not score";
        internal const string OthersMeans = "Others are players with more or fewer gameplay mods, or with a changed tech tree, parts or physics. Everyone needs the same planets.";
        private const string SamePlanets = " All players need the same planets.";
        private const string OtherKsp = "This KSP is not the one this game was made for:";
        private const string NotCompared = "Parsek could not compare this KSP with the one this game was made for:";
        internal const string NoEnd = "The game never ends.";
        internal const string EndUnreadable = "Write the end like this: 2027-01-31 20:00. Leave it empty for a game that never ends.";
        private const string Again = " Wait until your sync program has finished, then check again.";
        private const string UpdateParsek = " Update Parsek to join it.";
        private const string NothingLeft = " Nothing was left behind.";

        /// <summary>Stands in the empty field of a player's name.</summary>
        internal static readonly string PlayerNameLimit =
            RaceText.MaxPlayerNameLength.ToString(CultureInfo.InvariantCulture) + " characters at most";
        private static readonly string GameNameLimit =
            RaceText.MaxGameNameLength.ToString(CultureInfo.InvariantCulture) + " characters at most.";

        private static readonly string[] EndDateForms = { "yyyy-M-d H:mm", "yyyy-M-d" };

        /// <summary>One line for each token of <see cref="RaceSetupReasons.All"/>.</summary>
        internal static readonly Dictionary<string, string> Reasons = new Dictionary<string, string>
        {
            { RaceSetupReasons.RaceNamePrefix + RaceNames.Empty, "Give the game a name." },
            { RaceSetupReasons.RaceNamePrefix + RaceNames.TooLong, "The name of the game is too long: " + GameNameLimit },
            { RaceSetupReasons.RaceNamePrefix + RaceNames.Characters, "The name of the game cannot have { } or // in it." },
            { RaceSetupReasons.RaceNamePrefix + RaceNames.Invisible, "The name of the game has an invisible character in it. Type it again." },
            { RaceSetupReasons.DisplayNamePrefix + RaceNames.Empty, "Type your name." },
            { RaceSetupReasons.DisplayNamePrefix + RaceNames.TooLong, "Your name is too long: " + PlayerNameLimit + "." },
            { RaceSetupReasons.DisplayNamePrefix + RaceNames.Characters, "Your name cannot have { } or // in it." },
            { RaceSetupReasons.DisplayNamePrefix + RaceNames.Invisible, "Your name has an invisible character in it. Type it again." },
            { RaceSetupReasons.DisplayNamePrefix + RaceNames.Reserved, "Your name cannot be Ghost: your own replays are called that." },
            { RaceSetupReasons.LookInvalid, "Pick your color and your suit." },
            { RaceSetupReasons.ModeUnsupported, "This type of game cannot be played with others." },
            { RaceSetupReasons.EndDatePast, "The end you typed is already over." },
            { RaceSetupReasons.PartSetUnknown, "This game counts parts this version of Parsek does not know." + UpdateParsek },
            { RaceSetupReasons.MakingHistoryMissing, "This game uses the other launch sites. They come with Making History, which you do not have." },
            { RaceSetupReasons.DateUnitNotSecond, "This game counts time in a way this version of Parsek does not know." + UpdateParsek },
            { RaceSetupReasons.CalendarUnknown, "This game counts its days in a way this version of Parsek does not know." + UpdateParsek },
            { RaceSetupReasons.FileNotReadable, "Parsek could not write the files of this game. Try simpler names." },
            { RaceSetupReasons.FolderPathUnsafe, "Type the whole path of the folder, from the drive on: C:\\Sync\\Our game" },
            { RaceSetupReasons.FolderCharacters, "The path of the folder cannot have { } or // in it." },
            { RaceSetupReasons.FolderPathTooLong, "The path of this folder is too long. Use a folder closer to the drive." },
            { RaceSetupReasons.FolderMissing, "There is no such folder on this PC." },
            { RaceSetupReasons.FolderNotWritable, "Parsek cannot write in this folder." },
            { RaceSetupReasons.FolderUnreadable, "Parsek cannot read this folder." },
            { RaceSetupReasons.FolderHasRace, "This folder already holds a multiplayer game. Pick an empty folder, or join that game." },
            { RaceSetupReasons.FolderHasPlayers, "This folder holds the players of another game. Pick an empty folder." },
            { RaceSetupReasons.FolderNoRace, "There is no multiplayer game in this folder." + Again },
            { RaceSetupReasons.RaceUnreadable, "The game in this folder cannot be read yet." + Again },
            { RaceSetupReasons.RaceFormatNewer, "This game was made by a newer Parsek." + UpdateParsek },
            { RaceSetupReasons.DifficultyUnreadable, "The difficulty of this game cannot be read." + Again },
            { RaceSetupReasons.PlayersArriving, "The files of a player are still on their way." + Again },
            { RaceSetupReasons.RaceFull, "All four seats of this game are taken." },
            { RaceSetupReasons.DisplayNameTaken, "A player in this game already has this name. Take another one." },
            { RaceSetupReasons.LookTaken, "Somebody has this color. Pick another one." },
            { RaceSetupReasons.PlayerUnknown, "This player is not in the folder any more." + Again },
            { RaceSetupReasons.PlayerUnreadable, "The files of this player cannot be read yet." + Again },
            { RaceSetupReasons.LadderUnknown, "This game has milestones this version of Parsek does not know." + UpdateParsek },
            { RaceSetupReasons.SiteTableUnknown, "This game has space centers this version of Parsek does not know." + UpdateParsek },
            { RaceSetupReasons.ContentTableUnknown, "This game has a list of parts this version of Parsek does not know." + UpdateParsek },
            { RaceSetupReasons.ContentTableMissing, "The list of mods and parts of this game is not in the folder yet." + Again },
            { RaceSetupReasons.ModsMissing, "This game needs mods you do not have:" },
            { RaceSetupReasons.ModsNotAllowed, "This KSP has gameplay mods that are not in this game:" },
            { RaceSetupReasons.KerbinChanged, "A mod changes Kerbin in this KSP. A multiplayer game needs KSP's own Kerbin." },
            { RaceSetupReasons.ContentDiffers, OtherKsp },
            { RaceSetupReasons.ContentNotConfirmed, "This KSP is not the one this game was made for, so your flights would not score." },
            { RaceSetupReasons.InstallUnreadable, "Parsek could not read the parts and mods of this KSP. KSP.log says why." },
            { RaceSetupReasons.SavePathTooLong, "KSP lies too deep on this PC for a multiplayer save. Move it to a shorter path." },
            { RaceSetupReasons.SaveNameUnusable, "KSP cannot name a save after this game and you. Change one of the two names." },
            { RaceSetupReasons.SaveExists, "You already have a save for a game and a player with these names. Change one of them." },
            { RaceSetupReasons.Frozen, "Parsek cannot start a multiplayer game right now. Restart KSP and try again." },
            { RaceSetupReasons.SaveNotCreated, "KSP could not make your save." + NothingLeft },
            { RaceSetupReasons.SaveNotWritten, "Your save could not be written." + NothingLeft },
            { RaceSetupReasons.FolderNotWritten, "Parsek could not write in the shared folder." + NothingLeft },
            { RaceSetupReasons.SeatTaken, "Somebody else joined at the same moment. Try again." },
            { RaceSetupReasons.StartFailed, "Your save is ready, but the game did not start. Open it with Continue a game." },
        };

        /// <summary>
        /// The line for a <see cref="RaceSetupReasons"/> reason. The detail after the token is for the
        /// log, which has it already; only what was left behind, what differs from the race's tree
        /// and parts and the names of mods are told.
        /// </summary>
        internal static string ForReason(string reason)
        {
            string text;
            string token = reason.Split(' ')[0];
            if (!Reasons.TryGetValue(token, out text))
                return "This did not work: " + reason;
            if (token == RaceSetupReasons.ContentDiffers)
                return text + reason.Substring(token.Length);
            if (token == RaceSetupReasons.ModsMissing)
                return text + reason.Substring(token.Length) + ". Install them and restart KSP.";
            if (token == RaceSetupReasons.ModsNotAllowed)
                return text + reason.Substring(token.Length) + ". Remove them from GameData and restart KSP.";
            return reason.EndsWith(" " + RaceSetupReasons.LeftBehind, StringComparison.Ordinal)
                ? text.Replace(NothingLeft, "") + " Some of its files could not be removed; KSP.log names them."
                : text;
        }

        /// <summary>How many differences a text names; the others are counted.</summary>
        internal const int DifferencesShown = 3;

        /// <summary>The first differences from what the race was made for, a line each, and how many more there are.</summary>
        internal static string Describe(RaceContentDiff diff, string between = " ")
        {
            List<string> lines = diff.Differences.GetRange(0, Math.Min(DifferencesShown, diff.Differences.Count)).ConvertAll(d => Difference(d, diff.OfGameTable));
            int more = diff.Differences.Count - lines.Count;
            if (more > 0)
                lines.Add("And " + Number(more) + " more.");
            return string.Join(between, lines.ToArray());
        }

        /// <summary>The first planets that differ: the reason of a refusal that holds in every game.</summary>
        internal static string DescribePlanets(RaceContentDiff diff)
        {
            var planets = new RaceContentDiff { OfGameTable = diff.OfGameTable };
            planets.Differences.AddRange(diff.Differences.FindAll(RaceContentDiff.IsPlanet));
            return Describe(planets) + SamePlanets;
        }

        /// <param name="ofGameTable">What it is compared with is the game's own and not stock's.</param>
        private static string Difference(RaceContentDifference d, bool ofGameTable)
        {
            string name = RaceText.CleanTitle(d.Title);
            string inStock = ofGameTable ? " in this game." : " in stock KSP.";
            switch (d.What)
            {
                case RaceContentDifferenceKind.NodeMissing:
                    return "The tech tree has no " + name + ".";
                case RaceContentDifferenceKind.NodeCost:
                    return name + " costs " + d.Here + " science here, " + d.There + inStock;
                case RaceContentDifferenceKind.NodeRules:
                    return "The way to " + name + " in the tech tree is not the one" + inStock;
                case RaceContentDifferenceKind.Upgrade:
                    return "The upgrade " + name + " is not the one" + inStock;
                case RaceContentDifferenceKind.Experiment:
                    return name + " gives other science than" + inStock;
                case RaceContentDifferenceKind.BodyScience:
                    return "Science from " + name + " is worth something else than" + inStock;
                case RaceContentDifferenceKind.PartNode:
                    return string.IsNullOrEmpty(d.Here) ? name + " is not in the tech tree here."
                        : name + " unlocks in " + RaceText.CleanTitle(d.Here) + " here, in " + RaceText.CleanTitle(d.There) + inStock;
                case RaceContentDifferenceKind.PartEntryCost:
                    return name + " costs " + d.Here + " funds to unlock here, " + d.There + inStock;
                case RaceContentDifferenceKind.PartVariant:
                    return "A variant of " + name + " has other values than" + inStock;
                case RaceContentDifferenceKind.Physics:
                    return "KSP's physics settings (" + d.Title + " " + Values(d, false) + ").";
                case RaceContentDifferenceKind.Planet:
                    return name + " (" + Values(d, ofGameTable) + ").";
                case RaceContentDifferenceKind.PlanetMissing:
                    return name + " is missing.";
                case RaceContentDifferenceKind.PlanetNotInGame:
                    return name + " is not in this game.";
                case RaceContentDifferenceKind.ModsMissing:
                    return "This game has gameplay mods that you do not have: " + d.Title + ".";
                case RaceContentDifferenceKind.ModsNotInGame:
                    return "You have gameplay mods that are not in this game: " + d.Title + ".";
                case RaceContentDifferenceKind.ModsUnreadable:
                    return "Parsek could not read the mods of this KSP. KSP.log says why.";
                case RaceContentDifferenceKind.WorldUnreadable:
                    return "Parsek could not read the physics settings and the planets of this KSP. KSP.log says why.";
                case RaceContentDifferenceKind.Unreadable:
                    return "Parsek could not read the tech tree and the parts of this KSP. KSP.log says why.";
                default:
                    return name + " has other values than" + inStock;
            }
        }

        private static string Values(RaceContentDifference d, bool ofGameTable)
        {
            return d.Here + (ofGameTable ? ", in this game " : ", stock ") + d.There + (d.More > 0 ? ", and " + Number(d.More) + " more" : "");
        }

        /// <summary>A physics or planet value: up to seven digits, and never as a power of ten when it is large.</summary>
        internal static string Value(double value)
        {
            return Math.Abs(value) < 1e7 ? value.ToString("G7", CultureInfo.InvariantCulture)
                : value.ToString("0", CultureInfo.InvariantCulture);
        }

        internal const string UnscoredTitle = "Play without scoring?";
        internal const string UnscoredYes = "Continue";

        /// <summary>The question before a game that differs from what the race was made for is made, joined or loaded.</summary>
        internal static string UnscoredWarning(RaceContentDiff diff)
        {
            return (diff.OnlyUnread ? NotCompared : OtherKsp) + "\n\n" + Describe(diff, "\n") + "\n\n"
                + (diff.TreeDiffers
                    ? "You can play, but none of your flights score while it is like this. If you unlock a tech node meanwhile, "
                        + "nothing you fly in this save after that ever scores."
                    : diff.ModsReason != null ? "You can play, but none of your flights score until this KSP has exactly the gameplay mods of the game. "
                        + "Your save is not changed."
                    : diff.PhysicsDiffers || diff.PlanetsDiffer || diff.ModsDiffer ? "Flights do not score while this is so. Your save is not changed."
                    : "You can play, but a flight with one of these parts does not score.");
        }

        /// <summary>Which parts count, on the page of the mods (owner, 2026-12-30): all of them, with nothing to choose.</summary>
        internal static string PartsThatCount(bool otherLaunchSites)
        {
            return "All of them: KSP's own, and those of its expansions and of your mods. "
                + (otherLaunchSites ? "The other launch sites are on: only players who have Making History can join."
                    : "Players who lack an expansion can still join, with fewer parts.");
        }

        /// <summary>
        /// The message as a ship leaves the launch site with parts that do not count, or takes them on later (design 7.12): what it
        /// reached before then keeps its points.
        /// </summary>
        internal static string UnscoredFlight(IEnumerable<string> partTitles, bool atLaunch)
        {
            return (atLaunch ? "This ship earns no points: " : "This ship earns no more points: ") + Few(new List<string>(partTitles).ConvertAll(RaceText.CleanTitle));
        }

        internal static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

        internal static string PartSet(string set)
        {
            return set == RacePartSets.MakingHistory ? "Making History"
                : set == RacePartSets.BreakingGround ? "Breaking Ground"
                : set == RacePartSets.RestockPlus ? "ReStock+" : set;
        }

        /// <summary>A space center as a player knows it: numbered from one, in the order of the seats.</summary>
        internal static string NumberOfSlot(int slot)
        {
            return "space center " + (slot + 1).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The days the dates of a game are shown in. A planet pack's own are told by their lengths, in
        /// its own hours: the race file carries no name of them.
        /// </summary>
        internal static string DaysOf(GameCalendar calendar)
        {
            string kind = RaceCalendar.Write(calendar);
            return kind == RaceCalendar.Kerbin ? "Dates count in Kerbin's days of 6 hours"
                : kind == RaceCalendar.Earth ? "Dates count in Earth's days of 24 hours"
                : "Dates count in days of " + Count(calendar.Day, calendar.Hour, "hour")
                    + " and years of " + Count(calendar.Year, calendar.Day, "day");
        }

        private static string Count(int length, int unit, string name)
        {
            string count = ((double)length / unit).ToString("0.##", CultureInfo.InvariantCulture);
            return count + " " + name + (count == "1" ? "" : "s");
        }

        internal static string PlayersFound(int count)
        {
            return (count == 1 ? "1 player" : count.ToString(CultureInfo.InvariantCulture) + " players")
                + " found. If somebody is missing, wait until your sync program has finished, then check again.";
        }

        /// <summary>When a game ends, in this PC's time.</summary>
        internal static string Ends(DateTime? utc)
        {
            return utc == null ? NoEnd
                : "Ends " + LocalTime(utc.Value) + ", your time.";
        }

        /// <summary>The answer to Check on the first Create page: a typed end as it was read, nothing of an end that was not typed.</summary>
        internal static string Ready(DateTime? end)
        {
            return end == null ? FolderReady : FolderReady + " " + Ends(end);
        }

        /// <summary><c>28 Feb 2027, 20:00</c>, in this PC's time.</summary>
        internal static string LocalTime(DateTime utc)
        {
            return utc.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The end as typed in this PC's time; a day alone means the end of it, nothing or "never" means never.
        /// False when it does not read.
        /// </summary>
        internal static bool TryReadEnd(string typed, out DateTime? utc)
        {
            utc = null;
            typed = (typed ?? "").Trim();
            // The empty field's own hint says "never".
            if (typed.Length == 0 || string.Equals(typed, NeverEnds, StringComparison.OrdinalIgnoreCase))
                return true;
            DateTime local;
            if (!DateTime.TryParseExact(typed, EndDateForms, CultureInfo.InvariantCulture, DateTimeStyles.None, out local))
                return false;
            if (typed.IndexOf(':') < 0)
                local = local.AddMinutes(23 * 60 + 59);
            utc = DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();
            return true;
        }

        /// <summary>The end that a new stage is offered: the evening four weeks ahead, as <see cref="TryReadEnd"/> reads it.</summary>
        internal static string EndToOffer(DateTime localNow)
        {
            return EndToType(localNow.Date.AddDays(28).AddHours(20));
        }

        /// <summary>What stands on the buttons under the field of an end, and the time that is so long after another.</summary>
        internal static readonly KeyValuePair<string, Func<DateTime, DateTime>>[] EndButtons =
        {
            new KeyValuePair<string, Func<DateTime, DateTime>>("1 week", t => t.AddDays(7)),
            new KeyValuePair<string, Func<DateTime, DateTime>>("1 month", t => t.AddMonths(1)),
            new KeyValuePair<string, Func<DateTime, DateTime>>("3 months", t => t.AddMonths(3)),
        };

        internal const string NeverEnds = "never";

        /// <summary>
        /// The first evening at least so far ahead as a button of <see cref="EndButtons"/> says, as <see cref="TryReadEnd"/> reads it. An hour is to
        /// spare: where summer time begins on the way a week is an hour shorter, and a stage may not be shorter than one.
        /// </summary>
        internal static string EndIn(Func<DateTime, DateTime> after, DateTime localNow)
        {
            DateTime evening = after(localNow.Date).AddHours(20);
            return EndToType(evening < after(localNow).AddHours(1) ? evening.AddDays(1) : evening);
        }

        /// <summary>A time of this PC as <see cref="TryReadEnd"/> reads it.</summary>
        internal static string EndToType(DateTime local)
        {
            return local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The path when it fits, else its end: a text field shows the beginning, and the folder it ends in is what matters. Without
        /// the <c>&lt;</c> and <c>&gt;</c> that no folder can have and a label reads as a style.
        /// </summary>
        internal static string EndOfPath(string path, int most)
        {
            path = path.Replace("<", "").Replace(">", "");
            return path.Length <= most ? path : "..." + path.Substring(path.Length - most + 3);
        }

        /// <summary>The first few names and how many more there are.</summary>
        internal static string Few(IList<string> names, int most = 3)
        {
            var shown = new List<string>();
            for (int i = 0; i < names.Count && i < most; i++)
                shown.Add(names[i]);
            return string.Join(", ", shown.ToArray())
                + (names.Count > most ? " and " + (names.Count - most).ToString(CultureInfo.InvariantCulture) + " more" : "");
        }
    }
}
