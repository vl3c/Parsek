using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Display;
using Parsek.Logistics;
using Parsek.MapRender;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A committed flight looped the way a lane's <c>MissionConfig loop=true</c> loops it, with no game: the save's
    /// own mission entry, the real optimizer pass and unit builder, the stock bodies of <see cref="LoopWorld"/>, and
    /// the real crossing census fed the orbits the map draws. It has no timing of its own: every instant is asked of the
    /// unit's clock.
    /// </summary>
    internal sealed class ReplayLaneModel : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly string dir, temporary;
        private readonly SortedSet<int> seen = new SortedSet<int>();
        internal readonly LoopWorld World;
        internal GhostPlaybackLogic.LoopUnit Unit { get; private set; }
        internal GhostPlaybackLogic.LoopUnitSet Units { get; private set; }
        internal readonly bool Built;
        internal readonly Mission Mission;
        internal readonly RecordingTree Tree;
        internal readonly List<Recording> Committed;
        internal readonly double SwitchOnUT;
        /// <summary>The save's vessels.</summary>
        internal readonly ConfigNode FlightState;
        /// <summary>The save's own Parsek data.</summary>
        internal readonly ConfigNode Scenario;

        /// <param name="switchOnUT">When the lane switches the loop on; NaN is 5 s after the save's own clock.</param>
        /// <param name="forged">The forged flight the lane injects into the fixture, by its preset name. One that is looped in the save
        /// already runs on from the save's clock.</param>
        /// <param name="interval">The seconds between launches the lane asks for; NaN is as often as it can.</param>
        /// <param name="gameSun">With the Sun's pull to the digit the game has: the numbers a lane pins whole.</param>
        internal ReplayLaneModel(string fixture, string treeId = null, double switchOnUT = double.NaN, string forged = null, double interval = double.NaN, bool gameSun = false)
        {
            dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture);
            if (forged != null) dir = temporary = ForgedSave.InjectIntoCopy(forged, dir);
            World = forged != null ? ForgedSave.World(forged) : gameSun ? LoopWorld.StockAsTheGameReadsIt() : LoopWorld.Stock();
            FlightState = FixtureCorpus.LoadTextNode(Path.Combine(dir, "persistent.sfs")).GetNode("GAME").GetNode("FLIGHTSTATE");
            World.AddStationsFromSave(FlightState);
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.ClearOverridesForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(dir);
            VesselNameStore.Load(FixtureCorpus.ScenarioNode(dir)); // the links from a recorded vessel to the one it is now
            // The game loads the save through the optimizer: a row it cuts plays under a new id.
            CommittedListOptimizer.RunOptimizationPass();
            Committed = RecordingStore.CommittedRecordings.ToList();
            CommittedListOptimizer.PopulateLoopSyncParentIndices(Committed);
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            Tree = treeId == null ? trees.Single() : trees.SingleOrDefault(t => t.Id == treeId)
                ?? throw new ArgumentException("no tree " + treeId + ", the save holds " + string.Join(" ", trees.Select(t => t.Id)));
            Scenario = FixtureCorpus.ScenarioNode(dir);
            bool runs = forged != null && ForgedSave.IsOldLoop(forged);
            SwitchOnUT = runs ? SaveUT(dir) : double.IsNaN(switchOnUT) ? SaveUT(dir) + 5.0 : switchOnUT;
            ConfigNode saved = Scenario.GetNodes("MISSION").FirstOrDefault(n => n.GetValue("treeId") == Tree.Id);
            Mission = saved != null ? Mission.Load(saved) : new Mission("m-" + Tree.Id, Tree.Id, Tree.TreeName);
            Mission.LoopPlayback = true;
            if (!double.IsNaN(interval))
            {
                Mission.LoopTimeUnit = LoopTimeUnit.Sec;
                Mission.LoopIntervalSeconds = interval;
            }
            if (runs)
            {
                // The game's own load, which gives the loop the date the rules of 1.0.7 hold from.
                MissionStore.ResetForTesting();
                MissionStore.Load(Scenario);
                MissionStore.RestampLoopsAheadOfClock(SwitchOnUT, false, "dry run");
                Mission = MissionStore.FindById(Mission.Id);
            }
            else
                Mission.LoopAnchorUT = Mission.LoopTrueWindowsFromUT = Mission.LoopRules107FromUT = SwitchOnUT; // MissionStore.SetLoopEnabled
            Built = MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(Mission, trees, Committed, 30.0, World.Bodies,
                TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit unit);
            Unit = unit;
            if (!Built) return;
            GhostPlaybackLogic.LoopUnitSet all = MissionLoopUnitBuilder.Build(
                new[] { Mission }, trees, Committed, 30.0, World.Bodies, TransitedBodyRotationMode.Loose);
            PlaybackRows.Publish(all.Ships?.Rows);
            // The map asks these which way a launch's whole path is turned.
            GhostMapPresence.NoteMapLoopUnits(Units = all);
            LoopTails.Show(all);
            if (all.Ships != null && all.Ships.TryGet(Unit.OwnerIndex, out GhostPlaybackLogic.FlightShips ships))
                for (int ship = 1; ship < ships.Count; ship++)
                    FurtherShips.Add(new ReplayLaneModel(this, ship, ships[ship]));
            foreach (GhostPlaybackLogic.LoopUnit parted in Unit.Parted)
                FurtherShips.Add(new ReplayLaneModel(this, FurtherShips.Count + 1, parted));
        }

        /// <summary>Reads the recorded parts too, as the game does with every recording it loads.</summary>
        internal void LoadSnapshots() => UndockStationHalfTests.LoadSnapshots(dir, Tree);

        /// <summary>Has the map show this unit, a route's over the same flight, in place of the loop's own.</summary>
        internal void Show(GhostPlaybackLogic.LoopUnit unit)
        {
            Unit = unit;
            // With the way a ship leaves its station, as the scenes have it.
            Units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [Unit.OwnerIndex] = Unit },
                Unit.MemberIndices.ToDictionary(i => i, i => Unit.OwnerIndex)).WithBesideStations(besideStations);
            GhostMapPresence.NoteMapLoopUnits(Units);
        }

        /// <summary>The loop built again at <paramref name="ut"/> in the same game, as when a station's orbit reads differently. It shows
        /// the run that is finished first, then its own launches: <see cref="FollowBuild"/>.</summary>
        internal void BuildAgain(double ut)
        {
            World.BuildUT = World.ClockUT = ut;
            // As the scene builds it, which also says how a ship on its way goes over to a path that moved.
            GhostPlaybackLogic.LoopUnitSet all = MissionLoopUnitBuilder.Build(new[] { Mission }, RecordingStore.CommittedTrees.ToList(), Committed, 30.0, World.Bodies,
                TransitedBodyRotationMode.Loose);
            LastBuild = all;
            besideStations = all.BesideStations;
            if (FurtherShips.Count == 0 && all.Ships == null)
            {
                built = all.UnitsByOwner.Values.Single();
                Show(built.At(ut));
                return;
            }
            Assert.True(all.Ships != null && all.Ships.TryGet(Unit.OwnerIndex, out _), "the flight has no ships any more");
            all.Ships.TryGet(Unit.OwnerIndex, out GhostPlaybackLogic.FlightShips ships);
            PlaybackRows.Publish(all.Ships.Rows);
            LoopTails.Show(all);
            FurtherShips.Clear();
            built = ships[0];
            for (int i = 1; i < ships.Count; i++)
                FurtherShips.Add(new ReplayLaneModel(this, i, ships[i].At(ut)) { built = ships[i] });
            Unit = built.At(ut);
            ShowEveryShip();
        }

        // Every ship by the unit that plays it now: the run it finishes, or its own launches.
        private void ShowEveryShip()
        {
            GhostPlaybackLogic.LoopUnit[] play = new[] { this }.Concat(FurtherShips).Select(s => s.Unit).ToArray();
            Units = new GhostPlaybackLogic.LoopUnitSet(play.ToDictionary(u => u.OwnerIndex),
                play.SelectMany(u => u.MemberIndices.Select(i => (Row: i, u.OwnerIndex))).ToDictionary(x => x.Row, x => x.OwnerIndex)).WithBesideStations(besideStations);
            GhostMapPresence.NoteMapLoopUnits(Units);
        }

        /// <summary>The loop after a load at <paramref name="ut"/> of what <paramref name="save"/> holds of its ships on their way.</summary>
        internal void LoadAgain(ConfigNode save, double ut)
        {
            LoopFlight.ForgetBuilds();
            MissionLoopUnitBuilder.LoadRuns(save);
            BuildAgain(ut);
        }

        private GhostPlaybackLogic.LoopUnit built;
        private BesideStationPaths besideStations;

        /// <summary>What <see cref="BuildAgain"/> built last; null while the first build is played.</summary>
        internal GhostPlaybackLogic.LoopUnitSet LastBuild { get; private set; }

        /// <summary>The unit that plays is over with the run under way.</summary>
        internal bool FinishesARun => built.MemberIndices != null && !ReferenceEquals(built.RelaunchSchedule, Unit.RelaunchSchedule);

        /// <summary>True when another unit's clock runs from <paramref name="ut"/> on.</summary>
        internal bool FollowBuild(double ut)
        {
            bool further = false;
            foreach (ReplayLaneModel s in FurtherShips)
                further |= s.TakeUp(ut);
            bool first = TakeUp(ut);
            if (FurtherShips.Count == 0)
            {
                if (first) Show(Unit);
            }
            else if (first || further)
                ShowEveryShip();
            return first;
        }

        private bool TakeUp(double ut)
        {
            if (built.MemberIndices == null || ReferenceEquals(built.At(ut).RelaunchSchedule, Unit.RelaunchSchedule)) return false;
            Unit = built.At(ut);
            return true;
        }

        /// <summary>The further ships of a flight that leaves at every window, each on rows of its own, and those that part from
        /// the first on the way and fly on by themselves.</summary>
        internal readonly List<ReplayLaneModel> FurtherShips = new List<ReplayLaneModel>();
        private readonly int ship;

        /// <summary>The same save with <paramref name="unit"/> playing in it, on the rows published now.</summary>
        /// <param name="number">Tells its census from those of the units beside it.</param>
        internal ReplayLaneModel PlayedBy(int number, GhostPlaybackLogic.LoopUnit unit) => new ReplayLaneModel(this, number, unit);

        private ReplayLaneModel(ReplayLaneModel of, int ship, GhostPlaybackLogic.LoopUnit unit)
        {
            this.ship = ship;
            Unit = unit;
            Built = true;
            Committed = PlaybackRows.WithoutTails.ToList();
            dir = of.dir; World = of.World; Mission = of.Mission; Tree = of.Tree; SwitchOnUT = of.SwitchOnUT; FlightState = of.FlightState;
        }

        public void Dispose()
        {
            PlaybackRows.ShowTails(null);
            GhostMapPresence.NoteMapLoopUnits(null);
            ReaimPlaybackResolver.Shared.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            MissionStore.ResetForTesting();
            World.Dispose();
            if (temporary != null) Directory.Delete(temporary, true);
        }

        /// <summary>The unit a route of the save runs on once <c>RouteCommand action=activate</c> activates it.</summary>
        internal GhostPlaybackLogic.LoopUnit RouteUnit(string routeId, double activateUT, out Route route)
        {
            route = Route.DeserializeFrom(Named(FixtureCorpus.LoadTextNode(Path.Combine(dir, "persistent.sfs")), "ROUTE", routeId));
            Assert.True(route.Status == RouteStatus.Active || RouteOrchestrator.TryActivate(route, activateUT));
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(RouteBackingMission.BuildMission(route, activateUT),
                RecordingStore.CommittedTrees.ToList(), Committed, 30.0, World.Bodies, TransitedBodyRotationMode.Loose, false,
                out GhostPlaybackLogic.LoopUnit unit));
            return unit;
        }

        private static ConfigNode Named(ConfigNode n, string name, string id)
            => n.name == name && n.GetValue("id") == id ? n
                : n.nodes.Cast<ConfigNode>().Select(c => Named(c, name, id)).FirstOrDefault(c => c != null);

        internal static double SaveUT(string dir) => double.Parse(FixtureCorpus.LoadTextNode(Path.Combine(dir, "persistent.sfs"))
            .GetNode("GAME").GetNode("FLIGHTSTATE").GetValue("UT"), IC);

        internal double LaunchUT(long cycle)
        {
            if (Unit.RelaunchSchedule == null)
                return Unit.LaunchUTForCycle(cycle);
            Assert.True(Unit.RelaunchSchedule.TryGetLaunchUT(cycle, out double at), "no launch " + cycle);
            return at;
        }

        /// <summary>The live instant at which launch <paramref name="cycle"/> first shows <paramref name="recordedUT"/>,
        /// read off the unit's own clock.</summary>
        internal double LiveAt(long cycle, double recordedUT)
        {
            // No clock after the launch: that run is over and the next one waits.
            bool Reached(double ut) => !GhostPlaybackLogic.TryComputeUnitLoopUT(Unit, ut, out double head, out long c)
                || c > cycle || (c == cycle && head >= recordedUT);
            double lo = LaunchUT(cycle), step = Math.Max(1.0, recordedUT - Unit.SpanStartUT), hi = lo + step;
            for (int i = 0; i < 60 && !Reached(hi); i++)
                hi = lo + (step *= 1.5);
            for (int i = 0; i < 100 && hi - lo > 1e-4; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (Reached(mid)) hi = mid; else lo = mid;
            }
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(Unit, hi, out double at, out long got));
            Assert.True(got == cycle && at < recordedUT + 1.0, "launch " + cycle + " does not show " + recordedUT.ToString("R", IC)
                + ": " + at.ToString("R", IC) + " of launch " + got);
            return hi;
        }

        /// <summary>The orbits the map draws <paramref name="rec"/> on in launch <paramref name="cycle"/>, before the
        /// launch's whole path is turned.</summary>
        internal IReadOnlyList<OrbitSegment> Drawn(Recording rec, long cycle)
        {
            int row = Committed.IndexOf(rec);
            rec = PlaybackRows.Drawn(rec); // with what is drawn past its end
            if (Unit.DrawsEachLaunch)
                return Unit.PathOf(cycle)?.OrbitsOf(row, rec.OrbitSegments) ?? rec.OrbitSegments;
            if (GhostPlaybackLogic.TryGetAimedLaunch(Unit, double.NaN, cycle, out IAimedLaunch moon, out double offsetSeconds, out _)
                && moon.TryGetAimedSegments(rec.RecordingId, rec.OrbitSegments, offsetSeconds, out List<OrbitSegment> aimed, out _))
                return aimed;
            if (Unit.IsReaim && ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                    Unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments), rec.OrbitSegments,
                    Unit.ReaimPlan.Value, Unit.ReaimSchedule.Value, cycle, out List<OrbitSegment> segs, out _))
                return segs;
            // A row of the launch or the arrival that turns with the transfer's window, and a later recording of the
            // ship at the target, read as the map reads them (GhostMapPresence.ResolveEffectiveMapOrbitSegments).
            if (Unit.IsReaim && Unit.ReaimPlan.Value.SubstitutesPieces && Unit.LaterPieceTransferSegments != null
                && ReaimPlaybackResolver.Shared.TryResolvePieceWindowSegments(
                    Unit.ResolveReaimMemberKey(Unit.LaterPieceTransferRecordingId, Unit.LaterPieceTransferSegments),
                    Unit.LaterPieceTransferSegments, rec.RecordingId, Unit.ReaimPlan.Value, Unit.ReaimSchedule.Value, cycle,
                    out List<OrbitSegment> piece, out _))
                return piece;
            return rec.OrbitSegments;
        }

        /// <summary>The next recording of that vessel, null for none; the one itself where the game answers with the row it draws.</summary>
        internal Recording NextOf(Recording rec) => GhostMapPresence.TryResolveNextRecordingOfVessel(rec, out Recording next)
            ? Committed.Find(r => r.RecordingId == next.RecordingId) : null;

        internal struct Edge { internal Recording Before, After; internal double UT; internal string From, To; }

        /// <summary>The changes of body of the vessel that flies on through the most of them, in order.</summary>
        internal List<Edge> Edges() => MostEdges(out _);

        private List<Edge> MostEdges(out List<int> flownBy)
        {
            List<Edge> best = MostEdges(Unit.MemberIndices, out flownBy);
            // It may have come to the dock it leaves over an edge as well, and to the one before it: of two ways as long, the later was found.
            for (int count = 0; best.Count > count;)
            {
                count = best.Count;
                Recording first = Committed[flownBy[0]];
                double leavesUT = best[0].UT;
                foreach (int start in Unit.MemberIndices.Where(i => !Committed[i].IsDebris && Committed[i].StartUT < first.StartUT).OrderBy(i => Committed[i].StartUT))
                {
                    List<Edge> toIt = MostEdges(new[] { start }, out List<int> rows);
                    if (toIt.Count == 0 || toIt[toIt.Count - 1].UT >= leavesUT || !LeftAStationOf(rows, first))
                        continue;
                    best.InsertRange(0, toIt);
                    flownBy = rows.Concat(flownBy).ToList();
                    break;
                }
            }
            // A ship that docked on the way goes on as a recording of its own after the undock, also past docks round one body.
            var flown = new List<int>(flownBy);
            for (int again = 0; again < 8; again++)
            {
                List<Edge> onward = MostEdges(Unit.MemberIndices.Where(i => LeftAStationOf(flown, Committed[i])), out List<int> rows);
                if (rows.Count == 0 || (onward.Count > 0 && onward[0].UT <= best.LastOrDefault().UT))
                    break;
                flown.AddRange(rows.Except(flown).ToList());
                if (onward.Count == 0)
                    continue;
                best.AddRange(onward);
                flownBy = new List<int>(flown);
            }
            // A ship that others part from may have been let go itself: until then it is the one that carried it.
            if (Unit.Parted.Count > 0 && flownBy.Count > 0)
            {
                List<int> own = flownBy;
                double letGo = Committed[own[0]].StartUT;
                List<Edge> carried = MostEdges(Unit.MemberIndices.Except(own), out List<int> rows);
                best.InsertRange(0, carried.Where(e => e.UT < letGo));
                flownBy = rows.Where(r => Committed[r].StartUT < letGo).Concat(own).ToList();
            }
            return best;
        }

        private bool LeftAStationOf(List<int> rows, Recording ship)
        {
            BranchPoint from = Tree.BranchPoints?.Find(b => b.Id == ship.ParentBranchPointId);
            return !ship.IsDebris && from != null && from.Type == BranchPointType.Undock && !rows.Contains(Committed.IndexOf(ship))
                && rows.Any(r => from.ParentRecordingIds.Contains(Committed[r].RecordingId));
        }

        private List<Edge> MostEdges(IEnumerable<int> starts, out List<int> flownBy)
        {
            var best = new List<Edge>();
            flownBy = new List<int>();
            foreach (int start in starts)
            {
                var edges = new List<Edge>();
                var rows = new List<int>();
                Recording rec = Committed[start], lastRec = null;
                string body = null;
                for (int hop = 0; hop < 64 && rec != null; hop++)
                {
                    rows.Add(Committed.IndexOf(rec));
                    foreach (OrbitSegment s in rec.OrbitSegments ?? new List<OrbitSegment>())
                    {
                        if (body != null && s.bodyName != body)
                            edges.Add(new Edge { Before = lastRec ?? rec, After = rec, UT = s.startUT, From = body, To = s.bodyName });
                        body = s.bodyName;
                        lastRec = rec;
                    }
                    rec = NextOf(rec);
                }
                if (edges.Count > best.Count || (edges.Count == best.Count && !Committed[start].IsDebris && rows.Count > flownBy.Count))
                {
                    best = edges;
                    flownBy = rows;
                }
            }
            return best;
        }

        /// <summary>Flies the ghost over the edge as a lane's two stops do and gives what the census says of it.</summary>
        internal SeamCrossingTracker.Crossing Cross(Edge e, long cycle, double before = 48.0, double after = 180.0)
        {
            var census = new SeamCrossingTracker(new Geometry(this));
            var found = new List<SeamCrossingTracker.Crossing>();
            double at = LiveAt(cycle, e.UT);
            Observe(census, e.Before, cycle, at - before, found);
            Observe(census, e.After, cycle, at + after, found);
            return found.Count == 1 ? found[0] : default(SeamCrossingTracker.Crossing);
        }

        private void Observe(SeamCrossingTracker census, Recording rec, long cycle, double live, List<SeamCrossingTracker.Crossing> found, bool hidden = false)
        {
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(Unit, live, out double head, out long _));
            IReadOnlyList<OrbitSegment> segs = Drawn(rec, cycle);
            // While the clock stands and the ship flies on to an arrival that is late, the map shows the ship ahead of the head,
            // on the leg before the edge.
            double lead = GhostPlaybackLogic.ComputeUnitLoopFrame(Unit, live).CoastLeadSeconds;
            // The map joins equal orbits before it draws one (ChainAssembler).
            OrbitSegment leg = TrajectoryMath.CoalesceSameOrbitFragments(segs.ToList()).Where(s => s.startUT <= head + (lead > 0.0 ? 0.0 : 1.0)).OrderByDescending(s => s.startUT).FirstOrDefault();
            if (leg.bodyName == null)
                leg = segs[0];
            World.StandAt(live, leg.bodyName);
            OrbitSegment drawn = GhostPlaybackLogic.TurnMapTailSegment(rec, leg, live - head - lead, World[leg.bodyName], "replay-lane",
                GhostMapPresence.ResolveMapConicTurnBack(Committed.IndexOf(rec), leg, live - head - lead));
            drawn.epoch += live - head - lead;
            census.Observe(SeamCrossingTracker.OnStandingClock(new SeamCrossingTracker.Sample
            {
                Pid = (uint)ship * 1000000 + (hidden ? 200000 + (uint)Committed.IndexOf(rec) : 100000), RecId = rec.RecordingId, Cycle = "u" + cycle.ToString(IC), HeadUT = head + lead, Shift = live - head - lead,
                Conic = drawn, Seed = leg, OnConic = !hidden, Reaimed = Unit.IsReaim, Segments = Unit.DrawsEachLaunch ? segs : GhostPlaybackLogic.AimedOrRecordedSegments(Unit, PlaybackRows.Drawn(rec), live), LaunchLegs = Unit.DrawsEachLaunch,
            }, Unit, live), found);
        }

        internal SeamCrossingTracker NewCensus() => new SeamCrossingTracker(new Geometry(this));

        /// <summary>The rows of the vessel <see cref="Edges"/> follows, in flight order.</summary>
        internal List<int> ShipRows()
        {
            MostEdges(out List<int> rows);
            return rows;
        }

        /// <summary>What the flight census says of the loop's ships, all of them too far away to be drawn: the rows whose window
        /// the loop's clock is in.</summary>
        internal List<FlightGhostCensusRow> RowsAt(double live) => RowsAt(Unit, Committed, live);

        internal static List<FlightGhostCensusRow> RowsAt(GhostPlaybackLogic.LoopUnit unit, List<Recording> committed, double live)
        {
            if (!GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live, out double head, out long _))
                return new List<FlightGhostCensusRow>();
            return unit.MemberIndices.Where(i => !committed[i].IsDebris && committed[i].StartUT <= head && head < committed[i].EndUT)
                .Select(i => new FlightGhostCensusRow
                {
                    Index = i, RecordingId = committed[i].RecordingId, ShortId = GhostPlaybackEngine.FormatRecordingIdShort(committed[i].RecordingId),
                    State = FlightGhostCensusState.Hidden, Reason = FlightGhostCensus.ReasonDistance, VisibleParts = -1,
                }).ToList();
        }

        /// <summary>The row of that vessel the loop shows at a live instant, -1 for none.</summary>
        internal int WatchedRowAt(double live, out string body, out double head, string named = null)
        {
            body = null;
            if (!GhostPlaybackLogic.TryComputeUnitLoopUT(Unit, live, out head, out long cycle, out bool waits))
                return -1;
            // The carrier it left flies on beside it: the vessel is where its latest recording is.
            foreach (int i in named == null ? Enumerable.Reverse(ShipRows()) : Unit.MemberIndices.Where(i => Committed[i].RecordingId == named))
            {
                Recording r = Committed[i];
                // A ship that waits for the others of its flight is shown past the end of its own clock.
                var decision = waits ? GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail : default;
                if (waits && GhostPlaybackLogic.StaysAfterTheSpan(Unit, i))
                    GhostPlaybackLogic.TryExtendRenderIntoFall(Unit, i, live, r.StartUT, Unit.MemberEndUT(i, r.EndUT), cycle, ref decision, ref head);
                if (!(head >= r.StartUT && head < Unit.MemberEndUT(i, r.EndUT)))
                    continue;
                double at = head;
                OrbitSegment leg = Drawn(r, cycle)?.FirstOrDefault(s => s.startUT <= at && at < s.endUT) ?? default(OrbitSegment);
                body = leg.bodyName ?? BodyAt(r, at + 1e-6);
                return i;
            }
            return -1;
        }

        /// <summary>The body a recording is at: that of its last point so far, or of its orbit where it has no points.</summary>
        internal string BodyAt(Recording r, double ut) => r.Points.LastOrDefault(p => p.ut <= ut).bodyName
            ?? r.Points.FirstOrDefault().bodyName ?? r.OrbitSegments.LastOrDefault(s => s.startUT <= ut).bodyName ?? r.OrbitSegments.First().bodyName;

        /// <summary>The lines <see cref="GhostNearVesselTrace"/> writes for one drawn frame, with the save's vessels in the
        /// place of the loaded ones.</summary>
        internal IEnumerable<string> NearVesselLines(ReplayProbe probe, double live)
        {
            foreach (ProbeGhost g in probe.Flight(live).Where(x => x.Placed))
            {
                uint pid = World.StationPids.OrderBy(p => (World.StationPos(p, live) - g.Pos).magnitude).First();
                Vector3d at = World.StationPos(pid, live), off = g.Pos - at;
                if (off.magnitude < GhostNearVesselTrace.MaxDistanceMeters && GhostNearVesselTrace.TrySplit(
                        off, at - World.BodyPos(World.StationBody(pid), live), World.StationVel(pid, live), out double radial, out double along, out double cross))
                    yield return "[Parsek][VERBOSE][" + GhostNearVesselTrace.Tag + "] " + GhostNearVesselTrace.FormatLine(
                        Committed[g.Member].RecordingId, pid, true, live, 0, radial, along, cross);
            }
        }

        private bool Surface(string body, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo info)
        {
            info = new GhostTrajectoryPolylineRenderer.BodySurfaceInfo
            {
                radius = World.Bodies.Radius(body), gravParameter = World.Bodies.GravParameter(body),
            };
            return true;
        }

        /// <summary>What the census says of that vessel on one drawn frame.</summary>
        internal List<SeamCrossingTracker.Crossing> ObserveAt(SeamCrossingTracker census, double live)
        {
            var found = new List<SeamCrossingTracker.Crossing>();
            int row = WatchedRowAt(live, out _, out double shown);
            if (row < 0)
            {
                // A flight that docks on its way goes on as another vessel: its first ship crosses the edges.
                List<int> crossing = Edges().SelectMany(e => new[] { e.Before, e.After }).Select(r => Committed.IndexOf(r)).ToList();
                if (!ShipRows().Intersect(crossing).Any())
                    row = crossing.Concat(new[] { -1 }).First(i => i < 0 || Committed[i].StartUT <= shown && shown < Committed[i].EndUT);
            }
            if (row >= 0 && PlaybackRows.Drawn(Committed[row]).OrbitSegments?.Count > 0)
            {
                GhostPlaybackLogic.TryComputeUnitLoopUT(Unit, live, out double head, out long cycle);
                // Between two recorded orbits, and along a recorded ellipse that dips below the ground, the map draws
                // the recorded path instead of an orbit, which the census does not measure (LP-7's first
                // flight, 2026-12-24_0522).
                if (!Drawn(Committed[row], cycle).Any(s => s.startUT <= head + 1.0 && head < s.endUT
                        && !GhostTrajectoryPolylineRenderer.IsSegmentExcludedFromOrbitOwnership(s, Surface)))
                    return found;
                Observe(census, Committed[row], cycle, live, found);
                // The map vessel of a later row stays, hidden, from the launch before, and reads as on the new launch while
                // the loop's clock stands (FFL-23's first flight, 2026-12-24_1223).
                foreach (int other in seen.Where(r => r != row))
                    Observe(census, Committed[other], cycle, live, found, hidden: true);
                seen.Add(row);
            }
            return found;
        }

        private sealed class Geometry : SeamCrossingTracker.IGeometry
        {
            private readonly ReplayLaneModel m;
            internal Geometry(ReplayLaneModel model) { m = model; }

            private Vector3d Place(OrbitSegment s, double ut, double liveUT)
            {
                Vector3d at = new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                    s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, m.World[s.bodyName]).getRelativePositionAtUT(ut);
                return at + m.World.BodyPos(s.bodyName, liveUT);
            }

            public bool TryGapMeters(OrbitSegment a, double aUT, OrbitSegment b, double bUT, double liveUT, out double meters)
            {
                meters = (Place(a, aUT, liveUT) - Place(b, bUT, liveUT)).magnitude;
                return true;
            }
            public double SoiRadius(string b) => m.World.Bodies.SoiRadius(b);
            public double PhaseLockAllowance(string body, double shift)
            {
                SeamEndpointOracle.RatioToleranceDecision d = MapRenderProbe.ResolveSeamRatioTolerance(
                    faithfulSeed: true, shiftedClock: true, loopShiftSeconds: shift, destinationBodyName: body, bodyInfo: m.World.Bodies);
                return d.Source == SeamEndpointOracle.ToleranceSourcePhaseLock
                    ? d.Tolerance - SeamEndpointOracle.DefaultRatioTolerance : 0.0;
            }
            public bool TryNextRecording(string rec, out string next, out IReadOnlyList<OrbitSegment> legs)
            {
                Recording r = m.Committed.FirstOrDefault(x => x.RecordingId == rec), n = null;
                if (r != null)
                    GhostMapPresence.TryResolveNextRecordingOfVessel(r, out n);
                next = n?.RecordingId;
                legs = n?.OrbitSegments;
                return n != null;
            }
        }
    }
}
