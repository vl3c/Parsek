using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Puts the logged drives of unloaded ships (<see cref="AwayDriveLog"/>) into a tree that is
    /// about to be committed (docs/dev/mod-compatibility-notes.md, "BonVoyage"):
    /// <list type="bullet">
    /// <item>a visit that flies a committed ship on starts where the drive ended, so the drive
    /// becomes a recording of its own between the two: the committed one is not changed, the
    /// visit starts where it did, and the drive goes when the visit goes. It reaches from the one
    /// to the other, the ship standing before and after the drive: a drive has no end spawn that a
    /// later flight could own, so no hold would keep its ghost past its end;</item>
    /// <item>a drive inside a recording that is not committed yet (the ship drove off while the
    /// player flew another one of the same flight) fills the hole in that recording.</item>
    /// </list>
    /// Only what the commit covers leaves the log, and only after the commit went through.
    /// </summary>
    internal static class AwayDriveInsert
    {
        /// <summary>A ship that moved less than this did not drive (about 10 m on Kerbin).</summary>
        internal const double MovedDegrees = 1e-3;
        /// <summary>A visit that starts this soon after the last logged step found the ship still driving.</summary>
        internal const double StillDrivingSeconds = 60.0;
        private const double SameInstantSeconds = 0.01;
        /// <summary>A nose this close to straight up (cosine) names no direction of travel.</summary>
        private const float NoseTooSteep = 0.8f;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>What a commit takes out of the log once it went through.</summary>
        internal struct Covered
        {
            public string Guid;
            public double UpToUT;
        }

        /// <summary>
        /// Adds every drive <paramref name="tree"/> has room for. <paramref name="committed"/> is the
        /// committed tree of the same id, null for a new flight: a recording it holds keeps its
        /// committed end, whatever the live copy says. <paramref name="remnantAfter"/> says why a live
        /// copy holds no later flight after its committed end, or null when it does. Returns what to take out of the log with
        /// <see cref="TakeOutOfLog"/>.
        /// </summary>
        internal static List<Covered> AddDrives(RecordingTree tree, RecordingTree committed, Func<Recording, double, string> remnantAfter)
        {
            var covered = new List<Covered>();
            if (AwayDriveLog.Count == 0 || tree?.Recordings == null || ReferenceEquals(tree, committed))
                return covered;
            foreach (Recording rec in new List<Recording>(tree.Recordings.Values))
            {
                AwayDrive drive = DriveOf(rec);
                if (drive == null) continue;
                Recording before = null;
                bool isCommitted = committed?.Recordings != null
                    && committed.Recordings.TryGetValue(rec.RecordingId, out before) && before != null;
                double start = isCommitted ? CommittedEnd(before) : rec.StartUT;
                double end = rec.EndUT;
                // The live copy of a committed recording the player did not fly on: nothing is new here.
                if (isCommitted && remnantAfter(rec, start) != null) continue;
                if (!isCommitted) AddDriveBefore(tree, committed, rec, drive);
                FillHoles(rec, drive, start, end);
                covered.Add(new Covered { Guid = drive.Guid, UpToUT = end });
            }
            return covered;
        }

        internal static void TakeOutOfLog(List<Covered> covered, RecordingTree tree)
        {
            string treeId = tree?.Id;
            if (AwayDriveLog.OrderChanges.Count > 0 && tree?.Recordings != null)
                foreach (Recording rec in tree.Recordings.Values)
                    if (rec != null && !rec.IsDebris)
                        AwayDriveLog.DropOrderChangesUpTo(rec.RecordedVesselGuid, rec.VesselPersistentId, rec.EndUT);
            for (int i = 0; i < covered.Count; i++)
                AwayDriveLog.DropUpTo(covered[i].Guid, covered[i].UpToUT, "committed with tree " + (treeId ?? "<none>"));
        }

        private static AwayDrive DriveOf(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId) || rec.IsDebris) return null;
            string guid = VesselLaunchIdentity.NormalizeGuid(rec.RecordedVesselGuid);
            if (guid != null) return AwayDriveLog.Find(guid);
            // The recorder never read a guid: the ship's number is all there is to go by.
            AwayDrive found = null;
            foreach (AwayDrive drive in AwayDriveLog.Drives)
                if (drive.Pid != 0 && drive.Pid == rec.VesselPersistentId)
                {
                    if (found != null) return null;
                    found = drive;
                }
            return found;
        }

        // ------------------------------------------------------------------ a drive before a visit

        /// <summary>
        /// The drive between the end of <paramref name="visit"/>'s parent and its start, as a recording
        /// of its own. Only for a visit that flies the ship on from a parent of its own.
        /// </summary>
        private static Recording AddDriveBefore(RecordingTree tree, RecordingTree committed, Recording visit, AwayDrive drive)
        {
            BranchPoint link = FindBranchPoint(tree, visit.ParentBranchPointId);
            if (link == null || link.Type != BranchPointType.VesselSwitchContinuation
                || link.ParentRecordingIds == null || link.ParentRecordingIds.Count != 1
                || link.ChildRecordingIds == null || link.ChildRecordingIds.Count != 1
                || !tree.Recordings.TryGetValue(link.ParentRecordingIds[0], out Recording parent) || parent == null)
                return null;
            double from = committed?.Recordings != null
                && committed.Recordings.TryGetValue(parent.RecordingId, out Recording kept) && kept != null
                ? CommittedEnd(kept) : parent.EndUT;
            double visitStart = visit.StartUT;
            List<AwayDrivePoint> way = Between(drive, from, visitStart);
            if (way.Count < 2 || !Moved(way)) return null;

            ConfigNode look = visit.GhostVisualSnapshot ?? visit.VesselSnapshot;
            if (look == null)
            {
                ParsekLog.Warn(AwayDriveLog.Tag, string.Format(ic,
                    "Drive before rec={0} not recorded: the visit has no ship to show", visit.RecordingId));
                return null;
            }
            // Visited while it drove: the drive goes on up to where the visit begins.
            bool visitPlace = TryAttitude(visit, visitStart, true, out TrajectoryPoint first);
            double since = visitStart - way[way.Count - 1].UT;
            if (visitPlace && Far(way[way.Count - 1], first) && since > SameInstantSeconds && since < StillDrivingSeconds)
                way.Add(new AwayDrivePoint
                {
                    UT = visitStart, Latitude = first.latitude, Longitude = first.longitude,
                    Altitude = first.altitude, Clearance = first.recordedGroundClearance
                });
            bool parkedPlace = TryAttitude(parent, from, false, out TrajectoryPoint parked);
            if (!parkedPlace) parked = first;

            List<TrajectoryPoint> points = ToPoints(way, drive.BodyName, parked, look, visit);
            bool stoodThere = parkedPlace && parked.bodyName == drive.BodyName && !Far(way[0], parked);
            List<TrackSection> sections = StandBeforeAndAfter(points, stoodThere ? from : double.NaN, parked.rotation, visitStart);
            var rec = new Recording
            {
                TreeId = tree.Id,
                RecordingFormatVersion = RecordingSchema.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingSchema.CurrentRecordingSchemaGeneration,
                VesselPersistentId = visit.VesselPersistentId,
                RecordedVesselGuid = visit.RecordedVesselGuid,
                VesselName = visit.VesselName,
                RecordedVesselName = visit.RecordedVesselName,
                EvaCrewName = visit.EvaCrewName,
                // The stamp a reader without the tree tells a flown-on ship by (RecordingTree.ChildFliesVesselOn).
                SwitchSegmentSessionId = visit.SwitchSegmentSessionId,
                StartBodyName = drive.BodyName,
                StartSituation = visit.StartSituation,
                StartBiome = visit.StartBiome,
                GhostVisualSnapshot = look.CreateCopy(),
                Points = points,
                ExplicitStartUT = points[0].ut,
                ExplicitEndUT = points[points.Count - 1].ut,
                PreLaunchFunds = visit.PreLaunchFunds,
                PreLaunchScience = visit.PreLaunchScience,
                PreLaunchReputation = visit.PreLaunchReputation,
                // Its crew stays aboard for the visit that follows; nothing ends here.
                CrewEndStatesResolved = true
            };
            rec.TrackSections.AddRange(sections);
            CopyStartLook(visit, rec, points[0].ut);

            var next = new BranchPoint
            {
                Id = Guid.NewGuid().ToString("N"),
                UT = visitStart,
                Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { rec.RecordingId },
                ChildRecordingIds = new List<string> { visit.RecordingId }
            };
            link.UT = points[0].ut;
            link.ChildRecordingIds[0] = rec.RecordingId;
            rec.ParentBranchPointId = link.Id;
            rec.ChildBranchPointId = next.Id;
            visit.ParentBranchPointId = next.Id;
            tree.BranchPoints.Add(next);
            tree.AddOrReplaceRecording(rec);
            rec.MarkFilesDirty();
            ParsekLog.Info(AwayDriveLog.Tag, string.Format(ic,
                "Drive recorded: rec={0} vessel=\"{1}\" between parent={2} and visit={3} UT {4:F1} to {5:F1} points={6}, driving from {7:F1} to {8:F1}",
                rec.RecordingId, rec.VesselName, parent.RecordingId, visit.RecordingId,
                points[0].ut, points[points.Count - 1].ut, points.Count, way[0].UT, way[way.Count - 1].UT));
            return rec;
        }

        /// <summary>
        /// The sections of a drive with the ship standing at its first place from
        /// <paramref name="fromUT"/> on (NaN: not known where it stood) and at its last one until
        /// <paramref name="untilUT"/>. Adds the samples of the two stands to <paramref name="points"/>.
        /// </summary>
        private static List<TrackSection> StandBeforeAndAfter(List<TrajectoryPoint> points, double fromUT, Quaternion parkedRotation, double untilUT)
        {
            var sections = new List<TrackSection> { ToSection(points, SegmentEnvironment.SurfaceMobile) };
            TrajectoryPoint start = points[0], end = points[points.Count - 1];
            if (untilUT - end.ut > SameInstantSeconds)
            {
                TrajectoryPoint until = end;
                until.ut = untilUT;
                points.Add(until);
                sections.Add(ToSection(new List<TrajectoryPoint> { end, until }, SegmentEnvironment.SurfaceStationary));
            }
            double wait = start.ut - fromUT;
            if (wait > SameInstantSeconds)
            {
                // It turns its nose to the drive in the last second, not all through the wait.
                TrajectoryPoint from = start, turns = start;
                from.ut = fromUT;
                turns.ut = start.ut - Math.Min(1.0, wait / 2.0);
                from.rotation = turns.rotation = parkedRotation;
                points.Insert(0, from);
                points.Insert(1, turns);
                sections.Insert(0, ToSection(new List<TrajectoryPoint> { from, turns, start }, SegmentEnvironment.SurfaceStationary));
            }
            return sections;
        }

        /// <summary>
        /// What the ship looked like when the visit began (lamps, panels, doors) is what it looked like
        /// on the drive: the events a recording opens with, moved to the drive's start.
        /// </summary>
        private static void CopyStartLook(Recording visit, Recording rec, double startUT)
        {
            if (visit.PartEvents == null) return;
            for (int i = 0; i < visit.PartEvents.Count; i++)
            {
                PartEvent e = visit.PartEvents[i];
                if (e.ut > visit.StartUT) continue;
                e.ut = startUT;
                rec.PartEvents.Add(e);
            }
        }

        // ------------------------------------------------------------------ a drive inside a recording

        /// <summary>
        /// Puts the drive into the holes of <paramref name="rec"/> between <paramref name="start"/> and
        /// <paramref name="end"/>, where nothing sampled the ship because it was unloaded.
        /// </summary>
        private static void FillHoles(Recording rec, AwayDrive drive, double start, double end)
        {
            List<double> edges = HoleEdges(rec, start, end);
            for (int i = 0; i + 1 < edges.Count; i += 2)
            {
                List<AwayDrivePoint> way = Between(drive, edges[i], edges[i + 1]);
                if (way.Count < 2 || !Moved(way)) continue;
                if (!TryAttitude(rec, edges[i], false, out TrajectoryPoint parked)
                    && !TryAttitude(rec, edges[i + 1], true, out parked))
                {
                    ParsekLog.Warn(AwayDriveLog.Tag, string.Format(ic,
                        "Drive in rec={0} not recorded: no attitude known", rec.RecordingId));
                    continue;
                }
                List<TrajectoryPoint> points = ToPoints(way, drive.BodyName, parked,
                    rec.GhostVisualSnapshot ?? rec.VesselSnapshot, rec);
                int at = rec.TrackSections.FindIndex(s => s.startUT > points[0].ut);
                rec.TrackSections.Insert(at < 0 ? rec.TrackSections.Count : at, ToSection(points, SegmentEnvironment.SurfaceMobile));
                double firstUT = points[0].ut, lastUT = points[points.Count - 1].ut;
                rec.Points.RemoveAll(p => p.ut >= firstUT && p.ut <= lastUT);
                int flatAt = rec.Points.FindIndex(p => p.ut > firstUT);
                rec.Points.InsertRange(flatAt < 0 ? rec.Points.Count : flatAt, points);
                if (i + 2 == edges.Count) MoveParkedEnd(rec, points[points.Count - 1]);
                rec.CachedStats = null;
                rec.MarkFilesDirty();
                ParsekLog.Info(AwayDriveLog.Tag, string.Format(ic,
                    "Drive recorded inside rec={0} vessel=\"{1}\" UT {2:F1} to {3:F1} points={4}",
                    rec.RecordingId, rec.VesselName, firstUT, lastUT, points.Count));
            }
        }

        /// <summary>
        /// The holes in what <paramref name="rec"/> sampled between two UTs, as pairs of from and to.
        /// The last pair runs to <paramref name="end"/>.
        /// </summary>
        internal static List<double> HoleEdges(Recording rec, double start, double end)
        {
            var edges = new List<double>();
            double reached = start;
            foreach (TrackSection s in rec.TrackSections)
            {
                if (s.endUT <= reached) continue;
                if (s.startUT > reached)
                {
                    edges.Add(reached);
                    edges.Add(Math.Min(s.startUT, end));
                }
                reached = s.endUT;
                if (reached >= end) return edges;
            }
            edges.Add(reached);
            edges.Add(end);
            return edges;
        }

        /// <summary>
        /// The recording ends where the ship parked before it drove off: its end moves with the drive,
        /// or the ship is put back at the old place.
        /// </summary>
        private static void MoveParkedEnd(Recording rec, TrajectoryPoint last)
        {
            if (rec.SurfacePos.HasValue) rec.SurfacePos = At(rec.SurfacePos.Value, last);
            if (!rec.TerminalPosition.HasValue) return;
            SurfacePosition was = rec.TerminalPosition.Value;
            rec.TerminalPosition = At(was, last);
            if (rec.TerminalPosition.Value.altitude != was.altitude && !double.IsNaN(last.recordedGroundClearance))
                rec.TerrainHeightAtEnd = last.altitude - last.recordedGroundClearance;
        }

        // A position already read where the drive ended keeps its height, measured on the ship itself.
        private static SurfacePosition At(SurfacePosition was, TrajectoryPoint last)
        {
            if (Math.Abs(was.latitude - last.latitude) > MovedDegrees || Math.Abs(was.longitude - last.longitude) > MovedDegrees)
            {
                was.latitude = last.latitude;
                was.longitude = last.longitude;
                was.altitude = last.altitude;
                was.standingShips = null;
            }
            was.rotation = last.rotation;
            was.rotationRecorded = true;
            return was;
        }

        // ------------------------------------------------------------------ building the points

        private static List<AwayDrivePoint> Between(AwayDrive drive, double from, double to)
            => drive.Points.FindAll(p => p.UT > from && p.UT <= to);

        private static bool Moved(List<AwayDrivePoint> way)
        {
            for (int i = 1; i < way.Count; i++)
                if (Math.Abs(way[i].Latitude - way[0].Latitude) > MovedDegrees
                    || Math.Abs(way[i].Longitude - way[0].Longitude) > MovedDegrees)
                    return true;
            return false;
        }

        private static bool Far(AwayDrivePoint a, TrajectoryPoint b)
            => Math.Abs(a.Latitude - b.latitude) > MovedDegrees || Math.Abs(a.Longitude - b.longitude) > MovedDegrees;

        private static TrackSection ToSection(List<TrajectoryPoint> points, SegmentEnvironment environment)
        {
            float low = float.MaxValue, high = float.MinValue;
            foreach (TrajectoryPoint p in points)
            {
                low = Math.Min(low, (float)p.altitude);
                high = Math.Max(high, (float)p.altitude);
            }
            double span = points[points.Count - 1].ut - points[0].ut;
            return new TrackSection
            {
                environment = environment,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = points[0].ut,
                endUT = points[points.Count - 1].ut,
                frames = new List<TrajectoryPoint>(points),
                checkpoints = new List<OrbitSegment>(),
                sampleRateHz = span > 0.0 ? (float)((points.Count - 1) / span) : 0f,
                source = TrackSectionSource.Background,
                minAltitude = low,
                maxAltitude = high
            };
        }

        private static List<TrajectoryPoint> ToPoints(List<AwayDrivePoint> way, string bodyName, TrajectoryPoint parked,
            ConfigNode look, Recording owner)
        {
            // The mod changes no money; a zero here would read as a change.
            TrajectoryPoint purse = owner.Points != null && owner.Points.Count > 0 ? owner.Points[0] : default(TrajectoryPoint);
            Vector3 nose = NoseAxis(look, !string.IsNullOrEmpty(owner.EvaCrewName));
            var points = new List<TrajectoryPoint>(way.Count);
            Vector3 heading = Vector3.zero;
            for (int i = 0; i < way.Count; i++)
            {
                AwayDrivePoint p = way[i];
                Vector3 up = Up(p.Latitude, p.Longitude);
                // Towards the next place; standing still or at the end it keeps the last direction.
                if (i + 1 < way.Count && !p.SamePlace(way[i + 1]))
                    heading = Direction(p, way[i + 1]);
                points.Add(new TrajectoryPoint
                {
                    ut = p.UT,
                    latitude = p.Latitude,
                    longitude = p.Longitude,
                    altitude = p.Altitude,
                    rotation = DrivingAttitude(parked, up, heading, nose),
                    velocity = Vector3.zero,
                    bodyName = bodyName,
                    funds = purse.funds,
                    science = purse.science,
                    reputation = purse.reputation,
                    recordedGroundClearance = p.Clearance
                });
            }
            return points;
        }

        /// <summary>
        /// The attitude the ship was parked in, tilted with the ground's direction from the parking place
        /// to here, and turned so that its nose points along the drive. The mod does not turn an unloaded
        /// ship at all. A ship whose control part points straight up keeps the direction it was parked in.
        /// Body-fixed axes, as <c>Vessel.srfRelRotation</c>.
        /// </summary>
        internal static Quaternion DrivingAttitude(TrajectoryPoint parked, Vector3 up, Vector3 heading, Vector3 nose)
        {
            Quaternion carried = FromTo(Up(parked.latitude, parked.longitude), up) * parked.rotation;
            Vector3 pointing = carried * nose;
            if (heading == Vector3.zero || Math.Abs(Vector3.Dot(pointing, up)) > NoseTooSteep) return carried;
            Vector3 flat = pointing - up * Vector3.Dot(pointing, up);
            Vector3 wanted = heading - up * Vector3.Dot(heading, up);
            float turn = Mathf.Atan2(Vector3.Dot(up, Vector3.Cross(flat, wanted)), Vector3.Dot(flat, wanted));
            return Turn(up, turn) * carried;
        }

        /// <summary>The body-fixed direction straight up at a place (stock <c>CelestialBody.GetRelSurfaceNVector</c>).</summary>
        internal static Vector3 Up(double latitude, double longitude)
        {
            double lat = latitude * Math.PI / 180.0, lon = longitude * Math.PI / 180.0;
            return new Vector3((float)(Math.Cos(lat) * Math.Cos(lon)), (float)Math.Sin(lat), (float)(Math.Cos(lat) * Math.Sin(lon)));
        }

        // In doubles: one second of driving is far below what a float unit vector resolves.
        private static Vector3 Direction(AwayDrivePoint a, AwayDrivePoint b)
        {
            double lat = a.Latitude * Math.PI / 180.0, lon = a.Longitude * Math.PI / 180.0;
            double east = b.Longitude - a.Longitude;
            if (east > 180.0) east -= 360.0;
            if (east < -180.0) east += 360.0;
            east *= Math.Cos(lat);
            double north = b.Latitude - a.Latitude;
            double length = Math.Sqrt(east * east + north * north);
            if (!(length > 0.0)) return Vector3.zero;
            east /= length;
            north /= length;
            return new Vector3(
                (float)(-Math.Sin(lon) * east - Math.Sin(lat) * Math.Cos(lon) * north),
                (float)(Math.Cos(lat) * north),
                (float)(Math.Cos(lon) * east - Math.Sin(lat) * Math.Sin(lon) * north));
        }

        private static Quaternion FromTo(Vector3 from, Vector3 to)
        {
            Vector3 axis = Vector3.Cross(from, to);
            float w = 1f + Vector3.Dot(from, to);
            // The other side of the body: any level axis will do.
            if (w < 1e-6f) return Turn(Vector3.Cross(from, Math.Abs(from.y) < 0.9f ? Vector3.up : Vector3.right), Mathf.PI);
            return Unit(axis.x, axis.y, axis.z, w);
        }

        private static Quaternion Turn(Vector3 axis, float radians)
        {
            float s = Mathf.Sin(radians * 0.5f) / Mathf.Max(axis.magnitude, 1e-9f);
            return Unit(axis.x * s, axis.y * s, axis.z * s, Mathf.Cos(radians * 0.5f));
        }

        private static Quaternion Unit(float x, float y, float z, float w)
        {
            float n = Mathf.Sqrt(x * x + y * y + z * z + w * w);
            return new Quaternion(x / n, y / n, z / n, w / n);
        }

        /// <summary>
        /// The axis of the ship that points forward: the up axis of the part it is controlled from, or
        /// the way a kerbal faces.
        /// </summary>
        internal static Vector3 NoseAxis(ConfigNode ship, bool isKerbal)
        {
            if (isKerbal) return Vector3.forward;
            string control = ship?.GetValue("ref");
            if (string.IsNullOrEmpty(control) || control == "0") return Vector3.up;
            foreach (ConfigNode part in ship.GetNodes("PART"))
                if (part.GetValue("uid") == control
                    && TryReadQuaternion(part.GetValue("rotation"), out Quaternion rotation))
                    return rotation * Vector3.up;
            return Vector3.up;
        }

        private static bool TryReadQuaternion(string text, out Quaternion q)
        {
            q = Quaternion.identity;
            string[] parts = text != null ? text.Split(',') : new string[0];
            if (parts.Length != 4) return false;
            var v = new float[4];
            for (int i = 0; i < 4; i++)
                if (!float.TryParse(parts[i], NumberStyles.Float, ic, out v[i])) return false;
            q = new Quaternion(v[0], v[1], v[2], v[3]);
            return true;
        }

        // ------------------------------------------------------------------ reading a recording

        /// <summary>
        /// Where the ship stood and how, at the last sample up to <paramref name="ut"/> or, with
        /// <paramref name="forward"/>, the first one from it. Body-fixed samples only: those of a
        /// section relative to another ship say nothing about the ground.
        /// </summary>
        internal static bool TryAttitude(Recording rec, double ut, bool forward, out TrajectoryPoint found)
        {
            found = default(TrajectoryPoint);
            bool any = false;
            foreach (TrackSection s in rec.TrackSections)
            {
                List<TrajectoryPoint> frames = s.referenceFrame == ReferenceFrame.Absolute ? s.frames
                    : s.referenceFrame == ReferenceFrame.Relative ? s.bodyFixedFrames : null;
                if (frames == null) continue;
                foreach (TrajectoryPoint p in frames)
                {
                    if (forward ? p.ut < ut - SameInstantSeconds : p.ut > ut + SameInstantSeconds) continue;
                    if (any && (forward ? p.ut >= found.ut : p.ut < found.ut)) continue;
                    found = p;
                    any = true;
                }
            }
            if (any) return true;
            if (rec.SurfacePos.HasValue && rec.SurfacePos.Value.HasRecordedRotation)
            {
                SurfacePosition at = rec.SurfacePos.Value;
                found = new TrajectoryPoint
                {
                    ut = ut, latitude = at.latitude, longitude = at.longitude, altitude = at.altitude,
                    rotation = at.rotation, bodyName = at.body, recordedGroundClearance = double.NaN
                };
                return true;
            }
            // Without sections the flat points are body-fixed too.
            if (rec.TrackSections.Count > 0 || rec.Points.Count == 0) return false;
            found = forward ? rec.Points.Find(p => p.ut >= ut - SameInstantSeconds)
                : rec.Points.FindLast(p => p.ut <= ut + SameInstantSeconds);
            return !string.IsNullOrEmpty(found.bodyName);
        }

        private static double CommittedEnd(Recording rec)
        {
            double end = SplitRuleV4.CommitEndOf(rec);
            return double.IsNaN(end) ? rec.EndUT : end;
        }

        private static BranchPoint FindBranchPoint(RecordingTree tree, string id)
            => string.IsNullOrEmpty(id) || tree.BranchPoints == null ? null : tree.BranchPoints.Find(b => b != null && b.Id == id);
    }
}
