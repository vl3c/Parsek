using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // The way in to a real station for each launch to another planet, or of a flight whose launches are searched for
    // (StationArriveSlide): no coast is aimed there, and read here for the same reason as the coast after an undock.
    internal sealed partial class BesideStationPaths
    {
        private sealed class AimedArrival
        {
            internal LoopStationApproachPlan Plan;
            internal StationArriveSlide Slide;
            // What of it is in the ship's recordings before the one it docks in, by recording id.
            internal Dictionary<string, StationArriveSlide> Earlier;
            internal LiveStation Seen;
            internal BodyRotation Rotation;
            // Live times: when it begins to slide (the dock where it does not), the dock, and when it was made.
            internal double FromUT = double.NaN, DockUT = double.NaN, MadeUT = double.NaN;
            // The recorded time the ship is back on its own path from the station it left before; -Infinity without one.
            internal double LeftUntilUT = double.NegativeInfinity;
        }

        // For the speed of a ship at its dock, which is its station's.
        private const double AtTheDockSeconds = 20.0;

        private readonly Dictionary<(string id, double launchUT), AimedArrival> arrivals = new Dictionary<(string id, double launchUT), AimedArrival>();

        /// <summary>Whether row <paramref name="index"/> docks with a real station that no coast is aimed at, or is an earlier recording
        /// of the ship that does, so that a launch may slide over to it there (<see cref="ArrivalOf"/>).</summary>
        internal bool ArrivesAtAStation(in GhostPlaybackLogic.LoopUnit unit, int index)
            => ApproachWithoutACoast(unit, index) != null || DocksAfter(unit, index) >= 0;

        // The row the ship of row `index`, which docks nowhere, comes to such a station in; -1 for none.
        private int DocksAfter(in GhostPlaybackLogic.LoopUnit unit, int index)
        {
            if (!(unit.IsReaim || unit.DrawsEachLaunch) || unit.MemberIndices == null || rows == null || index < 0 || index >= rows.Count)
                return -1;
            int at = index;
            for (int i = 0; i < MostLaterRows && at >= 0 && unit.StationApproachOf(at) == null; i++)
                at = NextOf(unit, at);
            return at != index && ApproachWithoutACoast(unit, at) != null ? at : -1;
        }

        private LoopStationApproachPlan ApproachWithoutACoast(in GhostPlaybackLogic.LoopUnit unit, int index)
        {
            if (!(unit.IsReaim || unit.DrawsEachLaunch) || GhostPlaybackLogic.UnitMemberOverlaps(unit)
                || rows == null || index < 0 || index >= rows.Count || rows[index] == null)
                return null;
            LoopStationApproachPlan plan = unit.StationApproachOf(index);
            return plan != null && plan.Mode == StationApproachMode.LiveApproach && plan.Coast == null && !plan.AsRecorded
                && plan.DockUT >= plan.MeetingUT ? plan : null;
        }

        private StationArriveSlide ArrivalOf(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, double liveUT, long copyCycle)
        {
            if (aiming)
                return null;
            LoopStationApproachPlan plan = ApproachWithoutACoast(unit, index);
            if (plan != null)
                return AimedArrivalOf(units, index, unit, plan, liveUT, copyCycle)?.Slide;
            int docks = DocksAfter(unit, index);
            StationArriveSlide slide = null;
            return docks >= 0 && AimedArrivalOf(units, docks, unit, ApproachWithoutACoast(unit, docks), liveUT, copyCycle)
                ?.Earlier?.TryGetValue(rows[index].RecordingId, out slide) == true ? slide : null;
        }

        // The same object for the same launch, as the leaves are.
        private AimedArrival AimedArrivalOf(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, LoopStationApproachPlan plan,
            double liveUT, long copyCycle)
        {
            if (plan == null || !GhostPlaybackLogic.TryResolveCycle(unit, liveUT, copyCycle, out long cycle)
                || (double.IsNaN(liveUT) && copyCycle == GhostPlaybackLogic.PrimaryCopyCycle))
                return null;
            double launchUT = unit.Launches.LaunchUT(cycle);
            if (double.IsNaN(launchUT))
                return null;
            (string, double) key = (rows[index].RecordingId, launchUT);
            bool known = arrivals.TryGetValue(key, out AimedArrival arrival) && ReferenceEquals(arrival.Plan, plan);
            // One that is on its way is told as it is drawn.
            if (ahead != null && !(known && aheadNowUT >= arrival.FromUT && arrival.MadeUT >= arrival.FromUT))
                return ArrivalAhead(units, index, unit, plan, cycle, launchUT);
            if (known && (ahead != null || !IsDue(arrival, liveUT)))
                return arrival;
            double leftUntilUT = LeftUntilUT(units, index, unit, liveUT, copyCycle);
            if (known && leftUntilUT == arrival.LeftUntilUT && Stands(arrival, liveUT))
                return arrival;
            aiming = true;
            try
            {
                arrival = new AimedArrival { Plan = plan, MadeUT = liveUT, LeftUntilUT = leftUntilUT };
                LogArrival(rows[index].RecordingId, launchUT, arrival, SlideIn(units, index, unit, cycle, launchUT, arrival));
            }
            finally
            {
                aiming = false;
            }
            if (arrivals.Count >= LeavesKept && !arrivals.ContainsKey(key))
                arrivals.Clear();
            arrivals[key] = arrival;
            return arrival;
        }

        // While a list of launches to come is read (ReadAhead).
        private Dictionary<(string id, double launchUT, object launches), AimedArrival> aheadArrivals;

        private AimedArrival ArrivalAhead(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, LoopStationApproachPlan plan, long cycle, double launchUT)
        {
            (string, double, object) key = (rows[index].RecordingId, launchUT, unit.Launches);
            if (aheadArrivals.TryGetValue(key, out AimedArrival arrival))
                return arrival;
            arrival = new AimedArrival { Plan = plan, MadeUT = aheadNowUT, LeftUntilUT = LeftUntilUT(units, index, unit, aheadNowUT, cycle) };
            aiming = true;
            try
            {
                SlideIn(units, index, unit, cycle, launchUT, arrival);
            }
            finally
            {
                aiming = false;
            }
            return aheadArrivals[key] = arrival;
        }

        /// <summary>How launch <paramref name="cycle"/> will slide over to its station in row <paramref name="index"/>
        /// (<see cref="ArrivalOf"/>), within <see cref="ReadAhead"/>. Null for one that does not.</summary>
        internal StationArriveSlide TellArrival(GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, long cycle)
            => ahead == null ? null : ArrivalOf(units, index, unit, aheadNowUT, cycle);

        private double LeftUntilUT(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, double liveUT, long copyCycle)
        {
            for (int i = 0; i < MostLaterRows && index >= 0; i++)
            {
                if (LeavesAStation(index))
                    return AimedLeaveOf(units, index, unit, liveUT, copyCycle)?.Coast?.JoinUT ?? double.NegativeInfinity;
                index = BeforeOf(unit, index);
            }
            return double.NegativeInfinity;
        }

        // Looked at again now and then while it is ahead, and as the ship begins. From there on it is on its way.
        private static bool IsDue(AimedArrival arrival, double liveUT)
        {
            if (double.IsNaN(liveUT) || double.IsNaN(arrival.DockUT))
                return false;
            return double.IsNaN(arrival.MadeUT) || liveUT < arrival.MadeUT
                || (arrival.MadeUT < arrival.FromUT && (liveUT >= arrival.FromUT || liveUT - arrival.MadeUT >= RenewSeconds));
        }

        private bool Stands(AimedArrival arrival, double liveUT)
        {
            if (arrival.Rotation.BodyName == null)
                return true;
            LiveStation now = ReadStation(arrival.Plan.StationPid, arrival.Plan.StationGuid, arrival.Rotation, liveUT, byId: false);
            if (now.Found != arrival.Seen.Found || (now.Found && !((now.Orbit.GetPositionAtUT(arrival.DockUT)
                    - arrival.Seen.Orbit.GetPositionAtUT(arrival.DockUT)).magnitude <= (liveUT < arrival.FromUT ? KeptMeters : StepMeters))))
                return false;
            arrival.MadeUT = liveUT;
            return true;
        }

        private string SlideIn(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, long cycle, double launchUT, AimedArrival arrival)
        {
            Recording rec = rows[index];
            LoopStationApproachPlan plan = arrival.Plan;
            double meets = plan.MeetingUT;
            if (!TryReadClock(unit, cycle, launchUT, meets, out double offset) || !KeepsTheClock(unit, cycle, plan.DockUT - SameClockSeconds, offset))
                return "it waits on the way in";
            arrival.FromUT = arrival.DockUT = plan.DockUT + offset;
            if (!GhostPlaybackLogic.LaunchMeetsStation(unit, plan, meets + offset))
                return "this launch does not meet the station";
            if (!TryReadTheDock(rec, plan, out Piece piece, out List<double> times))
                return "too few samples at the dock";
            Setting s = Read(units, index, unit, rec, piece, liveUT: meets + offset, atUT: meets, offset: offset, copy: false, before: null);
            arrival.Rotation = s.Rotation;
            arrival.Seen = s.Met;
            if (!s.Met.Found || s.Circling != null)
                return "no real station to come to";
            // On an approach the ship is drawn at its frame's own time.
            double clockUT = meets;
            for (int i = 0; i < 3; i++)
                clockUT = meets - GhostPlaybackEngine.ResolveStationApproachFrame(unit, index, clockUT + offset, clockUT).SkewSeconds;

            Recording flown = GhostPlaybackLogic.TryGetAimedLaunch(unit, meets + offset, cycle, out IAimedLaunch aim, out double aimedOffset, out _)
                ? aim.DrawnRecording(rec, aimedOffset) : rec;
            TrajectoryMath.AxisTurn asRecorded = StationLeaveCoast.SampleTurnBetween(
                rec.TrackSections, flown.TrackSections, meets, plan.DockUT, s.Rotation).Inverse();
            var then = new Vector3d[3];
            for (int i = 0; i < 3; i++)
                if (!TryStationThen(rec, piece, s, times[i], out then[i]))
                    return "too few samples at the dock";
            if (!TryOrbitThrough(times, then, s.Rotation.GravParameter, out TwoBodyOrbit was)
                || !TryStationNow(s, s.Met, meets, clockUT - meets, out Vector3d place, out Vector3d speed)
                || !TwoBodyOrbit.TryCreate(asRecorded.Rotate(place), asRecorded.Rotate(speed), s.Rotation.GravParameter, meets, out TwoBodyOrbit now))
                return "the station's orbit does not propagate";
            var ask = new StationArriveSlide.Ask
            {
                Ship = rec, Orbits = rec.OrbitSegments, Body = s.Rotation, Then = was, Now = now,
                MeetingUT = meets, ArrivesUT = plan.HandOverEndUT > meets ? plan.HandOverEndUT : meets, DockUT = plan.DockUT,
                LowestRadius = s.Met.LowestRadius,
            };
            // Where the launch flies an orbit of its own, that is the one it slides over from.
            var drawn = new List<List<OrbitSegment>>();
            List<Recording> earlier = EarlierRows(unit, index, arrival.LeftUntilUT, ref ask);
            for (int i = index, n = 0; n <= earlier.Count; i = BeforeOf(unit, i), n++)
                drawn.Add(GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                    i, rows[i].RecordingId, rows[i].OrbitSegments, Math.Min(meets, rows[i].EndUT) + offset, units, out _, cycle));
            string reason;
            TrajectoryMath.AxisTurn? turned;
            do
            {
                ask.NotBeforeUT = FirstOnTheClock(unit, cycle, ask.NotBeforeUT, meets, offset);
                arrival.Slide = StationArriveSlide.TryMake(ask, out reason);
                turned = arrival.Slide?.TurnAtItsEnd(drawn[0]);
                arrival.Slide = arrival.Slide?.On(drawn[0], turned);
            }
            while (arrival.Slide != null && !TryGoBack(arrival, earlier, drawn, turned, ref ask));
            if (arrival.Slide == null)
                return reason ?? "the launch flies another orbit";
            arrival.FromUT = arrival.Slide.FromUT + offset;
            return arrival.Slide.Describe();
        }

        // The ship's recordings before the one it docks in that a slide may begin in, the latest first, and from when on it may, in `ask`.
        // None before something left the ship, or from another body.
        private List<Recording> EarlierRows(in GhostPlaybackLogic.LoopUnit unit, int index, double leftUntilUT, ref StationArriveSlide.Ask ask)
        {
            var earlier = new List<Recording>();
            double wantedUT = StationArriveSlide.WantedFromUT(ask);
            ask.NotBeforeUT = Math.Max(leftUntilUT, OwnPathFromUT(unit, index, rows[index], ask.MeetingUT, ask.Then, ask.Body));
            for (int at = index; earlier.Count < MostLaterRows && ask.NotBeforeUT > wantedUT && !(ask.NotBeforeUT > rows[at].StartUT + SameClockSeconds);)
            {
                at = BeforeOf(unit, at);
                if (at < 0 || PartsAtItsEnd(rows[at]))
                    break;
                double fromUT = Math.Max(leftUntilUT, OwnPathFromUT(unit, at, rows[at], rows[at].EndUT, ask.Then, ask.Body));
                if (!(fromUT < rows[at].EndUT))
                    break;
                ask.NotBeforeUT = fromUT;
                earlier.Add(rows[at]);
            }
            return earlier;
        }

        // The slide in the recordings before. False where one cannot be moved: it then begins after that one.
        private static bool TryGoBack(
            AimedArrival arrival, List<Recording> earlier, List<List<OrbitSegment>> drawn, TrajectoryMath.AxisTurn? turned, ref StationArriveSlide.Ask ask)
        {
            arrival.Earlier = null;
            for (int i = 0; i < earlier.Count && earlier[i].EndUT > arrival.Slide.FromUT; i++)
            {
                StationArriveSlide slide = arrival.Slide.In(earlier[i]);
                // Its end is where the next one begins, which tells it by a longer stretch.
                slide = slide?.On(drawn[i + 1], turned ?? slide.TurnAtItsEnd(drawn[i + 1]));
                if (slide == null)
                {
                    ask.NotBeforeUT = earlier[i].EndUT;
                    return false;
                }
                (arrival.Earlier = arrival.Earlier ?? new Dictionary<string, StationArriveSlide>(StringComparer.Ordinal))[earlier[i].RecordingId] = slide;
            }
            return true;
        }

        // What the ship was recorded with beside the station, and three sample times of it; or its own samples at the dock, where
        // it has the station's place and speed.
        private bool TryReadTheDock(Recording rec, LoopStationApproachPlan plan, out Piece piece, out List<double> times)
        {
            foreach (Piece p in PiecesOf(rec, plan).List ?? new List<Piece>())
                if (p.Approach != null && p.EndUT >= plan.DockUT - AtTheDockSeconds && TryThreeTimes(SamplesOf(rec, p), p.StartUT, Math.Min(p.EndUT, plan.DockUT), out times))
                {
                    piece = p;
                    return true;
                }
            piece = null;
            times = null;
            for (int k = (rec.TrackSections?.Count ?? 0) - 1; k >= 0; k--)
            {
                TrackSection s = rec.TrackSections[k];
                List<TrajectoryPoint> samples = s.referenceFrame == ReferenceFrame.Relative ? s.bodyFixedFrames
                    : s.referenceFrame == ReferenceFrame.Absolute ? s.frames : null;
                if (s.startUT > plan.DockUT || samples == null || samples.Count == 0
                    || !TryThreeTimes(samples, s.startUT, Math.Min(s.endUT, plan.DockUT), out times))
                    continue;
                s.bodyFixedFrames = samples;
                piece = new Piece
                {
                    Sections = new List<TrackSection> { s }, Index = 0, OwnIndex = k, Absolute = s.referenceFrame == ReferenceFrame.Absolute,
                    TurnedRound = true, Approach = plan, StartUT = s.startUT, EndUT = s.endUT, FarthestMeters = double.NaN,
                };
                return times[2] >= plan.DockUT - AtTheDockSeconds;
            }
            return false;
        }

        // Where the station was; the ship's own place where the recording has it at the dock alone.
        private static bool TryStationThen(Recording rec, Piece piece, in Setting s, double ut, out Vector3d stored)
        {
            stored = Vector3d.zero;
            if (!TryOwnPlace(SamplesOf(rec, piece), ut, s, default(BodyFixedTurn), out Vector3d ship, out Quaternion attitude))
                return false;
            if (!double.IsNaN(piece.FarthestMeters))
            {
                if (!LoopStationAnchor.TryInterpolateRelativeOffset(
                        piece.Sections[piece.Index].frames, ut, out Vector3d offset, out Quaternion relative))
                    return false;
                ship = AnchorOf(ship, attitude, offset, relative, out _);
            }
            stored = Lift(ship, ut, s, default(BodyFixedTurn));
            return true;
        }

        // From when on the ship is on a path of its own round the station's body: alone, and high enough to be moved.
        private double OwnPathFromUT(
            in GhostPlaybackLogic.LoopUnit unit, int index, Recording rec, double meetsUT, in TwoBodyOrbit station, in BodyRotation body)
        {
            double from = unit.MemberStartUT(index, rec.StartUT);
            Recording of = rec.ShipRowOf ?? rec;
            from = Math.Max(from, StationApproachCoast.LastPartingUT(of, meetsUT, TreeOf(of.RecordingId)));
            double lowest = Math.Min(LowestSlideMeters, LowestSlideShare * (station.GetPositionAtUT(meetsUT).magnitude - body.Radius));
            foreach (OrbitSegment o in rec.OrbitSegments ?? new List<OrbitSegment>())
                if (o.startUT < meetsUT && !string.Equals(o.bodyName, body.BodyName, StringComparison.Ordinal))
                    from = Math.Max(from, Math.Min(o.endUT, meetsUT));
            foreach (TrackSection s in rec.TrackSections ?? new List<TrackSection>())
            {
                List<TrajectoryPoint> samples = s.referenceFrame == ReferenceFrame.Relative ? s.bodyFixedFrames : s.frames;
                for (int i = 0; samples != null && i < samples.Count; i++)
                    if (samples[i].ut > from && samples[i].ut < meetsUT && (samples[i].altitude < lowest
                            || !string.Equals(samples[i].bodyName, body.BodyName, StringComparison.Ordinal)))
                        from = samples[i].ut;
            }
            return from;
        }

        // The first recorded time from fromUT on after which the launch neither waits nor cuts anything until untilUT.
        private static double FirstOnTheClock(in GhostPlaybackLogic.LoopUnit unit, long cycle, double fromUT, double untilUT, double offset)
        {
            if (!(fromUT < untilUT) || KeepsTheClock(unit, cycle, fromUT, offset))
                return fromUT;
            double lo = fromUT, hi = untilUT;
            for (int i = 0; i < 60 && hi - lo > SameClockSeconds; i++)
            {
                double mid = lo + (hi - lo) * 0.5;
                if (KeepsTheClock(unit, cycle, mid, offset))
                    hi = mid;
                else
                    lo = mid;
            }
            return hi + BeforeWaitSeconds;
        }

        private static void LogArrival(string recordingId, double launchUT, AimedArrival arrival, string outcome)
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.InfoRateLimited(LoopStationAnchor.Tag, "arrive" + LeaveLogKey(recordingId, launchUT, outcome),
                $"way in to the station: rec={recordingId} launch={launchUT.ToString("F1", ic)} dock={arrival.DockUT.ToString("F1", ic)} "
                + $"stationPid={arrival.Plan.StationPid.ToString(ic)} "
                + (arrival.Slide == null ? "" : $"gap={arrival.Slide.GapMeters.ToString("F0", ic)}m ") + outcome, 60.0);
        }
    }
}
