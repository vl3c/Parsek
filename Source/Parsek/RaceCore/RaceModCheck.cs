using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// Whether this install has the gameplay mods of a game and no others (multiplayer plan R1-28). Whatever the
    /// game allows to be played without scoring, a game is only open to installs with the same ones.
    /// </summary>
    internal static class RaceModCheck
    {
        /// <summary>
        /// Null, or <see cref="RaceSetupReasons.ModsMissing"/> or <see cref="RaceSetupReasons.ModsNotAllowed"/> with
        /// the names of the mods behind it.
        /// </summary>
        /// <param name="ofGame">The mods its creator ticked.</param>
        internal static string Check(ICollection<RaceGameMod> ofGame, ICollection<RaceInstalledMod> here)
        {
            List<string> missing = ofGame.Where(m => RaceModCatalog.Find(here, m.Folder) == null).Select(Name).ToList();
            if (missing.Count > 0)
                return RaceSetupReasons.With(RaceSetupReasons.ModsMissing, RaceSetupText.Few(missing));
            List<string> extra = here.Where(m => m.IsGameplay && !m.IsTestTool && RaceModCatalog.Find(ofGame, m.Folder) == null).Select(Name).ToList();
            return extra.Count == 0 ? null : RaceSetupReasons.With(RaceSetupReasons.ModsNotAllowed, RaceSetupText.Few(extra));
        }

        /// <summary>The same for the content table a game names.</summary>
        internal static string CheckTable(string tableId, ICollection<RaceInstalledMod> here)
        {
            return Check(ModsOf(tableId), here);
        }

        /// <summary>The mods a game's creator ticked, by the content table it names, which must be known; none for no table.</summary>
        internal static ICollection<RaceGameMod> ModsOf(string tableId)
        {
            RaceContentTable table;
            return tableId != null && RaceContentTables.TryGet(tableId, out table) ? table.Mods : new List<RaceGameMod>();
        }

        /// <summary>The game's mods that are here in another version, as <c>name 1.1 (here 1.0)</c>: allowed, and named.</summary>
        internal static List<string> OtherVersions(ICollection<RaceGameMod> ofGame, ICollection<RaceInstalledMod> here)
        {
            return ofGame.Select(m => new KeyValuePair<RaceGameMod, RaceInstalledMod>(m, RaceModCatalog.Find(here, m.Folder)))
                .Where(p => p.Value != null && p.Value.Version != p.Key.Version)
                .Select(p => WithVersion(p.Key) + " (here " + RaceText.CleanTitle(p.Value.Version) + ")").ToList();
        }

        /// <summary>From another player's file as well, so it is cleaned.</summary>
        internal static string Name(RaceGameMod mod) => RaceText.CleanTitle(mod.Title);

        internal static string WithVersion(RaceGameMod mod)
        {
            return mod.Version == RaceModCatalog.NoVersion ? Name(mod) : Name(mod) + " " + RaceText.CleanTitle(mod.Version);
        }
    }
}
