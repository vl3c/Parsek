using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Time one launch adds at one recorded instant of its span: the counterpart of
    /// <see cref="GhostPlaybackLogic.LoopCut"/>, which leaves time out.
    /// </summary>
    internal struct LoopInsert
    {
        /// <summary>The recorded instant the clock waits at (<see cref="Holds"/>), or the start of
        /// the recorded lap it repeats.</summary>
        public double AtUT;
        /// <summary>The seconds added: a whole number of laps where the ship goes round. A wait on
        /// an open path (<see cref="Holds"/>, no lap) may be any length.</summary>
        public double Seconds;
        /// <summary>The lap repeated, or flown on round while the clock waits.</summary>
        public double LapSeconds;
        /// <summary>True when the clock waits at <see cref="AtUT"/> while the ship flies on round its
        /// orbit (no whole lap was recorded to repeat, <see cref="StationLadderCoast.HoldUT"/>);
        /// false when it repeats the recorded lap that starts there.</summary>
        public bool Holds;
        /// <summary>True when the ship circles on <see cref="Orbit"/> while the clock waits (a
        /// route ship between the two parts of its departure burn, plan-route-catch-up-hop.md);
        /// always together with <see cref="Holds"/>.</summary>
        public bool Circling;
        /// <summary>The orbit flown while <see cref="Circling"/>, in the recording's stored element
        /// frame, from <see cref="AtUT"/> for <see cref="Seconds"/>: at AtUT it is at the ship's
        /// recorded position, moving along its recorded velocity. Unset on every other wait.</summary>
        public OrbitSegment Orbit;
        /// <summary>Where that is not so: the recorded position less the orbit's at AtUT, along its axes there
        /// (<see cref="OrbitPointJoin.ToAxes"/>). The ship moves over to the orbit during the wait.</summary>
        public Vector3d BeginsAside;

        // A wait with no length, no place or no lap to repeat adds nothing.
        internal bool Applies => Seconds > 0.0 && !double.IsNaN(AtUT)
            && (Holds || (LapSeconds > 0.0 && !double.IsInfinity(LapSeconds)));
    }

    // The waits a launch adds (LaunchTimingEntry.Inserts), in recorded order, on the clock of
    // ComputeScheduledSpanLoopFrame. Two axes: the launch's own timeline (seconds since the launch,
    // waits in it) and the recorded span with the cuts taken out (compressed). A wait's place is
    // fixed on the compressed axis and moves later on the timeline by every wait before it. Every
    // reader maps through this file, so the ghost, the map and the station approach agree. Pure.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>The seconds all waits of a launch add; 0 for null. Pure.</summary>
        internal static double TotalInsertLength(IReadOnlyList<LoopInsert> inserts)
        {
            double total = 0.0;
            for (int i = 0; inserts != null && i < inserts.Count; i++)
                if (inserts[i].Applies)
                    total += inserts[i].Seconds;
            return total;
        }

        /// <summary>
        /// A launch's phase (seconds since the launch) to the compressed-span phase the clock plays
        /// there. Inside a wait that holds, the phase stays at the wait's place and
        /// <paramref name="coastLeadSeconds"/> counts the seconds flown on
        /// (<see cref="CoastLeadAtPhase"/>); inside one that repeats a lap it runs through that lap
        /// again (<see cref="ApplyLoiterExtensionToPhase"/>). Pure.
        /// </summary>
        internal static double RemoveInsertsFromPhase(
            double phase, double spanStartUT, IReadOnlyList<LoopInsert> inserts,
            IReadOnlyList<LoopCut> cuts, out double coastLeadSeconds)
        {
            coastLeadSeconds = 0.0;
            for (int i = 0; inserts != null && i < inserts.Count; i++)
            {
                LoopInsert insert = inserts[i];
                if (!insert.Applies)
                    continue;
                double at = CompressSpanUT(insert.AtUT, cuts) - spanStartUT;
                if (phase <= at)
                    return phase;
                if (insert.Holds)
                {
                    coastLeadSeconds = CoastLeadAtPhase(phase, at, insert.Seconds);
                    if (phase <= at + insert.Seconds)
                        return ApplyArrivalHoldToPhase(phase, at, insert.Seconds);
                }
                else if (phase < at + insert.Seconds)
                {
                    return ApplyLoiterExtensionToPhase(phase, at, insert.Seconds, insert.LapSeconds);
                }
                phase -= insert.Seconds;
            }
            return phase;
        }

        /// <summary>
        /// A compressed-span phase to the launch's phase of its LAST pass: later by every wait at or
        /// before it. The other way round of <see cref="RemoveInsertsFromPhase"/>. Pure.
        /// </summary>
        internal static double AddInsertsToPhase(
            double compressedPhase, double spanStartUT, IReadOnlyList<LoopInsert> inserts,
            IReadOnlyList<LoopCut> cuts)
        {
            double phase = compressedPhase;
            for (int i = 0; inserts != null && i < inserts.Count; i++)
                if (inserts[i].Applies
                    && compressedPhase >= CompressSpanUT(inserts[i].AtUT, cuts) - spanStartUT)
                    phase += inserts[i].Seconds;
            return phase;
        }

        /// <summary>True when one of the waits holds the clock: the ship flies on while the loop
        /// time stands still. Pure.</summary>
        internal static bool AnyInsertHolds(IReadOnlyList<LoopInsert> inserts)
        {
            for (int i = 0; inserts != null && i < inserts.Count; i++)
                if (inserts[i].Holds && inserts[i].Applies)
                    return true;
            return false;
        }

        /// <summary>
        /// The clock of one launch with its own cuts and waits: the frame
        /// <paramref name="scheduledPhase"/> seconds after its launch. Pure.
        /// </summary>
        internal static SpanLoopFrame ComputeLaunchTimingFrame(
            in LaunchTimingEntry timing, double scheduledPhase, double spanStartUT, double span,
            long cycleIndex)
        {
            double effSpan = EffectiveLaunchSpanSeconds(timing, span);
            bool inTail = scheduledPhase >= effSpan;
            double coastLead = 0.0;
            // The tail parks at the span end itself: (span + waits) - waits can round one step below
            // it, and a route whose recorded dock IS the span end would never dock.
            double loopUT = inTail
                ? spanStartUT + span
                : DecompressSpanUT(
                    spanStartUT + RemoveInsertsFromPhase(
                        scheduledPhase, spanStartUT, timing.Inserts, timing.Cuts, out coastLead),
                    timing.Cuts);
            return new SpanLoopFrame(true, loopUT, cycleIndex, inTail, false, spanStartUT, 0, coastLead);
        }

        /// <summary>How long a launch plays: the span less its cuts plus its waits, the plain span
        /// for a degenerate entry. Pure.</summary>
        internal static double EffectiveLaunchSpanSeconds(in LaunchTimingEntry timing, double span)
        {
            double effSpan = span - TotalCutLength(timing.Cuts) + TotalInsertLength(timing.Inserts);
            return effSpan > 0.0 ? effSpan : span;
        }
    }
}
