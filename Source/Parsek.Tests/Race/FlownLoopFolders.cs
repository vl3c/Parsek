using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Parsek.Tests.LoopRules;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// Shared folders in which a friend loops a made-up flight of <see cref="ForgedFlights"/> or sends it as a supply route
    /// (multiplayer R7-12): the flights, their files and the launches are what the export writes for that loop or route, so a lane
    /// that plays one proves both ends.
    /// </summary>
    internal static class FlownLoopFolders
    {
        /// <summary>The persistentId stock's Jumping Flea is saved with, and so the one of each ship launched from it.</summary>
        internal const uint JumpingFleaPid = 2905720181;

        /// <summary>By folder name: the made-up flight.</summary>
        internal static readonly SortedDictionary<string, string> All = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            { "friend-duna-loop", "kerbin-duna-burn-round-the-sun" },
            { "friend-mun-station-loop", "kerbin-ground-mun-station" },
            { "friend-station-loop", "kerbin-ground-orbit-station-landing" },
            { "friend-supply-route", "kerbin-ground-orbit-station-landing" },
            { "friend-supply-route-paused", "kerbin-ground-orbit-station-landing" },
        };

        /// <summary>How long after its fourth launch the route is paused: that ship is on its way to the station then.</summary>
        internal const double PausedAfterSeconds = 700.0;

        /// <summary>How long after its flight has ended the route is switched on: its first ship then docks where the
        /// station's orbit crosses the equator, and RACE-47 can put a ship beside the two.</summary>
        private const double SwitchedOnAfterSeconds = 48500.0;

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
                    bool asRoute = name.StartsWith("friend-supply-route", StringComparison.Ordinal);
                    LoopFlight flight = ForgedFlights.Play(world, made, asRoute, asRoute ? SwitchedOnAfterSeconds / Situations.YearSeconds : 0.0);
                    if (flight.Refusal != null)
                        throw new InvalidOperationException(name + ": " + flight.Refusal);
                    RaceFolderBuilder race = new RaceFolderBuilder().TestGame();
                    if (asRoute)
                        SendTheRoute(race.Player("Ada"), flight, root, name == "friend-supply-route-paused");
                    else
                        Loop(race.Player("Ada"), flight, root);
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

        private static void Loop(RacePlayerBuilder player, LoopFlight flight, string root)
        {
            // The export asks the store which missions are looped.
            MissionStore.EnsureDefaultsForTrees(RecordingStore.CommittedTrees);
            Mission mission = MissionStore.Missions.First(m => m.TreeId == flight.Tree.Id);
            mission.LoopPlayback = true;
            mission.LoopTimeUnit = LoopTimeUnit.Auto;
            mission.LoopAnchorUT = mission.LoopTrueWindowsFromUT = flight.NowUT;
            mission.ExcludedIntervalKeys.UnionWith(flight.Mission.ExcludedIntervalKeys);
            flight.Mission = mission;
            flight.Build();
            Look(Units(flight), flight, flight.NowUT);
            player.ShareModel(root, "2026-12-22T19:00:00Z");
        }

        /// <summary>
        /// A standing for each change of the route: it is switched on, its second ship finds no room and stays home, the third
        /// leaves. Paused, it is in no scene any more.
        /// </summary>
        private static void SendTheRoute(RacePlayerBuilder player, LoopFlight flight, string root, bool pausedToo)
        {
            Route route = flight.Route;
            GhostPlaybackLogic.LoopUnitSet units = Units(flight);
            Look(units, flight, flight.NowUT);
            player.ShareModel(root, "2026-12-22T19:00:00Z");
            double[] launches = player.Newest.Loops.Single().Launches.Select(l => l.UT).ToArray();
            route.HeldLaunches = new List<HeldLaunch> { new HeldLaunch { LaunchUT = launches[1] } };
            Look(units, flight, launches[1] + 5.0);
            player.ShareModel(root, "2026-12-22T19:20:00Z");
            route.HeldLaunches[0] = new HeldLaunch { LaunchUT = launches[1], Passed = true };
            Look(units, flight, launches[2] + 5.0);
            player.ShareModel(root, "2026-12-22T19:40:00Z");
            if (!pausedToo)
                return;
            route.Status = RouteStatus.Paused;
            Look(GhostPlaybackLogic.LoopUnitSet.Empty, flight, launches[3] + PausedAfterSeconds);
            player.ShareModel(root, "2026-12-22T20:00:00Z");
        }

        private static GhostPlaybackLogic.LoopUnitSet Units(LoopFlight flight)
            => MissionLoopUnitBuilder.Build(new List<Mission> { flight.Mission }, flight.Trees, flight.Committed, 30.0, flight.World.Bodies, flight.Mode);

        /// <summary>A frame of the scene at that date.</summary>
        private static void Look(GhostPlaybackLogic.LoopUnitSet units, LoopFlight flight, double ut)
        {
            PlannedLoops.Note(units, flight.World.Bodies, ut, units == GhostPlaybackLogic.LoopUnitSet.Empty ? new Mission[0] : new[] { flight.Mission });
            LoopTails.Show(units.LiveAt(ut, new List<int>()));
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
