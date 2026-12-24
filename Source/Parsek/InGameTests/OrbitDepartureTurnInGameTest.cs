using System;
using System.Collections;
using System.Globalization;
using System.Text;
using Parsek.Reaim;
using UnityEngine;

namespace Parsek.InGameTests
{
    // The live check of the departure turn (todo REAIM-SOI-EDGE-DEPARTURE-JUMP): the resolver's own live
    // solve (ReaimPlaybackResolver.SolveDepartureTurn) on stock Orbit / CelestialBody, over the first five
    // loop windows of the duna-direct-recorded fixture (D0, recorded tof and cadence as in
    // OrbitArrivalTurnInGameTest).
    //
    // WHAT IT ASSERTS, per window. (1) The solve turns the window. (2) The recorded escape, turned by
    // psiD the way the assembler turns it (a LAN advance) and read through a stock Orbit, crosses the SOI
    // within 1 km of where the Sun leg starts. (3) The turned escape lies psiD east of the recorded one
    // in Kerbin's live body-fixed frame. (4) Kerbin spins the way the launch clock assumes: a point the
    // ship left on the recorded escape, body-fixed, carried by the live spin over the clock's launch
    // advance (OrbitDepartureTurn.TurnedLaunchAdvanceSeconds, no pad offset), lies on the turned escape
    // within 100 m. (3) and (4) are what no headless test can prove: a wrong sign launches the ship from
    // its pad onto an orbit that is not there.
    //
    // THE RECORDED ESCAPE is synthetic: each window's centre v-infinity, turned SyntheticTurnDeg about
    // Kerbin's pole, so the solve has to turn it back (psiD near -SyntheticTurnDeg).
    //
    // ONE SUMMARY LINE (Info, tag ReaimE2E):
    //   departure turn Kerbin->Duna: windows=5 turned=5 worstGapM=.. worstFrameDeg=.. worstLaunchM=.. spinRatio=.. | per window
    public class OrbitDepartureTurnInGameTest
    {
        internal const double SyntheticTurnDeg = 70.0;
        internal const double GapLimitMeters = 1000.0;
        internal const double LaunchLimitMeters = 100.0;
        internal const double FrameLimitDeg = 1e-3;
        internal const double SpinWaitGameSeconds = 5.0;
        internal const float SpinWaitRealSecondsCap = 30.0f;

        private static double WrapHalf(double deg) => OrbitArrivalTurn.Wrap180(deg);

        private static Orbit ToOrbit(OrbitSegment s, CelestialBody body) => new Orbit(
            s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
            s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body);

