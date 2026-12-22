using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Parsek.Reaim;
using UnityEngine;

namespace Parsek.InGameTests
{
    // The live check of the landing turn (todo REAIM-LANDING-ARRIVAL-TURN, W1 landings PR E1): the
    // real resolver build (BuildWindowSegments, no test builder) of a synthetic looped Kerbin->Duna
    // direct landing stamped landing-turn eligible, on stock Orbit / CelestialBody, over five loop
    // windows, read against Duna's live rotation.
    //
    // THE MEMBER. A Kerbin parking stub, a Sun leg over the recorded transfer (window 0's centre
    // synthesis at OrbitArrivalTurnInGameTest's duna-direct-recorded D0 and tof), the recorded Duna
    // arrival (an inbound SOI entry built from window 0's centre v-infinity and turned 70 degrees
    // away about Duna's pole, so the shell solve turns it back) and a low Duna deorbit arc that ends
    // at the descent start. The eligibility itself is the headless LandingTurnTests' business; the
    // plan is stamped LandingTurnEligible here.
    //
    // WHAT IT ASSERTS, per turned window. (1) The live build turned the deorbit arc by the window's
    // own psi (a LAN advance; the sign the clock reads). (2) Live, at the current instant, the
    // turned arc's end lies psi further east in Duna's body-fixed frame than the recorded arc's end
    // (stock Orbit and CelestialBody.GetLongitude), and the product's frame relation
    // (TrajectoryMath.BoundaryFrame, the one LandingTurnTests places the descent with) reads the
    // same latitude and longitude. (3) Over a few game seconds a fixed inertial point's body-fixed
    // longitude falls at 360 / rotationPeriod (Duna's live spin sense). (4) With that live spin, the
    // descent's first sample (the recorded arc's end, body-fixed at the recorded UT) placed at the
    // held clock's descent start (the clock's extra wait GhostPlaybackLogic.ApplyArrivalTurnToHold,
    // base hold 0) lies within 10 m of the turned arc's end: the hand-off the turn exists for, live.
    // A flipped sign on either side misses by 2 r sin(psi).
    //
    // ONE SUMMARY LINE (Info, tag ReaimE2E):
    //   landing turn Kerbin->Duna: windows=5 turned=.. worstHandoffM=.. worstFrameDeg=.. spinRatio=.. | per window
    public class LandingTurnInGameTest
    {
        internal const int Windows = 5;
        internal const double SyntheticTurnDeg = -70.0;
        internal const double ApproachSeconds = 20000.0;
        internal const double DeorbitSeconds = 300.0;
        internal const double HandoffLimitMeters = 10.0;
        internal const double FrameLimitDeg = 0.01;
        internal const double SpinWaitGameSeconds = 5.0;
        internal const float SpinWaitRealSecondsCap = 30.0f;

        private static Vector3d World(CelestialBody body, OrbitSegment seg, double ut)
        {
            var orbit = new Orbit(seg.inclination, seg.eccentricity, seg.semiMajorAxis,
                seg.longitudeOfAscendingNode, seg.argumentOfPeriapsis, seg.meanAnomalyAtEpoch, seg.epoch, body);
            return body.position + orbit.getRelativePositionAtUT(ut).xzy;
        }

        private static double WrapHalf(double deg)
        {
            double r = deg % 360.0;
            if (r > 180.0) r -= 360.0;
            else if (r <= -180.0) r += 360.0;
            return r;
        }

