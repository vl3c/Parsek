using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure half of the automation-only <c>RaceCommand</c> verb (multiplayer plan R1-08, R1-09):
    /// one verb with an <c>action=</c> argument, <c>RouteCommand</c>'s shape. The one action today is
    /// <c>status</c>, single-phase and read-only: the race gate's answers and the race mark, and in
    /// a running race the session, the shared folder's state and its seats. The changing actions
    /// (<c>set-folder</c>, <c>sync</c>, <c>offline</c>, <c>online</c>) come with their tasks; the first
    /// of them takes the verb off <see cref="TestCommandVerbs"/>' non-mutating list.
    /// </summary>
    internal static class TestCommandRaceCommand
    {
        internal const string Verb = "RaceCommand";
        internal const string ActionKey = "action";
        internal const string ActionStatus = "status";

        /// <summary>The action vocabulary, in wire spelling; exact and case-sensitive.</summary>
        internal static readonly string[] KnownActions = { ActionStatus };

        /// <summary>Shared with <c>RouteCommand</c> and <c>KscAction</c>.</summary>
        internal const string MissingArgReason = "missing-arg";
        internal const string UnknownActionReason = "unknown-action";

        /// <summary>The value of a field with nothing to say.</summary>
        internal const string None = "none";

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
        internal static List<KeyValuePair<string, string>> BuildStatusPayload(
            bool hasMark, bool active, string gateReason, RaceLink link, RaceSession session, RaceStatus status)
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
            add("folder", status.Folder);
            if (status.Folder == RaceStatus.FolderMissing || status.Folder == RaceSession.ReasonOtherRace)
                return fields;
            if (status.PlayersReason != null)
            {
                add("players", status.PlayersReason);
                return fields;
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
            return fields;
        }

        /// <summary><c>&lt;playerId&gt;,&lt;site&gt;,&lt;look&gt;,&lt;name&gt;</c>; the name is last because it may hold a comma.</summary>
        private static string FormatSeat(PlayerManifest p)
        {
            return p.PlayerId + "," + Int(p.SiteSlot) + "," + Int(p.Look) + "," + p.DisplayName;
        }

        /// <summary>The one log line a status leaves: the payload as <c>key=value</c>.</summary>
        internal static string FormatStatusLine(List<KeyValuePair<string, string>> payload)
        {
            return "racecommand status: " + string.Join(" ",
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
