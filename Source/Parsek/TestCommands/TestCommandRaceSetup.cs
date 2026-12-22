using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure half of the automation-only <c>RaceSetup</c> verb (multiplayer plan R1-10): what the race
    /// setup dialog does, with its fields as arguments. The one action today is <c>create</c>;
    /// <c>join</c> and <c>startover</c> come with their task. Two-phase on <c>NewGame</c>'s machinery:
    /// the same gate and quit to the main menu, <see cref="ParsekRaceSetup.Create"/> there instead of
    /// a plain new game, then the same wait for the Space Center.
    ///
    /// <para><b>Grammar.</b> <c>cmd=RaceSetup action=create race=&lt;name&gt; name=&lt;display name&gt;
    /// folder=&lt;absolute path&gt; mode= preset=</c> (<c>NewGame</c>'s values), and optional
    /// <c>look=0..3</c> (0), <c>sites=on|off</c> (off), <c>noRetakes=on|off</c> (off),
    /// <c>parts=</c> (a comma list of <c>mh</c>, <c>bg</c>, <c>rsp</c>, or <c>installed</c>, which is
    /// what the dialog offers first; left out means none, so a lane never depends on the install by
    /// accident), <c>endDate=yyyy-MM-ddTHH:mm:ssZ</c>, <c>as=&lt;save folder&gt;</c>.</para>
    ///
    /// <para>What the race itself refuses carries the dialog's own words
    /// (<see cref="RaceSetupReasons"/>): REJECTED while nothing has happened yet, ERROR once the
    /// loaded game has been left.</para>
    /// </summary>
    internal static class TestCommandRaceSetup
    {
        internal const string Verb = "RaceSetup";

        internal const string ActionKey = "action";
        internal const string RaceKey = "race";
        internal const string NameKey = "name";
        internal const string FolderKey = "folder";
        internal const string ModeKey = "mode";
        internal const string PresetKey = "preset";
        internal const string LookKey = "look";
        internal const string SitesKey = "sites";
        internal const string NoRetakesKey = "noRetakes";
        internal const string PartsKey = "parts";
        internal const string EndDateKey = "endDate";
        internal const string AsKey = "as";

        internal const string ActionCreate = "create";

        /// <summary>The action vocabulary, in wire spelling; exact and case-sensitive.</summary>
        internal static readonly string[] KnownActions = { "create" };

        internal static readonly string[] SwitchTokens = { "off", "on" };

        /// <summary><see cref="PartsKey"/>'s tokens, in <see cref="RacePartSets.All"/>'s order.</summary>
        internal static readonly string[] PartTokens = { "mh", "bg", "rsp" };

        internal const string PartsInstalled = "installed";

        /// <summary>Shared with <c>RaceCommand</c>, <c>RouteCommand</c> and <c>KscAction</c>.</summary>
        internal const string MissingArgReason = "missing-arg";
        internal const string UnknownActionReason = "unknown-action";

        /// <summary>Followed by the argument and its value.</summary>
        internal const string ArgInvalidReason = "racesetup-arg-invalid";

        /// <summary>ERROR: the Space Center settled on the new save, and Parsek does not run its race.</summary>
        internal const string NotActiveReason = "racesetup-not-active";

        /// <summary>
        /// Reads the arguments through <paramref name="arg"/> (null for one left out). False with a
        /// REJECTED reason. The names, the look's range, the date and the folder are the race's own to
        /// refuse, so they pass as they are.
        /// </summary>
        internal static bool TryParse(Func<string, string> arg, out RaceCreateRequest request,
            out NewGameMode mode, out NewGamePreset preset, out string reject)
        {
            request = null;
            mode = NewGameMode.None;
            preset = NewGamePreset.None;
            string action = arg(ActionKey);
            if (string.IsNullOrEmpty(action))
                return Missing(ActionKey, out reject);
            if (Array.IndexOf(KnownActions, action) < 0)
            {
                reject = UnknownActionReason;
                return false;
            }
            foreach (string key in new[] { RaceKey, NameKey, FolderKey, ModeKey, PresetKey })
            {
                if (arg(key) == null)
                    return Missing(key, out reject);
            }
            mode = TestCommandNewGame.ModeFromStockName(arg(ModeKey));
            if (mode == NewGameMode.None)
                return Invalid(ModeKey, arg, out reject);
            preset = TestCommandNewGame.PresetFromStockName(arg(PresetKey));
            if (preset == NewGamePreset.None)
                return Invalid(PresetKey, arg, out reject);

            int look = 0;
            if (arg(LookKey) != null
                && !int.TryParse(arg(LookKey), NumberStyles.None, CultureInfo.InvariantCulture, out look))
                return Invalid(LookKey, arg, out reject);
            bool sites, noRetakes;
            if (!TryReadSwitch(arg(SitesKey), out sites))
                return Invalid(SitesKey, arg, out reject);
            if (!TryReadSwitch(arg(NoRetakesKey), out noRetakes))
                return Invalid(NoRetakesKey, arg, out reject);
            string[] parts;
            if (!TryReadParts(arg(PartsKey), out parts))
                return Invalid(PartsKey, arg, out reject);
            DateTime end = default(DateTime);
            if (arg(EndDateKey) != null && !RaceTimestamp.TryParse(arg(EndDateKey), out end))
                return Invalid(EndDateKey, arg, out reject);
            if (arg(AsKey) != null && !TestCommandNewGame.IsSafeSaveName(arg(AsKey)))
                return Invalid(AsKey, arg, out reject);

            request = new RaceCreateRequest
            {
                RaceName = arg(RaceKey),
                DisplayName = arg(NameKey),
                Look = look,
                SharedFolderPath = arg(FolderKey),
                AlternateSites = sites,
                PartSets = parts,
                EndRealTime = arg(EndDateKey) != null ? end : (DateTime?)null,
                NoRetakes = noRetakes,
                SaveName = arg(AsKey),
            };
            reject = null;
            return true;
        }

        private static bool TryReadSwitch(string raw, out bool on)
        {
            int i = raw == null ? 0 : Array.IndexOf(SwitchTokens, raw);
            on = i == 1;
            return i >= 0;
        }

        /// <summary>Null <paramref name="sets"/>: the installed ones.</summary>
        private static bool TryReadParts(string raw, out string[] sets)
        {
            sets = raw == PartsInstalled ? null : new string[0];
            if (raw == null || raw == PartsInstalled)
                return true;
            string[] tokens = raw.Split(',');
            if (Array.Exists(tokens, t => Array.IndexOf(PartTokens, t) < 0))
                return false;
            sets = Array.ConvertAll(tokens, t => RacePartSets.All[Array.IndexOf(PartTokens, t)]);
            return true;
        }

        private static bool Missing(string key, out string reject)
        {
            reject = MissingArgReason + " " + key;
            return false;
        }

        private static bool Invalid(string key, Func<string, string> arg, out string reject)
        {
            reject = ArgInvalidReason + " " + key + "=" + arg(key);
            return false;
        }

        /// <summary>
        /// The OK payload: the race's own fields, then <c>NewGame</c>'s for the save. The folder's path
        /// is left out: it can hold the player's PC user name.
        /// </summary>
        internal static List<KeyValuePair<string, string>> BuildCompletePayload(
            RaceLink link, List<KeyValuePair<string, string>> newGame)
        {
            var fields = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("action", ActionCreate),
                new KeyValuePair<string, string>("raceId", link.RaceId),
                new KeyValuePair<string, string>("playerId", link.PlayerId),
                new KeyValuePair<string, string>("slot", link.SiteSlot.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("sites", SwitchTokens[link.AlternateSites ? 1 : 0]),
                new KeyValuePair<string, string>("partSets",
                    link.PartSets.Length > 0 ? string.Join(",", link.PartSets) : "none"),
            };
            fields.AddRange(newGame);
            return fields;
        }
    }
}
