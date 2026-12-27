using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Tests.Generators;
using Parsek.Tests.LoopRules;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// Shared folders in which a friend loops a made-up flight of <see cref="ForgedFlights"/> (multiplayer R7-12): the flights, their
    /// files and the launches are what the export writes for that loop, so a lane that plays one proves both ends.
    /// </summary>
    internal static class FlownLoopFolders
    {
        /// <summary>The persistentId stock's Jumping Flea is saved with, and so the one of each ship launched from it.</summary>
        internal const uint JumpingFleaPid = 2905720181;

        /// <summary>By folder name: the made-up flight.</summary>
        internal static readonly SortedDictionary<string, string> All = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            { "friend-duna-loop", "kerbin-duna-burn-round-the-sun" },
            { "friend-station-loop", "kerbin-ground-orbit-station-landing" },
        };

        internal static RaceFolderBuilder Build(string name)
        {
            string root = Path.Combine(Path.GetTempPath(), "parsek-flown-loop-" + Guid.NewGuid().ToString("N"));
            Reset();
            using (LoopWorld world = LoopWorld.Stock())
            {
                try
                {
                    ForgedFlights.Entry entry = ForgedFlights.Get(All[name]);
                    Stop[] stops = entry.Stops();
                    foreach (Stop stop in stops.Where(s => s.Kind == StopKind.Station))
                        stop.StationPid = JumpingFleaPid;
                    ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, entry.TakesLevel, stops);
                    made.Name = name;
                    ForgedSave.WriteSidecars(ForgedSave.Prefix + name, made, Path.Combine(root, "Parsek", "Recordings"));
                    LoopFlight flight = ForgedFlights.Play(world, made, false);
                    if (flight.Refusal != null)
                        throw new InvalidOperationException(name + ": " + flight.Refusal);
                    // The export asks the store which missions are looped.
                    MissionStore.EnsureDefaultsForTrees(RecordingStore.CommittedTrees);
                    Mission mission = MissionStore.Missions.First(m => m.TreeId == flight.Tree.Id);
                    mission.LoopPlayback = true;
                    mission.LoopTimeUnit = LoopTimeUnit.Auto;
                    mission.LoopAnchorUT = mission.LoopTrueWindowsFromUT = flight.NowUT;
                    mission.ExcludedIntervalKeys.UnionWith(flight.Mission.ExcludedIntervalKeys);
                    flight.Mission = mission;
                    flight.Build();
                    GhostPlaybackLogic.LoopUnitSet units = MissionLoopUnitBuilder.Build(new List<Mission> { mission }, flight.Trees, flight.Committed, 30.0,
                        world.Bodies, flight.Mode);
                    PlannedLoops.Note(units, world.Bodies, flight.NowUT);
                    LoopTails.Show(units.LiveAt(flight.NowUT, new List<int>()));
                    RaceFolderBuilder race = new RaceFolderBuilder().TestGame();
                    race.Player("Ada").ShareModel(root, "2026-12-22T19:00:00Z");
                    return race;
                }
                finally
                {
                    Reset();
                    if (Directory.Exists(root))
                        Directory.Delete(root, true);
                }
            }
        }

        private static void Reset()
        {
            LoopTails.Show(null);
            LoopTails.Forget();
            PlaybackRows.Clear();
            PlannedLoops.Clear();
            MissionStore.ResetForTesting();
            LoopFlight.ResetProduct();
        }
    }
}
