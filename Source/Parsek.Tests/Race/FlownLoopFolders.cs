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
    /// Shared folders in which a rival loops a made-up flight of <see cref="ForgedFlights"/>, or one that was flown in the game, or sends it as a supply route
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
            { "rival-base-route", "kerbin-station-kerbin-base-and-back" },
            { "rival-circling-route", "kerbin-ground-two-near-stations" },
            { "friend-duna-loop", "kerbin-duna-burn-round-the-sun" },
            { "friend-mun-station-loop", "kerbin-ground-mun-station" },
            { "friend-station-loop", "kerbin-ground-orbit-station-landing" },
            { "friend-supply-route", "kerbin-ground-orbit-station-landing" },
            { "friend-supply-route-paused", "kerbin-ground-orbit-station-landing" },
            { "rival-long-stay", "kerbin-station-long-stay" },
            { "rival-pushed-station-loop", "kerbin-ground-two-stations-mun-station" },
            { "rival-tour-route", "kerbin-past-eve-duna-station" },
        };

        /// <summary>By folder name: the committed save with the flight. What these launches do no made-up flight has.</summary>
        internal static readonly SortedDictionary<string, string> Flown = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            { "rival-hurrying-loop", "station-stay-recorded" },
            { "rival-led-in-route", "duna-depot-undocked" },
        };

        /// <summary>How long after its fourth launch the route is paused: that ship is on its way to the station then.</summary>
        internal const double PausedAfterSeconds = 700.0;

        /// <summary>How long after its flight has ended the route is switched on: its first ship then docks where the
        /// station's orbit crosses the equator, and RACE-47 can put a ship beside the two.</summary>
        private const double SwitchedOnAfterSeconds = 48500.0;

        /// <summary>The three stations of the ship that stays docked are on orbits as steep as this: over the ground they go round
        /// another way each lap.</summary>
        private const double StaysInclinationDeg = 20.0;

        /// <summary>As FFL-184 raises the first station of the ship that circles aside: after a stay docked it leaves 11 km from its own path.</summary>
        private const double PushedUpMeters = 3000.0;

        /// <summary>The space center of the player who joins the rival's game; the base stands 314 m north of its launch pad, on
        /// level ground.</summary>
        internal static SiteRow SecondSite => SiteTable.Get(RaceFormat.SiteTableKerbinEquator1)[1];
        internal static double BaseLatitude => SecondSite.PadLatitude + 0.03;

        internal static RaceFolderBuilder Build(string name)
        {
            string root = Path.Combine(Path.GetTempPath(), "parsek-flown-loop-" + Guid.NewGuid().ToString("N"));
            Reset();
            LaunchList.MsForTesting = () => 0.0;
            // The folders are committed: twelve launches a ship would make them six times as large.
            LaunchList.BetweenPlanetsForTesting = 2;
            using (LoopWorld world = LoopWorld.Stock())
            {
                try
                {
                    bool asRoute = !name.EndsWith("-loop", StringComparison.Ordinal);
                    if (Flown.TryGetValue(name, out string save))
                    {
                        LoopFlight played = LoopFlight.Fixture(world, save);
                        // The files of the save are read where they are committed; only the folder made here is taken away again.
                        return Shared(name, asRoute ? played.AsRoute() : played.Loop(), asRoute, Path.Combine(FixtureCorpus.HarnessSavesRoot(), save));
                    }
                    ForgedFlights.Entry entry = ForgedFlights.Get(All[name]);
                    Stop[] stops = entry.Stops();
                    if (name == "rival-long-stay")
                        foreach (Stop stop in stops)
                            stop.IncDeg = StaysInclinationDeg;
                    foreach (Stop stop in stops.Where(s => s.Kind == StopKind.Base))
                    {
                        stop.Lat = BaseLatitude;
                        stop.Lon = SecondSite.PadLongitude;
                        stop.Altitude = SecondSite.GroundHeightMeters;
                    }
                    // The first the ship comes to: a lane puts the player's ship beside that one.
                    Stop beside = stops.Skip(1).FirstOrDefault(s => s.Kind == StopKind.Station || s.Kind == StopKind.Base);
                    if (beside != null)
                        beside.StationPid = JumpingFleaPid;
                    ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, entry.TakesLevel, stops);
                    made.Name = name;
                    ForgedSave.WriteSidecars(ForgedSave.Prefix + name, made, Path.Combine(root, "Parsek", "Recordings"));
                    LoopFlight flight = ForgedFlights.Play(world, made, asRoute, name == "friend-supply-route" || name == "friend-supply-route-paused" ? SwitchedOnAfterSeconds / Situations.YearSeconds : 0.0);
                    if (name == "rival-pushed-station-loop")
                    {
                        world.ShiftStation(beside.StationPid, flight.NowUT, PushedUpMeters);
                        LoopFlight.ForgetBuilds();
                    }
                    return Shared(name, flight, asRoute, root);
                }
                finally
                {
                    Reset();
                    if (Directory.Exists(root))
                        Directory.Delete(root, true);
                }
            }
        }

        private static RaceFolderBuilder Shared(string name, LoopFlight flight, bool asRoute, string save)
        {
            if (flight.Refusal != null)
                throw new InvalidOperationException(name + ": " + flight.Refusal);
            RaceFolderBuilder race = new RaceFolderBuilder().TestGame();
            if (asRoute)
                SendTheRoute(race.Player("Ada"), flight, save, name);
            else
                Loop(race.Player("Ada"), flight, save);
            return race;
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
        /// leaves. Paused, it is in no scene any more. A rival's route is switched on, and that is all.
        /// </summary>
        private static void SendTheRoute(RacePlayerBuilder player, LoopFlight flight, string root, string name)
        {
            Route route = flight.Route;
            GhostPlaybackLogic.LoopUnitSet units = Units(flight);
            Look(units, flight, flight.NowUT);
            player.ShareModel(root, "2026-12-22T19:00:00Z");
            if (name.StartsWith("rival-", StringComparison.Ordinal))
                return;
            double[] launches = player.Newest.Loops.Single().Launches.Select(l => l.UT).ToArray();
            route.HeldLaunches = new List<HeldLaunch> { new HeldLaunch { LaunchUT = launches[1] } };
            Look(units, flight, launches[1] + 5.0);
            player.ShareModel(root, "2026-12-22T19:20:00Z");
            route.HeldLaunches[0] = new HeldLaunch { LaunchUT = launches[1], Passed = true };
            Look(units, flight, launches[2] + 5.0);
            player.ShareModel(root, "2026-12-22T19:40:00Z");
            if (name != "friend-supply-route-paused")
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
            LaunchList.MsForTesting = null;
            LaunchList.BetweenPlanetsForTesting = null;
            LoopTails.Show(null);
            LoopTails.Forget();
            PlaybackRows.Clear();
            PlannedLoops.Clear();
            MissionStore.ResetForTesting();
            LoopFlight.ResetProduct();
        }
    }
}
