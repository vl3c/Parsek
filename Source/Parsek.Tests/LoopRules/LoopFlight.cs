using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// One flight in a <see cref="LoopWorld"/>, and the loop unit the product builds for it: as a looped mission
    /// (<see cref="Loop"/>) or as a supply route (<see cref="AsRoute"/>). Both go through
    /// <c>MissionLoopUnitBuilder.Build</c>, the one entry both take in the game. The flight is a committed fixture
    /// (<see cref="Fixture"/>) or any made-up one already in the store (<see cref="FromStore"/>).
    /// </summary>
    internal sealed class LoopFlight
    {
        internal LoopWorld World;
        internal string Name;
        internal RecordingTree Tree;
        internal List<RecordingTree> Trees;
        internal List<Recording> Committed;
        internal GhostPlaybackLogic.LoopUnitSet Units;
        internal GhostPlaybackLogic.LoopUnit Unit;
        internal Mission Mission;
        internal Route Route;
        /// <summary>Why the product made no loop or route of it; null when <see cref="Unit"/> stands.</summary>
        internal string Refusal;
        /// <summary>The live clock the loop is switched on at: the recording's own end.</summary>
        internal double NowUT;
        /// <summary>How the ground of a body it lands on is timed: as the game builds every loop and route.</summary>
        internal TransitedBodyRotationMode Mode = ParsekSettings.LandingBodyAlignmentMode;
        /// <summary>The player asked for the recorded timing (<c>ParsekSettings.forceFaithfulLoopPlayback</c>).</summary>
        internal bool Faithful;
        /// <summary>The first recording of the ship <see cref="RuleAudit"/> follows, by the start of its id: with several ships let
        /// go by one carrier each is held to the rules by itself. Null: the one that goes to the most bodies.</summary>
        internal string AuditedShip;
        /// <summary>What a test does to a ghost before anyone sees it (null: it is not drawn), to plant a fault that a check has
        /// to find. The map is asked separately and never planted.</summary>
        internal Func<ProbeGhost, double, ProbeGhost?> Planted;

        internal static void ResetProduct()
        {
            ResetStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        /// <summary>Empties everything a flight leaves in the product, and leaves a test's log capture as it is.</summary>
        internal static void ResetStores()
        {
            ReaimPlaybackResolver.Shared.ClearOverridesForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            RouteStore.ResetForTesting();
            ForgetBuilds();
            MissionRelaunchSchedule.SearchesAtOnceForTesting = true;
            VesselNameStore.ResetForTesting();
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            GhostPlaybackLogic.ResetForTesting();
            GhostMapPresence.NoteMapLoopUnits(null); // a probe notes its own
        }

        /// <summary>A committed fixture's tree (the one whose id starts with <paramref name="treePrefix"/>, else the
        /// one with the longest flight) with the save's own vessels live beside it.</summary>
        internal static LoopFlight Fixture(LoopWorld world, string fixture, string treePrefix = null)
        {
            string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture);
            Assert.True(Directory.Exists(dir), "fixture missing: " + fixture);
            OptimizerRepeatPassSweepTests.LoadFixture(dir);
            // Which half of an undock is the station is read from the parts (StationLeaveInversion).
            foreach (RecordingTree tree in RecordingStore.CommittedTrees)
            {
                if (tree.BranchPoints.Exists(b => b.Type == BranchPointType.Undock))
                    UndockStationHalfTests.LoadSnapshots(dir, tree);
            }
            VesselNameStore.Load(FixtureCorpus.ScenarioNode(dir));
            world.AddStationsFromSave(FixtureCorpus.LoadTextNode(Path.Combine(dir, "persistent.sfs")));
            return FromStore(world, fixture, treePrefix);
        }

        /// <summary>The flight of a tree that is in the <c>RecordingStore</c> already.</summary>
        internal static LoopFlight FromStore(LoopWorld world, string name, string treePrefix = null)
        {
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            RecordingTree tree = treePrefix != null
                ? trees.Single(t => t.Id.StartsWith(treePrefix, StringComparison.Ordinal))
                : trees.OrderByDescending(t => t.Recordings.Values.Max(r => r.EndUT) - t.Recordings.Values.Min(r => r.StartUT)).First();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
            foreach (Recording r in committed)
                CoastBridgePlayback.Bridges(r, world.BridgeBodyOf);
            return new LoopFlight
            {
                World = world, Name = name, Trees = trees, Tree = tree, Committed = committed,
                NowUT = tree.Recordings.Values.Max(r => r.EndUT),
            };
        }

        internal LoopFlight OnRecordedTiming(bool faithful)
        {
            Faithful = faithful;
            return this;
        }

        /// <summary>Loops it as the player does today: switched on now, as often as it can, on true transfer windows
        /// (<c>MissionStore.SetLoopEnabled</c> stamps those on every loop it switches on).</summary>
        internal LoopFlight Loop(Action<Mission> change = null)
        {
            Mission = new Mission("m-" + Tree.Id, Tree.Id, Name)
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0,
                LoopAnchorUT = NowUT, LoopTrueWindowsFromUT = NowUT,
            };
            change?.Invoke(Mission);
            return Build();
        }

        /// <summary>Makes the supply route the route window would offer (<c>RouteCreationService.CreatePausedFromCandidate</c>),
        /// switches it on now, and takes its backing mission. As often as it can: the interval is one run.</summary>
        /// <param name="trim">The part of the flight the player makes the route of; null is all of it.</param>
        internal LoopFlight AsRoute(RouteTrimChoice trim = null)
        {
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(Tree, trim: trim);
            if (!analysis.IsEligible)
            {
                Refusal = "no route: " + analysis.Status + " " + analysis.RejectDetail;
                return this;
            }
            Route = RouteBuilder.BuildRoute(analysis, Tree,
                new RouteBuilder.RouteCreationInputs { Name = Name, DispatchIntervalSeconds = 1.0 },
                Game.Modes.SANDBOX, () => "route-" + Name, RouteStatus.Paused, allowIntervalBelowTransit: true, trim: trim).Route;
            if (Route == null)
            {
                Refusal = "no route built";
                return this;
            }
            RouteStore.AddRoute(Route);
            // The last step of the creation: a run that leaves out the docked waits it may.
            IBodyInfo prior = RouteOrchestrator.LoopUnitBodyInfoForTesting;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = World.Bodies;
            try { RouteStaySwitch.SwitchIdle(Route, NowUT, "create"); }
            finally { RouteOrchestrator.LoopUnitBodyInfoForTesting = prior; }
            Route.DispatchInterval = Route.RunSeconds;
            Route.LoopAnchorUT = NowUT;
            Route.Status = RouteStatus.Active;
            Mission = RouteBackingMission.BuildMission(Route, NowUT);
            Build();
            // The first tick says from when the further ships of a flight between planets count.
            bool ships;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = World.Bodies;
            try { ships = Refusal == null && RouteOrchestrator.CountFurtherShips(Route, Unit, NowUT); }
            finally { RouteOrchestrator.LoopUnitBodyInfoForTesting = prior; }
            if (ships)
            {
                Mission = RouteBackingMission.BuildMission(Route, NowUT);
                Build();
            }
            return this;
        }

        /// <summary>The same loop or route after the player saved at <paramref name="ut"/>, quit and loaded again: the mission or
        /// the route as its save node holds it, the runs that are over marked as delivered, the stations' orbits told from then
        /// on, and nothing left in the product's memory.</summary>
        internal LoopFlight Reload(double ut, bool savedByThisBuild = true, bool routeTicked = false)
        {
            var again = new LoopFlight { World = World, Name = Name, Tree = Tree, Trees = Trees, Committed = Committed, NowUT = ut, Faithful = Faithful };
            if (Route != null)
            {
                double lasts = Unit.SpanEndUT - Unit.SpanStartUT;
                List<LaunchTable.Launch> flown = LaunchTable.First(Unit, 4);
                for (int n = 8; n < 1000 && flown.Count == n / 2 && flown[flown.Count - 1].UT + lasts < ut; n *= 2)
                    flown = LaunchTable.First(Unit, n);
                foreach (LaunchTable.Launch over in flown.TakeWhile(l => !routeTicked && l.UT + lasts < ut))
                {
                    Route.LastObservedLoopCycleIndex = over.Cycle;
                    foreach (RouteStop stop in Route.Stops)
                        stop.LastFiredCycleIndex = over.Cycle;
                }
                RouteOrchestrator.ReconcileCursorClock(Route, Unit, ut);
                var node = new ConfigNode("ROUTE");
                RouteCodec.SerializeInto(Route, node);
                again.Route = RouteCodec.DeserializeFrom(node);
                Assert.NotNull(again.Route);
                RouteStore.ResetForTesting();
                RouteStore.AddRoute(again.Route);
            }
            else
            {
                var node = new ConfigNode("MISSION");
                Mission.Save(node);
                again.Mission = Mission.Load(node);
            }
            var parsekNode = new ConfigNode("PARSEK");
            if (savedByThisBuild)
                MissionLoopUnitBuilder.SaveRuns(parsekNode, Math.Max(ut, NowUT));
            ForgetBuilds();
            ForgetSearches();
            MissionLoopUnitBuilder.LoadRuns(parsekNode);
            World.TellStationsAnewAt(ut);
            if (again.Route != null)
                again.Mission = RouteBackingMission.BuildMission(again.Route, ut);
            return again.Build();
        }

        internal static void ForgetBuilds()
        {
            ReaimPlaybackResolver.Shared.ForgetWindowsForTesting();
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            MissionLoopUnitBuilder.ForgetDrawnUnits();
            MissionLoopUnitBuilder.ForgetSavedRuns();
            StationLoopCancel.ResetForTesting();
            StationsLeft.Forget();
        }

        // What the launches found for a tour or a moon's turn do not say: the bodies they were found among. A search is seconds
        // of work and finds the same launches again, so the tests of one flight share it, as the scenes of one game do.
        private static string searchedIn;

        private static void KeepSearchesOf(LoopWorld world)
        {
            if (searchedIn != world.Numbers)
                ForgetSearches();
            searchedIn = world.Numbers;
        }

        /// <summary>Forgets the launches found so far, for a test of how much is searched for.</summary>
        internal static void ForgetSearches()
        {
            MissionLoopUnitBuilder.ForgetToursForTesting();
            ReaimPlaybackResolver.Shared.ResetForTesting();
        }

        /// <summary>The same loop or route after a change to its recordings.</summary>
        internal LoopFlight Rebuild()
        {
            ForgetBuilds();
            return Build();
        }

        /// <summary>The same loop built again at <paramref name="ut"/> in the same game, as when its station's orbit reads
        /// differently.</summary>
        internal LoopFlight BuildAgain(double ut)
        {
            NowUT = ut;
            return Build();
        }

        /// <summary>Builds the unit again, with all the product keeps in a session.</summary>
        internal LoopFlight Build()
        {
            World.BuildUT = NowUT;
            KeepSearchesOf(World);
            GhostPlaybackLogic.LoopUnitSet all = MissionLoopUnitBuilder.Build(new List<Mission> { Mission }, Trees, Committed, 30.0, World.Bodies, Mode, Faithful);
            PlaybackRows.Publish(all.Ships?.Rows);
            EveryUnit = all;
            ships = null;
            besideStations = all.BesideStations;
            waysOut = all.WaysOut;
            List<GhostPlaybackLogic.LoopUnit> recorded = all.UnitsByOwner.Values.Where(u => u.OwnerIndex < Committed.Count).ToList();
            var parted = new HashSet<int>(recorded.SelectMany(u => u.Parted).Select(u => u.OwnerIndex));
            recorded.RemoveAll(u => parted.Contains(u.OwnerIndex));
            Refusal = recorded.Count != 1 ? "the builder made " + recorded.Count + " loop units" : null;
            if (Refusal == null)
            {
                SetUnit(recorded[0]);
                all.Ships?.TryGet(Unit.OwnerIndex, out ships);
            }
            OnlyFinishing = ships != null ? new List<GhostPlaybackLogic.LoopUnit>() : all.UnitsByOwner.Values.Where(u => u.OwnerIndex >= Committed.Count).ToList();
            return this;
        }

        /// <summary>All loop units as <see cref="Build"/> made them, for a scene that plays the flight.</summary>
        internal GhostPlaybackLogic.LoopUnitSet EveryUnit { get; private set; }

        private GhostPlaybackLogic.FlightShips ships;
        private BesideStationPaths besideStations;
        private Parsek.Reaim.PredictedWaysOut waysOut;

        /// <summary>How many ships of the flight are under way at once, the recorded one's own among them.</summary>
        internal int Ships => ships?.Count ?? 1;

        internal GhostPlaybackLogic.FlightShips EveryShip => ships;

        /// <summary>The further ships of a flight that has one at a time by now: each ends the run it had at the update, on a row of its own.</summary>
        internal List<GhostPlaybackLogic.LoopUnit> OnlyFinishing { get; private set; } = new List<GhostPlaybackLogic.LoopUnit>();

        /// <summary>The first launches of all ships of the flight together, in the order they leave, each ending
        /// <paramref name="takes"/> after it leaves.</summary>
        internal List<AuditLaunch> LaunchesOfAllShips(double takes)
        {
            // Those of a search are not known until each ship is asked for them.
            foreach (GhostPlaybackLogic.LoopUnit unit in Enumerable.Range(0, Ships).Select(s => ships[s]).Where(u => u.DrawsEachLaunch))
                LaunchTable.First(unit, (MatrixTests.Launches - 2) / Ships + 2);
            List<AuditLaunch> all = Enumerable.Range(0, Ships + MatrixTests.Launches - 1)
                .Select(n => ships.TryGetShip(n, out int ship, out long cycle) ? ships[ship].Launches.LaunchUT(cycle) : double.NaN)
                .Where(ut => !double.IsNaN(ut)).Select(ut => new AuditLaunch { LaunchUT = ut, EndUT = ut + takes }).ToList();
            // A ship that leaves again was home by then: its run was not the longest.
            for (int i = 0; i + Ships < all.Count; i++)
                all[i].EndUT = Math.Min(all[i].EndUT, all[i + Ships].LaunchUT);
            return all;
        }

        /// <summary>Ship <paramref name="ship"/> of the flight (from 1) as a flight of its own, on the rows the scenes play it on
        /// (<see cref="PlaybackRows"/>).</summary>
        internal LoopFlight FurtherShip(int ship)
        {
            List<Recording> rows = PlaybackRows.All.ToList();
            RecordingTree tree = Tree.ForShip(ship, r => rows.SingleOrDefault(x => x.RecordingId == ShipRowId.Of(r.RecordingId, ship)) ?? r.CreateShipRow(ship));
            var of = new LoopFlight
            {
                World = World, Name = Name + " ship " + ship, Tree = tree, Committed = rows, NowUT = NowUT, Mission = Mission,
                Trees = Trees.Select(t => ReferenceEquals(t, Tree) ? tree : t).ToList(), besideStations = besideStations, waysOut = waysOut, AuditedShip = AuditedShip, Planted = Planted,
            };
            of.SetUnit(ships[ship]);
            return of;
        }

        /// <summary>Plays another unit than the product's, to see what a wrong one looks like.</summary>
        internal void SetUnit(GhostPlaybackLogic.LoopUnit unit)
        {
            Unit = unit;
            var ships = new[] { unit }.Concat(unit.Parted).ToList();
            Units = new GhostPlaybackLogic.LoopUnitSet(
                ships.ToDictionary(u => u.OwnerIndex),
                ships.SelectMany(u => u.MemberIndices.Select(i => (Member: i, u.OwnerIndex))).ToDictionary(m => m.Member, m => m.OwnerIndex))
                .WithBesideStations(besideStations).WithWaysOut(waysOut);
        }

        /// <summary>The recordings of the flight, those of the ships that part from it (<see cref="GhostPlaybackLogic.LoopUnit.Parted"/>)
        /// among them.</summary>
        internal IEnumerable<int> Members => Unit.MemberIndices.Concat(Unit.Parted.SelectMany(u => u.MemberIndices));

        /// <summary>Plays a unit of a later build, with the ways to and from its stations that build worked out.</summary>
        internal void SetUnit(GhostPlaybackLogic.LoopUnit unit, GhostPlaybackLogic.LoopUnitSet built)
        {
            besideStations = built.BesideStations;
            waysOut = built.WaysOut;
            SetUnit(unit);
        }

        internal GhostPlaybackLogic.LoopUnit UnitOf(int member)
            => Units.TryGetUnitForMember(member, out GhostPlaybackLogic.LoopUnit of) ? of : Unit;

        internal double StartOf(int member) => UnitOf(member).MemberStartUT(member, Committed[member].StartUT);

        /// <summary>Where a member's own flight ends; it may be drawn on from there (<see cref="LoopTails"/>).</summary>
        internal double EndOf(int member) => UnitOf(member).MemberFlownEndUT(member, Committed[member]);

        internal double EndUT => Unit.Parted.Select(u => u.SpanEndUT).Append(Unit.SpanEndUT).Max();

        internal Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> Windows()
            => Members.ToDictionary(i => i, i => new GhostPlaybackLogic.LoopUnit.MemberWindow(StartOf(i), EndOf(i)));

        internal MissionTrip Trip() => MissionTripReader.Read(Tree, Windows(), Committed, World.Bodies);
    }

    internal static class FlownEnds
    {
        /// <summary>Where a member's own flight ends, without what is drawn past the end of its recording.</summary>
        internal static double MemberFlownEndUT(this GhostPlaybackLogic.LoopUnit unit, int member, Recording rec)
            => unit.TryGetDrawnTail(member, out _, out _) ? rec.EndUT : unit.MemberEndUT(member, rec.EndUT);
    }
}
