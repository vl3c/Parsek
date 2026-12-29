using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure half of the automation-only <c>RaceCommand</c> verb (multiplayer plan R1-08, R1-09):
    /// one verb with an <c>action=</c> argument, <c>RouteCommand</c>'s shape.
    /// <c>status</c> only reads: the race gate's answers and the race mark, and in a running race the
    /// session, the shared folder's state and its seats. <c>set-folder path=</c> (T-12) names the
    /// folder again, through <see cref="RacePlayerSettings"/>. Both are single-phase. <c>sync</c>
    /// (T-19) is two-phase: it waits until the exchange of the scene has nothing left to do and says
    /// where every player stands. It starts nothing itself; <c>sync now=true</c> first asks for a poll,
    /// as Sync now in Settings does. <c>offline</c> and <c>online</c> (T-19, single-phase) hold the
    /// exchange off every shared folder and let it back, also before a race is joined; no file is touched.
    /// <c>clock ahead=</c> (R7-16, single-phase) moves the clock a multiplayer game reads, so that an end date passes
    /// without the wait for it, or sets it to a date. <c>press button=</c> (R7-16, two-phase) waits until the open multiplayer dialog has
    /// that button and presses it, as the player does; for "Stop here" it answers at the main menu. It also presses the button
    /// of the welcome window of a new career (<see cref="WelcomeButton"/>), because no multiplayer dialog comes over it.
    /// </summary>
    internal static class TestCommandRaceCommand
    {
        internal const string Verb = "RaceCommand";
        internal const string ActionKey = "action";
        internal const string PathKey = "path";
        internal const string NowKey = "now";
        internal const string NowTrue = "true";
        internal const string ActionStatus = "status";
        internal const string ActionSetFolder = "set-folder";
        internal const string ActionSync = "sync";
        internal const string ActionOffline = "offline";
        internal const string ActionOnline = "online";
        internal const string ActionClock = "clock";
        internal const string ActionPress = "press";
        internal const string AheadKey = "ahead";
        internal const string ButtonKey = "button";

        /// <summary><c>dialog=</c> of KSP's welcome window of a new career (stock's <c>ScenarioNewGameIntro</c>), and its one button.</summary>
        internal const string WelcomeDialog = "ScenarioNewGameIntro", WelcomeButton = "Thanks, I've got it";

        /// <summary>The action vocabulary, in wire spelling; exact and case-sensitive.</summary>
        internal static readonly string[] KnownActions = { ActionStatus, ActionSetFolder, ActionSync, ActionOffline, ActionOnline, ActionClock, ActionPress };

        /// <summary>Shared with <c>RouteCommand</c> and <c>KscAction</c>.</summary>
        internal const string MissingArgReason = "missing-arg";
        internal const string UnknownActionReason = "unknown-action";

        /// <summary>REJECTED: <c>now=</c> with another value than <c>true</c>.</summary>
        internal const string NowInvalidReason = "racecommand-now-arg-invalid";

        /// <summary>REJECTED: a changing action where no race runs.</summary>
        internal const string NoRaceReason = "racecommand-no-race";

        /// <summary>REJECTED: <c>sync</c> in a flight, which leaves the shared folder alone.</summary>
        internal const string InFlightReason = "racecommand-in-flight";

        /// <summary>ERROR: the exchange was not done within the verb's budget, or never reached the shared folder.</summary>
        internal const string SyncTimeoutReason = "racecommand-sync-timeout";

        /// <summary>REJECTED: <c>ahead=</c> is no whole number of seconds from 0 to <see cref="MostSecondsAhead"/>, and no date.</summary>
        internal const string AheadInvalidReason = "racecommand-ahead-arg-invalid";

        /// <summary>A year: a stage ends half a year ahead at most.</summary>
        internal const int MostSecondsAhead = 366 * 86400;

        /// <summary>ERROR: no multiplayer dialog with that button, which can be pressed, came up within the verb's budget.</summary>
        internal const string PressTimeoutReason = "racecommand-press-timeout";

        /// <summary>
        /// The exchange looks once a second for something the player did
        /// (<see cref="RaceSyncDriver"/>), so what the step before did is seen by now.
        /// </summary>
        internal const double SyncMinSeconds = 1.5;

        /// <summary>The value of a field with nothing to say.</summary>
        internal const string None = "none";

        /// <summary>The values of <c>content</c> that are no list of what differs.</summary>
        internal const string ContentUnchecked = "unchecked", ContentSame = "same";

        /// <summary>Null when <paramref name="action"/> is known, else the REJECTED reason.</summary>
        internal static string ParseAction(string action)
        {
            if (string.IsNullOrEmpty(action))
                return MissingArgReason;
            return Array.IndexOf(KnownActions, action) >= 0 ? null : UnknownActionReason;
        }

        /// <summary>
        /// The OK payload of <c>action=status</c>. The gate and the mark are always there
        /// (<paramref name="link"/> null: no mark); the rest only with a
        /// <paramref name="session"/>, and the seats only when its shared folder is this race's.
        /// Paths are left out: they hold the player's PC user name.
        /// </summary>
        /// <param name="here">What is known against this game as it is now, whether or not it was shared.</param>
        internal static List<KeyValuePair<string, string>> BuildStatusPayload(bool hasMark, bool active, string gateReason,
            RaceLink link, RaceSession session, RaceStatus status, RaceDisclosure here)
        {
            var fields = new List<KeyValuePair<string, string>>();
            Action<string, string> add = (key, value) =>
                fields.Add(new KeyValuePair<string, string>(key, value));
            add("action", ActionStatus);
            add("mark", Bool(hasMark));
            add("active", Bool(active));
            add("reason", gateReason);
            if (link != null)
            {
                add("raceId", link.RaceId);
                add("playerId", link.PlayerId);
                add("slot", Int(link.SiteSlot));
            }
            add("session", Bool(session != null));
            if (session == null)
                return fields;

            add("race", session.Manifest != null ? session.Manifest.Name : None);
            add("testGame", session.Manifest != null ? Bool(session.Manifest.TestGame) : None);
            add("name", session.DisplayName ?? None);
            add("look", Int(session.Look));
            add("lastSync", session.Local != null && session.Local.LastSyncRealTime != null
                ? session.Local.LastSyncRealTime : None);
            add("folder", status.FolderName);
            AddSeats(add, status);

            // Last, so that they stand there whatever the folder is.
            add("content", session.Link.ContentTableId == null ? ContentUnchecked
                : here.ContentDiffers.Length == 0 ? ContentSame : string.Join(",", here.ContentDiffers));
            add("notScoring", Bool(here.NotScoring));
            add("saveMark", here.SaveMark == null ? None
                : here.SaveMark.Value.MarkKind + "@" + here.SaveMark.Value.UT.ToString("R", CultureInfo.InvariantCulture));
            add("debugCompleted", Int(here.DebugCompleted));
            return fields;
        }

        private static void AddSeats(Action<string, string> add, RaceStatus status)
        {
            if (status.FolderName == RaceStatus.FolderMissing || status.FolderName == RaceSession.ReasonOtherRace)
                return;
            if (status.PlayersReason != null)
            {
                add("players", status.PlayersReason);
                return;
            }

            add("seats", Int(status.Seats.Count));
            for (int i = 0; i < status.Seats.Count; i++)
                add("seat" + Int(i + 1), FormatSeat(status.Seats[i]));
            add("ignored", Join(status.Ignored.Select(p => p.PlayerId)));
            add("otherRace", Join(status.OtherRace));
            add("refused", Int(status.Refused.Count));
            if (status.Refused.Count > 0)
                add("firstRefused", status.Refused[0]);
            add("freeSlot", Int(status.FreeSlot));
            add("freeLooks", Join(status.FreeLooks.Select(Int)));
            add("seated", Bool(status.Clash != null));
            if (status.Clash != null)
            {
                add("sameSiteAs", status.Clash.SameSiteAs ?? None);
                add("laterAtSite", Bool(status.Clash.LaterAtSite));
                add("moveToSlot", Int(status.Clash.MoveToSlot));
                add("settledLook", Int(status.Clash.Look));
                add("lookChanged", Bool(status.Clash.LookChanged));
            }
            add("nameTaken", Bool(status.NameTaken));
        }

        /// <summary>False when <c>ahead=</c> cannot be used. A date, as the files have it, is how far that is from the PC's clock, also backwards.</summary>
        internal static bool TryParseAhead(string raw, DateTime pcClock, out TimeSpan ahead)
        {
            int seconds;
            DateTime date;
            if (RaceTimestamp.TryParse(raw, out date))
            {
                ahead = date - pcClock;
                return true;
            }
            bool reads = int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out seconds) && seconds <= MostSecondsAhead;
            ahead = TimeSpan.FromSeconds(reads ? seconds : 0);
            return reads;
        }

        /// <summary>The OK payload of <c>action=clock</c>, with the time the game reads from now on.</summary>
        internal static List<KeyValuePair<string, string>> BuildClockPayload(TimeSpan ahead, DateTime now)
        {
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("action", ActionClock),
                new KeyValuePair<string, string>("ahead", Int((int)ahead.TotalSeconds)),
                new KeyValuePair<string, string>("now", RaceTimestamp.Format(now)),
            };
        }

        /// <summary>The OK payload of <c>action=press</c>. The button's text is last: it has spaces.</summary>
        internal static List<KeyValuePair<string, string>> BuildPressPayload(string dialog, string button)
        {
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("action", ActionPress),
                new KeyValuePair<string, string>("dialog", dialog),
                new KeyValuePair<string, string>("button", button),
            };
        }

        /// <summary>The OK payload of <c>action=set-folder</c>. The path is left out, as above.</summary>
        internal static List<KeyValuePair<string, string>> BuildSetFolderPayload(RaceSession session, bool changed)
        {
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("action", ActionSetFolder),
                new KeyValuePair<string, string>("raceId", session.Link.RaceId),
                new KeyValuePair<string, string>("folder", RaceStatus.FolderOk),
                new KeyValuePair<string, string>("changed", Bool(changed)),
            };
        }

        /// <summary>The OK payload of <c>action=offline</c> and <c>action=online</c>.</summary>
        internal static List<KeyValuePair<string, string>> BuildHoldPayload(string action, bool changed)
        {
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("action", action),
                new KeyValuePair<string, string>("changed", Bool(changed)),
            };
        }

        /// <summary>Null, or why there is no exchange to wait for.</summary>
        /// <param name="frozen">Why no race file may be written now; null when it may.</param>
        internal static string DecideSyncStart(bool hasSession, bool hasFolder, bool inFlight, string frozen)
        {
            return !hasSession ? NoRaceReason
                : !hasFolder ? RaceSetupReasons.FolderMissing
                : inFlight ? InFlightReason
                : frozen != null ? RaceSetupReasons.Frozen + " " + frozen : null;
        }

        /// <summary>
        /// The poll this scene began with is over, which <c>local.cfg</c> says, a look has been taken since the
        /// verb began, and nothing is at work.
        /// </summary>
        /// <param name="before"><c>lastSyncRealTime</c> as the scene found it.</param>
        /// <param name="now">As <c>local.cfg</c> has it now.</param>
        internal static bool IsSyncDone(string before, string now, double seconds, bool works)
        {
            return now != null && now != before && seconds >= SyncMinSeconds && !works;
        }

        /// <summary>
        /// The same for <c>now=true</c>: the poll that was asked for has begun, and it is over. Whether it reached the
        /// folder does not matter, so it ends offline too.
        /// </summary>
        internal static bool IsRequestedSyncDone(bool waits, double seconds, bool works)
        {
            return !waits && seconds >= SyncMinSeconds && !works;
        }

        /// <summary>The OK payload of <c>action=sync</c>: the newest own standing, and the one in effect of each rival.</summary>
        internal static List<KeyValuePair<string, string>> BuildSyncPayload(string lastSync, Standing own, List<RivalStandingVerdict> rivals)
        {
            var fields = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("action", ActionSync),
                new KeyValuePair<string, string>("lastSync", lastSync ?? None),
                new KeyValuePair<string, string>("ownSeq", Int(own?.Seq ?? 0)),
                new KeyValuePair<string, string>("ownFlights", Int(own?.Recordings.Count ?? 0)),
                new KeyValuePair<string, string>("rivals", Int(rivals.Count)),
            };
            for (int i = 0; i < rivals.Count; i++)
                fields.Add(new KeyValuePair<string, string>("rival" + Int(i + 1), string.Join(",", new[]
                {
                    rivals[i].PlayerId, Int(rivals[i].AppliedSeq), Int(rivals[i].Shared?.Recordings.Count ?? 0),
                    Int(rivals[i].FilesDone) + "/" + Int(rivals[i].FilesTotal),
                })));
            return fields;
        }

        /// <summary>A choice that was refused is REJECTED; one Parsek took and could not keep is an ERROR.</summary>
        internal static string SetFolderVerdict(string reason)
        {
            return reason.StartsWith(RacePlayerSettings.LocalNotWritten, StringComparison.Ordinal)
                || reason.StartsWith(RaceSetupReasons.FolderNotWritten, StringComparison.Ordinal) ? "ERROR" : "REJECTED";
        }

        /// <summary><c>&lt;playerId&gt;,&lt;site&gt;,&lt;look&gt;,&lt;name&gt;</c>; the name is last because it may hold a comma.</summary>
        private static string FormatSeat(PlayerManifest p)
        {
            return p.PlayerId + "," + Int(p.SiteSlot) + "," + Int(p.Look) + "," + p.DisplayName;
        }

        /// <summary>The one log line an action leaves: the payload as <c>key=value</c>.</summary>
        internal static string FormatLine(List<KeyValuePair<string, string>> payload)
        {
            return "racecommand " + payload[0].Value + ": " + string.Join(" ",
                payload.Skip(1).Select(f => f.Key + "=" + f.Value).ToArray());
        }

        private static string Join(IEnumerable<string> items)
        {
            string joined = string.Join(",", items.ToArray());
            return joined.Length > 0 ? joined : None;
        }

        private static string Bool(bool b)
        {
            return b ? "true" : "false";
        }

        private static string Int(int n)
        {
            return n.ToString(CultureInfo.InvariantCulture);
        }
    }
}
