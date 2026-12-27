using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// Whether this install has the gameplay mods of a game and no others (multiplayer plan R1-28). One that has not
    /// differs from the game as one with another tech tree does (<see cref="RaceContentCheck"/>).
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
            List<string> missing = Missing(ofGame, here), extra = Extra(ofGame, here);
            return missing.Count > 0 ? RaceSetupReasons.With(RaceSetupReasons.ModsMissing, RaceSetupText.Few(missing))
                : extra.Count > 0 ? RaceSetupReasons.With(RaceSetupReasons.ModsNotAllowed, RaceSetupText.Few(extra)) : null;
        }

        /// <summary>
        /// Null when a creator with the mods <paramref name="here"/> can make a game of the ones he ticked, else the reason.
        /// The strict rule holds for him too. In a relaxed game he may tick none, which leaves the shipped table; a ticked mod
        /// makes the table from his install, where what an unticked one added cannot be told apart, and then nobody
        /// with exactly the ticked mods would score.
        /// </summary>
        internal static string CheckCreator(ICollection<RaceGameMod> ticked, ICollection<RaceInstalledMod> here, bool allowUnscoredPlay)
        {
            if (!allowUnscoredPlay)
                return Check(ticked, here);
            List<string> extra = Extra(ticked, here);
            return ticked.Count == 0 || extra.Count == 0 ? null : RaceSetupReasons.With(RaceSetupReasons.ModsMixed, RaceSetupText.Few(extra));
        }

        /// <summary>The names of the game's mods that are not here.</summary>
        internal static List<string> Missing(ICollection<RaceGameMod> ofGame, ICollection<RaceInstalledMod> here)
        {
            return ofGame.Where(m => RaceModCatalog.Find(here, m.FolderName) == null).Select(Name).ToList();
        }

        /// <summary>The names of the gameplay mods here that are not the game's.</summary>
        internal static List<string> Extra(ICollection<RaceGameMod> ofGame, ICollection<RaceInstalledMod> here)
        {
            return here.Where(m => m.IsGameplay && !m.IsTestTool && RaceModCatalog.Find(ofGame, m.FolderName) == null).Select(Name).ToList();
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
            return ofGame.Select(m => new KeyValuePair<RaceGameMod, RaceInstalledMod>(m, RaceModCatalog.Find(here, m.FolderName)))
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
