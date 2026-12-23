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
    // THE FOLDED TRANSFER (docs/dev/plans/plan-reaim-transfer-plane.md). The same cell then solves the
    // recorded Moho flight's first window with a mid-course corner allowed and reads the two arcs back
    // as stored segments through stock Orbit: they meet at the fold and the second ends on the turned
    // SOI entry. The first arc lies in Kerbin's own plane, inclination 0, where stock's node is not
    // defined, and that round trip is what the live check adds.
    //
    // TWO SUMMARY LINES (Info, tag ReaimE2E):
    //   orbit-arrival turn Kerbin->Duna: windows=5 turned=5 worstGapKm=.. worstChainGapKm=.. | per window
    //   folded transfer Kerbin->Moho: legs=2 foldGapKm=.. endGapKm=.. mid=.. firstInc=.. |
    public class OrbitArrivalTurnInGameTest
    {
        internal const int Windows = 5;
        internal const double DunaD0 = 24396028.987919036;
        internal const double DunaRecordedTof = 4385155.534375985;
        internal const double DunaCadence = 19653075.766896;
        internal const double SyntheticTurnDeg = -70.0;
        internal const double ChainGapLimitMeters = 1000.0;
        internal const double MohoD0 = 3361722.05233201;
        internal const double MohoRecordedTof = 2446149.5876669968;

        internal struct FoldReading
        {
            internal string Reason;
            internal double FoldGapMeters, EndGapMeters, MidDeg, FirstIncDeg;
        }

        // The second summary line; lane M2 pins it.
        internal static string FormatFoldLine(string from, string to, FoldReading r)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return $"folded transfer {from}->{to}: legs={(r.Reason == null ? "2" : "1")} " +
                $"foldGapKm={(r.FoldGapMeters / 1000.0).ToString("F3", ic)} " +
                $"endGapKm={(r.EndGapMeters / 1000.0).ToString("F3", ic)} mid={r.MidDeg.ToString("F2", ic)} " +
                $"firstInc={r.FirstIncDeg.ToString("F6", ic)} | {r.Reason ?? "<none>"}";
        }

        // A synthetic recorded entry: inbound on the SOI sphere along the centre v-infinity, offset
        // sideways by a fifth of the SOI, then turned away by SyntheticTurnDeg. Level drops the
        // approach into the target's equator plane, the way a flight that corrected its plane arrives.
        private static Vector3d SyntheticEntry(Orbit centre, CelestialBody target, double arr, bool level,
            out Vector3d entryVel)
        {
            Vector3d vinf = centre.getOrbitalVelocityAtUT(arr).xzy - target.orbit.getOrbitalVelocityAtUT(arr).xzy;
            if (level)
                vinf = new Vector3d(vinf.x, 0.0, vinf.z).normalized * vinf.magnitude;
            Vector3d vinfHat = vinf.normalized;
            Vector3d side = Vector3d.Cross(vinfHat, new Vector3d(0.0, 1.0, 0.0)).normalized;
            Vector3d entryPos = (-0.95 * vinfHat + 0.2 * side).normalized * (0.98 * target.sphereOfInfluence);
            entryVel = OrbitArrivalTurn.RotateAboutPole(vinf, SyntheticTurnDeg);
            return OrbitArrivalTurn.RotateAboutPole(entryPos, SyntheticTurnDeg);
        }

        // The folded transfer of the recorded Moho flight's first window, read back from its stored arcs.
        internal static FoldReading ReadFoldedMohoTransfer(CelestialBody kerbin, CelestialBody moho)
        {
            var reading = new FoldReading { FoldGapMeters = double.NaN, EndGapMeters = double.NaN };
            if (!ReaimTransferSynthesizer.TrySynthesizeTransfer(
                    kerbin, moho, MohoD0, MohoRecordedTof, prograde: true,
                    out Orbit centre, out _, out _, out string failReason, out bool repinned))
            {
                reading.Reason = "centre synthesis failed: " + failReason;
                return reading;
            }
            double arr = MohoD0 + MohoRecordedTof;
            Vector3d entryPos = SyntheticEntry(centre, moho, arr, true, out Vector3d entryVel);
            string reason = ReaimPlaybackResolver.SolveShellLive(
                kerbin, moho, MohoD0, MohoRecordedTof, true, entryPos, entryVel, Vector3d.zero, repinned,
                TransferFoldPolicy.WhereSmaller, out ReaimPlaybackResolver.LiveShell live);
            if (reason != null || !live.Shell.Folded)
            {
                reading.Reason = (reason ?? "one arc") + " (" + live.Shell.PlaneReason + ")";
                return reading;
            }
            CelestialBody parent = kerbin.referenceBody;
            Orbit first = StoredAndRead(live.First, parent), second = StoredAndRead(live.Second, parent);
            double fold = live.Shell.FoldUT;
            reading.FoldGapMeters = (first.getRelativePositionAtUT(fold) - second.getRelativePositionAtUT(fold)).magnitude;
            reading.EndGapMeters = (second.getRelativePositionAtUT(arr).xzy - moho.orbit.getRelativePositionAtUT(arr).xzy
                - OrbitArrivalTurn.RotateAboutPole(entryPos, live.Shell.PsiDeg)).magnitude;
            reading.MidDeg = Vector3d.Angle(first.getOrbitalVelocityAtUT(fold), second.getOrbitalVelocityAtUT(fold));
            reading.FirstIncDeg = first.inclination;
            return reading;
        }

        private static Orbit StoredAndRead(Orbit orbit, CelestialBody parent)
        {
            OrbitSegment s = ReaimOrbitSegmentConverter.ToSegment(orbit, parent.bodyName);
            return new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, parent);
        }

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

                Vector3d entryPos = SyntheticEntry(centre, duna, arr, false, out Vector3d entryVel);

                string reason = ReaimPlaybackResolver.SolveShellLive(
                    kerbin, duna, dep, DunaRecordedTof, true, entryPos, entryVel, Vector3d.zero, repinned,
                    TransferFoldPolicy.Never, out ReaimPlaybackResolver.LiveShell live);
                Orbit shell = live.First;
                double psi = live.Shell.PsiDeg;
                string shellDetail = live.Detail;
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

            CelestialBody moho = FlightGlobals.Bodies.Find(b => b.bodyName == "Moho");
            if (moho == null || moho.referenceBody != kerbin.referenceBody)
            {
                InGameAssert.Skip("Moho not in FlightGlobals.Bodies beside Kerbin (non-stock pack)");
                return;
            }
            FoldReading folded = ReadFoldedMohoTransfer(kerbin, moho);
            ParsekLog.Info("ReaimE2E", FormatFoldLine(kerbin.bodyName, moho.bodyName, folded));
            InGameAssert.IsTrue(folded.Reason == null,
                "the recorded Moho flight's first window must solve as two arcs: " + (folded.Reason ?? "<none>"));
            InGameAssert.IsTrue(folded.FoldGapMeters <= ChainGapLimitMeters && folded.EndGapMeters <= ChainGapLimitMeters,
                $"the two stored arcs must meet at the fold ({folded.FoldGapMeters.ToString("F0", ic)} m) and end on the turned SOI entry ({folded.EndGapMeters.ToString("F0", ic)} m)");
            InGameAssert.IsTrue(folded.FirstIncDeg < 0.001,
                $"the first arc must stay in Kerbin's own plane (inclination {folded.FirstIncDeg.ToString("R", ic)} deg)");
        }
    }
}
