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
        /// Outward from the sun, each planet before its moons. Of the game's table, which is one file for all players, and never
        /// of what is installed here.
        /// </summary>
        /// <param name="table">Null for a game that names none: it has KSP's own planets.</param>
        internal static IReadOnlyList<StatWorld> AllOf(RaceContentTable table)
        {
            if (table == null && !RaceContentTables.TryGet(RaceContentTables.CurrentId, out table))
                return new StatWorld[0];
            return LadderWorlds.Outward(table.World).ConvertAll(name => new StatWorld
            {
                Name = name,
                HasGround = table.World.Places[name].HasGround,
                HasAir = LadderWorlds.HasAir(table.World, name),
                IsHome = name == RacePlanetPlace.Home,
                IsSun = table.World.Places[name].Parent.Length == 0,
            });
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
