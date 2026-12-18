using System.Globalization;
using System.Text;
using Parsek.Reaim;

namespace Parsek.InGameTests
{
    // The in-game twin of ReaimEccentricWindowMeasurementTests (docs/dev/plans/
    // plan-reaim-fixed-vinf-transfer-search.md, steps 1 to 3): the real ReaimTransferSynthesizer, on stock
    // Orbit / CelestialBody, over twenty of the loop's own transfer windows for each committed eccentric
    // target recording (Kerbin->Moho, Kerbin->Eeloo).
    //
    // WHAT IT ASSERTS. In every window the search takes candidate 0 (the RECORDED time of flight), and the
    // accepted conic is inside the target's sphere of influence at the recorded arrival, which is where the
    // direct-departure path ends the drawn heliocentric leg (the loop clock replays the recorded arrival;
    // ReaimPlaybackResolver.BuildWindowSegments). Before the two repairs the headless model measured 2 of 20
    // Moho and 8 of 20 Eeloo windows leaving candidate 0: a Lambert solve that did not converge on the
    // 242-degree Eeloo arc (step 1, UvLambert's bracketed fallback) and a tilt re-pin whose conic then
    // missed the target (step 2, EncounterMissDisposition.RetainUncorrected). The model predicts 20 of 20
    // for both targets after them; this cell is that prediction's arbiter in the game.
    //
    // WHICH WINDOWS. The loop's, from the flown lanes rather than the model's synodic steps:
    //   Moho  D0 and recorded tof from V11 / V11A (`re-aimed transfer ready: departUT=3361722.05233201`).
    //         The cadence is ReaimWindowPlanner.PadAlignLaunch's pad-aligned synodic (a whole number of
    //         Kerbin sidereal days, 135 on stock), computed here from the live periods, so the windows are
    //         the ones the loop replays and not the plan's synodic sample.
    //   Eeloo D0 and recorded tof from V12A; the cadence is five synodic periods (V12A measured the
    //         multiple), not pad-aligned because cadence != synodic.
    // The candidate list is the resolver's own direct-path list (ReaimTofSearch.BuildCandidateTofs on the
    // recorded tof, the Hohmann tof from the live smas and the target's eccentricity) walked in its order
    // through TrySynthesizeTransfer with prograde = true, which is what the resolver's candidate loop does
    // for both recordings (direct departure, prograde heliocentric leg).
    //
    // ONE SUMMARY LINE PER TARGET (Info, tag ReaimE2E), stable fields first:
    //   eccentric loop windows Kerbin->Moho: windows=20 candidate0=20 faithful=0 arrivalInSoi=20
    //   worstMissSoi=0.0000 | banded=0 repinMissRetained=.. retainedTilt=.. firedTilt=.. ... | per window
    // The lane M2-periodicity-solver pins the leading run. Runs at the Space Center, no vessel, no
    // recordings: the bodies are stock and nothing here reads the live clock.
    public class ReaimEccentricLoopWindowsInGameTest
    {
        internal const int LoopWindows = 20;

        // V11 / V11A, measured byte-identical on two runs each.
        internal const double MohoLoopD0 = 3361722.05233201;
        internal const double MohoRecordedTof = 2446149.5876669968;
        // V12A's `re-aimed transfer ready:` line: departUT and tof (devFromRecorded=0s).
        internal const double EelooLoopD0 = 54007648.196326263;
        internal const double EelooRecordedTof = 41843983.835473977;
        internal const int EelooCadenceSynodics = 5;

