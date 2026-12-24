using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// An arrival that brakes in the target's air and goes back to space (todo
    /// REAIM-AEROCAPTURE-ARRIVAL-JUMP): an aerocapture, or a propulsive capture lowered in the air later. The
    /// pass is recorded over the ground, like a descent, so the landing turn takes it: the clock waits the
    /// turn at the SOI edge, the pass replays over its recorded ground, and every orbit before, between and
    /// after the passes turns by the same angle and meets it. The orbit turn cannot: it waits for nothing, so
    /// the pass would go over other ground than the rotation hold lines up. The same for a flight that brakes low
    /// over a body with no air and stays in orbit (todo REAIM-AIRLESS-LOW-CAPTURE-ORBIT-JUMP): the burn is stored
    /// as Approach, over the ground, until the ship is in orbit. Stored data only, pure.
    /// </summary>
    internal static partial class OrbitArrivalTurn
    {
        /// <summary>A parking stretch at the target is cut from the loop of an arrival that ends in orbit
        /// after an air pass: the planet stands under the ship as recorded on one side of the cut only, so
        /// what is recorded over the ground on the other (a burn, a pass, a dropped stage) would leave the
        /// turned orbits.</summary>
        internal const string ReasonCutAtTarget = "cut-at-target";

        /// <summary>
        /// True when the vessel line (<paramref name="tm"/> and its later <paramref name="pieces"/>) flies
        /// through the air of <paramref name="target"/> after <paramref name="arrivalUT"/> and is back in space
        /// there before it touches the ground, if it ever does. <paramref name="firstTouchUT"/>: the start of
        /// its first air section (NaN when false). Pure.
        /// </summary>
        internal static bool TryFindAirPassBackToSpace(Recording tm, IReadOnlyList<Recording> pieces,
            string target, double arrivalUT, out double firstTouchUT)
            => TryFindAirPassBackToSpace(tm, pieces, target, arrivalUT, false, out firstTouchUT, out _);

        // lowPassToo: a low pass over a body with no air (Approach, a landing's own fall there too) counts as one
        // through the air.
        private static bool TryFindAirPassBackToSpace(Recording tm, IReadOnlyList<Recording> pieces,
            string target, double arrivalUT, bool lowPassToo, out double firstTouchUT, out bool touchesGround)
        {
            double touch = double.PositiveInfinity, ground = double.PositiveInfinity;
            int count = 1 + (pieces?.Count ?? 0);
            for (int k = 0; k < count; k++)
            {
                List<TrackSection> sections = LineRecording(tm, pieces, k)?.TrackSections;
                for (int t = 0; sections != null && t < sections.Count; t++)
                {
                    TrackSection sec = sections[t];
                    if (sec.endUT <= arrivalUT || !IsRecordedOver(sec, target))
                        continue;
                    if (sec.environment == SegmentEnvironment.Atmospheric
                        || (lowPassToo && sec.environment == SegmentEnvironment.Approach))
                        touch = Math.Min(touch, sec.startUT);
                    else if (sec.environment == SegmentEnvironment.SurfaceMobile
                        || sec.environment == SegmentEnvironment.SurfaceStationary)
                        ground = Math.Min(ground, sec.startUT);
                }
            }
            touchesGround = !double.IsPositiveInfinity(ground);
            firstTouchUT = double.NaN;
            if (double.IsPositiveInfinity(touch))
                return false;
            for (int k = 0; k < count; k++)
            {
                if (!StartsInSpaceBetween(LineRecording(tm, pieces, k), target, touch, ground))
                    continue;
                firstTouchUT = touch;
                return true;
            }
            return false;
        }

        private static Recording LineRecording(Recording tm, IReadOnlyList<Recording> pieces, int k)
            => k == 0 ? tm : pieces[k - 1];

        private static bool IsRecordedOver(TrackSection sec, string target)
        {
            List<TrajectoryPoint> frames = sec.frames != null && sec.frames.Count > 0 ? sec.frames : sec.bodyFixedFrames;
            return frames != null && frames.Count > 0
                && string.Equals(frames[0].bodyName, target, StringComparison.Ordinal);
        }

        // A recorded orbit piece or an in-space section of the target that starts after afterUT and before
        // beforeUT.
        private static bool StartsInSpaceBetween(Recording rec, string target, double afterUT, double beforeUT)
        {
            List<OrbitSegment> segs = rec?.OrbitSegments;
            for (int s = 0; segs != null && s < segs.Count; s++)
                if (!segs[s].isPredicted && segs[s].startUT > afterUT && segs[s].startUT < beforeUT
                    && string.Equals(segs[s].bodyName, target, StringComparison.Ordinal))
                    return true;
            List<TrackSection> sections = rec?.TrackSections;
            for (int t = 0; sections != null && t < sections.Count; t++)
                if ((sections[t].environment == SegmentEnvironment.ExoBallistic
                        || sections[t].environment == SegmentEnvironment.ExoPropulsive)
                    && sections[t].startUT > afterUT && sections[t].startUT < beforeUT
                    && IsRecordedOver(sections[t], target))
                    return true;
            return false;
        }

        /// <summary>
        /// True when the line is an arrival that ends in orbit of <paramref name="target"/> after an air pass, or a
        /// low pass over a target with no air
        /// (<see cref="TryFindAirPassBackToSpace(Recording, IReadOnlyList{Recording}, string, double, out double)"/>)
        /// and never stood on its ground: the landing turn takes it. A line that ends sub-orbital counts, which
        /// is how stock names an orbit that still dips into the air. A flight that landed and lifted off again
        /// does not. Pure.
        /// </summary>
        internal static bool LineEndsInOrbitAfterAirPass(Recording tm, IReadOnlyList<Recording> pieces,
            string target, double arrivalUT, out double firstTouchUT)
        {
            if (!TryFindAirPassBackToSpace(tm, pieces, target, arrivalUT, true, out firstTouchUT, out bool touchesGround)
                || touchesGround)
                return false;
            Recording last = LastOfLine(tm, pieces);
            return TerminalOrbitIsFlown(last)
                && string.Equals(FlownEndBodyOf(last), target, StringComparison.Ordinal);
        }

        /// <summary>True when the clock's wait at the SOI edge serves this line, so its later pieces and its
        /// turn are a landing's: it ends on the target's ground or in orbit after an air pass. Pure.</summary>
        internal static bool LineIsTimedToTheGround(Recording tm, IReadOnlyList<Recording> pieces,
            string target, double arrivalUT, Func<Recording, string> dockedOnTheGroundOf)
            => LineEndsOnTargetSurface(tm, pieces, target, dockedOnTheGroundOf)
                || LineEndsInOrbitAfterAirPass(tm, pieces, target, arrivalUT, out _);

        private static string FlownEndBodyOf(Recording rec)
        {
            if (!string.IsNullOrEmpty(rec.TerminalOrbitBody))
                return rec.TerminalOrbitBody;
            string body = null;
            double best = double.NegativeInfinity;
            for (int s = 0; rec.OrbitSegments != null && s < rec.OrbitSegments.Count; s++)
                if (rec.OrbitSegments[s].endUT > best)
                {
                    best = rec.OrbitSegments[s].endUT;
                    body = rec.OrbitSegments[s].bodyName;
                }
            return body ?? EndBodyOf(rec);
        }

        /// <summary>True when one of the loop's cuts ends after <paramref name="ut"/>. Pure.</summary>
        internal static bool AnyCutEndsAfter(IReadOnlyList<double> cutEndUTs, double ut)
        {
            for (int c = 0; cutEndUTs != null && c < cutEndUTs.Count; c++)
                if (cutEndUTs[c] > ut)
                    return true;
            return false;
        }
    }
}
