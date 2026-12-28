using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    // Detects loiter runs in a recorded re-aim mission and computes the whole-period cuts that compress
    // them, plus the recorded->compressed UT map (docs/dev/plans/reaim-loiter-compression.md). PURE:
    // operates on OrbitSegment structs + a body->mu lookup, so all detection / cut / map logic is
    // unit-testable. The builder applies the cuts by time-shifting each member's segments onto the
    // compressed clock; the shared span clock is never touched.
    //
    // Model (section 2): a loiter is a closed orbit traversed > N revolutions; compress it to N revs by
    // excising an EXACT integer number of periods, which is position-/velocity-continuous (seamless,
    // section 2.1: getPositionAtUT attaches the recorded phase to the LIVE body, and a cut advances
    // RECORDED time by k*T while live time advances one frame). A transfer arc is a single pass
    // (duration < period) -> never a loiter -> kept.
    internal static class ReaimLoiterCompressor
    {
        // Defaults (section 4): keep ~1 revolution; a run ends at a > 5% semi-major-axis step (a
        // deliberate orbit-raise) so T_rep stays valid and the cut lands on a true period; segments are
        // contiguous when the UT gap is under a second (consecutive on-rails captures of one coast).
        internal const int DefaultKeepRevs = 1;
        internal const double DefaultAStepRelThreshold = 0.05;
        internal const double DefaultContiguityEpsilonSeconds = 1.0;
        // A gap LARGER than the contiguity window still merges when the two segments are the SAME orbit to
        // this tight relative tolerance (~0.1%). The recorder/optimizer splits one continuous parking
        // orbit into several OrbitalCheckpoint sections at warp boundaries, leaving small UT gaps between
        // byte-identical-sma segments; merging them keeps ONE parking orbit as ONE loiter run (kept to
        // ~keepRevs total, not keepRevs per chunk). The whole-period cut stays seamless because the merged
        // segments are the same orbit (identical period). A real maneuver shifts sma well past this
        // tolerance, so a genuine orbit change across a gap still ends the run.
        internal const double DefaultSameOrbitRelThreshold = 0.001;
        // Laps counted with the first orbit's period are kept where the ship lands this close to where it was
        // when they are left out: a mission whose laps are right within it keeps every launch it has.
        internal const double KeptLapMissMeters = 100.0;

        /// <summary>
        /// Orbital period <c>2*pi*sqrt(a^3/mu)</c> in seconds for an ELLIPTICAL orbit (a &gt; 0, finite
        /// mu &gt; 0). Returns NaN for a hyperbolic/parabolic (a &lt;= 0 in the KSP convention),
        /// degenerate, or unknown-mu segment - i.e. anything that is not a closed repeatable orbit and so
        /// is never a loiter candidate. Pure.
        /// </summary>
        internal static double OrbitalPeriod(double semiMajorAxis, double mu)
        {
            if (double.IsNaN(semiMajorAxis) || double.IsInfinity(semiMajorAxis) || semiMajorAxis <= 0.0
                || double.IsNaN(mu) || double.IsInfinity(mu) || mu <= 0.0)
                return double.NaN;
            return 2.0 * Math.PI * Math.Sqrt(semiMajorAxis * semiMajorAxis * semiMajorAxis / mu);
        }

        /// <summary>
        /// One detected loiter run: a maximal contiguous stretch of same-body, non-predicted,
        /// elliptical segments traversing at least one whole revolution of the run's anchor period.
        /// The metadata the per-cycle phasing knob (M4b) solves against: the recorded window, the
        /// repeat period T_rep, and the recorded whole-rev count R.
        /// </summary>
        internal struct LoiterRun
        {
            public double StartUT;
            public double EndUT;
            public double PeriodSeconds;
            public long WholeRevs;
            public string BodyName;
            /// <summary>Its laps are not counted by its first orbit (<see cref="CountAsFlown"/>).</summary>
            public bool CountedAsFlown;
        }

        /// <summary>
        /// Detects loiter runs in <paramref name="segs"/> (must be startUT-sorted). A run is a maximal
        /// contiguous run of same-body, non-predicted, elliptical segments with no &gt;
        /// <paramref name="aStepRelThreshold"/> semi-major-axis step from the run's FIRST segment
        /// (T_rep = the period from that first segment's a). Only runs with at least one whole
        /// revolution (snap-tolerant floor) are returned - a sub-period pass (a transfer arc) is never
        /// a loiter. Pure; <see cref="ComputeCuts"/> is a thin wrapper over this.
        /// <paramref name="lapsAsFlown"/>: the laps of a run whose first orbit was not the one the ship stayed
        /// on are counted over the whole run instead (<see cref="CountAsFlown"/>).
        /// </summary>
        internal static List<LoiterRun> DetectRuns(
            IReadOnlyList<OrbitSegment> segs,
            Func<string, double> bodyMu,
            double aStepRelThreshold = DefaultAStepRelThreshold,
            double contiguityEpsilonSeconds = DefaultContiguityEpsilonSeconds,
            double sameOrbitRelThreshold = DefaultSameOrbitRelThreshold,
            bool lapsAsFlown = false)
        {
            var runs = new List<LoiterRun>();
            if (segs == null || segs.Count == 0 || bodyMu == null)
                return runs;

            int i = 0;
            while (i < segs.Count)
            {
                OrbitSegment seg = segs[i];
                double period = OrbitalPeriod(seg.semiMajorAxis, bodyMu(seg.bodyName));
                // Not a loiter candidate (predicted / non-elliptical / unknown body): skip; it also ends
                // any run (a body change, a burn, an atmospheric pass, a ballistic tail).
                if (seg.isPredicted || string.IsNullOrEmpty(seg.bodyName)
                    || double.IsNaN(period) || period <= 0.0)
                {
                    i++;
                    continue;
                }

                // Extend the run while contiguous, same body, elliptical, no a-step. The a-step is
                // measured against the run's FIRST a (the anchor T_rep is computed from), NOT the
                // previous segment: a slow gradual drift (sub-threshold per step) must still end the run
                // once it has drifted past the threshold from the anchor, or T_rep would be wrong for the
                // late segments and the cut would land off a true period (review M2).
                string body = seg.bodyName;
                double firstA = seg.semiMajorAxis;
                double runStart = seg.startUT;
                double runEnd = seg.endUT;
                double prevEnd = seg.endUT;
                int j = i;
                while (j + 1 < segs.Count)
                {
                    OrbitSegment next = segs[j + 1];
                    if (next.isPredicted || next.bodyName != body)
                        break;
                    double nextPeriod = OrbitalPeriod(next.semiMajorAxis, bodyMu(next.bodyName));
                    if (double.IsNaN(nextPeriod) || nextPeriod <= 0.0)
                        break; // non-elliptical ends the run
                    double aRel = Math.Abs(next.semiMajorAxis - firstA) / Math.Max(1.0, Math.Abs(firstA));
                    if (aRel > aStepRelThreshold)
                        break; // drifted past the threshold from the anchor -> ends the run (T_rep valid)
                    // A gap ends the run UNLESS it is a sampling artifact within the SAME orbit (sma
                    // matches to the tight sameOrbit tolerance): the recorder/optimizer splits one
                    // continuous parking orbit into warp-boundary checkpoint sections with small gaps, and
                    // merging them keeps one parking orbit as ONE loiter run. A real orbit change across a
                    // gap (sma shifted past the tolerance, but still within the 5% a-step) still ends it.
                    if (next.startUT - prevEnd > contiguityEpsilonSeconds && aRel > sameOrbitRelThreshold)
                        break; // a real gap to a (slightly) different orbit -> ends the run
                    j++;
                    runEnd = next.endUT;
                    prevEnd = next.endUT;
                }

                double tRep = OrbitalPeriod(firstA, bodyMu(body));
                double dur = runEnd - runStart;
                if (tRep > 0.0 && !double.IsNaN(tRep))
                {
                    // Snap-tolerant floor (section 4.3): a loiter of EXACTLY k periods accumulates
                    // floating-point rounding so dur/T lands a hair under k -> a raw Floor would lose a
                    // whole revolution. The epsilon snaps dur/T up to the nearest integer when it is
                    // within ~1e-6 rev, which also keeps cutLength = (wholeRevs - keepRevs)*T an exact
                    // integer number of periods (the seam-exactness requirement of section 2.1). A real
                    // partial revolution (remainder >> 1e-6 rev) is unaffected.
                    long wholeRevs = (long)Math.Floor(dur / tRep + 1e-6);
                    bool countedAsFlown = lapsAsFlown && wholeRevs >= 2
                        && CountAsFlown(segs, i, j, bodyMu(body), ref tRep, ref wholeRevs);
                    if (wholeRevs >= 1)
                    {
                        runs.Add(new LoiterRun
                        {
                            StartUT = runStart,
                            EndUT = runEnd,
                            PeriodSeconds = tRep,
                            WholeRevs = wholeRevs,
                            BodyName = body,
                            CountedAsFlown = countedAsFlown,
                        });
                    }
                }

                i = j + 1;
            }

            return runs;
        }

        /// <summary>
        /// Counts the laps of the run <paramref name="first"/>..<paramref name="last"/> on the orbits they were flown on, for
        /// a wait whose first orbit is one the ship left again at once: a centimetre off, over thousands of laps it adds up
        /// to hundreds of metres, by which the ship then jumps where they are left out. The lap is the time in which all
        /// laps but the last were really flown, divided by their number.
        /// A launch may leave out any number of laps, all with this one length, so it is taken only where it is right within
        /// <see cref="KeptLapMissMeters"/> between any two places of the run. Where the orbit really changed on the way no one
        /// length is, and the first orbit's stays; so it does where it is right itself. False when it stays. Pure.
        /// </summary>
        private static bool CountAsFlown(
            IReadOnlyList<OrbitSegment> segs, int first, int last, double mu, ref double lapSeconds, ref long wholeRevs)
        {
            double missSeconds = KeptLapMissMeters * lapSeconds / (2.0 * Math.PI * segs[first].semiMajorAxis);
            if (!(Math.Abs(SecondsOfLaps(segs, first, last, mu, wholeRevs - 1) - (wholeRevs - 1) * lapSeconds) > missSeconds))
                return false;
            long flown = (long)Math.Floor(LapsFlown(segs, first, last, mu) + 1e-6);
            if (flown < 2)
                return false;
            double lap = SecondsOfLaps(segs, first, last, mu, flown - 1) / (flown - 1);
            if (WorstMissSeconds(segs, first, last, mu, lap) > missSeconds)
                return false;
            lapSeconds = lap;
            wholeRevs = flown;
            return true;
        }

        // How far the run is ahead of laps of one length at most, less how far behind: the most that a stretch of whole laps
        // of that length, from anywhere in the run to anywhere, misses by. It only turns where the orbit changes.
        private static double WorstMissSeconds(IReadOnlyList<OrbitSegment> segs, int first, int last, double mu, double lapSeconds)
        {
            double laps = 0.0, least = 0.0, most = 0.0;
            for (int k = first; k <= last; k++)
            {
                double untilUT = OnOrbitUntilUT(segs, k, last);
                laps += (untilUT - segs[k].startUT) / OrbitalPeriod(segs[k].semiMajorAxis, mu);
                double off = untilUT - segs[first].startUT - laps * lapSeconds;
                least = Math.Min(least, off);
                most = Math.Max(most, off);
            }
            return most - least;
        }

        // Until when the ship is on an orbit of the run: the start of the next one. A gap between them counts with the first.
        private static double OnOrbitUntilUT(IReadOnlyList<OrbitSegment> segs, int at, int last)
            => at < last ? Math.Max(segs[at].startUT, segs[at + 1].startUT) : segs[last].endUT;

        private static double LapsFlown(IReadOnlyList<OrbitSegment> segs, int first, int last, double mu)
        {
            double laps = 0.0;
            for (int k = first; k <= last; k++)
                laps += (OnOrbitUntilUT(segs, k, last) - segs[k].startUT) / OrbitalPeriod(segs[k].semiMajorAxis, mu);
            return laps;
        }

        // How long after the run's start the ship has flown so many laps; past the run's end on its last orbit.
        private static double SecondsOfLaps(IReadOnlyList<OrbitSegment> segs, int first, int last, double mu, double laps)
        {
            for (int k = first; ; k++)
            {
                double period = OrbitalPeriod(segs[k].semiMajorAxis, mu);
                double here = (OnOrbitUntilUT(segs, k, last) - segs[k].startUT) / period;
                if (k == last || laps <= here)
                    return segs[k].startUT - segs[first].startUT + laps * period;
                laps -= here;
            }
        }

        /// <summary>
        /// The whole-period cuts that compress each detected loiter run to
        /// <paramref name="keepRevs"/> revolutions. The cut excises <c>(wholeRevs - keepRevs)</c>
        /// whole periods from the run's START (keeping the tail = N revs + remainder, ending at the
        /// recorded run end so the exit phase is preserved). Pure. Returns an empty list when there
        /// are no loiters (then the compressed timeline == the recorded timeline). Behavior is
        /// identical to the pre-M4b inline implementation; the run walk lives in
        /// <see cref="DetectRuns"/> so the per-cycle phasing knob can solve per run.
        /// </summary>
        internal static List<GhostPlaybackLogic.LoopCut> ComputeCuts(
            IReadOnlyList<OrbitSegment> segs,
            Func<string, double> bodyMu,
            int keepRevs = DefaultKeepRevs,
            double aStepRelThreshold = DefaultAStepRelThreshold,
            double contiguityEpsilonSeconds = DefaultContiguityEpsilonSeconds,
            double sameOrbitRelThreshold = DefaultSameOrbitRelThreshold,
            bool lapsAsFlown = false)
        {
            return CutsOf(DetectRuns(
                segs, bodyMu, aStepRelThreshold, contiguityEpsilonSeconds, sameOrbitRelThreshold, lapsAsFlown), keepRevs);
        }

        /// <summary>The cuts of <see cref="ComputeCuts"/> for runs detected already. Pure.</summary>
        internal static List<GhostPlaybackLogic.LoopCut> CutsOf(List<LoiterRun> runs, int keepRevs = DefaultKeepRevs)
        {
            var cuts = new List<GhostPlaybackLogic.LoopCut>();
            if (keepRevs < 0)
                return cuts;
            for (int r = 0; r < runs.Count; r++)
            {
                if (runs[r].WholeRevs > keepRevs)
                {
                    double cutLength = (runs[r].WholeRevs - keepRevs) * runs[r].PeriodSeconds;
                    cuts.Add(new GhostPlaybackLogic.LoopCut
                    {
                        StartUT = runs[r].StartUT,
                        LengthSeconds = cutLength,
                    });
                }
            }
            return cuts;
        }
    }
}
