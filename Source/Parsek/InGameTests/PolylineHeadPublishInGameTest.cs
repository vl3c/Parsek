using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Display;
using UnityEngine;

namespace Parsek.InGameTests
{
    // Map icons plan step 5 (todo MAP-ICON-POLYLINE-HEAD-PUBLISH): the polyline decide pass
    // (LateUpdate -50) publishes each primary leg's head, body-relative in doubles. This test
    // reads the published head after the frame rendered and compares it with the head of the
    // line the map camera's onPreCull actually drew: the marker-ride chord between the drawn
    // scratch points at the head UT, taken back to body-relative metres through the scaled body
    // centre. Two synthetic Kerbin recordings cover both transforms: a body-fixed ascent leg (the
    // live surface capture) and a vacuum leg between two conics of one orbit (the conic anchor's
    // inertial re-capture and slerped rotation, wide enough to take the spherical slerp branch).
    // The native Unity rotations the draw uses cannot run headless; this is their only check.
    public class PolylineHeadPublishInGameTest
    {
        private const string KerbinBodyName = "Kerbin";
        private const double ToleranceFloorMeters = 1.0;
        private const int MaxFrames = 120;
        private const int ComparisonsWanted = 5;

        [InGameTest(Category = "MapRender", Scene = GameScenes.FLIGHT,
            Description = "The polyline head published at LateUpdate equals the head of the line the map camera drew that frame, body-fixed and conic-anchored, within 1 m")]
        public IEnumerator PolylineHeadPublish_MatchesTheDrawnHead()
        {
            CelestialBody kerbin = FlightGlobals.Bodies?.Find(b => b.bodyName == KerbinBodyName);
            if (kerbin == null || kerbin.scaledBody == null)
            {
                InGameAssert.Skip("Kerbin (with a scaled body) not found in FlightGlobals.Bodies (non-stock pack)");
                yield break;
            }
            if (ParsekFlight.Instance == null)
            {
                InGameAssert.Skip("needs a ParsekFlight instance (the polyline Driver defers without it)");
                yield break;
            }

            double liveUT = Planetarium.GetUniversalTime();
            Recording bodyFixed = BuildBodyFixedRecording(liveUT);
            Recording anchored = BuildAnchoredRecording(liveUT, kerbin);

            List<Recording> prevRecordings = RecordingStore.CommittedRecordings != null
                ? new List<Recording>(RecordingStore.CommittedRecordings)
                : new List<Recording>();
            List<RecordingTree> prevTrees = RecordingStore.CommittedTrees != null
                ? new List<RecordingTree>(RecordingStore.CommittedTrees)
                : new List<RecordingTree>();
            bool mapWasOn = MapView.MapIsEnabled;

            var stats = new Dictionary<string, Comparison>
            {
                [bodyFixed.RecordingId] = new Comparison(),
                [anchored.RecordingId] = new Comparison(),
            };

            RecordingStore.ClearCommittedInternal();
            RecordingStore.ClearCommittedTreesInternal();
            RecordingStore.AddCommittedInternal(bodyFixed);
            RecordingStore.AddCommittedInternal(anchored);
            // Both recordings start a minute before now, so without a replay-scope mark they are past
            // flights and the map draws no line for them (GhostPlaybackLogic.ResolveMapLineGhostHideReason).
            // The playhead is noted before their starts, as after a rewind to before them.
            var scopeBefore = new PlaybackScopeTracker.ScopeCopy();
            NotePlayheadBeforeStart(bodyFixed);
            NotePlayheadBeforeStart(anchored);
            try
            {
                if (!mapWasOn)
                    MapView.EnterMapView();
                for (int f = 0; f < MaxFrames; f++)
                {
                    yield return new WaitForEndOfFrame();
                    int frame = Time.frameCount;
                    CompareFrame(bodyFixed, kerbin, frame, stats[bodyFixed.RecordingId]);
                    CompareFrame(anchored, kerbin, frame, stats[anchored.RecordingId]);
                    if (stats[bodyFixed.RecordingId].Count >= ComparisonsWanted
                        && stats[anchored.RecordingId].Count >= ComparisonsWanted)
                        break;
                }
            }
            finally
            {
                if (!mapWasOn && MapView.MapIsEnabled)
                    MapView.ExitMapView();
                RecordingStore.ClearCommittedInternal();
                RecordingStore.ClearCommittedTreesInternal();
                for (int i = 0; i < prevRecordings.Count; i++)
                    RecordingStore.AddCommittedInternal(prevRecordings[i]);
                for (int i = 0; i < prevTrees.Count; i++)
                    RecordingStore.AddCommittedTreeInternal(prevTrees[i]);
                PlaybackScopeTracker.RestoreAfterAbandonedRewind(scopeBefore);
            }

            Comparison bf = stats[bodyFixed.RecordingId];
            Comparison an = stats[anchored.RecordingId];
            ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                "PolylineHeadPublish: bodyFixed compared={0} maxErr={1:F3}m anchoredFrames={2} lastRead={3}; "
                + "anchored compared={4} maxErr={5:F3}m anchoredFrames={6} lastRead={7}",
                bf.Count, bf.MaxError, bf.Anchored, PolylineHeadMath.DescribeRead(bf.LastRead),
                an.Count, an.MaxError, an.Anchored, PolylineHeadMath.DescribeRead(an.LastRead)));

