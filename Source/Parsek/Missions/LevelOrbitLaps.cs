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
    // way. An orbit is never quite round and level, so the two ends are looked for where they meet best. Frame: the stored
    // element frame (z = the planet's axis). Pure.
    internal static class LevelOrbitLaps
    {
        private const double TwoPi = 2.0 * Math.PI;
        // How many places of a lap the cut is tried at, and how nearly it is settled there.
        private const int PlacesPerLap = 48;
        private const int Settlings = 20;
        private const double SettledRadians = 1e-12;

        /// <summary>What <paramref name="runs"/> hold before the landing at <paramref name="surfaceUT"/>, when the ship's orbit there
        /// is level; null when it is not. <paramref name="overTheGround"/>: a cut over the ground is asked for. Pure.</summary>
        internal static DestinationLoiterTrim.LevelOrbit? Read(
            IReadOnlyList<ReaimLoiterCompressor.LoiterRun> runs, string planet, double arrivalUT, double surfaceUT,
            IReadOnlyList<Recording> committed, IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IBodyInfo bodies, bool overTheGround)
        {
            if (!DestinationLoiterTrim.TrySelectDestinationRun(runs, planet, arrivalUT, surfaceUT, out ReaimLoiterCompressor.LoiterRun run))
                return null;
            List<OrbitSegment> orbits = OrbitsOf(run, committed, memberWindows);
            if (orbits.Count == 0 || !orbits.TrueForAll(o => LowOrbitWait.IsLevel(o)))
                return null;
            var level = new DestinationLoiterTrim.LevelOrbit();
            if (overTheGround && surfaceUT > run.EndUT - DestinationLoiterTrim.DeorbitSelectionEpsilonSeconds
                && orbits.TrueForAll(o => LowOrbitWait.IsRound(o)))
                level.CutOverTheGround = CutOverTheGround(
                    orbits, run.StartUT, run.EndUT, bodies.RotationPeriod(planet), bodies.GravParameter(planet));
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
        /// ground at both ends, at one height but for <see cref="LandingWait.MaxGapShare"/>; null when there is none, or when
        /// the ship all but stands over the ground. <paramref name="orbits"/> are what it flies there, in time order. Pure.
        /// </summary>
        internal static LoopCut? CutOverTheGround(
            IReadOnlyList<OrbitSegment> orbits, double fromUT, double untilUT, double daySeconds, double gravParameter)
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
            // One lap fewer moves the ground, and with it where the two ends meet.
            long most = (long)Math.Floor((untilUT - fromUT) / lap);
            for (long laps = most; laps > 0 && laps > most - 2; laps--)
            {
                LoopCut best = default(LoopCut);
                double bestGap = double.PositiveInfinity, slack = Math.Min(lap, untilUT - fromUT - laps * lap);
                double step = slack / PlacesPerLap;
                for (int i = 0; i <= PlacesPerLap; i++)
                    Try(fromUT + step * i, laps * lap, ref best, ref bestGap);
                for (int i = 0; i < Settlings && !double.IsInfinity(bestGap); i++)
                {
                    step *= 0.5;
                    double about = best.StartUT;
                    Try(Math.Max(fromUT, about - step), laps * lap, ref best, ref bestGap);
                    Try(Math.Min(fromUT + slack, about + step), laps * lap, ref best, ref bestGap);
                }
                if (bestGap <= LandingWait.MaxGapShare * orbits[0].semiMajorAxis)
                    return best;
            }
            return null;

            Vector3d At(double ut)
            {
                int i = orbits.Count - 1;
                while (i > 0 && orbits[i].startUT > ut)
                    i--;
                return flown[i].GetPositionAtUT(ut);
            }

            void Try(double startUT, double about, ref LoopCut best, ref double bestGapMeters)
            {
                Vector3d there = At(startUT), back = default(Vector3d);
                double seconds = about, off = double.PositiveInfinity;
                for (int i = 0; i < Settlings && Math.Abs(off) > SettledRadians; i++)
                {
                    seconds -= i == 0 ? 0.0 : off / rate;
                    Vector3d ahead = At(startUT + seconds);
                    double cos = Math.Cos(ground * seconds), sin = Math.Sin(ground * seconds);
                    back = new Vector3d(ahead.x * cos + ahead.y * sin, ahead.y * cos - ahead.x * sin, ahead.z);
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
