using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Parsek.Tests.Generators;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Looped missions that leave a moon of Kerbin for another planet (track S step S5, weakness W3a)
    /// and the two arrivals with no captured orbit (W3g). The flights are synthetic
    /// (<see cref="MoonLaunchFixture"/>), committed through the real commit and split pass and built by
    /// the real loop-unit builder; the planner table is what
    /// <c>docs/dev/plans/plan-reaim-moon-launch.md</c> quotes.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimMoonLaunchTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly IBodyInfo Bodies = new MoonLaunchBodies();

        public ReaimMoonLaunchTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
        }

        private static MoonLaunchFixture.Options Opt(string moon, MoonLaunchFixture.Start from,
            double? park = null, string target = "Duna",
            MoonLaunchFixture.Arrival arrival = MoonLaunchFixture.Arrival.Orbit)
            => new MoonLaunchFixture.Options
            { Moon = moon, StartFrom = from, KerbinParkRevs = park, Target = target, ArriveBy = arrival };

        // The transfer search is the slow part and a chain is never written to: one build per shape.
        private static readonly Dictionary<string, MoonLaunchFixture.Chain> Chains = new Dictionary<string, MoonLaunchFixture.Chain>();

        private static MoonLaunchFixture.Chain ChainOf(MoonLaunchFixture.Options o)
        {
            string key = o.Moon + "|" + o.Target + "|" + o.StartFrom + "|" + o.KerbinParkRevs + "|" + o.ArriveBy;
            if (!Chains.TryGetValue(key, out MoonLaunchFixture.Chain c))
                Chains[key] = c = MoonLaunchFixture.BuildChain(o);
            return c;
        }

        private struct Built
        {
            internal MoonLaunchFixture.Chain Chain;
            internal List<Recording> Rows;
            internal bool HasUnit;
            internal GhostPlaybackLogic.LoopUnit Unit;
        }

        /// <summary>The flight committed through the real commit and split pass, then built into its
        /// loop unit by the real builder.</summary>
        private Built CommitAndBuild(MoonLaunchFixture.Options opt) => CommitAndBuild(ChainOf(opt));

        private Built CommitAndBuild(MoonLaunchFixture.Chain c)
        {
            OptimizerRepeatPassSweepTests.Reset();
            Recording rec = MoonLaunchFixture.BuildRecording(c, "moonlaunch");
            var tree = new RecordingTree
            { Id = "t-moonlaunch", TreeName = "Moon Launch", RootRecordingId = rec.RecordingId, ActiveRecordingId = rec.RecordingId };
            tree.AddOrReplaceRecording(rec);
            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
            rec.TreeId = tree.Id;
            rec.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
            rec.SplitPending = false;
            rec.SplitCommitEnd = false;
            Assert.True(TreeCommitService.CommitTree(tree));
            CommittedListOptimizer.RunOptimizationPass();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            var mission = new Mission("m-moonlaunch", tree.Id, "Moon Launch")
            { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0 };
            logLines.Clear();
            bool ok = MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                mission, RecordingStore.CommittedTrees.ToList(), committed, 30.0, Bodies,
                TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit unit);
            return new Built { Chain = c, Rows = committed.OrderBy(r => r.StartUT).ToList(), HasUnit = ok, Unit = unit };
        }

        private const string Refusal =
            "target 'Sun' is not a direct child of the common ancestor 'Kerbin' (deep/multi-hop, deferred)";

        // ------------------------------------------------------------------ the fixture

        [Theory]
        [InlineData("Mun", "Duna", false)]
        [InlineData("Mun", "Eve", false)]
        [InlineData("Mun", "Dres", false)]
        [InlineData("Mun", "Jool", false)]
        [InlineData("Mun", "Duna", true)]
        [InlineData("Minmus", "Duna", false)]
        [InlineData("Minmus", "Eve", false)]
        [InlineData("Minmus", "Dres", false)]
        [InlineData("Minmus", "Jool", false)]
        [InlineData("Minmus", "Duna", true)]
        public void Fixture_IsContinuousAtEverySoiEdge(string moon, string target, bool park)
        {
            MoonLaunchFixture.Chain c = ChainOf(
                Opt(moon, MoonLaunchFixture.Start.Surface, park ? 4.3 : (double?)null, target));
            for (int i = 1; i < c.Segments.Count; i++)
            {
                OrbitSegment a = c.Segments[i - 1], b = c.Segments[i];
                double gap = Gap(a, b);
                output.WriteLine(string.Format(IC, "{0}->{1} at {2:F0}: {3:F1} m", a.bodyName, b.bodyName, b.startUT, gap));
                // The capture into the low Kerbin orbit is a burn between two planes; the target's edge
                // carries the transfer solve's own closure error, the way down to a park the moon-side
                // escape's.
                double limit = a.bodyName == "Kerbin" && b.bodyName == "Kerbin" ? 200000.0
                    : park && a.bodyName == moon && b.bodyName == "Kerbin" ? 2000.0
                    : b.bodyName == target && a.bodyName == "Sun" ? 1e-3 * SplitRuleV4.BodyOf(target).SoiRadius : 1.0;
                Assert.True(gap < limit, a.bodyName + "->" + b.bodyName + " gap " + gap.ToString("F1", IC));
            }
        }

        // ------------------------------------------------------------------ what the loop does

        // Straight from the moon: the whole coast is one row that starts at the moon, the first
        // ancestor of the launch body is Kerbin, and the classifier refuses. The builder then reads the
        // flight from Kerbin on and times it to the moon (owner ruling 2026-12-22), from orbit and from
        // the ground of the Mun, which turns with its orbit. Minmus turns under its pad, so a ground
        // launch there keeps the old look and says why: it loops on the recorded span with no lock to
        // anything.
        // A burn for the planet at a low Kerbin periapsis on the way (the cheapest way out of the Kerbin
        // system) is the same row and the same refusal: the ship never circles Kerbin.
        [Theory]
        [InlineData("Minmus", false, false, false)]
        [InlineData("Minmus", true, false, true)]
        [InlineData("Minmus", false, true, false)]
        [InlineData("Mun", false, false, true)]
        [InlineData("Mun", true, false, true)]
        [InlineData("Mun", false, true, true)]
        public void StraightFromTheMoon_IsTimedToTheMoon_OrLoopsUnaimedAndSaysWhy(
            string moon, bool fromOrbit, bool burnAtKerbinPeriapsis, bool timed)
        {
            Built b = CommitAndBuild(Opt(moon, fromOrbit ? MoonLaunchFixture.Start.MoonOrbit : MoonLaunchFixture.Start.Surface,
                burnAtKerbinPeriapsis ? 0.0 : (double?)null));
            Recording space = b.Rows.Single(r => r.OrbitSegments.Count > 0);
            Assert.Equal(moon, space.OrbitSegments[0].bodyName);
            ReaimMissionPlan plan = ReaimClassifier.Classify(space.OrbitSegments, Bodies);
            Assert.False(plan.Supported);
            Assert.Equal(Refusal, plan.Reason);

            Assert.True(b.HasUnit);
            if (timed)
            {
                AssertTimedToTheMoon(b, moon, fromOrbit);
                return;
            }
            Assert.Contains(logLines, l => l.Contains("moon launch " + moon + "->Kerbin->Duna keeps today's look: reason=" + MoonLaunchPlanner.DeclineTurningMoon));
            Assert.False(b.Unit.IsReaim);
            Assert.Equal(b.Unit.SpanEndUT, b.Unit.PhaseAnchorUT, 3);
            Assert.Equal(b.Unit.SpanEndUT - b.Unit.SpanStartUT, b.Unit.CadenceSeconds, 3);
            Assert.Contains(logLines, l => l.Contains("[ReaimDiag]") && l.Contains("supported=False reason='" + Refusal + "'"));
            Assert.Contains(logLines, l => l.Contains("not re-aim (no member yields a re-aim transfer); faithful"));

            // What that looks like: the recorded Sun arc against Duna as each copy gets there.
            double nearest = double.MaxValue, furthest = 0.0;
            for (int k = 0; k < Windows; k++)
            {
                double arr = b.Chain.ArrivalUT, shift = b.Unit.PhaseAnchorUT - b.Unit.SpanStartUT + k * b.Unit.OverlapCadenceSeconds;
                MoonLaunchFixture.State("Duna", arr, out Vector3d rec, out _);
                MoonLaunchFixture.State("Duna", arr + shift, out Vector3d live, out _);
                double miss = MoonLaunchFixture.Len(live - rec) / SplitRuleV4.BodyOf("Duna").SoiRadius;
                nearest = Math.Min(nearest, miss);
                furthest = Math.Max(furthest, miss);
            }
            output.WriteLine(string.Format(IC, "{0} fromOrbit={1}: a copy every {2:F1} d, Duna is {3:F0} to {4:F0} of its SOI radii away from the arc's end",
                moon, fromOrbit, b.Unit.OverlapCadenceSeconds / KerbinDay, nearest, furthest));
            Assert.True(nearest > 20.0);
        }

        // The same flight in ONE row with a Kerbin parking orbit on the way (what an uncut row reads).
        [Theory]
        [InlineData("Minmus")]
        [InlineData("Mun")]
        public void WithAKerbinParkingOrbit_OneRow_IsRefusedForTheSameReason(string moon)
        {
            MoonLaunchFixture.Chain c = ChainOf(Opt(moon, MoonLaunchFixture.Start.Surface, 4.3));
            ReaimMissionPlan plan = ReaimClassifier.Classify(c.Segments, Bodies);
            Assert.False(plan.Supported);
            Assert.Equal(Refusal, plan.Reason);
        }

        /// <summary>The ghost leaves the moon, and lifts off it, a whole number of moon orbits after the
        /// recording did, in every window, within half a moon orbit of the window's best day.</summary>
        private void AssertTimedToTheMoon(Built b, string moon, bool fromOrbit)
        {
            Assert.True(b.Unit.IsReaim);
            Assert.Equal("Kerbin", b.Unit.ReaimPlan.Value.LaunchBody);
            Assert.Equal(moon, b.Unit.MoonLaunch.LaunchMoon);
            Assert.False(b.Unit.LaunchHoldEngaged);
            Assert.Contains(logLines, l => l.Contains("moon launch " + moon + "->Kerbin->Duna TIMED to the moon"));
            Assert.DoesNotContain(logLines, l => l.Contains("PAD-ALIGN"));
            double exit = b.Chain.MoonExitUT;
            double exitPhase = GhostPlaybackLogic.CompressSpanUT(exit, b.Unit.LoiterCuts) - b.Unit.SpanStartUT;
            var r20 = new Reading();
            for (int k = 0; k < Windows; k++)
            {
                double launchUT = b.Unit.PhaseAnchorForCycle(k) + k * b.Unit.CadenceSeconds;
                double exitUT = launchUT + exitPhase;
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(b.Unit, exitUT, out double loopUT, out long cycle));
                Assert.Equal(k, cycle);
                Assert.Equal(exit, loopUT, 3);
                Fold(r20, b.Chain, k, exitUT - exit, launchUT - b.Unit.SpanStartUT, double.NaN);
                Assert.True(Math.Abs(b.Unit.MoonLaunch.OffBestSeconds(k)) <= Bodies.OrbitPeriod(moon) / 2.0 + 1e-3);
            }
            output.WriteLine(moon + " fromOrbit=" + fromOrbit + " " + r20);
            Assert.True(r20.PhaseSoi < 1e-3, "worst moon displacement " + r20.PhaseSoi.ToString("F3", IC) + " SOI");
            if (!fromOrbit)
                Assert.True(r20.PadDeg < 0.01, "pad " + r20.PadDeg.ToString("F3", IC) + " deg");
        }

        // The committed flight is cut at the capture into the Kerbin orbit, so the row that carries the
        // transfer STARTS at Kerbin and classifies. Timed to the moon all the same; from the ground of
        // Minmus it keeps the old half-aimed look, the launch snapped to whole Kerbin days although it
        // stands on a moon, and one line says so.
        // catches: a change to either half (the cut, or the moon-side alignment) unnoticed.
        [Theory]
        [InlineData("Minmus", false, 40.0)]
        [InlineData("Minmus", true, 0.0)]
        [InlineData("Mun", false, 0.0)]
        [InlineData("Mun", true, 0.0)]
        public void WithAKerbinParkingOrbit_Committed_IsTimedToTheMoon_OrOnlyAimed(string moon, bool fromOrbit, double worstSoi)
        {
            Built b = CommitAndBuild(Opt(moon, fromOrbit ? MoonLaunchFixture.Start.MoonOrbit : MoonLaunchFixture.Start.Surface, 4.3));
            Assert.Equal(new[] { moon, "Kerbin" }, b.Rows.Where(r => r.OrbitSegments.Count > 0).Select(r => r.OrbitSegments[0].bodyName));
            if (worstSoi == 0.0)
            {
                AssertTimedToTheMoon(b, moon, fromOrbit);
                return;
            }
            Assert.Contains(logLines, l => l.Contains("keeps today's look: reason=" + MoonLaunchPlanner.DeclineTurningMoon));
            Assert.True(b.Unit.IsReaim);
            Assert.Equal("Kerbin", b.Unit.ReaimPlan.Value.LaunchBody);
            Assert.Contains(logLines, l => l.Contains("PAD-ALIGN launch to Kerbin rotation: siderealDay=21549.4s"));

            var r20 = new Reading();
            for (int k = 0; k < Windows; k++)
            {
                double exitUT = b.Unit.PhaseAnchorUT + k * b.Unit.CadenceSeconds + (b.Chain.MoonExitUT - b.Unit.SpanStartUT);
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(b.Unit, exitUT, out double loopUT, out _));
                Assert.Equal(b.Chain.MoonExitUT, loopUT, 3);
                double shift = exitUT - b.Chain.MoonExitUT;
                Fold(r20, b.Chain, k, shift, shift, double.NaN);
            }
            output.WriteLine(moon + " fromOrbit=" + fromOrbit + " " + r20);
            Assert.True(r20.PhaseSoi > worstSoi, "worst moon displacement " + r20.PhaseSoi.ToString("F1", IC) + " SOI");
            Assert.True(r20.PadDeg > 90.0);
        }

        // ------------------------------------------------------------------ a piece timed to the target's day

        // The ship leaves the target's orbit again, so its last piece is timed to the target's day by the
        // descent trigger. The trigger counts from each window's own launch: on the even steps the piece
        // came up to half a moon orbit early, while the ship was still round the Sun, and hid its row.
        [Theory]
        [InlineData("Minmus")]
        [InlineData("Mun")]
        public void APieceTimedToTheTargetsDay_FollowsEachWindowsOwnLaunch(string moon)
        {
            const double later = 1500000.0;
            MoonLaunchFixture.Chain c = MoonLaunchFixture.BuildChain(Opt(moon, MoonLaunchFixture.Start.MoonOrbit, 0.0));
            int n = c.Segments.Count;
            OrbitSegment sun = c.Segments[n - 3], hyp = c.Segments[n - 2], park = c.Segments[n - 1];
            Assert.Equal("Sun", sun.bodyName);
            sun.endUT += later; hyp.startUT += later; hyp.endUT += later; hyp.epoch += later;
            park.startUT += later; park.epoch += later; park.endUT = park.startUT + 40000.0;
            OrbitSegment away = hyp;
            away.startUT = away.epoch = park.endUT; away.meanAnomalyAtEpoch = 0.0; away.endUT = park.endUT + 20000.0;
            c.Segments[n - 3] = sun; c.Segments[n - 2] = hyp; c.Segments[n - 1] = park; c.Segments.Add(away);
            c.ArrivalUT += later; c.EndUT = away.endUT;

            Built b = CommitAndBuild(c);
            GhostPlaybackLogic.LoopUnit u = b.Unit;
            Assert.NotNull(u.MoonLaunch);
            Assert.True(u.HasDescentTrigger);
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            var set = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [u.OwnerIndex] = u }, u.MemberIndices.ToDictionary(i => i, i => u.OwnerIndex));
            int d = u.MemberIndices.First(u.IsDescentMember), t = u.TransferMemberIndex;
            Recording last = committed[d];
            double day = Bodies.RotationPeriod("Duna");
            double At(long k, double recordedUT) => u.PhaseAnchorForCycle(k) + k * u.CadenceSeconds
                + GhostPlaybackLogic.CompressSpanUT(recordedUT, u.LoiterCuts) - u.SpanStartUT;
            bool Hidden(int i, double ut)
            {
                GhostPlaybackLogic.ResolveTrackingStationSampleUT(i, committed[i].StartUT, committed[i].EndUT, ut, set, out bool hidden);
                return hidden;
            }
            double lead0 = double.NaN, worstOffset = 0.0;
            for (long k = 0; k < 6; k++)
            {
                // The re-aimed transfer arrives captureShift from the recorded slot, and the orbit with it.
                double due = At(k, last.StartUT), first = double.NaN;
                double entry = At(k, c.ArrivalUT) + GhostPlaybackLogic.ResolveDescentCaptureShiftSeconds(u, k);
                for (double ut = At(k, u.SpanStartUT) + 1.0; ut < due + day; ut += 500.0)
                    if (!Hidden(d, ut)) { first = ut; break; }
                Assert.False(double.IsNaN(first), "window " + k + ": the last piece is never drawn");
                double lead = due - first;
                if (k == 0) lead0 = lead;
                worstOffset = Math.Max(worstOffset, Math.Abs(u.MoonLaunch.LaunchOffsetSeconds(k)));
                output.WriteLine(string.Format(IC, "{0} window {1}: offset {2:F0} s, last piece drawn {3:F0} s before its recorded place, {4:F0} s after the Duna edge",
                    moon, k, u.MoonLaunch.LaunchOffsetSeconds(k), lead, first - entry));
                Assert.True(first > entry, "window " + k + ": the last piece is drawn before the ship is at the target");
                // One day of the target is the whole freedom the trigger has.
                Assert.True(Math.Abs(lead - lead0) <= day + 1000.0, "window " + k + " lead " + lead.ToString("F0", IC) + " against " + lead0.ToString("F0", IC));
                // Until then the ship itself is drawn, and it hands over only once.
                foreach (double ut in new[] { At(k, u.ReaimPlan.Value.RecordedDepartureUT) + 1000.0, entry - 1000.0, first - 600.0 })
                    Assert.False(Hidden(t, ut), "window " + k + ": the ship is hidden at " + ut.ToString("F0", IC));
                Assert.True(Hidden(t, first + 1.0));
            }
            // The windows read here are moved by more than the trigger's freedom, or this proves nothing.
            Assert.True(worstOffset > day);
        }

        // Another moon on the way out is refused by the classifier of the whole flight, so no transfer row
        // exists to hang the reason on. It is still named, once.
        [Fact]
        public void AnotherMoonOnTheWay_KeepsTodaysLook_AndSaysWhyOnce()
        {
            MoonLaunchFixture.Chain c = MoonLaunchFixture.BuildChain(Opt("Minmus", MoonLaunchFixture.Start.MoonOrbit));
            int i = c.Segments.FindIndex(s => s.bodyName == "Kerbin");
            OrbitSegment before = c.Segments[i], pass = before, after = before;
            double mid = 0.5 * (before.startUT + before.endUT);
            before.endUT = pass.startUT = mid - 2000.0;
            pass.endUT = after.startUT = mid + 2000.0;
            pass.bodyName = "Mun"; pass.semiMajorAxis = -100000.0; pass.eccentricity = 5.0;
            c.Segments[i] = before;
            c.Segments.InsertRange(i + 1, new[] { pass, after });
            Built b = CommitAndBuild(c);
            Assert.False(b.Unit.IsReaim);
            Assert.Null(b.Unit.MoonLaunch);
            Assert.Equal(b.Unit.SpanEndUT - b.Unit.SpanStartUT, b.Unit.CadenceSeconds, 3);
            Assert.Single(logLines, l => l.Contains("[Reaim]") && l.Contains(
                "moon launch Minmus->Kerbin->Duna keeps today's look: reason=passes Mun before leaving the planet"));
        }

        // An ordinary trip home from a moon is no moon launch and says nothing.
        [Fact]
        public void AFlightThatStaysRoundThePlanet_LogsNoMoonLaunch()
        {
            MoonLaunchFixture.Chain c = MoonLaunchFixture.BuildChain(Opt("Mun", MoonLaunchFixture.Start.MoonOrbit));
            c.Segments = c.Segments.TakeWhile(s => s.bodyName != "Sun").ToList();
            c.EndUT = c.Segments.Last().endUT;
            Built b = CommitAndBuild(c);
            Assert.Null(b.Unit.MoonLaunch);
            Assert.DoesNotContain(logLines, l => l.Contains("moon launch"));
        }

        // ------------------------------------------------------------------ arrivals with no captured orbit (W3g)

        // Neither the classifier nor the hold planner declines them. Aerocapture: the pass and the
        // captured ellipse are their own row, the approach hyperbola is the arrival leg, the rotation
        // hold is taken. Direct entry: the same, with the landing. What declines is the orbit-arrival
        // turn (reason landing) and, for the aerocapture only, the landing turn (reason not-landing).
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ArrivalWithNoCapturedOrbit_IsAimed_WithTheRotationHold(bool directEntry)
        {
            Built b = CommitAndBuild(Opt("Mun", MoonLaunchFixture.Start.Surface, 4.3, "Duna",
                directEntry ? MoonLaunchFixture.Arrival.DirectEntry : MoonLaunchFixture.Arrival.Aerocapture));
            foreach (string l in logLines.Where(l => l.Contains("[Reaim]"))) output.WriteLine(l);
            Assert.True(b.Unit.IsReaim);
            ReaimMissionPlan plan = b.Unit.ReaimPlan.Value;
            Assert.Equal("Duna", plan.TargetBody);
            Assert.True(plan.ArrivalLeg.eccentricity > 1.0);
            Assert.Equal(b.Chain.ArrivalUT, plan.RecordedArrivalUT, 3);
            Assert.True(b.Unit.ArrivalHoldSeconds > 0.0);
            Assert.Equal(Bodies.RotationPeriod("Duna"), b.Unit.ArrivalAlignPeriodSeconds, 3);
            Assert.False(plan.OrbitArrivalTurnEligible);
            Assert.Equal("landing", plan.OrbitArrivalTurnDecline);
            string declined = "landing turn not eligible reason=not-landing";
            if (directEntry)
                Assert.DoesNotContain(logLines, l => l.Contains(declined));
            else
                Assert.Contains(logLines, l => l.Contains(declined));
        }

        // The one part that can decline them is the classifier, and only when the ship was never on rails
        // inside the target's SOI: then no arrival leg was recorded at all.
        [Fact]
        public void ArrivalNeverOnRailsInTheTargetSoi_IsDeclinedByTheClassifier()
        {
            MoonLaunchFixture.Chain c = ChainOf(Opt("Mun", MoonLaunchFixture.Start.Surface, 4.3, "Duna", MoonLaunchFixture.Arrival.DirectEntry));
            List<OrbitSegment> fromKerbin = c.Segments.SkipWhile(s => s.bodyName != "Kerbin").ToList();
            Assert.True(ReaimClassifier.Classify(fromKerbin, Bodies).Supported);
            ReaimMissionPlan plan = ReaimClassifier.Classify(fromKerbin.Where(s => s.bodyName != "Duna").ToList(), Bodies);
            Assert.False(plan.Supported);
            Assert.Equal("no target arrival leg after the heliocentric coast", plan.Reason);
        }

        // ------------------------------------------------------------------ how closely the periods can be met

        private const int Windows = 20;

        // ------------------------------------------------------------------ the root body

        [Theory]
        [InlineData("Sun", "Sun", null)] // stock 1.12.5: CelestialBody.referenceBody is `this` with no OrbitDriver
        [InlineData("Kerbin", "Sun", "Sun")]
        [InlineData("Minmus", "Kerbin", "Kerbin")]
        [InlineData("Sun", null, null)]
        [InlineData("Sun", "", null)]
        public void TheLiveReader_AnswersNoParentForTheRootBody(string body, string stockReference, string want)
            => Assert.Equal(want, FlightGlobalsBodyInfo.ParentNameOrNull(body, stockReference));

        /// <summary>The stock table answering parents as the game does, the root as itself, with or
        /// without the live reader's rule.</summary>
        private sealed class GameBodies : IBodyInfo
        {
            private readonly MoonLaunchBodies table = new MoonLaunchBodies();
            private readonly bool raw;
            internal GameBodies(bool raw) { this.raw = raw; }
            public string ReferenceBodyName(string b)
            {
                string stock = table.ReferenceBodyName(b) ?? b;
                return raw ? stock : FlightGlobalsBodyInfo.ParentNameOrNull(b, stock);
            }
            public double RotationPeriod(string b) => table.RotationPeriod(b);
            public double OrbitPeriod(string b) => table.OrbitPeriod(b);
            public double SoiRadius(string b) => table.SoiRadius(b);
            public double OrbitalVelocity(string b) => table.OrbitalVelocity(b);
            public double GravParameter(string b) => table.GravParameter(b);
            public double Radius(string b) => table.Radius(b);
            public bool TryGetVesselOrbit(uint pid, string guid, out double periodSeconds, out string orbitBodyName)
                => table.TryGetVesselOrbit(pid, guid, out periodSeconds, out orbitBodyName);
        }

        // The legs LoneMoonHoldInGameTest reads against the live bodies.
        private static List<OrbitSegment> FourLegs(string moon, string target)
        {
            OrbitSegment Leg(string b, double from, double sma) => new OrbitSegment
            { bodyName = b, startUT = from, endUT = from + 1000.0, semiMajorAxis = sma, eccentricity = 0.1 };
            return new List<OrbitSegment>
            { Leg(moon, 0.0, 1.0e6), Leg("Kerbin", 1000.0, 1.0e7), Leg("Sun", 2000.0, 1.5e10), Leg(target, 3000.0, 1.0e7) };
        }

        [Theory]
        [InlineData("Minmus", "Duna")]
        [InlineData("Mun", "Duna")]
        [InlineData("Minmus", "Jool")]
        public void WithTheGamesOwnParents_AMoonLaunchIsRead(string moon, string target)
        {
            MoonLaunchShape shape = ReaimClassifier.ClassifyMoonLaunch(FourLegs(moon, target), new GameBodies(raw: false));
            Assert.True(shape.Found, shape.Reason);
            Assert.Equal(moon, shape.LaunchMoon);
            Assert.Equal(target, shape.Plan.TargetBody);

            // What the first flights hit (V49K 2026-12-22_2059): the star's own name read as its parent.
            MoonLaunchShape first = ReaimClassifier.ClassifyMoonLaunch(FourLegs(moon, target), new GameBodies(raw: true));
            Assert.False(first.Found);
            Assert.Equal("starts at a moon of a moon", first.Reason);
        }

        /// <summary>The stock tables the re-aim tests share answer every body the live reader answers,
        /// and leave open only what it leaves open: the root has no parent, orbit or orbital speed.</summary>
        [Fact]
        public void TheSharedStockTables_AnswerWhatTheLiveReaderDoes()
        {
            string[] all = { "Moho", "Eve", "Gilly", "Kerbin", "Mun", "Minmus", "Duna", "Ike", "Dres",
                "Jool", "Laythe", "Vall", "Tylo", "Bop", "Pol", "Eeloo" };
            foreach (IBodyInfo t in new IBodyInfo[] { new MoonLaunchBodies(),
                new OptimizerBurnCutsPhase0Tests.StockBodies(), new OrbitArrivalTurnFixtureTests.RotatingStockBodies() })
            {
                string who = t.GetType().Name;
                Assert.Null(t.ReferenceBodyName("Sun"));
                Assert.True(double.IsNaN(t.OrbitPeriod("Sun")) && double.IsNaN(t.OrbitalVelocity("Sun")), who);
                foreach (string b in all)
                {
                    Assert.Equal(Bodies.ReferenceBodyName(b), t.ReferenceBodyName(b));
                    Near(Bodies.OrbitPeriod(b), t.OrbitPeriod(b), who + " period " + b);
                    Near(Bodies.RotationPeriod(b), t.RotationPeriod(b), who + " rotation " + b);
                    Near(Bodies.SoiRadius(b), t.SoiRadius(b), who + " SOI " + b);
                    Near(Bodies.GravParameter(b), t.GravParameter(b), who + " GM " + b);
                    Near(Bodies.Radius(b), t.Radius(b), who + " radius " + b);
                    Near(Bodies.OrbitalVelocity(b), t.OrbitalVelocity(b), who + " speed " + b);
                }
            }

            void Near(double want, double got, string what)
                => Assert.True(want > 0.0 && Math.Abs(got - want) <= 1e-3 * want,
                    what + ": " + got.ToString("R", IC) + " vs " + want.ToString("R", IC));
        }

        /// <summary>One planner's worst reading over windows 1..20.</summary>
        private sealed class Reading
        {
            internal double PhaseDeg, PhaseKm, PhaseSoi, PadDeg, OffDays, OffDeg, DepDv, ArrDv, BearingDeg, TiltDeg;
            internal double PhaseDegMin = double.MaxValue;

            public override string ToString() => string.Format(IC,
                "moon {0,6:F2} deg {1,7:F0} km {2,6:F2} SOI (best {9:F2}) | pad {3,6:F2} deg | window off {4,6:F1} d {5,5:F1} deg | dVinf dep {6,5:F0} arr {7,5:F0} m/s | escape turn {8,5:F1} deg tilt {10:F2}",
                PhaseDeg, PhaseKm, PhaseSoi, PadDeg, OffDays, OffDeg, DepDv, ArrDv, BearingDeg, PhaseDegMin, TiltDeg);
        }

        private const double KerbinDay = 21600.0;

        private static double WrapHalf(double x, double period)
        {
            double r = x - Math.Round(x / period) * period;
            return r;
        }

        /// <summary>Folds window <paramref name="k"/> into <paramref name="r"/>:
        /// <paramref name="exitShift"/> / <paramref name="padShift"/> / <paramref name="depShift"/> are
        /// how much later than recorded the ghost leaves the moon's SOI, lifts off and leaves Kerbin.</summary>
        private static void Fold(Reading r, MoonLaunchFixture.Chain c, int k, double exitShift, double padShift, double depShift)
        {
            SplitRuleV4.Body moon = SplitRuleV4.BodyOf(c.Opt.Moon);
            double pm = Bodies.OrbitPeriod(c.Opt.Moon), rot = Bodies.RotationPeriod(c.Opt.Moon);
            double phase = Math.Abs(WrapHalf(exitShift, pm)) / pm * 360.0;
            double km = 2.0 * moon.Sma * Math.Sin(phase * Math.PI / 360.0) / 1000.0;
            r.PhaseDeg = Math.Max(r.PhaseDeg, phase);
            r.PhaseDegMin = Math.Min(r.PhaseDegMin, phase);
            r.PhaseKm = Math.Max(r.PhaseKm, km);
            r.PhaseSoi = Math.Max(r.PhaseSoi, km * 1000.0 / moon.SoiRadius);
            r.PadDeg = Math.Max(r.PadDeg, Math.Abs(WrapHalf(padShift, rot)) / rot * 360.0);
            if (double.IsNaN(depShift)) return;
            double syn = MoonLaunchFixture.Synodic("Kerbin", c.Opt.Target);
            double off = depShift - k * syn;
            r.OffDays = Math.Max(r.OffDays, Math.Abs(off) / KerbinDay);
            r.OffDeg = Math.Max(r.OffDeg, Math.Abs(off) / syn * 360.0);
            double tof = c.ArrivalUT - c.KerbinExitUT;
            PlanarTransfer(c.Opt.Target, c.KerbinExitUT, tof, out Vector3d d0, out Vector3d a0);
            PlanarTransfer(c.Opt.Target, c.KerbinExitUT + depShift, tof, out Vector3d d1, out Vector3d a1);
            r.DepDv = Math.Max(r.DepDv, Math.Abs(MoonLaunchFixture.Len(d1) - MoonLaunchFixture.Len(d0)));
            r.ArrDv = Math.Max(r.ArrDv, Math.Abs(MoonLaunchFixture.Len(a1) - MoonLaunchFixture.Len(a0)));
            r.BearingDeg = Math.Max(r.BearingDeg, AngleDeg(d0, d1));
        }

        /// <summary>The transfer with the target's inclination taken out: near a half turn the full
        /// solve's out-of-plane speed swings with the angle to 180 degrees (re-aim's tilt guard re-pins
        /// that), which would drown what a shifted departure costs.</summary>
        private static void PlanarTransfer(string target, double dep, double tof, out Vector3d vinfDep, out Vector3d vinfArr)
        {
            MoonLaunchFixture.State("Kerbin", dep, out Vector3d r1, out Vector3d vL);
            MoonLaunchFixture.State(target, dep + tof, out Vector3d r2, out Vector3d vT);
            r2.z = vT.z = 0.0;
            Assert.True(MoonLaunchFixture.Lambert(r1, vL, r2, tof, out Vector3d v1, out Vector3d v2));
            vinfDep = v1 - vL;
            vinfArr = v2 - vT;
        }

        private static double AngleDeg(Vector3d a, Vector3d b)
            => Math.Acos(Math.Max(-1.0, Math.Min(1.0, Vector3d.Dot(MoonLaunchFixture.Unit(a), MoonLaunchFixture.Unit(b))))) * 180.0 / Math.PI;

        private static Vector3d Turn(Vector3d v, Vector3d axis, double deg)
        {
            double a = deg * Math.PI / 180.0;
            return Math.Cos(a) * v + Math.Sin(a) * Vector3d.Cross(axis, v) + (1.0 - Math.Cos(a)) * Vector3d.Dot(axis, v) * axis;
        }

        // The pad-day launch and the whole park revolutions that leave the moon nearest its recorded
        // place, for a wanted exit shift.
        private static void ParkWait(double wantExitShift, double pm, double day, double park, out double padShift, out double exitShift)
        {
            padShift = exitShift = 0.0;
            double best = double.MaxValue;
            for (double n = Math.Floor(wantExitShift / day) - 3; n <= Math.Floor(wantExitShift / day); n++)
            {
                double wait = Math.Round((wantExitShift - n * day) / park) * park;
                double err = Math.Abs(n * day + wait - wantExitShift);
                if (wait < 0.0 || err >= best) continue;
                best = err; padShift = n * day; exitShift = n * day + wait;
            }
        }

        // Every way to pick the launch instant, read over the windows 1..20 after the recorded one.
        // Pinned: the Mun (locked, its day is its orbit) can always be met exactly, a fixed cadence at
        // the price of leaving the window (offDays), a per-window launch within half a Mun orbit;
        // Minmus never by a fixed cadence, and by a per-window launch only with whole revolutions spent
        // in its own parking orbit (0.11 SOI) and up to 25 days off the window, which only a wait in a
        // Kerbin parking orbit takes back.
        [Theory]
        [InlineData("Mun", "Duna", 45.3)]
        [InlineData("Mun", "Eve", 42.0)]
        [InlineData("Mun", "Dres", 3.5)]
        [InlineData("Mun", "Jool", 50.9)]
        [InlineData("Minmus", "Duna", 235.3)]
        [InlineData("Minmus", "Eve", 366.0)]
        [InlineData("Minmus", "Dres", 423.6)]
        [InlineData("Minmus", "Jool", 365.8)]
        public void HowCloselyThePeriodsCanBeMet_OverTwentyWindows(string moon, string target, double fixedCadenceOffDays)
        {
            MoonLaunchFixture.Chain c = ChainOf(Opt(moon, MoonLaunchFixture.Start.Surface, null, target));
            double pm = Bodies.OrbitPeriod(moon), rot = Bodies.RotationPeriod(moon);
            double syn = MoonLaunchFixture.Synodic("Kerbin", target);
            double kerbinPark = 2.0 * Math.PI * Math.Sqrt(Math.Pow(MoonLaunchFixture.KerbinParkRadius, 3) / MoonLaunchFixture.MuOf("Kerbin"));
            double FixedCadence(double day) => ReaimWindowPlanner.PadAlignLaunch(
                c.LaunchUT, syn, c.KerbinExitUT, syn, c.LaunchUT, day, c.LaunchUT).CadenceSeconds;
            double kerbinDay = FixedCadence(Bodies.RotationPeriod("Kerbin")), moonDay = FixedCadence(rot), moonOrbit = FixedCadence(pm);
            MoonLaunchFixture.State(moon, 0.0, out Vector3d rm, out Vector3d vm);
            Vector3d axis = MoonLaunchFixture.Unit(Vector3d.Cross(rm, vm));
            double tof = c.ArrivalUT - c.KerbinExitUT;
            PlanarTransfer(target, c.KerbinExitUT, tof, out Vector3d recorded, out _);

            Reading exact = new Reading(), byKerbinDay = new Reading(), byMoonDay = new Reading(), byMoonOrbit = new Reading(),
                nearest = new Reading(), moonWait = new Reading(), kerbinWait = new Reading(), turned = new Reading();
            for (int k = 1; k <= Windows; k++)
            {
                Fold(exact, c, k, k * syn, k * syn, k * syn);
                Fold(byKerbinDay, c, k, k * kerbinDay, k * kerbinDay, k * kerbinDay);
                Fold(byMoonDay, c, k, k * moonDay, k * moonDay, k * moonDay);
                Fold(byMoonOrbit, c, k, k * moonOrbit, k * moonOrbit, k * moonOrbit);
                // Each window its own launch: the whole moon orbit nearest the exact window.
                double want = Math.Round(k * syn / pm) * pm;
                Fold(nearest, c, k, want, want, want);
                ParkWait(want, pm, rot, c.MoonParkPeriod, out double pad, out double exit);
                Fold(moonWait, c, k, exit, pad, exit);
                // With a park at Kerbin: the whole moon orbit before the window, then whole park
                // revolutions up to it.
                ParkWait(Math.Floor(k * syn / pm) * pm, pm, rot, c.MoonParkPeriod, out pad, out exit);
                Fold(kerbinWait, c, k, exit, pad, exit + Math.Round((k * syn - exit) / kerbinPark) * kerbinPark);
                // The turned departure: leave when the moon has gone round by the angle the escape has
                // to turn; the moon's place, its locked pad and the escape then turn together.
                double best = double.MaxValue, at = 0.0;
                for (double d = -pm / 2; d <= pm / 2; d += pm / 2000.0)
                {
                    PlanarTransfer(target, c.KerbinExitUT + k * syn + d, tof, out Vector3d wanted, out _);
                    double tilt = AngleDeg(Turn(recorded, axis, 360.0 * (k * syn + d) / pm), wanted);
                    if (tilt < best) { best = tilt; at = k * syn + d; }
                }
                turned.TiltDeg = Math.Max(turned.TiltDeg, best);
                Fold(turned, c, k, Math.Round(at / pm) * pm, Math.Round(at / rot) * rot, at);
            }
            output.WriteLine(string.Format(IC, "{0} -> {1}: span {2:F0} s, synodic {3:F0} s, one loop per {4:F0} windows, moon orbit {5:F0} s, day {6:F0} s",
                moon, target, c.EndUT - c.LaunchUT, syn, Math.Max(1.0, Math.Ceiling((c.EndUT - c.LaunchUT) / syn - 1e-9)), pm, rot));
            output.WriteLine("  exact window                " + exact);
            output.WriteLine("  fixed cadence, Kerbin days  " + byKerbinDay);
            output.WriteLine("  fixed cadence, moon days    " + byMoonDay);
            output.WriteLine("  fixed cadence, moon orbits  " + byMoonOrbit);
            output.WriteLine("  per window, moon orbits     " + nearest);
            output.WriteLine("    + moon park wait          " + moonWait);
            output.WriteLine("    + Kerbin park wait        " + kerbinWait);
            output.WriteLine("  per window, turned          " + turned);

            double worst = moon == "Mun" ? 9.0 : 41.0;
            Assert.True(exact.PhaseSoi > worst);
            Assert.True(byKerbinDay.PhaseSoi > worst);
            Assert.True(byMoonOrbit.PhaseSoi < 1e-3);
            Assert.Equal(fixedCadenceOffDays, byMoonOrbit.OffDays, 1);
            Assert.True(moonWait.PhaseSoi < 0.11 && moonWait.PadDeg < 1e-3);
            Assert.True(kerbinWait.PhaseSoi < 0.11 && kerbinWait.PadDeg < 1e-3 && kerbinWait.OffDays < 0.1);
            double halfOrbitDays = pm / 2.0 / KerbinDay;
            Assert.True(nearest.OffDays <= halfOrbitDays + 1e-6);
            Assert.True(turned.OffDays <= halfOrbitDays + 1e-6);
            if (moon == "Mun")
            {
                Assert.True(byMoonDay.PhaseSoi < 1e-3 && nearest.PadDeg < 1e-3);
                Assert.True(turned.TiltDeg < 0.1);
            }
            else
            {
                Assert.True(byMoonDay.PhaseSoi > worst && nearest.PadDeg > 150.0);
                Assert.True(turned.TiltDeg > 5.0 && turned.TiltDeg < 13.5);
            }
        }

        private static double Gap(OrbitSegment a, OrbitSegment b)
        {
            Vector3d pa = SunPos(a, a.endUT), pb = SunPos(b, b.startUT);
            return MoonLaunchFixture.Len(pa - pb);
        }

        private static Vector3d SunPos(OrbitSegment s, double ut)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, MoonLaunchFixture.MuOf(s.bodyName), out var o));
            Vector3d p = o.GetPositionAtUT(ut);
            for (string b = s.bodyName; b != "Sun"; b = SplitRuleV4.BodyOf(b).Parent)
            {
                MoonLaunchFixture.State(b, ut, out Vector3d r, out _);
                p += r;
            }
            return p;
        }
    }
}