            InGameAssert.IsTrue(bf.Count >= ComparisonsWanted,
                "the body-fixed leg published and drew on too few frames: " + bf.Count
                + " (last read " + PolylineHeadMath.DescribeRead(bf.LastRead) + ")");
            InGameAssert.IsTrue(an.Count >= ComparisonsWanted,
                "the conic-bracketed leg published and drew on too few frames: " + an.Count
                + " (last read " + PolylineHeadMath.DescribeRead(an.LastRead) + ")");
            InGameAssert.IsTrue(bf.Mismatch == null, bf.Mismatch ?? "");
            InGameAssert.IsTrue(an.Mismatch == null, an.Mismatch ?? "");
            InGameAssert.AreEqual(0, bf.Anchored, "the ascent leg has no conic on either side and must stay body-fixed");
            InGameAssert.AreEqual(an.Count, an.Anchored,
                "the vacuum leg between two conics of one orbit must be conic-anchored on every compared frame");
        }

        private static void NotePlayheadBeforeStart(Recording rec)
        {
            double start = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec);
            PlaybackScopeTracker.NotePlayhead(rec.RecordingId, start - 1.0, start);
        }

        private sealed class Comparison
        {
            public int Count;
            public int Anchored;
            public double MaxError;
            public PolylineHeadRead LastRead = PolylineHeadRead.NotPublished;
            public string Mismatch;
        }

        // One frame: the published head against the chord the map camera drew at the head UT.
        // A frame the leg was not drawn on (Driver deferred, map not yet up) is not compared.
        private static void CompareFrame(Recording rec, CelestialBody body, int frame, Comparison c)
        {
            PolylineHeadRead read = GhostTrajectoryPolylineRenderer.TryGetPublishedHead(
                rec.RecordingId, frame, out PolylineHeadPoint head);
            c.LastRead = read;
            if (read != PolylineHeadRead.Point) return;
            if (!GhostTrajectoryPolylineRenderer.CacheForTesting.TryGetValue(rec.RecordingId, out var set)
                || set.legs == null || head.LegIndex < 0 || head.LegIndex >= set.legs.Length)
                return;
            GhostTrajectoryPolylineRenderer.LegPolyline leg = set.legs[head.LegIndex];
            if (leg.lastDrawnFrame != frame || leg.scratchScaledSpace == null) return;

            int m = leg.PointCount;
            GhostTrajectoryPolylineRenderer.ResolveMarkerBracket(
                leg.recordedUTs, m, head.HeadUT, out int idx, out float frac);
            Vector3 drawn = Vector3.Lerp(leg.scratchScaledSpace[idx], leg.scratchScaledSpace[idx + 1], frac);
            Vector3 centre = body.scaledBody.transform.position;
            Vector3d drawnBodyRel = ((Vector3d)drawn - (Vector3d)centre) * ScaledSpace.ScaleFactor;

            double error = (drawnBodyRel - head.BodyRelative).magnitude;
            double scaledAxis = Mathf.Max(Mathf.Abs(drawn.x), Mathf.Max(Mathf.Abs(drawn.y), Mathf.Abs(drawn.z)));
            double tolerance = System.Math.Max(ToleranceFloorMeters,
                InGameFixtureMath.SceneFloatGridToleranceMeters(scaledAxis) * ScaledSpace.ScaleFactor);

            c.Count++;
            if (head.Anchored) c.Anchored++;
            if (error > c.MaxError) c.MaxError = error;
            if (c.Mismatch == null && head.Anchored != leg.wasAnchored)
                c.Mismatch = string.Format(CultureInfo.InvariantCulture,
                    "rec={0} frame={1}: published anchored={2} but the draw anchored={3}",
                    rec.RecordingId, frame, head.Anchored, leg.wasAnchored);
            if (c.Mismatch == null && error > tolerance)
                c.Mismatch = string.Format(CultureInfo.InvariantCulture,
                    "rec={0} frame={1}: published head is {2:F3} m from the drawn head (tolerance {3:F3} m, "
                    + "bracket published={4}+{5:F4} drawn={6}+{7:F4}, anchored={8})",
                    rec.RecordingId, frame, error, tolerance, head.BracketIndex, head.BracketFraction,
                    idx, frac, head.Anchored);
        }

        // An equatorial ascent around the live UT: flat points, no conic, so the leg stays
        // body-fixed.
        private static Recording BuildBodyFixedRecording(double liveUT)
        {
            var rec = NewRecording("head-publish-bodyfixed-", "Parsek Head Publish Ascent",
                RecordingEndpointPhase.TrajectoryPoint, liveUT - 60.0, liveUT + 60.0);
            for (int k = 0; k <= 12; k++)
            {
                double ut = liveUT - 60.0 + 10.0 * k;
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = ut, latitude = 0.2 * k, longitude = -74.0 + 0.6 * k, altitude = 2000.0 + 4000.0 * k,
                    rotation = Quaternion.identity, velocity = new Vector3(0f, 400f, 0f), bodyName = KerbinBodyName,
                });
            }
            rec.MarkFilesDirty();
            return rec;
        }

        // A vacuum leg between two conics of one circular orbit (radius = the leg's), so the
        // anchor's radius guard reads zero residual. The leg sweeps 70 deg of longitude while the
        // orbit moves about 8 deg over the same two minutes, so the start and end rotations
        // differ by far more than the slerp's linear-branch angle.
        private static Recording BuildAnchoredRecording(double liveUT, CelestialBody kerbin)
        {
            const double altitude = 800000.0;
            double legStart = liveUT - 60.0, legEnd = liveUT + 60.0;
            var rec = NewRecording("head-publish-anchored-", "Parsek Head Publish Burn",
                RecordingEndpointPhase.OrbitSegment, legStart - 300.0, legEnd + 300.0);
            double sma = kerbin.Radius + altitude;
            rec.OrbitSegments.Add(CircularSegment(legStart - 300.0, legStart - 0.5, sma, liveUT));
            rec.OrbitSegments.Add(CircularSegment(legEnd + 0.5, legEnd + 300.0, sma, liveUT));
            for (int k = 0; k <= 12; k++)
            {
                double ut = legStart + 10.0 * k;
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = ut, latitude = 0.0, longitude = 10.0 + 70.0 * k / 12.0, altitude = altitude,
                    rotation = Quaternion.identity, velocity = new Vector3(0f, 2000f, 0f), bodyName = KerbinBodyName,
                });
            }
            rec.MarkFilesDirty();
            return rec;
        }

        private static OrbitSegment CircularSegment(double startUT, double endUT, double sma, double epoch)
            => new OrbitSegment
            {
                startUT = startUT, endUT = endUT, bodyName = KerbinBodyName,
                semiMajorAxis = sma, eccentricity = 0.0, inclination = 0.0,
                longitudeOfAscendingNode = 0.0, argumentOfPeriapsis = 0.0,
                meanAnomalyAtEpoch = 0.0, epoch = epoch,
            };

        private static Recording NewRecording(string idPrefix, string name, RecordingEndpointPhase phase,
            double startUT, double endUT)
            => new Recording
            {
                RecordingId = idPrefix + System.Guid.NewGuid().ToString("N"),
                VesselName = name,
                EndpointPhase = phase,
                EndpointBodyName = KerbinBodyName,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                PlaybackEnabled = true,
            };
    }
}