        private static OrbitSegment? ArcCovering(List<OrbitSegment> segs, string body, double ut)
        {
            OrbitSegment? arc = null;
            if (segs == null) return null;
            foreach (OrbitSegment s in segs)
                if (s.bodyName == body && s.startUT < ut && s.endUT >= ut - 1e-6
                    && (!arc.HasValue || s.startUT > arc.Value.startUT))
                    arc = s;
            return arc;
        }

        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            Description = "Landing turn on five Kerbin->Duna loop windows through the live resolver build: the deorbit arc turns by the window's psi, psi east in Duna's live body-fixed frame, Duna spins the way the clock's wait assumes, and the descent sample placed at the held clock meets the turned arc within 10 m (REAIM-LANDING-ARRIVAL-TURN)")]
        public IEnumerator Reaim_LandingTurn_DunaWindows_DescentMeetsTheTurnedArc()
        {
            var ic = CultureInfo.InvariantCulture;
            CelestialBody kerbin = FlightGlobals.Bodies?.Find(b => b.bodyName == "Kerbin");
            CelestialBody duna = FlightGlobals.Bodies?.Find(b => b.bodyName == "Duna");
            if (kerbin == null || duna == null || kerbin.referenceBody == null
                || duna.referenceBody != kerbin.referenceBody || !duna.rotates || !(duna.rotationPeriod > 0.0))
            {
                InGameAssert.Skip("Kerbin / Duna not in FlightGlobals.Bodies with a common parent and a rotating Duna (non-stock pack)");
                yield break;
            }
            string parent = kerbin.referenceBody.bodyName;
            double dep0 = OrbitArrivalTurnInGameTest.DunaD0;
            double tof = OrbitArrivalTurnInGameTest.DunaRecordedTof;
            double arr0 = dep0 + tof;
            double soi = duna.sphereOfInfluence;
            double T = duna.rotationPeriod;

            InGameAssert.IsTrue(ReaimTransferSynthesizer.TrySynthesizeTransfer(
                    kerbin, duna, dep0, tof, prograde: true,
                    out Orbit centre, out _, out _, out string failReason, out _),
                "window 0's centre synthesis must succeed on stock: " + (failReason ?? "<none>"));

            // The recorded arrival: inbound on the SOI sphere along the centre v-infinity, offset
            // sideways by a fifth of the SOI, turned away by SyntheticTurnDeg.
            Vector3d vinf = centre.getOrbitalVelocityAtUT(arr0).xzy - duna.orbit.getOrbitalVelocityAtUT(arr0).xzy;
            Vector3d vinfHat = vinf.normalized;
            Vector3d side = Vector3d.Cross(vinfHat, new Vector3d(0.0, 1.0, 0.0)).normalized;
            Vector3d entryPos = OrbitArrivalTurn.RotateAboutPole(
                (-0.95 * vinfHat + 0.2 * side).normalized * (0.98 * soi), SyntheticTurnDeg);
            Vector3d entryVel = OrbitArrivalTurn.RotateAboutPole(vinf, SyntheticTurnDeg);
            var approachOrbit = new Orbit();
            approachOrbit.UpdateFromStateVectors(entryPos.xzy, entryVel.xzy, duna, arr0);

            OrbitSegment parking = new OrbitSegment
            {
                bodyName = kerbin.bodyName, startUT = dep0 - 600.0, endUT = dep0,
                semiMajorAxis = kerbin.Radius + 100000.0, eccentricity = 0.001, epoch = dep0 - 600.0,
            };
            OrbitSegment helio = ReaimOrbitSegmentConverter.ToSegment(centre, parent);
            helio.startUT = dep0;
            helio.endUT = arr0;
            OrbitSegment approach = ReaimOrbitSegmentConverter.ToSegment(approachOrbit, duna.bodyName);
            approach.startUT = arr0;
            approach.endUT = arr0 + ApproachSeconds;
            double deorbitStart = approach.endUT;
            double descentUT = deorbitStart + DeorbitSeconds;
            OrbitSegment deorbit = new OrbitSegment
            {
                bodyName = duna.bodyName, inclination = 6.0, eccentricity = 0.2,
                semiMajorAxis = duna.Radius * 1.3, longitudeOfAscendingNode = 40.0,
                argumentOfPeriapsis = 10.0, meanAnomalyAtEpoch = 0.3, epoch = deorbitStart,
                startUT = deorbitStart, endUT = descentUT,
            };
            var members = new List<OrbitSegment> { parking, helio, approach, deorbit };
            double spanStart = parking.startUT;
            double spanEnd = descentUT + 600.0;
            var plan = new ReaimMissionPlan
            {
                Supported = true,
                LaunchBody = kerbin.bodyName,
                TargetBody = duna.bodyName,
                CommonAncestor = parent,
                ParkingOrbit = parking,
                HeliocentricLeg = helio,
                ArrivalLeg = approach,
                RecordedDepartureUT = dep0,
                RecordedArrivalUT = arr0,
                RecordedTransferTofSeconds = tof,
                LandingTurnEligible = true,
            };
            ReaimWindowPlanner.ReaimWindowSchedule sched = ReaimWindowPlanner.Plan(
                kerbin.orbit.period, duna.orbit.period, dep0, tof, spanStart, spanEnd, referenceUT: dep0 - 1.0);
            InGameAssert.IsTrue(sched.Valid, "window schedule must be valid: " + (sched.Reason ?? ""));
            InGameAssert.IsTrue(ReaimPlaybackResolver.ShouldSolveLandingTurn(plan), "the plan must solve the landing turn");

            const string memberId = "landing-turn-ig";
            var resolver = new ReaimPlaybackResolver();
            ReaimMemberKey key = ReaimMemberKey.Compute(memberId, members, plan, sched);
            InGameAssert.IsTrue(key.Eligible, "the synthetic member must be re-aim eligible");
            var source = new GhostPlaybackLogic.ArrivalTurnSource(memberId, members, key,
                w => resolver.TryGetWindowDecision(key, members, plan, sched, w,
                        out ReaimPlaybackResolver.WindowDecision dd) && dd.Reaimed
                    ? dd.OrbitArrivalTurnDeg : 0.0);

            // (1) The live build, window by window.
            var psiByWindow = new double[Windows];
            var arcByWindow = new OrbitSegment?[Windows];
            int turned = 0;
            double worstLanErr = 0.0;
            string firstFail = null;
            double span = spanEnd - spanStart;
            for (int k = 0; k < Windows; k++)
            {
                double liveUT = sched.PhaseAnchorUT + k * sched.CadenceSeconds + 0.5 * span;
                bool ok = resolver.TryResolveWindowSegments(
                    key, members, plan, sched, sched.PhaseAnchorUT, spanStart, spanEnd, sched.CadenceSeconds,
                    liveUT, out List<OrbitSegment> drawn, out long window);
                if (!ok || window != k
                    || !resolver.TryGetWindowDecision(key, members, plan, sched, k, out ReaimPlaybackResolver.WindowDecision d)
                    || !d.Reaimed || d.OrbitArrivalTurnDeg == 0.0)
                {
                    firstFail = firstFail ?? $"w{k.ToString(ic)} not turned (resolved={ok} window={window.ToString(ic)})";
                    continue;
                }
                OrbitSegment? arc = ArcCovering(drawn, duna.bodyName, descentUT);
                InGameAssert.IsTrue(arc.HasValue, $"w{k.ToString(ic)}: the drawn window has a Duna arc at the descent start");
                double psi = d.OrbitArrivalTurnDeg;
                double lanErr = Math.Abs(WrapHalf(arc.Value.longitudeOfAscendingNode - deorbit.longitudeOfAscendingNode - psi));
                if (lanErr > worstLanErr) worstLanErr = lanErr;
                InGameAssert.IsTrue(lanErr < 1e-6,
                    $"w{k.ToString(ic)}: the live build must turn the deorbit arc by +psi (LAN advance {WrapHalf(arc.Value.longitudeOfAscendingNode - deorbit.longitudeOfAscendingNode).ToString("R", ic)} vs psi {psi.ToString("R", ic)})");
                InGameAssert.IsTrue(Math.Abs(source.TurnDegrees(k) - psi) < 1e-12,
                    $"w{k.ToString(ic)}: the clock's source must read the drawn window's psi");
                psiByWindow[k] = psi;
                arcByWindow[k] = arc;
                turned++;
            }
            InGameAssert.IsTrue(turned > 0, "at least one Duna window must turn its landing; first: " + (firstFail ?? "<none>"));

            // (3) Duna's live spin sense: a fixed inertial point (the recorded arc's end) read in the
            // body-fixed frame now and a few game seconds later.
            double t1 = Planetarium.GetUniversalTime();
            double lon1 = duna.GetLongitude(World(duna, deorbit, descentUT));
            float realStart = Time.realtimeSinceStartup;
            while (Planetarium.GetUniversalTime() < t1 + SpinWaitGameSeconds
                   && Time.realtimeSinceStartup - realStart < SpinWaitRealSecondsCap)
                yield return null;
            double t2 = Planetarium.GetUniversalTime();
            if (t2 - t1 < 1.0)
            {
                InGameAssert.Skip($"the game clock did not advance ({(t2 - t1).ToString("R", ic)} s in {SpinWaitRealSecondsCap.ToString(ic)} real s): cannot read Duna's spin sense");
                yield break;
            }
            Vector3d wRec = World(duna, deorbit, descentUT);
            double lon2 = duna.GetLongitude(wRec);
            double rateLive = WrapHalf(lon2 - lon1) / (t2 - t1);
            double rateModel = -360.0 / T;
            double spinRatio = rateLive / rateModel;
            InGameAssert.IsTrue(Math.Abs(spinRatio - 1.0) < 0.05,
                $"a fixed inertial point's Duna longitude must fall at 360/T: live {rateLive.ToString("R", ic)} deg/s vs {rateModel.ToString("R", ic)} (ratio {spinRatio.ToString("F4", ic)})");
            double spinSign = Math.Sign(rateLive) < 0 ? -1.0 : 1.0;

            // (2) and (4) in one frame (now = t2).
            double latRec = duna.GetLatitude(wRec), lonRec = lon2, altRec = duna.GetAltitude(wRec);
            var rot = new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = duna.bodyName, Radius = duna.Radius, GravParameter = duna.gravParameter,
                RotationPeriod = T, InitialRotationDeg = duna.initialRotation, Rotates = duna.rotates,
            };
            double worstFrame = 0.0, worstHandoff = 0.0;
            var detail = new StringBuilder();
            for (int k = 0; k < Windows; k++)
            {
                if (!arcByWindow[k].HasValue) { detail.Append($" {k.ToString(ic)}:declined"); continue; }
                OrbitSegment arc = arcByWindow[k].Value;
                double psi = psiByWindow[k];
                Vector3d wTurn = World(duna, arc, descentUT);
                double lonTurn = duna.GetLongitude(wTurn), latTurn = duna.GetLatitude(wTurn);
                double eastErr = Math.Abs(WrapHalf(lonTurn - lonRec - psi));
                InGameAssert.IsTrue(eastErr < FrameLimitDeg && Math.Abs(latTurn - latRec) < FrameLimitDeg,
                    $"w{k.ToString(ic)}: the turned arc's end must lie psi east of the recorded one in Duna's live frame (off by {eastErr.ToString("R", ic)} deg, lat {(latTurn - latRec).ToString("R", ic)} deg)");

                // The product's frame relation against the live body.
                foreach (OrbitSegment seg in new[] { deorbit, arc })
                {
                    InGameAssert.IsTrue(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                        seg, duna.gravParameter, out BallisticExtrapolator.TwoBodyOrbit two), "stored-frame conic");
                    InGameAssert.IsTrue(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                        two.GetPositionAtUT(descentUT), rot, t2, out double pLat, out double pLon, out _), "frame relation");
                    Vector3d w = World(duna, seg, descentUT);
                    double frameErr = Math.Max(Math.Abs(WrapHalf(pLon - duna.GetLongitude(w))),
                        Math.Abs(pLat - duna.GetLatitude(w)));
                    if (frameErr > worstFrame) worstFrame = frameErr;
                }

                // The descent's first sample: the recorded arc's end, body-fixed at descentUT; the
                // held clock starts the descent W' = ApplyArrivalTurnToHold(0, ...) later.
                double wait = GhostPlaybackLogic.ApplyArrivalTurnToHold(0.0, source, k, T);
                double lonAtHeld = lonRec - spinSign * 360.0 * wait / T;
                Vector3d sample = duna.GetWorldSurfacePosition(latRec, lonAtHeld, altRec);
                double handoff = (sample - wTurn).magnitude;
                if (handoff > worstHandoff) worstHandoff = handoff;
                detail.Append($" {k.ToString(ic)}:psi={psi.ToString("F2", ic)},wait={wait.ToString("F0", ic)}s,handoff={handoff.ToString("F2", ic)}m");
            }

            ParsekLog.Info("ReaimE2E",
                $"landing turn {kerbin.bodyName}->{duna.bodyName}: windows={Windows.ToString(ic)} turned={turned.ToString(ic)} " +
                $"worstHandoffM={worstHandoff.ToString("F3", ic)} worstFrameDeg={worstFrame.ToString("F6", ic)} " +
                $"spinRatio={spinRatio.ToString("F4", ic)} |" + detail);

            InGameAssert.IsTrue(worstFrame < FrameLimitDeg,
                $"the product's frame relation must read Duna's live frame (worst {worstFrame.ToString("R", ic)} deg)");
            InGameAssert.IsTrue(worstHandoff < HandoffLimitMeters,
                $"the descent sample at the held clock must meet the turned arc (worst {worstHandoff.ToString("F1", ic)} m); " +
                "a miss near 2 r sin(psi) means the turn and the wait disagree in sign in the live frame");
        }
    }
}