        // The body-relative point of an orbit at one instant, as a world position in the CURRENT frame.
        private static Vector3d World(CelestialBody body, Orbit orbit, double ut)
            => body.position + orbit.getRelativePositionAtUT(ut).xzy;

        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            Description = "Departure turn on five Kerbin->Duna loop windows: the live solve turns each window, the recorded escape turned by psiD crosses Kerbin's SOI within 1 km of the Sun leg's start and lies psiD east in Kerbin's live frame, and Kerbin's live spin over the launch advance carries the launch onto it within 100 m (REAIM-SOI-EDGE-DEPARTURE-JUMP)")]
        public IEnumerator Reaim_DepartureTurn_DunaWindows_LeaveWithoutAJump()
        {
            var ic = CultureInfo.InvariantCulture;
            CelestialBody kerbin = FlightGlobals.Bodies?.Find(b => b.bodyName == "Kerbin");
            CelestialBody duna = FlightGlobals.Bodies?.Find(b => b.bodyName == "Duna");
            if (kerbin == null || duna == null || kerbin.referenceBody == null
                || duna.referenceBody != kerbin.referenceBody || !(Math.Abs(kerbin.rotationPeriod) > 0.0))
            {
                InGameAssert.Skip("Kerbin / Duna not in FlightGlobals.Bodies with a common parent (non-stock pack)");
                yield break;
            }

            // Kerbin's live spin sense: the body-fixed longitude of a fixed inertial point falls at 360 / T.
            double day = kerbin.rotationPeriod;
            var probe = new Orbit(0.0, 0.0, kerbin.Radius * 2.0, 0.0, 0.0, 0.0, 0.0, kerbin);
            double t1 = Planetarium.GetUniversalTime();
            double lon1 = kerbin.GetLongitude(World(kerbin, probe, 0.0));
            float realStart = Time.realtimeSinceStartup;
            while (Planetarium.GetUniversalTime() < t1 + SpinWaitGameSeconds
                   && Time.realtimeSinceStartup - realStart < SpinWaitRealSecondsCap)
                yield return null;
            double t2 = Planetarium.GetUniversalTime();
            if (!(t2 - t1 > 1.0))
            {
                InGameAssert.Skip($"the game clock did not advance ({(t2 - t1).ToString("R", ic)} s in {SpinWaitRealSecondsCap.ToString(ic)} real s): cannot read Kerbin's spin sense");
                yield break;
            }
            double rateLive = WrapHalf(kerbin.GetLongitude(World(kerbin, probe, 0.0)) - lon1) / (t2 - t1);
            double spinRatio = rateLive / (-360.0 / day);
            double spinSign = rateLive < 0.0 ? 1.0 : -1.0;

            Measured m = MeasureWindows(kerbin, duna, spinSign);

            ParsekLog.Info("ReaimE2E",
                $"departure turn {kerbin.bodyName}->{duna.bodyName}: windows={OrbitArrivalTurnInGameTest.Windows.ToString(ic)} " +
                $"turned={m.Turned.ToString(ic)} worstGapM={m.WorstGapMeters.ToString("F1", ic)} " +
                $"worstFrameDeg={m.WorstFrameDeg.ToString("F6", ic)} worstLaunchM={m.WorstLaunchMeters.ToString("F2", ic)} " +
                $"spinRatio={spinRatio.ToString("F4", ic)} |" + m.Detail);

            InGameAssert.IsTrue(Math.Abs(spinRatio - 1.0) < 0.05,
                $"a fixed inertial point's Kerbin longitude must fall at 360/T (ratio {spinRatio.ToString("F4", ic)})");
            InGameAssert.AreEqual(OrbitArrivalTurnInGameTest.Windows, m.Turned,
                $"every Duna window must turn its departure; first decline: {m.FirstFail ?? "<none>"}");
            InGameAssert.IsTrue(m.WorstGapMeters <= GapLimitMeters,
                $"the turned escape must cross the SOI where the Sun leg starts (worst {m.WorstGapMeters.ToString("F0", ic)} m)");
            InGameAssert.IsTrue(m.WorstFrameDeg <= FrameLimitDeg,
                $"a turn of psiD must lie psiD east in Kerbin's live frame (worst {m.WorstFrameDeg.ToString("R", ic)} deg)");
            InGameAssert.IsTrue(m.WorstLaunchMeters <= LaunchLimitMeters,
                $"Kerbin's spin over the launch advance must carry the launch onto the turned escape (worst {m.WorstLaunchMeters.ToString("F1", ic)} m)");
        }

        internal struct Measured
        {
            public int Turned;
            public double WorstGapMeters, WorstFrameDeg, WorstLaunchMeters;
            public string FirstFail, Detail;
        }

        // The five windows measured on the given bodies. spinSign is +1 when the launch body turns
        // towards growing longitude (stock Kerbin), read live by the cell.
        internal static Measured MeasureWindows(CelestialBody kerbin, CelestialBody duna, double spinSign)
        {
                        var ic = CultureInfo.InvariantCulture;
            var m = new Measured();
            var detail = new StringBuilder();
            double day = kerbin.rotationPeriod;
            for (int k = 0; k < OrbitArrivalTurnInGameTest.Windows; k++)
            {
                double dep = OrbitArrivalTurnInGameTest.DunaD0 + k * OrbitArrivalTurnInGameTest.DunaCadence;
                double tof = OrbitArrivalTurnInGameTest.DunaRecordedTof;
                if (!ReaimTransferSynthesizer.TrySynthesizeTransfer(
                        kerbin, duna, dep, tof, prograde: true,
                        out Orbit centre, out _, out _, out string failReason, out bool repinned))
                {
                    m.FirstFail = m.FirstFail ?? $"w{k.ToString(ic)} centre synthesis failed: {failReason}";
                    detail.Append($" {k.ToString(ic)}:centre-fail");
                    continue;
                }

                // Outbound on the SOI sphere along the centre v-infinity, offset sideways, then turned away.
                Vector3d vinf = centre.getOrbitalVelocityAtUT(dep).xzy - kerbin.orbit.getOrbitalVelocityAtUT(dep).xzy;
                Vector3d side = Vector3d.Cross(vinf.normalized, new Vector3d(0.0, 1.0, 0.0)).normalized;
                Vector3d exitPos = (0.95 * vinf.normalized + 0.2 * side).normalized * (0.98 * kerbin.sphereOfInfluence);
                exitPos = OrbitArrivalTurn.RotateAboutPole(exitPos, SyntheticTurnDeg);
                Vector3d exitVel = OrbitArrivalTurn.RotateAboutPole(vinf, SyntheticTurnDeg);

                string reason = ReaimPlaybackResolver.SolveDepartureTurn(
                    kerbin, duna, dep, tof, true, exitPos, exitVel, false, false, Vector3d.zero, Vector3d.zero, repinned,
                    false, TransferFoldPolicy.Never,
                    out ReaimPlaybackResolver.DepartureTurnSolution solution, out string solveDetail);
                if (reason != null)
                {
                    m.FirstFail = m.FirstFail ?? $"w{k.ToString(ic)} {reason} ({solveDetail})";
                    detail.Append($" {k.ToString(ic)}:{reason}");
                    continue;
                }
                m.Turned++;
                double psi = solution.DepartPsiDeg;

                // The recorded escape as a stored segment, turned the way the assembler turns it.
                var recorded = new Orbit();
                recorded.UpdateFromStateVectors(exitPos.xzy, exitVel.xzy, kerbin, dep);
                OrbitSegment seg = ReaimOrbitSegmentConverter.ToSegment(recorded, kerbin.bodyName);
                Orbit flown = ToOrbit(seg, kerbin);
                Orbit drawn = ToOrbit(ReaimSegmentAssembler.RotateLanForParkRephase(seg, psi), kerbin);
                double gap = (kerbin.orbit.getRelativePositionAtUT(dep) + drawn.getRelativePositionAtUT(dep)
                    - solution.Transfer.getRelativePositionAtUT(dep)).magnitude;

                Vector3d wFlown = World(kerbin, flown, dep), wDrawn = World(kerbin, drawn, dep);
                double lonFlown = kerbin.GetLongitude(wFlown);
                double frame = Math.Abs(WrapHalf(kerbin.GetLongitude(wDrawn) - lonFlown - psi));

                // The body-fixed point carried by the live spin: the copy launches `advance` early, so
                // Kerbin stands that much less far round than at the nominal launch.
                double advance = OrbitDepartureTurn.TurnedLaunchAdvanceSeconds(0.0, psi, day);
                Vector3d carried = kerbin.GetWorldSurfacePosition(kerbin.GetLatitude(wFlown),
                    lonFlown - spinSign * 360.0 * advance / Math.Abs(day), kerbin.GetAltitude(wFlown));
                double launch = (carried - wDrawn).magnitude;

                m.WorstGapMeters = Worse(m.WorstGapMeters, gap);
                m.WorstFrameDeg = Worse(m.WorstFrameDeg, frame);
                m.WorstLaunchMeters = Worse(m.WorstLaunchMeters, launch);
                detail.Append($" {k.ToString(ic)}:psiD={psi.ToString("F2", ic)},advance={advance.ToString("F0", ic)}s," +
                    $"left={solution.ResidualDeg.ToString("F1", ic)},gap={gap.ToString("F0", ic)}m,launch={launch.ToString("F2", ic)}m");
            }
            m.Detail = detail.ToString();
            return m;
        }

        private static double Worse(double worst, double value)
            => double.IsNaN(value) ? double.PositiveInfinity : Math.Max(worst, value);
    }
}
