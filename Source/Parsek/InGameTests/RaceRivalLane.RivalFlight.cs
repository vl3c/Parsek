using System.Collections.Generic;
using System.Globalization;

namespace Parsek.InGameTests
{
    public partial class RaceRivalLane
    {
        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "A RivalFlight built from one of the save's own recordings: empty lists before its payload, the fixed rival answers, the recorded lists and the live coast bridges after it, a second payload refused, and an id no own-store lookup answers")]
        public void RivalFlightFromOwnRecording()
        {
            Recording own = FirstOwnRecordingForARival();
            if (own == null)
            {
                InGameAssert.Skip(NeedsOwnRecording);
                return;
            }
            IPlaybackTrajectory ownFace = own;

            RivalFlight flight = RivalFlightWithoutPayload(own);
            IPlaybackTrajectory face = flight;

            InGameAssert.IsFalse(flight.HasPayload, "No payload before AttachPayload");
            InGameAssert.AreEqual(0, face.Points.Count + face.OrbitSegments.Count + face.TrackSections.Count
                + face.PartEvents.Count, "Every list must be empty before the payload");
            InGameAssert.IsFalse(face.HasOrbitSegments, "No orbit segments before the payload");

            RivalFlightPayload payload = PayloadCopyOf(own);
            InGameAssert.IsTrue(flight.AttachPayload(payload, CoastBridgePlayback.LiveBodies, out string reason),
                "The payload must attach, got " + reason);
            InGameAssert.IsTrue(flight.HasPayload, "HasPayload after AttachPayload");
            InGameAssert.AreEqual(own.Points.Count, face.Points.Count, "The recorded points");
            InGameAssert.AreEqual(own.PartEvents.Count, face.PartEvents.Count, "The recorded part events");
            InGameAssert.AreEqual(CoastBridgePlayback.PlaybackOrbitSegments(own).Count, face.OrbitSegments.Count,
                "The rival's segments must be the recorded ones plus the bridges the own ghost plays over the same holes");
            InGameAssert.IsTrue(face.StartUT <= own.Points[0].ut && face.EndUT >= own.Points[own.Points.Count - 1].ut,
                "StartUT / EndUT must enclose the payload");
            InGameAssert.IsFalse(flight.IsNotDrawnAt(own.Points[0].ut), "The first recorded sample must be drawn");
            InGameAssert.IsFalse(flight.AttachPayload(new RivalFlightPayload(), CoastBridgePlayback.LiveBodies, out reason),
                "A second payload must be refused");
            InGameAssert.AreEqual(RivalFlight.RefusedAlreadyAttached, reason, "The refusal reason");
            InGameAssert.AreEqual(own.Points.Count, face.Points.Count, "A refused payload must change nothing");

            InGameAssert.AreEqual(own.RecordingId, flight.Header.RecordingId, "The header keeps the bare recording id");
            InGameAssert.IsFalse(RecordingPlaybackCatalog.Own.TryFindRecording(
                    face.RecordingId, CatalogRecordingScope.TreesThenPendingThenList, out Recording _),
                "The rival's playback id must not find an own recording, even built from that recording's id");
            InGameAssert.IsNull(face.VesselSnapshot, "No snapshot to spawn a vessel from");
            InGameAssert.IsNull(face.RecordedVesselGuid, "No launch guid");
            InGameAssert.IsNull(face.ParentAnchorRecordingId, "No parent anchor");
            InGameAssert.AreEqual(0, face.FlagEvents.Count, "No flag to plant");
            InGameAssert.IsFalse(face.LoopPlayback, "No loop");
            InGameAssert.AreEqual(0u, face.LoopAnchorVesselId, "No loop anchor");
            InGameAssert.AreEqual(-1, face.LoopSyncParentIdx, "No position in the own list");
            InGameAssert.IsTrue(face.PlaybackEnabled, "Always enabled; the host skips");
            InGameAssert.AreEqual(ownFace.QuietDestroyedEnd, face.QuietDestroyedEnd, "The quiet ending is carried over");

            ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                "RaceRivalLane rival flight OK: source={0} points={1} segments={2} recordedSegments={3} sections={4}",
                own.RecordingId, face.Points.Count, face.OrbitSegments.Count, own.OrbitSegments.Count,
                face.TrackSections.Count));
        }

        private const string NeedsOwnRecording =
            "Needs a committed recording with at least two points and no Relative track section (a flown and merged flight)";

        private static Recording FirstOwnRecordingForARival()
        {
            foreach (Recording rec in EffectiveState.ComputeERS())
            {
                if (rec == null || rec.Points.Count < 2
                    || rec.TrackSections.Exists(s => s.referenceFrame == ReferenceFrame.Relative))
                    continue;
                return rec;
            }
            return null;
        }

        private static RivalFlight RivalFlightWithoutPayload(Recording own)
        {
            return new RivalFlight(new RivalFlightHeader
            {
                PlayerId = "rival-lane-test",
                RecordingId = own.RecordingId,
                TreeId = own.TreeId,
                VesselName = own.VesselName,
                RecordingFormatVersion = own.RecordingFormatVersion,
                StartUT = own.StartUT,
                EndUT = own.EndUT,
                Playable = true,
                IsDebris = own.IsDebris,
                TerminalStateValue = own.TerminalStateValue,
                QuietDestroyedEnd = own.QuietDestroyedEnd,
                EndIsLinkedOldTip = RecordingChainQueries.IsLinkedOldTip(own),
                TerminalPosition = own.TerminalPosition,
                SurfacePos = own.SurfacePos,
                TerrainHeightAtEnd = own.TerrainHeightAtEnd,
                EndpointPhase = own.EndpointPhase,
                EndpointBodyName = own.EndpointBodyName,
                TerminalOrbitBody = own.TerminalOrbitBody,
                TerminalOrbitSemiMajorAxis = own.TerminalOrbitSemiMajorAxis,
                TerminalOrbitEccentricity = own.TerminalOrbitEccentricity,
                TerminalOrbitInclination = own.TerminalOrbitInclination,
                TerminalOrbitLAN = own.TerminalOrbitLAN,
                TerminalOrbitArgumentOfPeriapsis = own.TerminalOrbitArgumentOfPeriapsis,
                TerminalOrbitMeanAnomalyAtEpoch = own.TerminalOrbitMeanAnomalyAtEpoch,
                TerminalOrbitEpoch = own.TerminalOrbitEpoch,
            });
        }

        private static RivalFlightPayload PayloadCopyOf(Recording own)
        {
            return new RivalFlightPayload
            {
                Points = new List<TrajectoryPoint>(own.Points),
                OrbitSegments = new List<OrbitSegment>(own.OrbitSegments),
                TrackSections = new List<TrackSection>(own.TrackSections),
                PartEvents = new List<PartEvent>(own.PartEvents),
                GhostVisualSnapshot = own.GhostVisualSnapshot?.CreateCopy(),
            };
        }
    }
}