        private struct TargetRun
        {
            internal int Windows;
            internal int Candidate0;
            internal int Banded;
            internal int Faithful;
            internal int ArrivalInSoi;
            internal double WorstMissSoi;
            internal long RepinMissRetained;
            internal long RetainedTilt;
            internal long FiredTilt;
            internal string LastFail;
            internal string Detail;
        }

        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            Description = "Re-aim over the loop's own windows (Moho pad-aligned, Eeloo five synodics), 20 each: every window takes the recorded time of flight (candidate 0) and the drawn leg's arrival lies inside the target SOI (plan-reaim-fixed-vinf-transfer-search steps 1 and 2, in game)")]
        public void Reaim_EccentricTargets_LoopWindows_TakeRecordedTofAndArriveInSoi()
        {
            var ic = CultureInfo.InvariantCulture;
            CelestialBody kerbin = FlightGlobals.Bodies?.Find(b => b.bodyName == "Kerbin");
            CelestialBody moho = FlightGlobals.Bodies?.Find(b => b.bodyName == "Moho");
            CelestialBody eeloo = FlightGlobals.Bodies?.Find(b => b.bodyName == "Eeloo");
            if (kerbin == null || moho == null || eeloo == null)
            {
                InGameAssert.Skip("Kerbin / Moho / Eeloo not in FlightGlobals.Bodies (non-stock pack)");
                return;
            }
            if (kerbin.referenceBody == null || moho.referenceBody != kerbin.referenceBody
                || eeloo.referenceBody != kerbin.referenceBody)
            {
                InGameAssert.Skip("Kerbin, Moho and Eeloo do not share a parent in this pack");
                return;
            }

            // Moho: the loop's pad-aligned cadence, from the live periods and Kerbin's sidereal day.
            double mohoSynodic = TransferWindowMath.SynodicPeriodSeconds(kerbin.orbit.period, moho.orbit.period);
            ReaimWindowPlanner.PadAlignResult pad = ReaimWindowPlanner.PadAlignLaunch(
                0.0, mohoSynodic, MohoLoopD0, mohoSynodic, 0.0, kerbin.rotationPeriod, double.NaN);
            InGameAssert.IsTrue(pad.Applied && pad.CadenceSeconds > 0.0,
                $"PadAlignLaunch must quantize the Moho synodic ({mohoSynodic.ToString("R", ic)} s) to whole sidereal days " +
                $"(day={kerbin.rotationPeriod.ToString("R", ic)} s)");
            double eelooCadence = EelooCadenceSynodics
                * TransferWindowMath.SynodicPeriodSeconds(kerbin.orbit.period, eeloo.orbit.period);

            TargetRun mohoRun = RunLoopWindows(kerbin, moho, pad.FirstDepartureUT, pad.CadenceSeconds, MohoRecordedTof);
            LogSummary(kerbin, moho, mohoRun, pad.FirstDepartureUT, pad.CadenceSeconds, MohoRecordedTof);
            TargetRun eelooRun = RunLoopWindows(kerbin, eeloo, EelooLoopD0, eelooCadence, EelooRecordedTof);
            LogSummary(kerbin, eeloo, eelooRun, EelooLoopD0, eelooCadence, EelooRecordedTof);

            AssertRun("Moho", mohoRun);
            AssertRun("Eeloo", eelooRun);
        }

        private static void AssertRun(string target, TargetRun run)
        {
            var ic = CultureInfo.InvariantCulture;
            InGameAssert.AreEqual(LoopWindows, run.Candidate0,
                $"Kerbin->{target}: every loop window must take the recorded tof (candidate 0); " +
                $"candidate0={run.Candidate0.ToString(ic)} banded={run.Banded.ToString(ic)} faithful={run.Faithful.ToString(ic)} " +
                $"lastFail={run.LastFail ?? "<none>"}");
            InGameAssert.AreEqual(LoopWindows, run.ArrivalInSoi,
                $"Kerbin->{target}: every window's drawn leg must end inside the target SOI at the recorded arrival; " +
                $"arrivalInSoi={run.ArrivalInSoi.ToString(ic)} worstMissSoi={run.WorstMissSoi.ToString("F4", ic)}");
        }

        // Walks the resolver's direct-path candidate list through the real synthesizer for each window and
        // measures where the accepted conic is at the recorded arrival.
        private static TargetRun RunLoopWindows(
            CelestialBody launch, CelestialBody target, double d0, double cadence, double recordedTof)
        {
            var ic = CultureInfo.InvariantCulture;
            double geomTof = TransferWindowMath.HohmannTransferTimeSeconds(
                launch.orbit.semiMajorAxis, target.orbit.semiMajorAxis, launch.referenceBody.gravParameter);
            var candidates = ReaimTofSearch.BuildCandidateTofs(recordedTof, geomTof, target.orbit.eccentricity);
            double soi = target.sphereOfInfluence;
            var run = new TargetRun();
            var detail = new StringBuilder();
            long repinBefore = ReaimTransferSynthesizer.RepinMissRetainedCount;
            long retainedBefore = ReaimTransferSynthesizer.RetainedTiltCount;
            long firedBefore = ReaimTransferSynthesizer.FiredCorrectionCount;
            for (int k = 0; k < LoopWindows; k++)
            {
                double dk = d0 + k * cadence;
                int used = -1;
                Orbit accepted = null;
                for (int c = 0; c < candidates.Count; c++)
                {
                    if (!(candidates[c] > 0.0))
                        continue;
                    if (ReaimTransferSynthesizer.TrySynthesizeTransfer(
                            launch, target, dk, candidates[c], prograde: true,
                            out Orbit transfer, out _, out _, out string failReason))
                    {
                        used = c;
                        accepted = transfer;
                        break;
                    }
                    run.LastFail = $"w{k.ToString(ic)} c{c.ToString(ic)}: {failReason}";
                }
                run.Windows++;
                if (used < 0)
                {
                    run.Faithful++;
                    detail.Append($" {k.ToString(ic)}:faithful");
                    continue;
                }
                if (used == 0) run.Candidate0++; else run.Banded++;

                double arrivalUT = dk + recordedTof;
                double miss = (accepted.getRelativePositionAtUT(arrivalUT)
                    - target.orbit.getRelativePositionAtUT(arrivalUT)).magnitude;
                double missSoi = soi > 0.0 ? miss / soi : double.NaN;
                if (missSoi <= 1.0) run.ArrivalInSoi++;
                if (double.IsNaN(missSoi) || missSoi > run.WorstMissSoi)
                    run.WorstMissSoi = double.IsNaN(missSoi) ? double.PositiveInfinity : missSoi;
                detail.Append($" {k.ToString(ic)}:c{used.ToString(ic)},miss={missSoi.ToString("F4", ic)}");
            }
            run.RepinMissRetained = ReaimTransferSynthesizer.RepinMissRetainedCount - repinBefore;
            run.RetainedTilt = ReaimTransferSynthesizer.RetainedTiltCount - retainedBefore;
            run.FiredTilt = ReaimTransferSynthesizer.FiredCorrectionCount - firedBefore;
            run.Detail = detail.ToString();
            return run;
        }

        private static void LogSummary(
            CelestialBody launch, CelestialBody target, TargetRun run, double d0, double cadence, double recordedTof)
        {
            var ic = CultureInfo.InvariantCulture;
            // Field order is load-bearing: the lane pins the leading run up to the first `|`; the counters
            // after it are the reading (which windows retained, fired or took the step-2 retain).
            ParsekLog.Info("ReaimE2E",
                $"eccentric loop windows {launch.bodyName}->{target.bodyName}: " +
                $"windows={run.Windows.ToString(ic)} candidate0={run.Candidate0.ToString(ic)} " +
                $"faithful={run.Faithful.ToString(ic)} arrivalInSoi={run.ArrivalInSoi.ToString(ic)} " +
                $"worstMissSoi={run.WorstMissSoi.ToString("F4", ic)} | " +
                $"banded={run.Banded.ToString(ic)} repinMissRetained={run.RepinMissRetained.ToString(ic)} " +
                $"retainedTilt={run.RetainedTilt.ToString(ic)} firedTilt={run.FiredTilt.ToString(ic)} " +
                $"d0={d0.ToString("R", ic)} cadence={cadence.ToString("R", ic)} recordedTof={recordedTof.ToString("R", ic)} " +
                $"soi={target.sphereOfInfluence.ToString("F0", ic)} |" + run.Detail);
        }
    }
}
