using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure half of the automation-only <c>RaceSetup</c> verb (multiplayer plan R1-10, R1-11): what the
    /// race setup dialog does, with its fields as arguments. Two-phase on <c>NewGame</c>'s machinery:
    /// the same gate and quit to the main menu, <see cref="ParsekRaceSetup.Create"/> or
    /// <see cref="ParsekRaceSetup.Join"/> there instead of a plain new game, then the same wait for
    /// the Space Center.
    ///
    /// <para><b>Grammar.</b> <c>cmd=RaceSetup action=join folder=&lt;absolute path&gt; name=&lt;display
    /// name&gt;</c>, and optional <c>look=0..3</c> (the first free one), <c>anyway=on|off</c> (off: a
    /// player's record that is still arriving refuses the join) and <c>as=</c>; or, to start over in a
    /// player's seat, <c>startOverPlayerId=&lt;player id&gt;</c> in place of <c>name=</c> and
    /// <c>look=</c>, which the seat keeps.</para>
    ///
    /// <para><c>cmd=RaceSetup action=create race=&lt;name&gt; name=&lt;display name&gt;
    /// folder=&lt;absolute path&gt; mode= preset=</c> (<c>NewGame</c>'s values), and optional
    /// <c>look=0..3</c> (0), <c>sites=on|off</c> (off), <c>noRetakes=on|off</c> (off),
    /// <c>parts=</c> (a comma list of <c>mh</c>, <c>bg</c>, <c>rsp</c>, or <c>installed</c>, which is
    /// what the dialog offers first; left out means none, so a lane never depends on the install by
    /// accident), <c>mods=</c> (a comma list of folders of <c>GameData</c>, <c>none</c>, or <c>all</c>, the
    /// gameplay mods this install has, which is what a player's game always takes and what left out means),
    /// <c>unscored=on|off</c> (on: a game that differs from the race content table may play
    /// without scoring), <c>teleport=on|off</c> (on: teleport test mode is allowed),
    /// <c>endDate=yyyy-MM-ddTHH:mm:ssZ</c>, <c>as=&lt;save folder&gt;</c>.</para>
    ///
    /// <para>Both take <c>unscoredConfirm=continue|cancel</c>, the answer to the warning that this
    /// install's tree or parts are not the race's (R1-20); cancel when left out, so that a lane which
    /// did not expect the warning stops at it. <c>LoadGame</c> has the same argument.</para>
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
        internal const string ModsKey = "mods";
        internal const string UnscoredKey = "unscored";
        internal const string TeleportKey = "teleport";
        internal const string EndDateKey = "endDate";
        internal const string AsKey = "as";
        internal const string StartOverKey = "startOverPlayerId";
        internal const string AnywayKey = "anyway";

        internal const string UnscoredConfirmKey = "unscoredConfirm";

        internal const string ActionCreate = "create";
        internal const string ActionJoin = "join";

        /// <summary>The action vocabulary, in wire spelling; exact and case-sensitive.</summary>
        internal static readonly string[] KnownActions = { "create", "join" };

        internal static readonly string[] SwitchTokens = { "off", "on" };

        /// <summary><see cref="UnscoredConfirmKey"/>'s tokens.</summary>
        internal static readonly string[] ConfirmTokens = { "cancel", "continue" };

        /// <summary><see cref="PartsKey"/>'s tokens, in <see cref="RacePartSets.All"/>'s order.</summary>
        internal static readonly string[] PartTokens = { "mh", "bg", "rsp" };

        internal const string PartsInstalled = "installed";

        internal const string ModsAll = "all";
        internal const string ModsNone = "none";

        /// <summary>Shared with <c>RaceCommand</c>, <c>RouteCommand</c> and <c>KscAction</c>.</summary>
        internal const string MissingArgReason = "missing-arg";
        internal const string UnknownActionReason = "unknown-action";

        /// <summary>Followed by the argument and its value.</summary>
        internal const string ArgInvalidReason = "racesetup-arg-invalid";

        /// <summary>ERROR: the Space Center settled on the new save, and Parsek does not run its race.</summary>
        internal const string NotActiveReason = "racesetup-not-active";

        /// <summary>
        /// The first check: null when <c>action=</c> is one of <see cref="KnownActions"/>, else the
        /// REJECTED reason.
        /// </summary>
        internal static string ParseAction(string action)
        {
            if (string.IsNullOrEmpty(action))
                return MissingArgReason + " " + ActionKey;
            return Array.IndexOf(KnownActions, action) >= 0 ? null : UnknownActionReason;
        }

        /// <summary>
        /// Reads a create's arguments through <paramref name="arg"/> (null for one left out). False with a
        /// REJECTED reason. The names, the look's range, the date and the folder are the race's own to
        /// refuse, so they pass as they are.
        /// </summary>
        internal static bool TryParse(Func<string, string> arg, out RaceCreateRequest request,
            out NewGameMode mode, out NewGamePreset preset, out bool playUnscored, out string reject)
        {
            request = null;
            playUnscored = false;
            mode = NewGameMode.None;
            preset = NewGamePreset.None;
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

            int? look;
            if (!TryReadLook(arg(LookKey), out look))
                return Invalid(LookKey, arg, out reject);
            bool sites, noRetakes;
            if (!TryReadSwitch(arg(SitesKey), out sites))
                return Invalid(SitesKey, arg, out reject);
            if (!TryReadSwitch(arg(NoRetakesKey), out noRetakes))
                return Invalid(NoRetakesKey, arg, out reject);
            string[] parts;
            if (!TryReadParts(arg(PartsKey), out parts))
                return Invalid(PartsKey, arg, out reject);
            string[] mods;
            if (!TryReadMods(arg(ModsKey), out mods))
                return Invalid(ModsKey, arg, out reject);
            bool unscored = true;
            if (arg(UnscoredKey) != null && !TryReadSwitch(arg(UnscoredKey), out unscored))
                return Invalid(UnscoredKey, arg, out reject);
            bool teleport = true;
            if (arg(TeleportKey) != null && !TryReadSwitch(arg(TeleportKey), out teleport))
                return Invalid(TeleportKey, arg, out reject);
            DateTime end = default(DateTime);
            if (arg(EndDateKey) != null && !RaceTimestamp.TryParse(arg(EndDateKey), out end))
                return Invalid(EndDateKey, arg, out reject);
            if (arg(AsKey) != null && !TestCommandNewGame.IsSafeSaveName(arg(AsKey)))
                return Invalid(AsKey, arg, out reject);
            if (!TryParseUnscoredConfirm(arg(UnscoredConfirmKey), out playUnscored))
                return Invalid(UnscoredConfirmKey, arg, out reject);

            request = new RaceCreateRequest
            {
                RaceName = arg(RaceKey),
                DisplayName = arg(NameKey),
                Look = look ?? 0,
                SharedFolderPath = arg(FolderKey),
                AlternateSites = sites,
                PartSets = parts,
                Mods = mods,
                EndRealTime = arg(EndDateKey) != null ? end : (DateTime?)null,
                NoRetakes = noRetakes,
                AllowUnscoredPlay = unscored,
                AllowTeleportTest = teleport,
                SaveName = arg(AsKey),
            };
            reject = null;
            return true;
        }

        /// <summary>Reads a join's arguments, by the same rules.</summary>
        internal static bool TryParseJoin(Func<string, string> arg, out RaceJoinRequest request, out bool playUnscored,
            out string reject)
        {
            request = null;
            playUnscored = false;
            bool startsOver = arg(StartOverKey) != null;
            if (arg(FolderKey) == null)
                return Missing(FolderKey, out reject);
            if (!startsOver && arg(NameKey) == null)
                return Missing(NameKey, out reject);
            // A name or look beside the seat's own would be ignored, and a lane would think it was set.
            if (startsOver && arg(NameKey) != null)
                return Invalid(NameKey, arg, out reject);
            int? look;
            if (!TryReadLook(arg(LookKey), out look) || (startsOver && look != null))
                return Invalid(LookKey, arg, out reject);
            bool anyway;
            if (!TryReadSwitch(arg(AnywayKey), out anyway))
                return Invalid(AnywayKey, arg, out reject);
            if (arg(AsKey) != null && !TestCommandNewGame.IsSafeSaveName(arg(AsKey)))
                return Invalid(AsKey, arg, out reject);
            if (!TryParseUnscoredConfirm(arg(UnscoredConfirmKey), out playUnscored))
                return Invalid(UnscoredConfirmKey, arg, out reject);
            request = new RaceJoinRequest
            {
                SharedFolderPath = arg(FolderKey),
                DisplayName = arg(NameKey),
                Look = look,
                StartOverPlayerId = arg(StartOverKey),
                JoinAnyway = anyway,
                SaveName = arg(AsKey),
            };
            reject = null;
            return true;
        }

        /// <summary>False for anything but one of <see cref="ConfirmTokens"/>; left out means cancel.</summary>
        internal static bool TryParseUnscoredConfirm(string raw, out bool goOn)
        {
            int i = raw == null ? 0 : Array.IndexOf(ConfirmTokens, raw);
            goOn = i == 1;
            return i >= 0;
        }

        private static bool TryReadLook(string raw, out int? look)
        {
            int value = 0;
            bool ok = raw == null || int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value);
            look = raw == null ? (int?)null : value;
            return ok;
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

        /// <summary>
        /// Null <paramref name="folders"/>: all there are. Whether this install has a named one is the setup's to say.
        /// </summary>
        private static bool TryReadMods(string raw, out string[] folders)
        {
            folders = raw == null || raw == ModsAll ? null : raw == ModsNone ? new string[0] : raw.Split(',');
            return folders == null || Array.TrueForAll(folders, f => f.Trim().Length > 0);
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
            RaceSavePlan plan, List<KeyValuePair<string, string>> newGame)
        {
            RaceLink link = plan.Link;
            var join = plan as RaceJoinPlan;
            var fields = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("action", join != null ? ActionJoin : ActionCreate),
                new KeyValuePair<string, string>("raceId", link.RaceId),
                new KeyValuePair<string, string>("playerId", link.PlayerId),
                new KeyValuePair<string, string>("slot", link.SiteSlot.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("sites", SwitchTokens[link.AlternateSites ? 1 : 0]),
                new KeyValuePair<string, string>("partSets",
                    link.PartSets.Length > 0 ? string.Join(",", link.PartSets) : "none"),
                new KeyValuePair<string, string>("contentTable", link.ContentTableId ?? "none"),
                new KeyValuePair<string, string>("mods", RaceModCheck.ModsOf(link.ContentTableId).Count.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("unscored", SwitchTokens[link.AllowUnscoredPlay ? 1 : 0]),
                new KeyValuePair<string, string>("teleport", SwitchTokens[link.AllowTeleportTest ? 1 : 0]),
            };
            if (join != null)
            {
                fields.Add(new KeyValuePair<string, string>("look", join.Look.ToString(CultureInfo.InvariantCulture)));
                fields.Add(new KeyValuePair<string, string>("startedOver", Bool(join.StartsOver)));
                fields.Add(new KeyValuePair<string, string>("late", Bool(join.Late)));
                fields.Add(new KeyValuePair<string, string>("onlyUntouchedFirsts", Bool(join.OnlyUntouchedFirsts)));
                fields.Add(new KeyValuePair<string, string>("setsMissing", RaceJoinPlan.Names(join.MissingPartSets)));
                fields.Add(new KeyValuePair<string, string>("modsMissing", RaceJoinPlan.Names(join.Mods.Missing)));
                fields.Add(new KeyValuePair<string, string>("modsExtra", RaceJoinPlan.Names(join.Mods.Extra)));
                fields.Add(new KeyValuePair<string, string>("modsChanged", RaceJoinPlan.Names(join.Mods.Changed)));
                fields.Add(new KeyValuePair<string, string>("gameModsChanged", RaceJoinPlan.Names(join.OtherModVersions)));
            }
            fields.AddRange(newGame);
            return fields;
        }

        private static string Bool(bool value)
        {
            return value ? "true" : "false";
        }
    }
}
