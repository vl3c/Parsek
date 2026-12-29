using System;
using System.Collections.Generic;
using Parsek.Reaim;
using LoopCut = Parsek.GhostPlaybackLogic.LoopCut;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // The laps a landing on another planet leaves out of a level parking orbit (docs/dev/route-and-loop-rules.md: "From a level
    // orbit: lands within one lap").
    //
    // Whole laps keep the ship on its orbit, but the ground has turned on by some part of a day meanwhile, and with it a moon
    // that comes round once in that day (Ike). So for a landing past such a moon laps are left out as the ground sees them: the
    // ship is over the same place of the ground at both ends of the cut. What it flies afterwards is then turned back by as much
    // as the ground turns in the time left out, and the moon, the ground and the ship stand to each other as recorded all the
    // way. An orbit is never quite round and level, so the two ends are looked for where they meet best. What is still between
    // them there is taken up by the coast after the cut, made anew over a part of a lap: it starts where the ship is and ends
    // on the recorded orbit. Where no coast can take it up one lap fewer is left out, or none. Frame: the stored element frame
    // (z = the planet's axis). Pure.
    internal static class LevelOrbitLaps
    {
        private const double TwoPi = 2.0 * Math.PI;
        // How many places of a lap the cut is tried at, and how nearly it is settled there.
        private const int PlacesPerLap = 48;
        private const int Settlings = 20;
        private const double SettledRadians = 1e-12;
        // The coast that takes up a step, in laps: the more of a lap, the smaller its burns, but half a lap on it can no longer
        // be moved up or down.
        private const double LongestCoastLaps = 0.35, ShortestCoastLaps = 0.15;
        // A step this large is not seen beside a ship on its way round a planet, where nothing can take it up.
        private const double UnseenMeters = 100.0;
        private const double SameInstantSeconds = 1e-3;
        private const int CoastSamples = 24;

        /// <summary>Laps left out, and the coast that is flown after them in place of the recorded orbit; null where the two ends
        /// meet as they are.</summary>
        internal struct Found
        {
            internal LoopCut Cut;
            internal OrbitSegment? Coast;
        }

        /// <summary>What <paramref name="runs"/> hold before the landing at <paramref name="surfaceUT"/>, when the ship's orbit there
        /// is level; null when it is not. <paramref name="overTheGround"/>: a cut over the ground is asked for. Pure.</summary>
        internal static DestinationLoiterTrim.LevelOrbit? Read(
            IReadOnlyList<ReaimLoiterCompressor.LoiterRun> runs, string planet, double arrivalUT, double surfaceUT,
            IReadOnlyList<Recording> committed, IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IBodyInfo bodies, bool overTheGround, in SpeedLimits speeds)
        {
            if (!DestinationLoiterTrim.TrySelectDestinationRun(runs, planet, arrivalUT, surfaceUT, out ReaimLoiterCompressor.LoiterRun run))
                return null;
            List<OrbitSegment> orbits = OrbitsOf(run, committed, memberWindows);
            if (orbits.Count == 0 || !orbits.TrueForAll(o => LowOrbitWait.IsLevel(o)))
                return null;
            var level = new DestinationLoiterTrim.LevelOrbit();
            if (overTheGround && surfaceUT > run.EndUT - DestinationLoiterTrim.DeorbitSelectionEpsilonSeconds
                && orbits.TrueForAll(o => LowOrbitWait.IsRound(o)))
            {
                BodyOrbitLimits limits = default(BodyOrbitLimits);
                bool known = bodies is IBodyOrbitLimitsSource source && source.TryGetOrbitLimits(planet, out limits);
                Found? found = CutOverTheGround(
                    orbits, run.StartUT, run.EndUT, bodies.RotationPeriod(planet), bodies.GravParameter(planet),
                    known && limits.HasAtmosphere ? limits.Radius + limits.AtmosphereDepth : 0.0, speeds.Aiming);
                level.CutOverTheGround = found?.Cut;
                level.CoastAfterIt = found?.Coast;
            }
            return level;
        }

        // The recorded orbits of that run, in time order.
        private static List<OrbitSegment> OrbitsOf(in ReaimLoiterCompressor.LoiterRun run,
            IReadOnlyList<Recording> committed, IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows)
        {
            var orbits = new List<OrbitSegment>();
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> member in memberWindows)
            {
                List<OrbitSegment> own = member.Key >= 0 && member.Key < committed.Count ? committed[member.Key]?.OrbitSegments : null;
                for (int s = 0; own != null && s < own.Count; s++)
                {
                    OrbitSegment o = own[s];
                    o.startUT = Math.Max(o.startUT, member.Value.StartUT);
                    o.endUT = Math.Min(o.endUT, member.Value.EndUT);
                    if (!o.isPredicted && o.endUT > run.StartUT && o.startUT < run.EndUT && o.endUT > o.startUT
                        && string.Equals(o.bodyName, run.BodyName, StringComparison.Ordinal))
                        orbits.Add(o);
                }
            }
            orbits.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            return orbits;
        }

        /// <summary>
        /// The longest cut between <paramref name="fromUT"/> and <paramref name="untilUT"/> with the ship over one place of the
        /// ground at both ends, with the coast that closes what is still between them; null when there is none, or when the ship
        /// all but stands over the ground. <paramref name="orbits"/> are what it flies there, in time order, and above
        /// <paramref name="airRadius"/>; the coast may cost <paramref name="mostMetersPerSecond"/>. Pure.
        /// </summary>
        internal static Found? CutOverTheGround(
            IReadOnlyList<OrbitSegment> orbits, double fromUT, double untilUT, double daySeconds, double gravParameter,
            double airRadius, double mostMetersPerSecond)
        {
            var flown = new List<TwoBodyOrbit>();
            foreach (OrbitSegment o in orbits)
            {
                if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(o, gravParameter, out TwoBodyOrbit orbit))
                    return null;
                flown.Add(orbit);
            }
            if (flown.Count == 0 || daySeconds == 0.0 || double.IsNaN(daySeconds))
                return null;
            double ground = TwoPi / daySeconds;
            double rate = TwoPi / flown[0].Period * (Math.Cos(orbits[0].inclination * Math.PI / 180.0) < 0.0 ? -1.0 : 1.0) - ground;
            double lap = TwoPi / Math.Abs(rate);
            if (!(lap < untilUT - fromUT))
                return null;
            // One lap fewer moves the ground, and with it where the two ends meet, and leaves room for the coast.
            long most = (long)Math.Floor((untilUT - fromUT) / lap);
            for (long laps = most; laps > 0 && laps > most - 2; laps--)
            {
                double slack = Math.Min(lap, untilUT - fromUT - laps * lap);
                Best(laps, slack, out LoopCut nearest, out double gap);
                if (gap <= WayDownCoast.SmallestGapMeters)
                    return new Found { Cut = nearest };
                double room = Math.Min(lap, untilUT - fromUT - laps * lap - ShortestCoastLaps * flown[0].Period);
                if (room > 0.0)
                {
                    Best(laps, room, out LoopCut cut, out double step);
                    if (step <= LandingWait.MaxGapShare * orbits[0].semiMajorAxis && CoastAfter(cut) is OrbitSegment coast)
                        return new Found { Cut = cut, Coast = coast };
                }
                if (gap <= UnseenMeters)
                    return new Found { Cut = nearest };
            }
            return null;

            void Best(long laps, double within, out LoopCut best, out double bestGap)
            {
                best = default(LoopCut);
                bestGap = double.PositiveInfinity;
                double step = within / PlacesPerLap;
                for (int i = 0; i <= PlacesPerLap; i++)
                    Try(fromUT + step * i, laps * lap, ref best, ref bestGap);
                for (int i = 0; i < Settlings && !double.IsInfinity(bestGap); i++)
                {
                    step *= 0.5;
                    double about = best.StartUT;
                    Try(Math.Max(fromUT, about - step), laps * lap, ref best, ref bestGap);
                    Try(Math.Min(fromUT + within, about + step), laps * lap, ref best, ref bestGap);
                }
            }

            // From where the ship is before the cut, as the ground sees it, to its recorded orbit; null when no coast of its own
            // comes after the cut or the burns would be too large. Before what follows the cut is turned.
            OrbitSegment? CoastAfter(in LoopCut cut)
            {
                double start = cut.EndUT, end = start;
                foreach (OrbitSegment o in orbits)
                    if (o.startUT <= end + SameInstantSeconds && o.endUT > end)
                        end = o.endUT;
                end = Math.Min(end, start + LongestCoastLaps * flown[0].Period);
                if (!(end - start >= ShortestCoastLaps * flown[0].Period - 1.0))
                    return null;
                int first = IndexAt(cut.StartUT), last = IndexAt(end - SameInstantSeconds);
                flown[first].GetStateAtUT(cut.StartUT, out Vector3d p, out Vector3d v);
                flown[last].GetStateAtUT(end, out Vector3d to, out Vector3d after);
                double turned = ground * cut.LengthSeconds;
                p = Turn(p, turned);
                v = Turn(v, turned);
                if (!ShipCoast.TryAim(p, v, start, to, end, gravParameter, mostMetersPerSecond, out TwoBodyOrbit coast))
                    return null;
                coast.GetStateAtUT(start, out _, out Vector3d leaves);
                coast.GetStateAtUT(end, out _, out Vector3d arrives);
                if (!((leaves - v).magnitude + (arrives - after).magnitude <= mostMetersPerSecond))
                    return null;
                double lowest = double.PositiveInfinity, low = double.PositiveInfinity;
                for (int i = 0; i <= CoastSamples; i++)
                {
                    double ut = start + (end - start) * i / CoastSamples;
                    lowest = Math.Min(lowest, At(ut).magnitude);
                    low = Math.Min(low, coast.GetPositionAtUT(ut).magnitude);
                }
                if (low < Math.Max(airRadius, Math.Min(lowest, p.magnitude) - 1000.0))
                    return null;
                OrbitSegment drawn = BallisticExtrapolator.CreateSegmentStoredFrame(coast, orbits[last].bodyName, start, end);
                drawn.isAimedCoast = true;
                return drawn;
            }

            Vector3d Turn(Vector3d v, double angle)
            {
                double cos = Math.Cos(angle), sin = Math.Sin(angle);
                return new Vector3d(v.x * cos - v.y * sin, v.x * sin + v.y * cos, v.z);
            }

            int IndexAt(double ut)
            {
                int i = orbits.Count - 1;
                while (i > 0 && orbits[i].startUT > ut)
                    i--;
                return i;
            }

            Vector3d At(double ut) => flown[IndexAt(ut)].GetPositionAtUT(ut);

            void Try(double startUT, double about, ref LoopCut best, ref double bestGapMeters)
            {
                Vector3d there = At(startUT), back = default(Vector3d);
                double seconds = about, off = double.PositiveInfinity;
                for (int i = 0; i < Settlings && Math.Abs(off) > SettledRadians; i++)
                {
                    seconds -= i == 0 ? 0.0 : off / rate;
                    Vector3d ahead = At(startUT + seconds);
                    back = Turn(ahead, -ground * seconds);
                    off = Math.Atan2(there.x * back.y - there.y * back.x, there.x * back.x + there.y * back.y);
                }
                double gap = (back - there).magnitude;
                if (!(Math.Abs(off) < 1e-9) || startUT + seconds > untilUT || !(gap < bestGapMeters))
                    return;
                best = new LoopCut { StartUT = startUT, LengthSeconds = seconds };
                bestGapMeters = gap;
            }
        }

        /// <summary>How far, in degrees about the axis, what is flown after <paramref name="cut"/> is turned further than what is
        /// flown before it. Pure.</summary>
        internal static double TurnedFurtherDegrees(in LoopCut cut, double daySeconds)
            => Math.IEEERemainder(-360.0 * (cut.LengthSeconds / daySeconds % 1.0), 360.0);
    }
}
