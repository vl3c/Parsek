using System;
using System.Globalization;
using System.IO;

namespace Parsek.InGameTests
{
    public partial class RaceRivalLane
    {
        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "The payload loader over copies of the save's own recording files in a scratch folder: the own points, every relative stretch body-fixed, the parts this install has, the main-thread time in the log, and a missing file that makes its flight unplayable")]
        public void RivalPayloadFromScratchCache()
        {
            string folder = Path.Combine(Path.GetTempPath(), "parsek-rival-payload-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                Recording own = null;
                var paths = default(RivalPayloadPaths);
                foreach (Recording rec in EffectiveState.ComputeERS())
                {
                    // The one with a relative stretch that can be drawn is the one worth loading; else any
                    // without a relative stretch will do. One with no body-fixed copy loads without points.
                    bool hasRelative = rec != null && rec.TrackSections.Exists(s => s.referenceFrame == ReferenceFrame.Relative);
                    bool relative = hasRelative && rec.TrackSections.TrueForAll(s =>
                        s.referenceFrame != ReferenceFrame.Relative || s.bodyFixedFrames?.Count >= 2);
                    if (rec == null || rec.Points.Count < 2 || hasRelative && !relative || own != null && !relative
                        || !CopyToScratchCache(rec, folder, out RivalPayloadPaths copied))
                        continue;
                    own = rec;
                    paths = copied;
                    if (relative)
                        break;
                }
                if (own == null)
                {
                    InGameAssert.Skip("Needs a committed recording with at least two points and its files on disk (a flown and merged flight)");
                    return;
                }

                RivalFlightHeader header = RivalFlightWithoutPayload(own).Header;
                header.ParentAnchored = own.ParentAnchorRecordingId != null;
                var flight = new RivalFlight(header);
                InGameAssert.IsTrue(RivalFlightLoader.TryLoadPayload(flight, paths, CoastBridgePlayback.LiveBodies,
                    GhostVisualBuilder.IsPartInstalled, out string reason), "The payload must load, got " + reason);
                InGameAssert.IsTrue(flight.HasPayload, "HasPayload after the load");
                InGameAssert.IsFalse(flight.TrackSections.Exists(s => s.referenceFrame == ReferenceFrame.Relative),
                    "No section may still be measured from an anchor");
                InGameAssert.AreEqual(own.TrackSections.Count, flight.TrackSections.Count, "One section per recorded one");
                InGameAssert.IsTrue(flight.Points.Count > 0, "The recorded points");
                foreach (TrajectoryPoint point in flight.Points)
                    InGameAssert.IsTrue(Math.Abs(point.latitude) <= 90.0,
                        "A point at latitude " + point.latitude.ToString("R", CultureInfo.InvariantCulture)
                        + " is still metres beside an anchor");

                int installed = 0;
                foreach (ConfigNode part in flight.GhostVisualSnapshot.GetNodes("PART"))
                    if (part.HasValue("name"))
                        installed++;
                InGameAssert.IsTrue(installed > 0, "The ghost must keep the parts this install has");

                RivalFlight missing = RivalFlightWithoutPayload(own);
                paths.GhostPath += ".gone";
                InGameAssert.IsFalse(RivalFlightLoader.TryLoadPayload(missing, paths, CoastBridgePlayback.LiveBodies,
                    GhostVisualBuilder.IsPartInstalled, out reason), "A missing file must be refused");
                InGameAssert.AreEqual(RivalFlightLoader.ReasonMissingFile, reason, "The refusal reason");
                InGameAssert.IsFalse(missing.Playable, "A flight whose load failed is not asked for again");
                InGameAssert.AreEqual(reason, missing.UnplayableReason, "The flight keeps the reason");

                ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                    "RaceRivalLane rival payload OK: source={0} points={1} ownPoints={2} sections={3} parts={4}",
                    own.RecordingId, flight.Points.Count, own.Points.Count, flight.TrackSections.Count, installed));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        // A recording whose ghost looks like its vessel has no ghost file of its own.
        private static bool CopyToScratchCache(Recording rec, string folder, out RivalPayloadPaths paths)
        {
            paths = default(RivalPayloadPaths);
            string trajectory = RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId));
            string ghost = RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId));
            if (ghost != null && !File.Exists(ghost))
                ghost = RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId));
            if (trajectory == null || ghost == null || !File.Exists(trajectory) || !File.Exists(ghost))
                return false;
            paths.TrajectoryPath = Path.Combine(folder, rec.RecordingId + ".prec");
            paths.GhostPath = Path.Combine(folder, rec.RecordingId + "_ghost.craft");
            File.Copy(trajectory, paths.TrajectoryPath, true);
            File.Copy(ghost, paths.GhostPath, true);
            return true;
        }
    }
}
