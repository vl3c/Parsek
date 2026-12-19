using System.Globalization;
using System.Text;
using Parsek.Reaim;

namespace Parsek.InGameTests
{
    // The live check of the orbit-arrival turn (todo REAIM-SOI-EDGE-ARRIVAL-JUMP): the real
    // ReaimTransferSynthesizer and the resolver's own live shell solve (ReaimPlaybackResolver.SolveShellLive),
    // on stock Orbit / CelestialBody, over five Kerbin->Duna loop windows.
    //
    // WHAT IT ASSERTS, per window. The shell solve turns the window (an orbit arrival on a Duna window
    // whose centre transfer was not re-pinned); the stock conic it builds ends on the turned SOI entry
    // point (the resolver's endpoint accept); and the recorded arrival, turned by psi the way the
    // assembler turns the chain (ReaimSegmentAssembler.RotateLanForParkRephase, a LAN advance) and
    // evaluated through a stock Orbit, starts within 1 km of where the conic ends. That last part is
    // the one a headless test cannot prove: it pins the sign of psi against the live frame.
    //
    // WHICH WINDOWS. The duna-direct-recorded fixture's loop windows (D0 and the recorded tof as the
    // headless OrbitArrivalTurnFixtureTests model reads them; cadence = its window step). The recorded
    // arrival is a synthetic inbound SOI entry built from each window's centre v-infinity and turned
    // 70 degrees about Duna's pole, so the solve has to turn it back (psi near +70).
    //
    // ONE SUMMARY LINE (Info, tag ReaimE2E):
    //   orbit-arrival turn Kerbin->Duna: windows=5 turned=5 worstGapKm=.. worstChainGapKm=.. | per window
    public class OrbitArrivalTurnInGameTest
    {
        internal const int Windows = 5;
        internal const double DunaD0 = 24396028.987919036;
        internal const double DunaRecordedTof = 4385155.534375985;
        internal const double DunaCadence = 19653075.766896;
        internal const double SyntheticTurnDeg = -70.0;
        internal const double ChainGapLimitMeters = 1000.0;

        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            Description = "Orbit-arrival turn on five Kerbin->Duna loop windows: the live shell solve turns each window, its stock conic ends on the turned SOI entry, and the recorded arrival turned by psi starts within 1 km of the conic's end (REAIM-SOI-EDGE-ARRIVAL-JUMP)")]
        public void Reaim_OrbitArrivalTurn_DunaWindows_CloseTheArrivalGap()
        {
            var ic = CultureInfo.InvariantCulture;
            CelestialBody kerbin = FlightGlobals.Bodies?.Find(b => b.bodyName == "Kerbin");
            CelestialBody duna = FlightGlobals.Bodies?.Find(b => b.bodyName == "Duna");
            if (kerbin == null || duna == null || kerbin.referenceBody == null
                || duna.referenceBody != kerbin.referenceBody)
            {
                InGameAssert.Skip("Kerbin / Duna not in FlightGlobals.Bodies with a common parent (non-stock pack)");
                return;
            }

            double soi = duna.sphereOfInfluence;
            int turned = 0;
            double worstGap = 0.0, worstChainGap = 0.0;
            string firstFail = null;
            var detail = new StringBuilder();
            for (int k = 0; k < Windows; k++)
            {
                double dep = DunaD0 + k * DunaCadence;
                double arr = dep + DunaRecordedTof;
                if (!ReaimTransferSynthesizer.TrySynthesizeTransfer(
                        kerbin, duna, dep, DunaRecordedTof, prograde: true,
                        out Orbit centre, out _, out _, out string failReason, out bool repinned))
                {
                    firstFail = firstFail ?? $"w{k.ToString(ic)} centre synthesis failed: {failReason}";
                    detail.Append($" {k.ToString(ic)}:centre-fail");
                    continue;
                }

                // A synthetic recorded entry: inbound on the SOI sphere along the centre v-infinity,
                // offset sideways by a fifth of the SOI, then turned away by SyntheticTurnDeg.
                Vector3d vinf = centre.getOrbitalVelocityAtUT(arr).xzy - duna.orbit.getOrbitalVelocityAtUT(arr).xzy;
                Vector3d vinfHat = vinf.normalized;
                Vector3d side = Vector3d.Cross(vinfHat, new Vector3d(0.0, 1.0, 0.0)).normalized;
                Vector3d entryPos = (-0.95 * vinfHat + 0.2 * side).normalized * (0.98 * soi);
                entryPos = OrbitArrivalTurn.RotateAboutPole(entryPos, SyntheticTurnDeg);
                Vector3d entryVel = OrbitArrivalTurn.RotateAboutPole(vinf, SyntheticTurnDeg);

                string reason = ReaimPlaybackResolver.SolveShellLive(
                    kerbin, duna, dep, DunaRecordedTof, true, entryPos, entryVel, repinned,
                    out Orbit shell, out double psi, out string shellDetail);
                if (reason != null)
                {
                    firstFail = firstFail ?? $"w{k.ToString(ic)} {reason} ({shellDetail})";
                    detail.Append($" {k.ToString(ic)}:{reason}");
                    continue;
                }
                turned++;

                Vector3d dunaAtArr = duna.orbit.getRelativePositionAtUT(arr).xzy;
                Vector3d conicEnd = shell.getRelativePositionAtUT(arr).xzy;
                double gap = ((conicEnd - dunaAtArr) - OrbitArrivalTurn.RotateAboutPole(entryPos, psi)).magnitude;

                // The recorded arrival as a stored segment, turned the way the assembler turns the chain.
                var recorded = new Orbit();
                recorded.UpdateFromStateVectors(entryPos.xzy, entryVel.xzy, duna, arr);
                OrbitSegment seg = ReaimOrbitSegmentConverter.ToSegment(recorded, duna.bodyName);
                OrbitSegment turnedSeg = ReaimSegmentAssembler.RotateLanForParkRephase(seg, psi);
                var turnedOrbit = new Orbit(
                    turnedSeg.inclination, turnedSeg.eccentricity, turnedSeg.semiMajorAxis,
                    turnedSeg.longitudeOfAscendingNode, turnedSeg.argumentOfPeriapsis,
                    turnedSeg.meanAnomalyAtEpoch, turnedSeg.epoch, duna);
                double chainGap = ((dunaAtArr + turnedOrbit.getRelativePositionAtUT(arr).xzy) - conicEnd).magnitude;

                if (gap > worstGap) worstGap = gap;
                if (double.IsNaN(chainGap) || chainGap > worstChainGap)
                    worstChainGap = double.IsNaN(chainGap) ? double.PositiveInfinity : chainGap;
                detail.Append($" {k.ToString(ic)}:psi={psi.ToString("F2", ic)},gap={gap.ToString("F0", ic)}m,chain={chainGap.ToString("F0", ic)}m");
            }

            ParsekLog.Info("ReaimE2E",
                $"orbit-arrival turn {kerbin.bodyName}->{duna.bodyName}: windows={Windows.ToString(ic)} " +
                $"turned={turned.ToString(ic)} worstGapKm={(worstGap / 1000.0).ToString("F3", ic)} " +
                $"worstChainGapKm={(worstChainGap / 1000.0).ToString("F3", ic)} |" + detail);

            InGameAssert.AreEqual(Windows, turned,
                $"every Duna window must turn its orbit arrival; first decline: {firstFail ?? "<none>"}");
            InGameAssert.IsTrue(OrbitArrivalTurn.EndpointWithinTolerance(worstGap, soi),
                $"the shell conic must end on the turned SOI entry (worst gap {worstGap.ToString("F0", ic)} m, soi {soi.ToString("F0", ic)} m)");
            InGameAssert.IsTrue(worstChainGap <= ChainGapLimitMeters,
                $"the turned recorded arrival must start where the shell conic ends (worst {worstChainGap.ToString("F0", ic)} m); " +
                "a gap near twice the SOI radius times sin(psi/2) means the turn's sign is wrong in the live frame");
        }
    }
}
