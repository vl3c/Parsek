using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    // Looped flights to another planet that START AT A MOON of the launch planet (todo
    // REAIM-MOON-LAUNCH, docs/dev/plans/plan-reaim-moon-launch.md). The planets line up once a
    // synodic period; the moon is at its recorded place round its planet once a moon orbit. The two
    // never coincide, so the launch goes at the whole moon orbit nearest the window (owner ruling
    // 2026-12-22: the ship leaves "when Minmus is back in place"): the climb out of the moon's SOI and
    // the fall past the planet replay on the recorded path, and the planet departure is off the best
    // day by at most half a moon orbit. The window's transfer is solved for the day it is flown on.
    //
    // PURE: plain doubles and recorded segments, no Unity.

    /// <summary>
    /// The per-window launch offsets of a moon launch. Window k launches at
    /// <c>anchor + k * cadence + LaunchOffsetSeconds(k)</c>; the offset moves it onto a whole number of
    /// moon orbits from the recorded launch. Immutable; null on every other unit and schedule, which
    /// keeps their arithmetic bit-identical.
    /// </summary>
    internal sealed class MoonLaunchTiming
    {
        internal string LaunchMoon { get; }
        internal double MoonPeriodSeconds { get; }
        internal double CadenceSeconds { get; }

        /// <summary>The first window's best departure minus its flown departure, in +-half a moon
        /// orbit (<see cref="LaunchOffsetSeconds"/> of window 0 is 0 by construction).</summary>
        internal double FirstWindowBestMinusFlownSeconds { get; }

        internal MoonLaunchTiming(
            string launchMoon, double moonPeriodSeconds, double cadenceSeconds,
            double firstWindowBestMinusFlownSeconds)
        {
            LaunchMoon = launchMoon;
            MoonPeriodSeconds = moonPeriodSeconds;
            CadenceSeconds = cadenceSeconds;
            FirstWindowBestMinusFlownSeconds = firstWindowBestMinusFlownSeconds;
        }

        /// <summary>What window <paramref name="window"/>'s launch (and planet departure) adds to the
        /// even step <c>k * cadence</c>: at most one moon orbit either way, 0 for window 0. Pure.</summary>
        internal double LaunchOffsetSeconds(long window)
        {
            if (window == 0)
                return 0.0;
            double even = window * CadenceSeconds;
            double wholeOrbits = Math.Round((FirstWindowBestMinusFlownSeconds + even) / MoonPeriodSeconds);
            return wholeOrbits * MoonPeriodSeconds - even;
        }

        /// <summary>How far window <paramref name="window"/>'s planet departure is from the window's
        /// best one (positive: late), in +-half a moon orbit. Pure.</summary>
        internal double OffBestSeconds(long window)
            => LaunchOffsetSeconds(window) - FirstWindowBestMinusFlownSeconds;

        /// <summary>
        /// The newest window launched <paramref name="elapsedSeconds"/> after the first launch; false
        /// before the first. An offset is under one moon orbit and the cadence is longer than that
        /// (<see cref="MoonLaunchPlanner.Plan"/>), so only the even step's own window and its two
        /// neighbours can be the answer. Pure.
        /// </summary>
        internal bool TryResolveWindow(double elapsedSeconds, out long window)
        {
            window = 0;
            if (double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds) || elapsedSeconds < 0.0)
                return false;
            long even = (long)(elapsedSeconds / CadenceSeconds);
            for (long k = even + 1; k >= Math.Max(0L, even - 1); k--)
            {
                if (k * CadenceSeconds + LaunchOffsetSeconds(k) <= elapsedSeconds)
                {
                    window = k;
                    return true;
                }
            }
            return true;
        }

        /// <summary>The live UT of the first launch at or after <paramref name="nowUT"/>, for a unit
        /// whose window 0 launches at <paramref name="phaseAnchorUT"/>. Pure.</summary>
        internal double NextLaunchUT(double phaseAnchorUT, double nowUT)
        {
            if (!TryResolveWindow(nowUT - phaseAnchorUT, out long window))
                return phaseAnchorUT;
            double launchUT = phaseAnchorUT + (window * CadenceSeconds + LaunchOffsetSeconds(window));
            if (launchUT >= nowUT - 1e-6)
                return launchUT;
            window++;
            return phaseAnchorUT + (window * CadenceSeconds + LaunchOffsetSeconds(window));
        }

        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            return "moon launch: moon=" + LaunchMoon
                + " moonOrbit=" + MoonPeriodSeconds.ToString("F1", ic)
                + "s cadence=" + CadenceSeconds.ToString("F1", ic)
                + "s offBest0=" + OffBestSeconds(0).ToString("F1", ic)
                + "s maxOffBest=" + (MoonPeriodSeconds * 0.5).ToString("F1", ic) + "s";
        }
    }

    /// <summary>The recorded moon departure of a moon launch (<see cref="MoonLaunchPlanner.Classify"/>).</summary>
    internal struct MoonLaunchShape
    {
        /// <summary>True when the flight starts at a moon of the planet it leaves the Sun-side SOI of.</summary>
        public bool Found;
        /// <summary>Why not, or null: also null when the flight does not start at a moon at all.</summary>
        public string Reason;
        public string LaunchMoon;
        /// <summary>The recorded instant the ship is first in the planet's SOI.</summary>
        public double MoonExitUT;
        /// <summary>The re-aim plan read from the planet on (LaunchBody = the planet).</summary>
        public ReaimMissionPlan Plan;
    }

    internal static class MoonLaunchPlanner
    {
        internal const string DeclineRoute = "supply-route";
        internal const string DeclineEarlierFlight = "another-flight-starts-first";
        internal const string DeclineStation = "meets-a-station";
        internal const string DeclineTurningMoon = "launch-from-the-ground-of-a-turning-moon";
        internal const string DeclineSurface = "surface-part-at-";
        internal const string DeclineAirOrGround = "air-or-ground-part-after-the-moon";
        internal const string DeclineOtherBody = "timed-to-";
        internal const string DeclineSchedule = "no-schedule: ";

        /// <summary>
        /// Reads a vessel line's recorded orbit segments as a moon launch: a run at a moon, then that
        /// moon's planet, then a flight <see cref="ReaimClassifier.Classify"/> supports from the planet.
        /// Refused with a reason: a moon of a moon, a return to the launch moon, another moon before the
        /// Sun leg, and every reason the planet flight itself refuses with. A flight that does not start
        /// at a moon answers Found = false with a null reason. Pure.
        /// </summary>
        internal static MoonLaunchShape Classify(IReadOnlyList<OrbitSegment> lineSegments, IBodyInfo bodyInfo)
        {
            var shape = new MoonLaunchShape { MoonExitUT = double.NaN };
            if (lineSegments == null || bodyInfo == null)
                return shape;
            var segs = new List<OrbitSegment>(lineSegments.Count);
            for (int i = 0; i < lineSegments.Count; i++)
                if (!lineSegments[i].isPredicted && !string.IsNullOrEmpty(lineSegments[i].bodyName))
                    segs.Add(lineSegments[i]);
            if (segs.Count == 0)
                return shape;
            segs.Sort((a, b) => a.startUT.CompareTo(b.startUT));

            string moon = segs[0].bodyName;
            string planet = bodyInfo.ReferenceBodyName(moon);
            string star = string.IsNullOrEmpty(planet) ? null : bodyInfo.ReferenceBodyName(planet);
            if (string.IsNullOrEmpty(planet) || string.IsNullOrEmpty(star))
                return shape; // starts at a planet (or the star): not a moon launch
            shape.LaunchMoon = moon;
            if (!string.IsNullOrEmpty(bodyInfo.ReferenceBodyName(star)))
            {
                shape.Reason = "starts at a moon of a moon";
                return shape;
            }

            int first = 0;
            while (first < segs.Count && segs[first].bodyName == moon)
                first++;
            if (first >= segs.Count || segs[first].bodyName != planet)
            {
                shape.Reason = "never leaves the moon for its planet";
                return shape;
            }
            bool sunSeen = false;
            for (int i = first; i < segs.Count; i++)
            {
                string b = segs[i].bodyName;
                if (b == star)
                    sunSeen = true;
                if (b == moon)
                {
                    shape.Reason = "comes back to the launch moon";
                    return shape;
                }
                if (!sunSeen && b != planet)
                {
                    shape.Reason = "passes " + b + " before leaving the planet";
                    return shape;
                }
            }

            ReaimMissionPlan plan = ReaimClassifier.Classify(segs.GetRange(first, segs.Count - first), bodyInfo);
            if (!plan.Supported)
            {
                shape.Reason = plan.Reason;
                return shape;
            }
            shape.Found = true;
            shape.MoonExitUT = segs[first].startUT;
            shape.Plan = plan;
            return shape;
        }

        /// <summary>
        /// Why a moon launch keeps today's look, or null when it may be timed to the moon.
        /// <paramref name="constraints"/> are the mission's extracted timing constraints: a moon launch
        /// moves the launch by whole moon orbits and nothing else, so any other part that needs its own
        /// time (a landing, a station, a moon at the target, a ground launch from a moon that turns
        /// under the ship) declines. A ground launch from a moon that always shows its planet the same
        /// face turns with its orbit, so it is timed by the same whole orbits;
        /// <paramref name="groundLaunch"/> then says so, because the wait between that launch and the
        /// moon exit has to keep its recorded length. Pure.
        /// </summary>
        internal static string DecideDecline(
            bool isRouteMission, double spanStartUT, double lineStartUT,
            string launchMoon, string planet, string target,
            double moonPeriodSeconds, double moonRotationSeconds,
            IReadOnlyList<PhaseConstraint> constraints, out bool groundLaunch)
        {
            groundLaunch = false;
            if (isRouteMission)
                return DeclineRoute;
            if (spanStartUT < lineStartUT - 1.0)
                return DeclineEarlierFlight;
            if (constraints == null)
                return null;
            for (int i = 0; i < constraints.Count; i++)
            {
                PhaseConstraint c = constraints[i];
                if (c.Kind == ConstraintKind.VesselOrbital)
                    return DeclineStation;
                if (c.Kind == ConstraintKind.Rotation)
                {
                    if (c.BodyName != launchMoon)
                        return DeclineSurface + c.BodyName;
                    if (!TurnsWithItsOrbit(moonRotationSeconds, moonPeriodSeconds))
                        return DeclineTurningMoon;
                    groundLaunch = true;
                }
                else if (c.BodyName != launchMoon && c.BodyName != planet && c.BodyName != target)
                    return DeclineOtherBody + c.BodyName;
            }
            return null;
        }

        /// <summary>
        /// True when any member was recorded in air, near the ground or on it after
        /// <paramref name="moonExitUT"/>: such a part is drawn over a body's turning ground, which a
        /// launch moved by whole moon orbits does not line up (the timing constraints do not always
        /// name it). Pure.
        /// </summary>
        internal static bool HasAirOrGroundPartAfter(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, double moonExitUT)
        {
            for (int m = 0; m < memberIndices.Count; m++)
            {
                int idx = memberIndices[m];
                List<TrackSection> sections = idx >= 0 && idx < committed.Count
                    ? committed[idx]?.TrackSections : null;
                for (int t = 0; sections != null && t < sections.Count; t++)
                {
                    SegmentEnvironment env = sections[t].environment;
                    if (sections[t].endUT > moonExitUT + 1.0
                        && (env == SegmentEnvironment.Atmospheric || env == SegmentEnvironment.Approach
                            || env == SegmentEnvironment.SurfaceMobile
                            || env == SegmentEnvironment.SurfaceStationary))
                        return true;
                }
            }
            return false;
        }

        /// <summary>The one line a build logs about a flight that starts at a moon: timed to it, or not
        /// and why. Harness lanes match it, so the wording is a contract. Pure.</summary>
        internal static string FormatDecision(
            string mission, string moon, string planet, string target, double moonExitUT,
            string decline, MoonLaunchTiming timing)
        {
            var ic = CultureInfo.InvariantCulture;
            string head = "MissionLoopUnit: mission='" + mission + "' moon launch " + moon + "->"
                + (planet ?? "?") + "->" + (target ?? "?");
            return decline == null
                ? head + " TIMED to the moon (moonExit=" + moonExitUT.ToString("R", ic) + "): " + timing.Describe()
                : head + " keeps today's look: reason=" + decline;
        }

        /// <summary>True when the body's day equals its orbit (it keeps one face to its planet) to one
        /// part in a million, about 20 s over 20 Kerbin-Duna windows for the Mun. Pure.</summary>
        internal static bool TurnsWithItsOrbit(double rotationSeconds, double orbitSeconds)
        {
            double rot = Math.Abs(rotationSeconds);
            return orbitSeconds > 0.0 && rot > 0.0 && Math.Abs(rot - orbitSeconds) <= 1e-6 * orbitSeconds;
        }

        /// <summary>
        /// The schedule of a moon launch. Window j's best planet departure is the recorded one plus j
        /// synodic periods; the flown one is the nearest that keeps the moon exit a whole number of moon
        /// orbits from the recorded exit (the exact instant, no quantizing to the planet's day: nothing
        /// in the flight is fixed to the planet's ground). The first window is the first whose flown
        /// departure is at or after <paramref name="referenceUT"/>. The cadence is the smallest synodic
        /// multiple with room for the recorded span and one moon orbit, so a launch that slides by its
        /// offset never starts before the previous one has ended. <see cref="ReaimWindowPlanner.ReaimWindowSchedule.PhaseAnchorUT"/>
        /// already carries the loiter cuts. Pure.
        /// </summary>
        /// <param name="cutBeforeDepartureSeconds">All loiter-cut time before the planet departure.</param>
        /// <param name="cutAfterMoonExitSeconds">The part of it after the moon exit.</param>
        internal static ReaimWindowPlanner.ReaimWindowSchedule Plan(
            string launchMoon, double moonPeriodSeconds,
            double planetPeriodSeconds, double targetPeriodSeconds,
            double recordedDepartureUT, double recordedTofSeconds,
            double cutBeforeDepartureSeconds, double cutAfterMoonExitSeconds,
            double spanStartUT, double spanEndUT, double referenceUT)
        {
            ReaimWindowPlanner.ReaimWindowSchedule even = ReaimWindowPlanner.Plan(
                planetPeriodSeconds, targetPeriodSeconds, recordedDepartureUT, recordedTofSeconds,
                spanStartUT, spanEndUT, referenceUT);
            if (!even.Valid)
                return even;
            if (!(moonPeriodSeconds > 0.0) || double.IsInfinity(moonPeriodSeconds))
                return ReaimWindowPlanner.ReaimWindowSchedule.Invalid_("degenerate moon orbit period");
            if (!(cutBeforeDepartureSeconds >= 0.0) || !(cutAfterMoonExitSeconds >= 0.0)
                || !(spanEndUT > spanStartUT))
                return ReaimWindowPlanner.ReaimWindowSchedule.Invalid_("degenerate span or cuts");

            double synodic = even.SynodicPeriodSeconds;
            double cadence = Math.Max(1.0,
                Math.Ceiling((spanEndUT - spanStartUT + moonPeriodSeconds) / synodic - 1e-9)) * synodic;
            // The departure the recorded moon exit leads to once the parking after it is cut.
            double baseDepartureUT = recordedDepartureUT - cutAfterMoonExitSeconds;
            double j = Math.Max(0.0, Math.Floor((referenceUT - moonPeriodSeconds - recordedDepartureUT) / synodic));
            double flownUT, bestUT;
            do
            {
                bestUT = recordedDepartureUT + j * synodic;
                flownUT = baseDepartureUT
                    + Math.Round((bestUT - baseDepartureUT) / moonPeriodSeconds) * moonPeriodSeconds;
                j += 1.0;
            }
            while (flownUT < referenceUT);

            even.FirstDepartureUT = flownUT;
            even.CadenceSeconds = cadence;
            even.PhaseAnchorUT = flownUT - (recordedDepartureUT - spanStartUT) + cutBeforeDepartureSeconds;
            even.MoonLaunch = new MoonLaunchTiming(launchMoon, moonPeriodSeconds, cadence, bestUT - flownUT);
            return even;
        }
    }
}
