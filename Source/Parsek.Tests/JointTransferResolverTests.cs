using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The departure turn and the folded transfer in one window (step T5 of
    /// docs/dev/plans/plan-reaim-transfer-plane.md), through the resolver's real window build on stock
    /// orbit objects. Every number is read back from the drawn segments, not from the solve: the jump
    /// and the bend at each sphere of influence's edge and at the fold, for windows 0 to 20, with the
    /// departure turn alone, the fold alone and both.
    /// </summary>
    [Collection("Sequential")]
    public class JointTransferResolverTests : IDisposable
    {
        private const long Windows = 20;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public JointTransferResolverTests(ITestOutputHelper output)
        {
            this.output = output;
            Reset();
        }

        public void Dispose()
        {
            Reset();
            GroundLaunch.OffForTesting = false;
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
        }

        private static void Reset()
        {
            GroundLaunch.OffForTesting = true; // the wait before the edge, which a start whose hour cannot turn it keeps
            OrbitDepartureTurn.SwitchOffForTesting = false;
            ReaimPlaybackResolver.FoldPolicyForTesting = null;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        private enum Build { DepartureAlone, FoldAlone, Both }

        /// <summary>One drawn window: jumps in SOI radii, bends in degrees.</summary>
        private struct Drawn
        {
            internal double JumpOut, JumpIn, BendOut, BendIn, Mid;
            internal bool Two;
            internal string Reason, Plane, DepartureDecline, Bits;
            internal double Worst => Math.Max(Mid, Math.Max(BendOut, BendIn));
            internal double UpDown => Math.Max(Mid, Math.Max(Number(Plane, "depart"), Number(Plane, "arrive")));
        }

        private sealed class Subject
        {
            internal OrbitArrivalTurnFixtureTests.LoadedUnit U;
            internal Recording Transfer;
            internal CelestialBody Launch, Target, Sun;
            internal bool Landing => ReaimPlaybackResolver.ShouldSolveLandingTurn(U.Plan);
        }

        private static Subject Load(string fixture, StockReaimBodies stock)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(
                fixture, c => CommittedListOptimizer.PopulateLoopSyncParentIndices(c));
            return new Subject
            {
                U = u, Transfer = u.Committed[u.TransferMemberIndex],
                Launch = stock[u.Plan.LaunchBody], Target = stock[u.Plan.TargetBody], Sun = stock["Sun"],
            };
        }

        private Drawn Ask(Subject s, long window, Build build)
        {
            OrbitDepartureTurn.SwitchOffForTesting = build == Build.FoldAlone;
            // Alone, the fold covers orbit arrivals only, as it did before the joint solve.
            ReaimPlaybackResolver.FoldPolicyForTesting = build == Build.DepartureAlone
                || (build == Build.FoldAlone && s.Landing) ? TransferFoldPolicy.Never : (TransferFoldPolicy?)null;
            lines.Clear();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = lines.Add;
            var r = new ReaimPlaybackResolver();
            var plan = s.U.Plan;
            var key = s.U.Unit.ResolveReaimMemberKey(s.Transfer.RecordingId, s.Transfer.OrbitSegments);
            Assert.True(r.TryResolveWindowSegments(key, s.Transfer.OrbitSegments, plan, s.U.Schedule, window,
                out List<OrbitSegment> segs, out _));
            Assert.True(r.TryGetWindowDecision(key, s.Transfer.OrbitSegments, plan, s.U.Schedule, window,
                out ReaimPlaybackResolver.WindowDecision d));
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;

            double shift = plan.RecordedDepartureUT - s.U.Schedule.DepartureUTForWindow(window);
            double exit = plan.RecordedSoiExitUT, entry = plan.RecordedArrivalUT;
            List<OrbitSegment> sunLeg = segs.Where(x => x.bodyName == "Sun" && x.startUT >= plan.RecordedDepartureUT - 1.0
                && x.endUT <= entry + 1.0).ToList();
            var w = new Drawn { Two = sunLeg.Count == 2 };
            Assert.InRange(sunLeg.Count, 1, 2);
            Edge(sunLeg[0], s.Sun, ReaimSegmentAssembler.RotateLanForParkRephase(plan.ParkingOrbit, d.DepartureTurnDeg),
                s.Launch, exit, 0.0, shift, out w.JumpOut, out w.BendOut);
            Edge(sunLeg[sunLeg.Count - 1], s.Sun, ReaimSegmentAssembler.RotateLanForParkRephase(plan.ArrivalLeg, d.OrbitArrivalTurnDeg),
                s.Target, entry, d.ArrivesLaterSeconds, shift, out w.JumpIn, out w.BendIn);
            if (w.Two)
            {
                double fold = sunLeg[0].endUT;
                Assert.Equal(fold, sunLeg[1].startUT);
                Orbit a = Stock(sunLeg[0], s.Sun), b = Stock(sunLeg[1], s.Sun);
                Assert.InRange((a.getRelativePositionAtUT(fold) - b.getRelativePositionAtUT(fold)).magnitude, 0.0, 1.0);
                w.Mid = OrbitDepartureTurn.AngleDeg(a.getOrbitalVelocityAtUT(fold), b.getOrbitalVelocityAtUT(fold));
            }
            w.Plane = Assert.Single(lines, l => l.Contains("transfer plane:"));
            w.Reason = Regex.Match(w.Plane, @"reason=(\S+)").Groups[1].Value;
            Assert.Contains(w.Two ? " legs=two " : " legs=one ", w.Plane);
            w.DepartureDecline = lines.Where(l => l.Contains("departure turn declined:"))
                .Select(l => Regex.Match(l, @"reason=(\S+)").Groups[1].Value).SingleOrDefault();
            w.Bits = string.Concat(segs.Select(x => x.bodyName + string.Concat(new[] { x.startUT, x.endUT, x.inclination,
                x.eccentricity, x.semiMajorAxis, x.longitudeOfAscendingNode, x.argumentOfPeriapsis, x.meanAnomalyAtEpoch,
                x.epoch }.Select(v => BitConverter.DoubleToInt64Bits(v).ToString("X16", IC)))));
            return w;
        }

        private static Orbit Stock(OrbitSegment s, CelestialBody body)
            => new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body);

        private static void Edge(OrbitSegment sunArc, CelestialBody sun, OrbitSegment local, CelestialBody planet,
            double ut, double later, double shift, out double jumpSoi, out double bendDeg)
        {
            // A landing that arrives later meets its planet that much after the recorded instant.
            double met = ut + later;
            Orbit leg = Stock(sunArc, sun), ship = Stock(local, planet);
            jumpSoi = (leg.getRelativePositionAtUT(met) - planet.orbit.getRelativePositionAtUT(met - shift)
                - ship.getRelativePositionAtUT(ut)).magnitude / planet.sphereOfInfluence;
            bendDeg = OrbitDepartureTurn.AngleDeg(
                leg.getOrbitalVelocityAtUT(met) - planet.orbit.getOrbitalVelocityAtUT(met - shift),
                ship.getOrbitalVelocityAtUT(ut));
        }

        // jumpsAlone: windows with a jump at the arrival under the departure turn alone (its own edge is
        // clean); two: windows with two arcs; within10 / within30: windows whose largest bend, every edge
        // and the fold, is at most that.
        [Theory]
        [InlineData("duna-direct-recorded", 0, 0, 21, 21)]
        [InlineData("duna-direct-landing-recorded", 0, 0, 21, 21)]
        [InlineData("eve3-landing-stock", 0, 20, 19, 21)]
        [InlineData("moho-orbit-recorded", 9, 21, 20, 20)]
        [InlineData("eeloo-orbit-recorded", 0, 15, 11, 21)]
        [InlineData("jool-orbit-recorded", 7, 19, 21, 21)]
        [InlineData("dres-orbit-recorded", 0, 19, 19, 21)]
        public void BothTogether_CloseEveryEdge_AndBendLessThanEitherAlone(
            string fixture, int jumpsAlone, int two, int within10, int within30)
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                Subject s = Load(fixture, stock);
                Assert.True(s.U.Plan.DepartureTurnEligible);
                Dictionary<Build, List<Drawn>> all = Measure(fixture, s);
                for (int w = 0; w <= Windows; w++)
                {
                    string at = fixture + " window " + w.ToString(IC) + ": " + all[Build.Both][w].Plane;
                    Drawn dep = all[Build.DepartureAlone][w], fold = all[Build.FoldAlone][w], both = all[Build.Both][w];
                    Assert.True(both.DepartureDecline == null, at);
                    Assert.True(both.JumpOut < 1e-5 && both.JumpIn < 1e-5, at);
                    Assert.True(fold.JumpOut > 0.9 && fold.JumpIn < 1e-5, at);
                    Assert.True(both.Worst <= dep.Worst + 0.01 && both.Worst <= fold.Worst + 0.01, at);
                    // The fold's own measure, up and down only: what moving the start off the planet's
                    // centre costs.
                    Assert.True(both.UpDown <= fold.UpDown + 0.1 || both.UpDown <= OrbitArrivalTurn.KeepOneArcDeg
                        || !both.Two, at); // one arc is the departure turn's own (below)
                    // The numbers the line states are the drawn ones.
                    Assert.InRange(both.Mid - Number(both.Plane, "mid"), -0.02, 0.02);
                    Assert.InRange(both.BendOut - Number(both.Plane, "depart"), -0.1, 0.1);
                    Assert.InRange(both.BendIn - Number(both.Plane, "arrive"), -0.1, 0.1);
                    // One arc is the departure turn's own, bit for bit, unless it leaves an edge open.
                    if (!both.Two)
                        Assert.Equal(dep.Bits, both.Bits);
                }
                Assert.Equal(jumpsAlone, all[Build.DepartureAlone].Count(d => d.JumpIn > 0.9));
                Assert.Equal(two, all[Build.Both].Count(d => d.Two));
                Assert.Equal(within10, all[Build.Both].Count(d => d.Worst <= 10.0));
                Assert.Equal(within30, all[Build.Both].Count(d => d.Worst <= 30.0));
            }
        }

        // catches: the fold reaching a mission it does not cover, or the joint solve moving a window of a
        // mission that turns at one end only.
        [Theory]
        [InlineData("eve-orbit-recorded", false, true)]
        [InlineData("eve-gilly-recorded", false, false)]
        [InlineData("duna-park-recorded", false, false)]
        [InlineData("duna-ike-recorded", true, false)]
        [InlineData("duna-one-recorded", true, false)]
        public void AMissionThatTurnsAtOneEnd_IsThatFeaturesOwn_BitForBit(string fixture, bool departs, bool arrives)
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                Subject s = Load(fixture, stock);
                Assert.Equal(departs, s.U.Plan.DepartureTurnEligible);
                Assert.Equal(arrives, s.U.Plan.OrbitArrivalTurnEligible);
                Assert.False(s.Landing);
                Dictionary<Build, List<Drawn>> all = Measure(fixture, s);
                for (int w = 0; w <= Windows; w++)
                    Assert.Equal(all[departs ? Build.DepartureAlone : Build.FoldAlone][w].Bits, all[Build.Both][w].Bits);
            }
        }

        // Moho window 0, the case the two features meet in: alone, the departure turn leaves the arrival
        // jump (its v-infinity is too steep to turn) and the fold leaves the departure jump.
        [Fact]
        public void MohoWindow0_ClosesBothEdges()
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                Subject s = Load("moho-orbit-recorded", stock);
                Drawn dep = Ask(s, 0, Build.DepartureAlone), fold = Ask(s, 0, Build.FoldAlone), both = Ask(s, 0, Build.Both);
                foreach (Drawn d in new[] { dep, fold, both })
                    output.WriteLine(Row("moho", 0, Build.Both, d));
                Assert.True(dep.JumpOut < 1e-5 && dep.JumpIn > 0.9);
                Assert.True(fold.JumpOut > 0.9 && fold.JumpIn < 1e-5);
                Assert.True(both.JumpOut < 1e-5 && both.JumpIn < 1e-5);
                Assert.Equal(OrbitArrivalTurn.PlaneFoldTurnsArrival, both.Reason);
                Assert.True(both.Worst < 10.0);
            }
        }

        // A joint solve that gives up its fold: the window keeps its departure turn on one arc and says why,
        // and an arrival only the fold had turned goes back to the planet's centre with the reason one arc
        // has. On Dres the stock conics miss the fold: a 1 km sphere of influence (1 m tolerance) tells the
        // folds, which end some metres off, from the one arc. Moho's folds end closer than that, so there
        // the joint solve is told not to fold.
        [Theory]
        [InlineData("moho-orbit-recorded", true, OrbitArrivalTurn.PlaneFoldOff)]
        [InlineData("dres-orbit-recorded", false, "fold-" + OrbitArrivalTurn.ReasonEndpoint)]
        public void AJointFoldThatFails_KeepsTheDepartureTurn(string fixture, bool arrivalNeedsTheFold, string reason)
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                Subject s = Load(fixture, stock);
                ReaimMissionPlan plan = s.U.Plan;
                Vector3d entry = Stock(plan.ArrivalLeg, s.Target).getRelativePositionAtUT(plan.RecordedArrivalUT).xzy;
                Vector3d entryVel = Stock(plan.ArrivalLeg, s.Target).getOrbitalVelocityAtUT(plan.RecordedArrivalUT).xzy;
                Vector3d exitVel = Stock(plan.ParkingOrbit, s.Launch).getOrbitalVelocityAtUT(plan.RecordedSoiExitUT).xzy;
                double soi = s.Target.sphereOfInfluence, tof = s.U.Schedule.TofSeconds;
                int refused = 0;
                for (long w = 0; w <= Windows; w++)
                {
                    double dep = s.U.Schedule.DepartureUTForWindow(w);
                    s.Target.sphereOfInfluence = soi;
                    string arrive = ReaimPlaybackResolver.SolveShellLive(s.Launch, s.Target, dep, tof, true, entry, entryVel,
                        exitVel, false, TransferFoldPolicy.WhereSmaller, out ReaimPlaybackResolver.LiveShell shell);
                    Assert.Null(arrive);
                    if (!shell.Shell.Folded || shell.Shell.OneArcReason == null == arrivalNeedsTheFold)
                        continue;
                    string oneArc = shell.Shell.OneArcReason;
                    if (reason == OrbitArrivalTurn.PlaneFoldOff)
                        ReaimPlaybackResolver.FoldPolicyForTesting = TransferFoldPolicy.Never;
                    else
                        s.Target.sphereOfInfluence = 1000.0;
                    Orbit transfer = shell.First;
                    double turn = shell.Shell.PsiDeg, soiEntry = dep + tof, departTurn = 0.0;
                    string line = ReaimPlaybackResolver.ApplyDepartureTurn("m", w, plan, s.U.Schedule, s.Launch, s.Target,
                        dep, tof, true, 0, false, ref arrive, ref shell, ref transfer, ref turn, ref soiEntry, ref departTurn);
                    if (shell.Shell.PlaneReason != reason)
                        continue;
                    refused++;
                    Assert.NotNull(line);
                    Assert.NotEqual(0.0, departTurn);
                    Assert.Null(shell.Second);
                    Assert.False(shell.Shell.Folded);
                    Assert.Same(transfer, shell.First);
                    Assert.Equal(oneArc, arrive);
                    Assert.Equal(arrivalNeedsTheFold, turn == 0.0);
                    Assert.Contains(" legs=one reason=" + reason + " ", OrbitArrivalTurn.FormatTransferPlaneLine("m", w, shell.Shell, arrive));
                }
                output.WriteLine("refused " + refused);
                Assert.True(refused > 0);
            }
        }

        private Dictionary<Build, List<Drawn>> Measure(string fixture, Subject s)
        {
            var all = new[] { Build.DepartureAlone, Build.FoldAlone, Build.Both }.ToDictionary(b => b, b => new List<Drawn>());
            var sb = new StringBuilder();
            for (long w = 0; w <= Windows; w++)
                foreach (Build b in all.Keys.ToList())
                {
                    Drawn d = Ask(s, w, b);
                    all[b].Add(d);
                    sb.AppendLine(Row(fixture, w, b, d));
                }
            foreach (Build b in all.Keys)
                sb.AppendFormat(IC, "SUM {0} {1}: jumps out {2} in {3}; out {4}; in {5}; mid {6}; worst {7}; two {8}; worst<=10 {9} <=30 {10}\n",
                    fixture, b, all[b].Count(d => d.JumpOut > 0.01), all[b].Count(d => d.JumpIn > 0.01),
                    MedMax(all[b], d => d.BendOut), MedMax(all[b], d => d.BendIn), MedMax(all[b].Where(d => d.Two), d => d.Mid),
                    MedMax(all[b], d => d.Worst), all[b].Count(d => d.Two), all[b].Count(d => d.Worst <= 10.0), all[b].Count(d => d.Worst <= 30.0));
            output.WriteLine(sb.ToString());
            return all;
        }

        private static string Row(string fixture, long w, Build b, in Drawn d)
            => string.Format(IC, "{0}{1,3} {2,-14} jump {3:F4} {4:F4} bend out {5,6:F2} in {6,6:F2} mid {7,5:F2} {8} {9}",
                fixture, w, b, d.JumpOut, d.JumpIn, d.BendOut, d.BendIn, d.Mid, d.Reason, d.DepartureDecline);

        private static double Number(string line, string name)
            => double.Parse(Regex.Match(line, @"\b" + name + @"=(\S+)").Groups[1].Value, IC);

        private static string MedMax(IEnumerable<Drawn> all, Func<Drawn, double> f)
        {
            List<double> v = all.Select(f).OrderBy(x => x).ToList();
            return v.Count == 0 ? "-" : string.Format(IC, "{0:F1} / {1:F1}", v[v.Count / 2], v[v.Count - 1]);
        }
    }
}
