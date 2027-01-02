using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>A world of the game's own planet list, as far as an entry of a world asks (<see cref="StatEntry.ForWorld"/>).</summary>
    internal sealed class StatWorld
    {
        internal string Name;
        internal bool HasGround;
        internal bool HasAir;
        /// <summary>Where the players start.</summary>
        internal bool IsHome;
        internal bool IsSun;
        /// <summary>
        /// A planet table does not say which worlds have a sea. Of KSP's own it is known (<c>CelestialBody.ocean</c>, set in its planet
        /// prefabs); of another one <see cref="MayHaveSea"/> is all there is, and the flights tell.
        /// </summary>
        internal bool HasSea;
        internal bool MayHaveSea;

        private static readonly string[] StockSeas = { "Kerbin", "Eve", "Laythe" };

        /// <summary>
        /// Outward from the sun, each planet before its moons. Of the game's table, which is one file for all players, and never
        /// of what is installed here.
        /// </summary>
        /// <param name="table">Null for a game that names none: it has KSP's own planets.</param>
        internal static IReadOnlyList<StatWorld> AllOf(RaceContentTable table)
        {
            if (table == null && !RaceContentTables.TryGet(RaceContentTables.CurrentId, out table))
                return new StatWorld[0];
            return LadderWorlds.Outward(table.World).ConvertAll(name => Make(name, table.World));
        }

        private static StatWorld Make(string name, RaceWorldReading world)
        {
            var made = new StatWorld
            {
                Name = name,
                HasGround = world.Places[name].HasGround,
                HasAir = LadderWorlds.HasAir(world, name),
                IsHome = name == RacePlanetPlace.Home,
                IsSun = world.Places[name].Parent.Length == 0,
                HasSea = StockSeas.Contains(name),
            };
            // A sea under no air is not looked for.
            made.MayHaveSea = RacePlanetPlace.Stock.ContainsKey(name) ? made.HasSea : made.HasGround && made.HasAir;
            return made;
        }

        internal static IReadOnlyList<StatWorld> AllOf(RaceManifest race)
        {
            RaceContentTable table;
            RaceContentTables.TryGet(race.ContentTableId, out table);
            return AllOf(table);
        }

        internal static IReadOnlyCollection<string> NamesOf(IEnumerable<StatWorld> worlds) => worlds.Select(w => w.Name).ToList();
    }
}
