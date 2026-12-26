using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>What the stay cut planner decides for one looped mission, and the
    /// inputs it was decided from (<see cref="Matches"/>).</summary>
    internal sealed class MissionStayCutPlan
    {
        /// <summary>A recording the loop draws, and from when to when.</summary>
        internal struct DrawnRecording
        {
            public Recording Recording;
            public double StartUT;
            public double EndUT;
        }

        /// <summary>One stretch of docked time left out of the loop.</summary>
        internal struct Cut
        {
            public double StartUT;
            public double LengthSeconds;
            public double EndUT => StartUT + LengthSeconds;
        }

        /// <summary>A docked stay that is played as recorded, and why.</summary>
        internal struct KeptStay
        {
            public double DockUT;
            public double UndockUT;
            public string Reason;
            /// <summary>The recording the reason is about, null for the docked pair itself.</summary>
            public string RecordingId;
        }

        /// <summary>Sorted, apart, inside the span.</summary>
        public readonly List<Cut> Cuts = new List<Cut>();
        public readonly List<KeptStay> Kept = new List<KeptStay>();

        /// <summary>How many of <see cref="Cuts"/>, from the first on, lie before the mission leaves
        /// the ground: the loop starts that much later.</summary>
        public int LeadCuts;

        /// <summary>A body whose radius was not known when the plan was made; such a plan is never
        /// kept.</summary>
        public string MissingBody;

        internal bool Logged;
        internal List<BranchPoint> BranchPoints;
        internal int BranchPointCount;
        internal List<DrawnRecording> Drawn;

        /// <summary>True when the plan was made from these inputs.</summary>
        internal bool Matches(List<BranchPoint> branchPoints, List<DrawnRecording> drawn)
        {
            if (MissingBody != null || branchPoints.Count != BranchPointCount || drawn.Count != Drawn.Count
                || (!ReferenceEquals(branchPoints, BranchPoints) && !SameBranchPoints(branchPoints, BranchPoints)))
                return false;
            for (int i = 0; i < drawn.Count; i++)
            {
                if (!ReferenceEquals(drawn[i].Recording, Drawn[i].Recording)
                    || drawn[i].StartUT != Drawn[i].StartUT || drawn[i].EndUT != Drawn[i].EndUT)
                    return false;
            }
            return true;
        }

        // A mission with a merged Re-Fly is built from a view of its tree (MissionCountingFlight),
        // whose list, and whose copy of a branch point the Re-Fly touched, are new at every build.
        private static bool SameBranchPoints(List<BranchPoint> a, List<BranchPoint> b)
        {
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!ReferenceEquals(a[i], b[i])
                    && (a[i] == null || b[i] == null || a[i].Id != b[i].Id || a[i].UT != b[i].UT
                        || !SameIds(a[i].ParentRecordingIds, b[i].ParentRecordingIds)
                        || !SameIds(a[i].ChildRecordingIds, b[i].ChildRecordingIds)))
                    return false;
            }
            return true;
        }

        private static bool SameIds(List<string> a, List<string> b)
        {
            int count = a?.Count ?? 0;
            if (count != (b?.Count ?? 0))
                return false;
            for (int i = 0; i < count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                    return false;
            }
            return true;
        }
    }

    /// <summary>
    /// The docked time on the ground that a looped mission leaves out, about 10 s per stop staying
    /// (plan-route-instant-docks.md step 5, owner rulings O11 and 2026-12-19). Unlike a supply route a mission can
    /// draw several ships at once, so a stretch is left out only when EVERY ship the loop draws
    /// stands still on the ground from one end of it to the other: anything else would jump. The
    /// other rules are the route's (<see cref="GroundDockPause"/>, plan-one-wait-schedule.md 4.5):
    /// the rest of the mission stays on the ground, or everything before the stay did (then the loop
    /// starts later). Fail closed: any doubt keeps the stay as recorded, with a reason. A stay in
    /// orbit is always kept. Pure.
    /// </summary>
    internal static class MissionStayCuts
    {
        internal const string KeptNotDrawn = "not-drawn";
        internal const string KeptNoUndock = "no-undock";
        internal const string KeptShort = "short-stay";
        internal const string KeptOutsideRun = "outside-run";
        internal const string KeptOverlap = "overlaps-another-stay";
        internal const string KeptInFlight = "not-on-the-ground";
        internal const string KeptMoved = "moved-while-docked";
        internal const string KeptUnread = "movement-unread";
        internal const string KeptFlightAround = "flight-before-and-after";
        internal const string KeptOtherInFlight = "another-ship-in-flight";
        internal const string KeptOtherMoves = "another-ship-moves";
        internal const string KeptOtherComesOrGoes = "another-ship-comes-or-goes";
        internal const string KeptOtherUnread = "another-ship-unread";

        // An instant is inside a recording this close to its ends.
        private const double EdgeSeconds = 1e-3;

        // Recorded places say where a ship stood at an instant when one lies this near to it.
        private const double PlaceEdgeSeconds = 5.0;

        private const int MaxLoggedStays = 8;

        private sealed class Stay
        {
            public double DockUT;
            public double UndockUT;
            public BranchPoint Dock;
            public BranchPoint Undock;
            public HashSet<string> Keys;
            /// <summary>The stop on the ground this dock belongs to.</summary>
            public int Stop;
        }

        private enum Stood { Still, Moved, Flew, ComesOrGoes, Unread, Absent }

        /// <summary>The plan for a loop over [<paramref name="spanStartUT"/>,
        /// <paramref name="spanEndUT"/>] that draws <paramref name="drawn"/>, a flight tree with these
        /// recordings and branch points (the tree itself would pull this type into the type knot).
        /// Never null.</summary>
        internal static MissionStayCutPlan Plan(
            IDictionary<string, Recording> recordings, List<BranchPoint> branchPoints, List<MissionStayCutPlan.DrawnRecording> drawn,
            double spanStartUT, double spanEndUT, Func<string, double> bodyRadius)
        {
            var plan = new MissionStayCutPlan
            {
                BranchPoints = branchPoints,
                BranchPointCount = branchPoints.Count,
                Drawn = drawn,
            };
            List<Stay> stays = CollectStays(recordings, branchPoints);
            NumberStops(stays, recordings, drawn, bodyRadius);
            var stops = new GroundDockPause.Stops();
            double freeFromUT = spanStartUT;
            for (int i = 0; i < stays.Count; i++)
            {
                Stay stay = stays[i];
                string reason = Decide(stay, stops.KeepSeconds(stay.Stop), drawn, spanStartUT, spanEndUT, freeFromUT, bodyRadius,
                    out bool lead, out MissionStayCutPlan.Cut cut, out string recordingId, out string missingBody);
                if (missingBody != null)
                    plan.MissingBody = missingBody;
                stops.Stood(stay.Stop, stay.UndockUT - stay.DockUT - cut.LengthSeconds);
                if (reason != null)
                {
                    plan.Kept.Add(new MissionStayCutPlan.KeptStay
                    {
                        DockUT = stay.DockUT, UndockUT = stay.UndockUT, Reason = reason, RecordingId = recordingId
                    });
                    continue;
                }
                plan.Cuts.Add(cut);
                // Everything before a lead stay is on the ground, so the lead cuts come first.
                if (lead)
                    plan.LeadCuts = plan.Cuts.Count;
                freeFromUT = stay.UndockUT;
            }
            return plan;
        }

        // The pieces of one vessel's line that the optimizer cut apart share a key.
        internal static string KeyOf(Recording rec)
            => string.IsNullOrEmpty(rec.ChainId)
                ? rec.RecordingId
                : rec.ChainId + "/" + rec.ChainBranch.ToString(CultureInfo.InvariantCulture);

        // Every dock of the tree with the undock that ends it, in dock order. The docked pair is
        // followed over a switch of the flown vessel (a pair left alone and come back to); anything
        // else that ends its line leaves the stay without an undock.
        private static List<Stay> CollectStays(IDictionary<string, Recording> recordings, List<BranchPoint> branchPoints)
        {
            var stays = new List<Stay>();
            for (int i = 0; i < branchPoints.Count; i++)
            {
                BranchPoint dock = branchPoints[i];
                if (dock == null || dock.Type != BranchPointType.Dock || dock.ChildRecordingIds == null
                    || dock.ChildRecordingIds.Count == 0 || !TryKey(recordings, dock.ChildRecordingIds[0], out string key))
                    continue;
                var stay = new Stay
                {
                    DockUT = dock.UT, UndockUT = double.NaN, Dock = dock,
                    Keys = new HashSet<string>(StringComparer.Ordinal) { key }
                };
                double fromUT = dock.UT;
                while (true)
                {
                    BranchPoint end = FirstEndOf(recordings, branchPoints, key, fromUT);
                    if (end == null)
                        break;
                    if (end.Type == BranchPointType.Undock)
                    {
                        stay.UndockUT = end.UT;
                        stay.Undock = end;
                        break;
                    }
                    if (end.Type != BranchPointType.VesselSwitchContinuation
                        || end.ChildRecordingIds == null || end.ChildRecordingIds.Count != 1
                        || !TryKey(recordings, end.ChildRecordingIds[0], out key) || !stay.Keys.Add(key))
                        break;
                    fromUT = end.UT;
                }
                stays.Add(stay);
            }
            stays.Sort((a, b) => a.DockUT.CompareTo(b.DockUT));
            return stays;
        }

        // A dock belongs to the stop of the last dock before it that either ship took part in, when both
        // did, at the same place, and neither mined in between (GroundDockPause.SecondsPerStop). Any doubt
        // makes it a stop of its own, which only waits longer.
        private static void NumberStops(
            List<Stay> stays, IDictionary<string, Recording> recordings,
            List<MissionStayCutPlan.DrawnRecording> drawn, Func<string, double> bodyRadius)
        {
            for (int i = 0; i < stays.Count; i++)
            {
                stays[i].Stop = i;
                for (int j = i - 1; j >= 0; j--)
                {
                    List<Recording> halves = HalvesDockingAgain(recordings, stays[j], stays[i]);
                    if (halves.Count == 0)
                        continue;
                    if (halves.Count == 2 && SamePlace(stays[j], stays[i], drawn, bodyRadius)
                        && !Mined(recordings, halves, stays[j].UndockUT, stays[i].DockUT))
                        stays[i].Stop = stays[j].Stop;
                    break;
                }
            }
        }

        // The ships an undock set apart that take part in the later dock. A dock with one recorded side
        // names the other by its pid.
        private static List<Recording> HalvesDockingAgain(IDictionary<string, Recording> recordings, Stay before, Stay later)
        {
            var again = new List<Recording>();
            if (before.Undock?.ChildRecordingIds == null || !(before.UndockUT <= later.DockUT))
                return again;
            var sides = new List<Recording>();
            for (int i = 0; later.Dock.ParentRecordingIds != null && i < later.Dock.ParentRecordingIds.Count; i++)
            {
                if (recordings.TryGetValue(later.Dock.ParentRecordingIds[i] ?? "", out Recording side) && side != null)
                    sides.Add(side);
            }
            uint named = sides.Count < 2 ? later.Dock.TargetVesselPersistentId : 0;
            for (int i = 0; i < before.Undock.ChildRecordingIds.Count; i++)
            {
                if (recordings.TryGetValue(before.Undock.ChildRecordingIds[i] ?? "", out Recording half) && half != null
                    && (sides.Exists(side => IsSameVessel(side, half))
                        || (named != 0 && half.VesselPersistentId == named)))
                    again.Add(half);
            }
            return again;
        }

        private static bool IsSameVessel(Recording a, Recording b)
            => VesselLaunchIdentity.RecordingsShareLaunch(a, b)
                || VesselLaunchIdentity.GuidsPositivelySameIdentity(a.RecordedVesselGuid, b.RecordedVesselGuid);

        private static bool Mined(
            IDictionary<string, Recording> recordings, List<Recording> ships, double fromUT, double toUT)
        {
            foreach (Recording rec in recordings.Values)
            {
                if (rec != null && rec.MinedBetween(fromUT, toUT) && ships.Exists(ship => IsSameVessel(ship, rec)))
                    return true;
            }
            return false;
        }

        private static bool SamePlace(
            Stay before, Stay later, List<MissionStayCutPlan.DrawnRecording> drawn, Func<string, double> bodyRadius)
        {
            return TryPlace(before, before.UndockUT, drawn, out string bodyA, out double latA, out double lonA)
                && TryPlace(later, later.DockUT, drawn, out string bodyB, out double latB, out double lonB)
                && string.Equals(bodyA, bodyB, StringComparison.Ordinal)
                && LaunchAreaGeometry.SurfaceDistanceMeters(latA, lonA, latB, lonB, ReadRadius(bodyRadius, bodyA))
                    <= GroundDockPause.SamePlaceMeters;
        }

        // Where the docked pair stood at the recorded place nearest to an instant.
        private static bool TryPlace(
            Stay stay, double ut, List<MissionStayCutPlan.DrawnRecording> drawn,
            out string body, out double latitude, out double longitude)
        {
            body = null;
            latitude = longitude = double.NaN;
            double nearest = double.PositiveInfinity;
            for (int d = 0; d < drawn.Count; d++)
            {
                Recording rec = drawn[d].Recording;
                if (!stay.Keys.Contains(KeyOf(rec) ?? ""))
                    continue;
                if (body == null && rec.SurfacePos.HasValue)
                {
                    body = rec.SurfacePos.Value.body;
                    latitude = rec.SurfacePos.Value.latitude;
                    longitude = rec.SurfacePos.Value.longitude;
                }
                for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
                {
                    List<TrajectoryPoint> points = BodyFixedPoints(rec.TrackSections[i]);
                    for (int p = 0; points != null && p < points.Count; p++)
                    {
                        if (!(Math.Abs(points[p].ut - ut) < nearest))
                            continue;
                        nearest = Math.Abs(points[p].ut - ut);
                        body = points[p].bodyName;
                        latitude = points[p].latitude;
                        longitude = points[p].longitude;
                    }
                }
            }
            return body != null;
        }

        private static List<TrajectoryPoint> BodyFixedPoints(TrackSection section)
            => section.referenceFrame == ReferenceFrame.Absolute ? section.frames : section.bodyFixedFrames;

        private static bool TryKey(IDictionary<string, Recording> recordings, string recordingId, out string key)
        {
            key = null;
            if (recordingId == null || !recordings.TryGetValue(recordingId, out Recording rec) || rec == null)
                return false;
            key = KeyOf(rec);
            return key != null;
        }

        // The first branch point after fromUT that a piece with this key goes into.
        private static BranchPoint FirstEndOf(
            IDictionary<string, Recording> recordings, List<BranchPoint> branchPoints, string key, double fromUT)
        {
            BranchPoint first = null;
            for (int i = 0; i < branchPoints.Count; i++)
            {
                BranchPoint bp = branchPoints[i];
                if (bp?.ParentRecordingIds == null || !(bp.UT >= fromUT) || (first != null && bp.UT >= first.UT))
                    continue;
                for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
                {
                    if (TryKey(recordings, bp.ParentRecordingIds[p], out string parent)
                        && string.Equals(parent, key, StringComparison.Ordinal))
                    {
                        first = bp;
                        break;
                    }
                }
            }
            return first;
        }

        // Null with the cut set, or the reason the stay is played as recorded.
        private static string Decide(
            Stay stay, double keepSeconds, List<MissionStayCutPlan.DrawnRecording> drawn, double spanStartUT, double spanEndUT, double freeFromUT,
            Func<string, double> bodyRadius, out bool lead, out MissionStayCutPlan.Cut cut,
            out string recordingId, out string missingBody)
        {
            lead = false;
            cut = default;
            recordingId = null;
            missingBody = null;
            if (double.IsNaN(stay.UndockUT))
                return KeptNoUndock;
            double half = keepSeconds / 2.0;
            double start = stay.DockUT + half;
            double end = stay.UndockUT - half;
            if (!(end - start > GroundDockPause.MinCutSeconds))
                return KeptShort;
            if (!(start > spanStartUT && end < spanEndUT))
                return KeptOutsideRun;
            if (stay.DockUT < freeFromUT)
                return KeptOverlap;

            List<MissionStayCutPlan.DrawnRecording> pair =
                drawn.FindAll(piece => stay.Keys.Contains(KeyOf(piece.Recording) ?? ""));
            string body = null;
            switch (HowItStood(pair, start, end, bodyRadius, ref body, ref missingBody))
            {
                case Stood.Still: break;
                case Stood.Moved: return KeptMoved;
                case Stood.Flew: return KeptInFlight;
                case Stood.Unread: return KeptUnread;
                default: return KeptNotDrawn;
            }
            string another = AnotherShip(drawn, stay.Keys, start, end, bodyRadius, out recordingId, ref missingBody);
            if (another != null)
                return another;
            if (!OnTheGround(drawn, end, double.PositiveInfinity, body))
            {
                if (!OnTheGround(drawn, double.NegativeInfinity, start, body))
                    return KeptFlightAround;
                lead = true;
            }
            cut = new MissionStayCutPlan.Cut { StartUT = start, LengthSeconds = end - start };
            return null;
        }

        /// <summary>
        /// Why a stretch of docked time cannot be left out for the sake of a drawn ship that is not the docked
        /// pair (<paramref name="pairKeys"/>, <see cref="KeyOf"/>): it moves, flies, comes or goes meanwhile, or
        /// cannot be read. Null when every other ship is not there or stands still, for supply routes too.
        /// </summary>
        internal static string AnotherShip(
            List<MissionStayCutPlan.DrawnRecording> drawn, ICollection<string> pairKeys, double startUT, double endUT,
            Func<string, double> bodyRadius, out string recordingId, ref string missingBody)
        {
            recordingId = null;
            var lines = new Dictionary<string, List<MissionStayCutPlan.DrawnRecording>>(StringComparer.Ordinal);
            for (int i = 0; i < drawn.Count; i++)
            {
                string key = KeyOf(drawn[i].Recording) ?? "";
                if (pairKeys.Contains(key))
                    continue;
                if (!lines.TryGetValue(key, out List<MissionStayCutPlan.DrawnRecording> line))
                    lines[key] = line = new List<MissionStayCutPlan.DrawnRecording>();
                line.Add(drawn[i]);
            }
            foreach (KeyValuePair<string, List<MissionStayCutPlan.DrawnRecording>> line in lines)
            {
                string otherBody = null;
                Stood stood = HowItStood(line.Value, startUT, endUT, bodyRadius, ref otherBody, ref missingBody);
                if (stood == Stood.Absent || stood == Stood.Still)
                    continue;
                recordingId = line.Value[0].Recording.RecordingId;
                return stood == Stood.Moved ? KeptOtherMoves
                    : stood == Stood.Flew ? KeptOtherInFlight
                    : stood == Stood.ComesOrGoes ? KeptOtherComesOrGoes
                    : KeptOtherUnread;
            }
            return null;
        }

        // Whether one ship is at the same place, on the ground, at both ends of a stretch and all
        // the way between.
        private static Stood HowItStood(
            List<MissionStayCutPlan.DrawnRecording> line, double startUT, double endUT, Func<string, double> bodyRadius,
            ref string body, ref string missingBody)
        {
            bool any = false, atStart = false, atEnd = false;
            double offGround = 0.0;
            var places = new List<TrajectoryPoint>();
            SurfacePosition? parked = null;
            for (int d = 0; d < line.Count; d++)
            {
                Recording rec = line[d].Recording;
                if (!(line[d].EndUT > startUT + EdgeSeconds && line[d].StartUT < endUT - EdgeSeconds))
                    continue;
                any = true;
                atStart |= line[d].StartUT <= startUT + EdgeSeconds;
                atEnd |= line[d].EndUT >= endUT - EdgeSeconds;
                for (int i = 0; rec.OrbitSegments != null && i < rec.OrbitSegments.Count; i++)
                {
                    if (rec.OrbitSegments[i].endUT > startUT && rec.OrbitSegments[i].startUT < endUT)
                        return Stood.Flew;
                }
                bool sections = false;
                for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
                {
                    TrackSection s = rec.TrackSections[i];
                    List<TrajectoryPoint> fixedPoints = BodyFixedPoints(s);
                    if (s.endUT > startUT && s.startUT < endUT)
                    {
                        sections = true;
                        if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                            return Stood.Flew;
                        if (s.environment != SegmentEnvironment.SurfaceMobile
                            && s.environment != SegmentEnvironment.SurfaceStationary)
                            offGround += Math.Min(s.endUT, endUT) - Math.Max(s.startUT, startUT);
                        if (fixedPoints == null || fixedPoints.Count == 0)
                            return Stood.Unread;
                    }
                    if (fixedPoints != null)
                        AddPlaces(fixedPoints, startUT, endUT, places);
                }
                if (sections)
                    continue;
                // A background vessel that never moved keeps one place and no sections.
                if (!rec.SurfacePos.HasValue || parked.HasValue)
                    return Stood.Unread;
                parked = rec.SurfacePos;
            }
            if (!any)
                return Stood.Absent;
            if (!atStart || !atEnd)
                return Stood.ComesOrGoes;
            if (offGround > GroundDockPause.GrazeToleranceSeconds)
                return Stood.Flew;
            if (parked.HasValue && places.Count == 0)
            {
                body = parked.Value.body;
                return Stood.Still;
            }
            return parked.HasValue ? Stood.Unread : Measure(places, startUT, endUT, bodyRadius, ref body, ref missingBody);
        }

        // The recorded places from the last at or before startUT to the first at or after endUT.
        private static void AddPlaces(
            List<TrajectoryPoint> points, double startUT, double endUT, List<TrajectoryPoint> into)
        {
            int first = 0;
            while (first + 1 < points.Count && points[first + 1].ut <= startUT)
                first++;
            for (int i = first; i < points.Count; i++)
            {
                into.Add(points[i]);
                if (points[i].ut >= endUT)
                    break;
            }
        }

        private static Stood Measure(
            List<TrajectoryPoint> places, double startUT, double endUT, Func<string, double> bodyRadius,
            ref string body, ref string missingBody)
        {
            places.SortCounted((a, b) => a.ut.CompareTo(b.ut));
            int first = 0;
            while (first + 1 < places.Count && places[first + 1].ut <= startUT)
                first++;
            if (places.Count == 0 || places[first].ut > startUT + PlaceEdgeSeconds
                || places[places.Count - 1].ut < endUT - PlaceEdgeSeconds)
                return Stood.Unread;
            body = places[first].bodyName;
            double radius = ReadRadius(bodyRadius, body);
            if (!(radius > 0.0))
            {
                missingBody = body ?? "";
                return Stood.Unread;
            }
            for (int i = first + 1; i < places.Count; i++)
            {
                if (!string.Equals(places[i].bodyName, body, StringComparison.Ordinal))
                    return Stood.Flew;
                double ground = LaunchAreaGeometry.SurfaceDistanceMeters(places[first].latitude, places[first].longitude,
                    places[i].latitude, places[i].longitude, radius);
                double height = places[i].altitude - places[first].altitude;
                double metres = Math.Sqrt(ground * ground + height * height);
                double degrees = GroundDockPause.AngleDegrees(places[first].rotation, places[i].rotation);
                if (double.IsNaN(metres) || double.IsNaN(degrees))
                    return Stood.Unread;
                if (metres > GroundDockPause.MaxMovementMeters || degrees > GroundDockPause.MaxTurnDegrees)
                    return Stood.Moved;
                if (places[i].ut >= endUT)
                    break;
            }
            return Stood.Still;
        }

        private static double ReadRadius(Func<string, double> bodyRadius, string body)
        {
            try
            {
                return bodyRadius(body);
            }
            catch (Exception)
            {
                // No live game yet (the body list is not up): unknown, asked again at the next build.
                return double.NaN;
            }
        }

        // True when nothing the loop draws between these instants was in space, in orbit (a
        // predicted fall included) or at another body, and every recording there says so.
        private static bool OnTheGround(List<MissionStayCutPlan.DrawnRecording> drawn, double fromUT, double toUT, string body)
        {
            for (int d = 0; d < drawn.Count; d++)
            {
                double from = Math.Max(fromUT, drawn[d].StartUT);
                double to = Math.Min(toUT, drawn[d].EndUT);
                if (!(to > from + EdgeSeconds))
                    continue;
                Recording rec = drawn[d].Recording;
                for (int i = 0; rec.OrbitSegments != null && i < rec.OrbitSegments.Count; i++)
                {
                    if (rec.OrbitSegments[i].endUT > from && rec.OrbitSegments[i].startUT < to)
                        return false;
                }
                bool told = false;
                for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
                {
                    TrackSection s = rec.TrackSections[i];
                    if (!(s.endUT > from && s.startUT < to))
                        continue;
                    told = true;
                    if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint
                        || s.environment == SegmentEnvironment.ExoBallistic
                        || s.environment == SegmentEnvironment.ExoPropulsive)
                        return false;
                    List<TrajectoryPoint> fixedPoints = BodyFixedPoints(s);
                    if (fixedPoints != null && fixedPoints.Count > 0
                        && !string.Equals(fixedPoints[0].bodyName, body, StringComparison.Ordinal))
                        return false;
                }
                if (!told && !(rec.SurfacePos.HasValue
                    && string.Equals(rec.SurfacePos.Value.body, body, StringComparison.Ordinal)))
                    return false;
            }
            return true;
        }

        /// <summary>One line: <c>Docked stays of the loop: mission=... run=... cuts=N cut=...
        /// shortRun=... [start..end] kept=K [dock..undock reason recording]</c>. InvariantCulture.</summary>
        internal static string FormatLogLine(
            string missionName, double spanStartUT, double spanEndUT, MissionStayCutPlan plan)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            double run = spanEndUT - spanStartUT;
            double cut = 0.0;
            for (int i = 0; i < plan.Cuts.Count; i++)
                cut += plan.Cuts[i].LengthSeconds;
            var sb = new StringBuilder();
            sb.Append("Docked stays of the loop: mission='").Append(missionName).Append("' run=")
                .Append(run.ToString("0.###", ic)).Append(" cuts=").Append(plan.Cuts.Count.ToString(ic))
                .Append(" cut=").Append(cut.ToString("0.###", ic))
                .Append(" shortRun=").Append((run - cut).ToString("0.###", ic))
                .Append(" lead=").Append(plan.LeadCuts.ToString(ic));
            for (int i = 0; i < plan.Cuts.Count && i < MaxLoggedStays; i++)
                sb.Append(" [").Append(plan.Cuts[i].StartUT.ToString("0.###", ic)).Append("..")
                    .Append(plan.Cuts[i].EndUT.ToString("0.###", ic)).Append(']');
            sb.Append(" kept=").Append(plan.Kept.Count.ToString(ic));
            for (int i = 0; i < plan.Kept.Count && i < MaxLoggedStays; i++)
            {
                MissionStayCutPlan.KeptStay k = plan.Kept[i];
                sb.Append(" [").Append(k.DockUT.ToString("0.###", ic)).Append("..")
                    .Append(k.UndockUT.ToString("0.###", ic)).Append(' ').Append(k.Reason);
                if (k.RecordingId != null)
                    sb.Append(" rec=").Append(k.RecordingId);
                sb.Append(']');
            }
            if (plan.MissingBody != null)
                sb.Append(" (body not known yet: ").Append(plan.MissingBody).Append(')');
            return sb.ToString();
        }
    }
}
