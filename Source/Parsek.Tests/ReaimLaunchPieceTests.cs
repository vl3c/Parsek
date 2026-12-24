using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Display;
using Parsek.MapRender;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Step P4 of the departure turn (docs/dev/plans/plan-reaim-departure-restitch.md): the recordings
    /// beside the transfer member that fly at the launch planet (the ship's ascent and parking rows,
    /// dropped stages, a probe left in orbit) turn with a turned window. Switched off; the turn here is
    /// a test-only angle, driven through the real resolver, substitution pass and span clock.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimLaunchPieceTests : IDisposable
    {
        internal const double Day = 21549.425183;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        internal static readonly TrajectoryMath.BoundaryFrame.BodyRotation Kerbin =
            new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = "Kerbin", Radius = 600000.0, GravParameter = 3.5316e12,
                RotationPeriod = Day, InitialRotationDeg = 90.0, Rotates = true,
            };

        public ReaimLaunchPieceTests() => Reset();

        public void Dispose()
        {
            Reset();
            GroundLaunch.OffForTesting = false;
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static void Reset()
        {
            GroundLaunch.OffForTesting = true; // the wait before the edge, which a start whose hour cannot turn it keeps
            OrbitDepartureTurn.SwitchOffForTesting = false;
            ReaimPlaybackResolver r = ReaimPlaybackResolver.Shared;
            r.ResetForTesting();
            r.BuilderOverrideForTesting = null;
            r.DepartureTurnOverrideForTesting = null;
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
        }

        // Never 0, both signs, up to 170 degrees.
        private static double Psi(long window) => OrbitArrivalTurn.Wrap180(23.0 + 31.0 * window);

        // What P5's solve will do to a window's launch side, with a made-up angle and no new Sun leg.
        private static void ArmTurnedWindows()
        {
            ReaimPlaybackResolver r = ReaimPlaybackResolver.Shared;
            r.ResetForTesting();
            r.DepartureTurnOverrideForTesting = (id, w) => Psi(w);
            r.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> segs, ReaimMissionPlan plan,
                    ReaimWindowPlanner.ReaimWindowSchedule schedule, long w, out double shift) =>
                {
                    shift = 0.0;
                    return OrbitDepartureTurn.DeclineWindowBeforeSolve(plan, w) != null
                        ? segs.ToList()
                        : OrbitArrivalTurn.TurnPieceSurface(segs, null, null, plan.LaunchBody, Psi(w), 0.0).Segments;
                };
        }

        internal sealed class Built
        {
            internal string Name;
            internal GhostPlaybackLogic.LoopUnit Unit;
            internal List<Recording> Committed;
            internal ReaimMissionPlan Plan => Unit.ReaimPlan.Value;
        }

        internal static List<Built> BuildAll(string fixture)
        {
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            CommittedListOptimizer.PopulateLoopSyncParentIndices(RecordingStore.CommittedRecordings);
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            var units = new List<Built>();
            foreach (RecordingTree tree in trees)
            {
                var mission = new Mission("m-" + tree.Id, tree.Id, fixture)
                {
                    LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0
                };
                if (MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, trees, committed, 30.0,
                        new OrbitArrivalTurnFixtureTests.RotatingStockBodies(), TransitedBodyRotationMode.Loose,
                        false, out GhostPlaybackLogic.LoopUnit unit) && unit.IsReaim)
                    units.Add(new Built { Name = fixture + " " + tree.Id.Substring(0, 8), Unit = unit, Committed = committed });
            }
            return units;
        }

        // ------------------------------------------------------------------ the proof

        internal static Vector3d Over(OrbitSegment conic, double ut, double clockUT)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                conic, Kerbin.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit));
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                orbit.GetPositionAtUT(ut), Kerbin, clockUT, out double la, out double lo, out double al));
            return GhostCoastAttitudePlan.BodyLocalPosition(la, lo, al, Kerbin.Radius);
        }

        internal static List<TrajectoryPoint> BodyFixedSamples(Recording r)
            => r.TrackSections
                .Where(s => s.referenceFrame != ReferenceFrame.OrbitalCheckpoint)
                .SelectMany(s => (s.referenceFrame == ReferenceFrame.Absolute ? s.frames : s.bodyFixedFrames)
                    ?? new List<TrajectoryPoint>())
                .Where(p => p.bodyName == "Kerbin").OrderBy(p => p.ut).ToList();

        // The live time copy n shows recorded time ut at the launch planet, checked against the clock
        // every reader uses.
        internal static double LiveAt(GhostPlaybackLogic.LoopUnit u, long n, double psi, double ut)
        {
            double nominal = u.PhaseAnchorUT + n * u.CadenceSeconds;
            double back = nominal - u.SpanStartUT - psi / 360.0 * Day;
            // A flight that starts in orbit turns where it stands: no launch moves.
            double early = u.ReaimPlan.Value.DepartureTurnInPlace ? 0.0 : (back % Day + Day) % Day;
            double live = nominal - early + (ut - u.SpanStartUT);
            foreach (GhostPlaybackLogic.LoopCut cut in u.LoiterCuts ?? new GhostPlaybackLogic.LoopCut[0])
                if (cut.EndUT <= ut)
                    live -= cut.EndUT - cut.StartUT;
            return live;
        }

        // Every hand-off between an orbit about the launch planet and the recorded samples beside it, for
        // every ship, stage and probe of every re-aimed mission in the committed saves, windows 0 to 20:
        // the turned orbit, seen from the ground at the time the copy flies it, is as far from the sample
        // as the recording's own orbit is.
        public static IEnumerable<object[]> Fixtures()
            => OrbitDepartureTurnEligibilityTests.EligibleFixtures().Select(f => new object[] { f });

        [Theory]
        [MemberData(nameof(Fixtures))]
        public void TurnedLaunchOrbits_MeetTheRecordedSamples_AtTheMovedClock_Windows0To20(string fixture)
        {
            OrbitDepartureTurn.SwitchOffForTesting = false;
            List<Built> units = BuildAll(fixture).Where(b => b.Plan.DepartureTurnEligible).ToList();
            Assert.NotEmpty(units);
            ArmTurnedWindows();
            foreach (Built b in units)
            {
                int handOffs = 0;
                double worstRecorded = 0.0, worstChange = 0.0;
                double exit = b.Plan.RecordedSoiExitUT;
                for (long n = b.Plan.DepartureTurnNoRoomBeforeFirst ? 1 : 0; n <= 20; n++)
                {
                    double psi = Psi(n);
                    double midUT = LiveAt(b.Unit, n, psi, exit - 100.0);
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(b.Unit, midUT, out double loopUT, out long cycle));
                    Assert.Equal(n, cycle);
                    Assert.Equal(exit - 100.0, loopUT, 2);
                    var drawn = b.Committed.Select(r => (IPlaybackTrajectory)r).ToList();
                    foreach (int m in b.Unit.MemberIndices)
                        drawn[m] = ReaimPlaybackResolver.Shared.ResolveForFrame(
                            b.Unit.ResolveReaimMemberKey(drawn[m].RecordingId, drawn[m].OrbitSegments), drawn[m],
                            b.Plan, b.Unit.ReaimSchedule.Value, n, out long _);
                    ParsekFlightPlaybackHost.SubstituteLaterPieces(b.Unit, midUT, drawn);

                    for (int i = 0; i < b.Committed.Count; i++)
                    {
                        Recording rec = b.Committed[i];
                        bool rides = b.Unit.MemberIndices.Contains(i)
                            || (rec.LoopSyncParentIdx >= 0 && b.Unit.MemberIndices.Contains(rec.LoopSyncParentIdx));
                        if (!rides || !OrbitDepartureTurn.HoldsLaunchConic(rec, "Kerbin", b.Unit.SpanStartUT))
                            continue;
                        Assert.False(ReferenceEquals(rec, drawn[i]), b.Name + " not turned: " + rec.RecordingId);
                        List<TrajectoryPoint> samples = BodyFixedSamples(rec);
                        for (int s = 0; s < rec.OrbitSegments.Count; s++)
                        {
                            OrbitSegment was = rec.OrbitSegments[s];
                            if (was.startUT > exit)
                                continue;
                            // An orbit flown over the turns left out round the Sun comes back in halves.
                            OrbitSegment turned = drawn[i].OrbitSegments.First(g => g.startUT == was.startUT);
                            if (was.bodyName != "Kerbin")
                                continue;
                            foreach (TrajectoryPoint pt in samples.Where(p => p.ut <= was.startUT + 1e-6).Reverse().Take(1)
                                .Concat(samples.Where(p => p.ut >= was.endUT - 1e-6).Take(1)))
                            {
                                double away = Math.Max(was.startUT - pt.ut, pt.ut - was.endUT);
                                if (away > 5.0 || pt.ut > exit)
                                    continue; // not a hand-off: something else was drawn in between
                                double live = LiveAt(b.Unit, n, psi, pt.ut);
                                // Past a cut parking orbit the playback shifts the samples by the cut time.
                                double shift = GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(b.Unit, pt.ut, 0);
                                // A flight that starts in orbit draws its samples at their recorded place in space,
                                // turned like the orbits.
                                if (b.Plan.DepartureTurnInPlace)
                                    shift = live - pt.ut + b.Unit.LaunchCutAt(live).Turn.ShiftSecondsFor("Kerbin");
                                // A path that ends on the ground is turned by the playback itself (R4b).
                                double tail = GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(
                                    drawn[i], turned, true, pt.ut, live, shift);
                                turned.longitudeOfAscendingNode -= 360.0 * tail / Day;
                                Vector3d at = GhostCoastAttitudePlan.BodyLocalPosition(
                                    pt.latitude, pt.longitude, pt.altitude, Kerbin.Radius);
                                Vector3d drawnAt = GhostCoastAttitudePlan.BodyLocalPosition(
                                    pt.latitude, pt.longitude - 360.0 * shift / Day, pt.altitude, Kerbin.Radius);
                                double gap = (Over(turned, pt.ut, live) - drawnAt).magnitude;
                                double recorded = (Over(was, pt.ut, pt.ut) - at).magnitude;
                                string tag = string.Format(IC, "{0} window {1} psi {2:F0} rec {3} seg {4} +{5:F1}s: gap {6:F1} m, recorded {7:F1} m",
                                    b.Name, n, psi, rec.RecordingId.Substring(0, 8), s, pt.ut - rec.StartUT, gap, recorded);
                                Assert.True(Math.Abs(gap - recorded) < 1.0, tag);
                                // The unturned orbit would miss it: the check can fail.
                                if (tail == 0.0)
                                    Assert.True((Over(was, pt.ut, live) - drawnAt).magnitude > recorded + 1000.0, tag + " (unturned)");
                                worstRecorded = Math.Max(worstRecorded, recorded);
                                worstChange = Math.Max(worstChange, Math.Abs(gap - recorded));
                                handOffs++;
                            }
                        }
                    }
                }
                Assert.True(handOffs >= 20 * 2 && worstRecorded < 20.0 && worstChange < 0.01, string.Format(IC,
                    "{0} hand-offs {1} worst recorded {2:F2} m, worst change {3:F4} m", b.Name, handOffs, worstRecorded, worstChange));
            }
        }

        // ------------------------------------------------------------------ identification

        private static OrbitSegment Conic(string body, double from, double to, bool predicted = false)
            => new OrbitSegment { bodyName = body, startUT = from, endUT = to, epoch = from,
                semiMajorAxis = 700000.0, longitudeOfAscendingNode = 10.0, isPredicted = predicted };

        private static Recording Rec(string id, params OrbitSegment[] conics)
        {
            var r = new Recording { RecordingId = id };
            r.OrbitSegments.AddRange(conics);
            return r;
        }

        private static LaterPieceSet Identify(List<Recording> committed, Func<string, bool> turnedAtTarget = null)
            => OrbitDepartureTurn.IdentifyLaunchPieces(new OrbitDepartureTurn.EligibilityInputs
            {
                TransferMember = committed[0], LaunchBody = "Kerbin", SpanStartUT = 100.0, LaunchDaySeconds = Day,
                Members = committed.Where(r => !r.IsDebris).ToList(), LoopRiders = committed.Where(r => r.IsDebris).ToList(),
            }, committed, r => r.OrbitSegments.Any(s => s.bodyName == "Sun"), turnedAtTarget);

        [Fact]
        public void EveryOtherShipStageAndProbe_WithALaunchOrbit_IsAPiece()
        {
            Recording transfer = Rec("transfer", Conic("Kerbin", 300, 400), Conic("Sun", 400, 900));
            Recording ascent = Rec("ascent", Conic("Kerbin", 200, 300));
            Recording second = Rec("own-window", Conic("Kerbin", 300, 400), Conic("Sun", 400, 900));
            Recording earlier = Rec("before-the-span", Conic("Kerbin", 10, 90));
            Recording atTarget = Rec("lander", Conic("Duna", 900, 990));
            Recording stage = Rec("stage", Conic("Kerbin", 250, 800));
            stage.IsDebris = true;
            // Falls to the ground on a predicted path: playback turns it with the planet already (R4b).
            Recording falling = Rec("falling-stage", Conic("Kerbin", 250, 280, predicted: true));
            falling.IsDebris = true;
            falling.TerminalStateValue = TerminalState.Destroyed;
            Recording checkpoint = Rec("probe");
            checkpoint.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = 250, endUT = 350,
                checkpoints = new List<OrbitSegment> { Conic("Kerbin", 250, 350) },
            });
            var committed = new List<Recording> { transfer, ascent, second, earlier, atTarget, stage, falling, checkpoint };

            OrbitDepartureTurn.SwitchOffForTesting = true;
            LaterPieceSet set = Identify(committed);
            Assert.Equal(new[] { "ascent", "stage", "probe" }, set.TurnedIds);
            Assert.Equal(new[] { 1, 5, 7 }, set.TurnedIndices);
            Assert.Equal(LaterPieceUse.Launch, set.Use);
            Assert.False(set.SwitchOn);
            OrbitDepartureTurn.SwitchOffForTesting = false;
            Assert.True(Identify(committed).SwitchOn);
            Assert.Same(LaterPieceSet.None, Identify(new List<Recording> { transfer, second, falling }));
        }

        [Fact]
        public void AShipTurnedAtBothEnds_DeclinesTheSet()
        {
            var committed = new List<Recording>
            {
                Rec("transfer", Conic("Sun", 400, 900)), Rec("ascent", Conic("Kerbin", 200, 300)), Rec("both", Conic("Kerbin", 200, 300)),
            };
            OrbitDepartureTurn.SwitchOffForTesting = false;
            LaterPieceSet set = Identify(committed, id => id == "both");
            Assert.Equal(OrbitDepartureTurn.ReasonPieceNotTurnable, set.Decline);
            Assert.False(set.SwitchOn);
        }

        // ------------------------------------------------------------------ one turn, never two

        [Fact]
        public void TheTurnedPiece_TurnsItsOrbitsAndEnding_AndLeavesTheGroundTailToThePlayback()
        {
            Recording r = Rec("stage", Conic("Kerbin", 200, 300), Conic("Mun", 300, 320), Conic("Kerbin", 320, 400, predicted: true));
            r.TerminalStateValue = TerminalState.Destroyed;
            r.TerminalOrbitBody = "Kerbin";
            r.TerminalOrbitLAN = 350.0;
            string tail = OrbitArrivalTurn.GroundTailBody(r.TerminalStateValue, r.OrbitSegments);
            Assert.Equal("Kerbin", tail);
            OrbitArrivalTurn.TurnedPieceSurface surface = OrbitArrivalTurn.TurnPieceSurface(
                r.OrbitSegments, r.TrackSections, r.Points, "Kerbin", 40.0, 0.0, tail);
            Assert.Equal(new[] { 50.0, 10.0, 10.0 }, surface.Segments.Select(s => s.longitudeOfAscendingNode));
            var turned = new ReaimedPieceTrajectory(r, surface, 40.0, "Kerbin");
            Assert.Equal(30.0, turned.TerminalOrbitLAN, 9);
            // The body whose framed checkpoints the engine must not turn a second time.
            Assert.Equal("Kerbin", ReaimedPieceTrajectory.TurnedConicBodiesOf(turned));
            // A path that does not end on the ground is a plain orbit and turns.
            surface = OrbitArrivalTurn.TurnPieceSurface(r.OrbitSegments, r.TrackSections, r.Points, "Kerbin", 40.0, 0.0,
                OrbitArrivalTurn.GroundTailBody(TerminalState.Orbiting, r.OrbitSegments));
            Assert.Equal(50.0, surface.Segments[2].longitudeOfAscendingNode, 9);
        }

        // ------------------------------------------------------------------ the map, and off

        private static GhostPlaybackLogic.LoopUnitSet UnitSet(Built b)
            => new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { b.Unit.OwnerIndex, b.Unit } },
                b.Unit.MemberIndices.ToDictionary(i => i, i => b.Unit.OwnerIndex));

        [Fact]
        public void TheMapLine_AnchorsLaunchBurnsToTheTurnedOrbits_OnTheTransferMemberAndOnAPiece()
        {
            OrbitDepartureTurn.SwitchOffForTesting = false;
            Built b = BuildAll("duna-one-recorded").Single(x => x.Plan.DepartureTurnEligible);
            ArmTurnedWindows();
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = lines.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            GhostPlaybackLogic.LoopUnitSet units = UnitSet(b);
            double live = LiveAt(b.Unit, 3, Psi(3), b.Plan.RecordedSoiExitUT - 50.0);
            int transfer = b.Unit.TransferMemberIndex;
            int piece = b.Unit.MemberIndices.First(m => b.Plan.LaunchPieces.TurnedIndices.Contains(m));
            foreach (int m in new[] { transfer, piece })
            {
                Recording rec = b.Committed[m];
                List<OrbitSegment> anchor = GhostMapPresence.ResolveLaunchTurnedMapOrbitSegments(
                    m, rec.RecordingId, rec.OrbitSegments, live, units, out TurnedBodies body);
                Assert.Equal("Kerbin", body.Planet);
                Assert.Null(body.Moon);
                int k = rec.OrbitSegments.FindIndex(s => s.bodyName == "Kerbin");
                Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(anchor[k].longitudeOfAscendingNode
                    - rec.OrbitSegments[k].longitudeOfAscendingNode - Psi(3)), 6);
                // What the map draws is the same list, so the burn's line cannot leave the drawn orbits.
                Assert.Same(anchor, GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                    m, rec.RecordingId, rec.OrbitSegments, live, units));
                Assert.Same(anchor, GhostTrajectoryPolylineRenderer.SelectLegAnchorSegments(null, null, anchor, body, "Kerbin"));
                Assert.Null(GhostTrajectoryPolylineRenderer.SelectLegAnchorSegments(null, null, anchor, body, "Duna"));
            }
            // A turned piece gets no ending orbit made up from its unturned recording.
            Assert.True(GhostMapPresence.IsSwitchedOnLaterPiece(piece, b.Committed[piece], units));
            Assert.Contains(lines, l => l.Contains("[INFO][Reaim]") && l.Contains("launch piece turned: piece="
                + b.Committed[piece].RecordingId + " use=launch window=3"));
        }

        internal sealed class OneGhostScene : IGhostMapScene
        {
            internal IPlaybackTrajectory Ghost;
            internal int Index;
            internal double UT;
            internal GhostPlaybackLogic.LoopUnitSet Units;
            public bool IsActive => true;
            public double CurrentUT => UT;
            public GhostPlaybackLogic.LoopUnitSet LoopUnits => Units;
            public IReadOnlyCollection<uint> GhostPids { get; } = new[] { 77u };
            public bool TryResolveGhost(uint pid, out IPlaybackTrajectory traj, out int idx)
            {
                traj = Ghost;
                idx = Index;
                return true;
            }
            public GhostTrajectoryPolylineRenderer.BodySurfaceProvider BodySurface { get; set; }
            public bool IsStarBody(string bodyName) => bodyName == "Sun";
            public CelestialBody ResolveBody(string bodyName) => null;
            public void DriveMapPresence(double currentUT) { }
        }

        /// <summary>
        /// A probe that came off the ship at the launch planet: the orbit the flight map and the Tracking
        /// Station bake on its map vessel is the turned one its ghost flies. The frame driver both scenes run
        /// used to refuse a separated probe's turned list and bake its recorded orbit, psi off the ghost.
        /// </summary>
        [Theory]
        [InlineData("duna-one-recorded", "6561c8eb")]
        [InlineData("interbody-route-recorded", "527f25b4")]
        [InlineData("interbody-route-recorded", "5ca48c99")]
        public void ASeparatedProbesMapOrbit_TurnsWithItsFlight_OnBothMaps(string fixture, string probeId)
        {
            Built b = BuildAll(fixture).Single(x => x.Plan.DepartureTurnEligible
                && x.Unit.MemberIndices.Any(m => x.Committed[m].RecordingId.StartsWith(probeId, StringComparison.Ordinal)));
            ArmTurnedWindows();
            int index = b.Unit.MemberIndices.Single(m => b.Committed[m].RecordingId.StartsWith(probeId, StringComparison.Ordinal));
            Recording probe = b.Committed[index];
            Assert.False(probe.IsDebris);
            Assert.False(string.IsNullOrEmpty(probe.ParentAnchorRecordingId));
            Assert.Contains(index, b.Plan.LaunchPieces.TurnedIndices);
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = lines.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            int frame = 500, orbits = 0;
            MapRenderTrace.FrameCounterOverrideForTesting = () => frame;
            MapRenderTrace.ForceEnabledForTesting = true;
            GhostMapPresence.ResetForTesting();
            ShadowRenderDriver.Reset();
            try
            {
                var scene = new OneGhostScene { Ghost = probe, Index = index, Units = UnitSet(b) };
                for (long n = b.Plan.DepartureTurnNoRoomBeforeFirst ? 1 : 0; n <= 5; n++)
                    foreach (OrbitSegment was in TrajectoryMath.CoalesceSameOrbitFragments(probe.OrbitSegments))
                    {
                        double ut = was.startUT + Math.Min(5.0, 0.5 * (was.endUT - was.startUT));
                        if (was.endUT - was.startUT < 10.0
                            || (b.Unit.LoiterCuts ?? new GhostPlaybackLogic.LoopCut[0]).Any(c => ut > c.StartUT && ut < c.EndUT)
                            || ut > b.Plan.RecordedSoiExitUT)
                            continue;
                        frame++;
                        scene.UT = LiveAt(b.Unit, n, Psi(n), ut);
                        ShadowRenderDriver.RunFrame(scene);
                        string at = string.Format(IC, "{0} window {1} ut {2:F0}", b.Name, n, ut);
                        Assert.True(ShadowRenderDriver.TryGetFreshStockConicSeed(77u, frame, out OrbitSegment drawn, out string body), at);
                        Assert.Equal("Kerbin", body);
                        Assert.Equal(was.semiMajorAxis, drawn.semiMajorAxis);
                        Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(
                            drawn.longitudeOfAscendingNode - was.longitudeOfAscendingNode - Psi(n)), 6);
                        orbits++;
                    }
            }
            finally
            {
                MapRenderTrace.FrameCounterOverrideForTesting = null;
                MapRenderTrace.ForceEnabledForTesting = false;
                ShadowRenderDriver.Reset();
                GhostMapPresence.ResetForTesting();
            }
            Assert.True(orbits >= 5, "orbits " + orbits);
            Assert.Contains(lines, l => l.Contains("launch piece turned: piece=" + probe.RecordingId));
            Assert.Contains(lines, l => l.Contains("factory chain rec=" + probe.RecordingId) && l.Contains("reaimed=True"));
            Assert.DoesNotContain(lines, l => l.Contains("handed a re-aimed segment override") || l.Contains("factory-parity"));
        }

        [Theory]
        [InlineData("duna-one-recorded")]
        [InlineData("dres-orbit-recorded")]
        public void SwitchedOff_NothingIsTurned_AndNoPieceLinkIsSet(string fixture)
        {
            OrbitDepartureTurn.SwitchOffForTesting = true;
            Built b = Assert.Single(BuildAll(fixture));
            Assert.True(b.Plan.DepartureTurnEligible);
            Assert.NotEmpty(b.Plan.LaunchPieces.TurnedIds);
            Assert.False(b.Plan.SubstitutesPieces);
            Assert.Null(b.Unit.LaterPieceTransferRecordingId);
            Assert.Null(b.Unit.LaterPieceTransferSegments);
            ArmTurnedWindows();
            double live = LiveAt(b.Unit, 3, 0.0, b.Plan.RecordedSoiExitUT - 50.0);
            var drawn = b.Committed.Select(r => (IPlaybackTrajectory)r).ToList();
            Assert.Equal(0, ParsekFlightPlaybackHost.SubstituteLaterPieces(b.Unit, live, drawn));
            for (int i = 0; i < drawn.Count; i++)
                Assert.Same(b.Committed[i], drawn[i]);
            int m = b.Unit.TransferMemberIndex;
            Assert.Null(GhostMapPresence.ResolveLaunchTurnedMapOrbitSegments(
                m, b.Committed[m].RecordingId, b.Committed[m].OrbitSegments, live, UnitSet(b), out TurnedBodies body));
            Assert.Null(body.Planet);
        }
    }
}
