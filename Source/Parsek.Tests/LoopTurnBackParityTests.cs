using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Parsek.Display;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo LOOP-BODY-FIXED-PHASE-MISMATCH, owner ruling 2026-12-09 "Burn stays with its orbit":
    /// the turn-back reaches every surface that draws a body-fixed sample (flight ghost, map
    /// marker and icon, map polyline and its published head, Tracking Station, Space Center),
    /// turns a Relative section's placements with their anchor (LoopTurnBackAnchoredTests), and
    /// is the identity for a non-loop replay. Pure cells over the shared seams plus source gates
    /// over the wiring.
    /// </summary>
    [Collection("Sequential")]
    public class LoopTurnBackParityTests : IDisposable
    {
        private const double MinmusSiderealSeconds = 40400.0;
        private const double LoopOffsetSeconds = 1077471.259;
        private const double SphereRadius = 1000.0;

        private readonly List<string> logLines = new List<string>();

        public LoopTurnBackParityTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => MinmusSiderealSeconds;
            HomeWorld.HomeBodyNameOverrideForTesting = "Kerbin";
        }

        public void Dispose()
        {
            HomeWorld.HomeBodyNameOverrideForTesting = null;
            TrajectoryMath.FrameTransform.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static CelestialBody FakeBody()
        {
            return (CelestialBody)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(CelestialBody));
        }

        private static TrajectoryPoint Pt(double ut, string body, double lon)
        {
            return new TrajectoryPoint
            {
                ut = ut, bodyName = body, latitude = 5.0, longitude = lon, altitude = 0.0,
                rotation = Quaternion.identity,
            };
        }

        private static TrackSection Section(SegmentEnvironment env, string body, double startUT, double endUT,
            ReferenceFrame frame = ReferenceFrame.Absolute)
        {
            var frames = new List<TrajectoryPoint> { Pt(startUT, body, 10.0), Pt(endUT, body, 20.0) };
            return new TrackSection
            {
                environment = env,
                referenceFrame = frame,
                startUT = startUT,
                endUT = endUT,
                frames = frame == ReferenceFrame.Absolute ? frames : null,
                bodyFixedFrames = frame == ReferenceFrame.Relative ? frames : null,
            };
        }

        // A looped orbital piece flown wholly above Kerbin (a standalone loop starting in orbit):
        // Kerbin is orbit-only for it, the one way a Space Center ghost meets the turn-back.
        private static Recording KerbinOrbitOnlyRecording()
        {
            var rec = new Recording
            {
                RecordingId = "orbit-piece",
                VesselName = "Orbit Piece",
                TerminalStateValue = TerminalState.Orbiting,
                EndpointBodyName = "Kerbin",
            };
            rec.TrackSections.Add(Section(SegmentEnvironment.ExoPropulsive, "Kerbin", 100, 200));
            rec.Points.Add(Pt(100, "Kerbin", 10.0));
            rec.Points.Add(Pt(200, "Kerbin", 20.0));
            return rec;
        }

        private static LoopTurnBack TurnBackFor(Recording rec, double offset)
        {
            var list = new List<IPlaybackTrajectory> { rec };
            return new LoopTurnBack(
                offset, GhostPlaybackLogic.BuildLoopTurnBackBodies(new List<int> { 0 }, list));
        }

        private static Vector3d Sphere(double lat, double lon)
        {
            double la = lat * Math.PI / 180.0, lo = lon * Math.PI / 180.0;
            return new Vector3d(
                SphereRadius * Math.Cos(la) * Math.Cos(lo),
                SphereRadius * Math.Sin(la),
                SphereRadius * Math.Cos(la) * Math.Sin(lo));
        }

        private static bool SphereLookup(string bodyName, double lat, double lon, double alt,
            out Vector3d worldPos, out Quaternion bodyRot)
        {
            bodyRot = Quaternion.identity;
            worldPos = Sphere(lat, lon);
            return bodyName == "Kerbin";
        }

        private static bool OriginBody(string bodyName, out Vector3d bodyPos, out double mu)
        {
            bodyPos = Vector3d.zero;
            mu = 3.5316e12;
            return true;
        }

        private static bool SphereTurn(string bodyName, BodyFixedTurn shiftSeconds, out GhostPlaybackLogic.TailPlanetTurn turn)
        {
            double turnedLon = TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(0.0, shiftSeconds.Seconds, FakeBody());
            return GhostPlaybackLogic.TryBuildTailPlanetTurn(
                new Vector3d(0, SphereRadius, 0), Sphere(0.0, 0.0), Sphere(0.0, turnedLon), out turn);
        }

        private static ParsekKSC.KscPoseResolution KscPose(
            Recording rec, double targetUT, LoopTurnBack turnBack)
        {
            int cachedIndex = 0;
            int cachedKey = ParsekKSC.KscFlatPointFrameSourceKey;
            Assert.True(ParsekKSC.TryInterpolateKscPlaybackPose(
                rec, ref cachedIndex, ref cachedKey, targetUT, SphereLookup,
                (Recording r, TrackSection s, int i, double ut, out ParsekKSC.KscAnchorFrame a) =>
                {
                    a = default(ParsekKSC.KscAnchorFrame);
                    return false;
                },
                out ParsekKSC.KscPoseResolution pose, OriginBody, SphereTurn,
                replayOffsetSeconds: -LoopOffsetSeconds, loopTurnBack: turnBack));
            return pose;
        }

        // ---- polyline ----

        // Where the map line draws the recorded longitude (latitude 0: a pole turn keeps it).
        private static double LegLongitude(double lon, string[] mask, int i, BodyFixedTurn turn, LoopTurnBack turnBack,
            string bodyName, CelestialBody body)
        {
            GhostTrajectoryPolylineRenderer.LegDrawPlace(0.0, lon, mask, i, turn, turnBack, bodyName, 0.0, body,
                out double lat, out double drawn);
            Assert.Equal(0.0, lat);
            return drawn;
        }

        [Fact]
        public void Polyline_LegDrawLongitude_ZeroIsTheRecordedLongitude_ElseTheTurnedOne()
        {
            CelestialBody body = FakeBody();
            Assert.Equal(37.25, LegLongitude(
                37.25, null, 0, 0.0, default(LoopTurnBack), "Kerbin", body));
            double turned = LegLongitude(
                37.25, null, 0, LoopOffsetSeconds, default(LoopTurnBack), "Kerbin", body);
            Assert.Equal(
                TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(37.25, LoopOffsetSeconds, body), turned);
            Assert.NotEqual(37.25, turned);
        }

        [Fact]
        public void Polyline_RelativeShadowSample_FollowsItsAnchor_NotTheLegsTurn()
        {
            // The anchor is not in the replay set: its shadow sample keeps its longitude even
            // though the leg's own samples turn; a live loop anchor ("") never turns.
            CelestialBody body = FakeBody();
            var mask = new[] { null, "other-tree-station", "" };
            LoopTurnBack turnBack = TurnBackFor(KerbinOrbitOnlyRecording(), LoopOffsetSeconds);
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.LegPointTurnBackSeconds(
                mask, 1, LoopOffsetSeconds, turnBack, "Kerbin").Seconds);
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.LegPointTurnBackSeconds(
                mask, 2, LoopOffsetSeconds, turnBack, "Kerbin").Seconds);
            Assert.Equal(LoopOffsetSeconds, GhostTrajectoryPolylineRenderer.LegPointTurnBackSeconds(
                mask, 0, LoopOffsetSeconds, turnBack, "Kerbin").Seconds);
            Assert.Equal(12.0, LegLongitude(
                12.0, mask, 1, LoopOffsetSeconds, turnBack, "Kerbin", body));
            // An anchor inside the replay set (here the recording itself) turns with it.
            var self = new[] { "orbit-piece" };
            Assert.Equal(LoopOffsetSeconds, GhostTrajectoryPolylineRenderer.LegPointTurnBackSeconds(
                self, 0, 0.0, turnBack, "Kerbin").Seconds);
        }

        [Fact]
        public void Polyline_RelativeShadowMask_MarksOnlyRelativeShadowSamples()
        {
            var sections = new List<TrackSection>
            {
                Section(SegmentEnvironment.ExoPropulsive, "Minmus", 0, 10),
                Section(SegmentEnvironment.ExoPropulsive, "Minmus", 10, 20, ReferenceFrame.Relative),
                Section(SegmentEnvironment.ExoPropulsive, "Minmus", 20, 30, ReferenceFrame.Relative),
            };
            TrackSection anchored = sections[1];
            anchored.anchorRecordingId = " station ";
            sections[1] = anchored;
            var legs = new List<GhostTrajectoryPolylineRenderer.LegPolyline>
            {
                new GhostTrajectoryPolylineRenderer.LegPolyline { recordedUTs = new[] { 5.0, 10.0, 15.0, 20.0, 25.0 } },
                new GhostTrajectoryPolylineRenderer.LegPolyline { recordedUTs = new[] { 1.0, 2.0 } },
            };
            GhostTrajectoryPolylineRenderer.StampRelativeShadowMasks(legs, sections);
            Assert.Equal(new[] { null, null, "station", "station", "" }, legs[0].relativeShadowAnchor);
            Assert.Null(legs[1].relativeShadowAnchor);

            // No Relative section anywhere: no mask.
            var absoluteOnly = new List<GhostTrajectoryPolylineRenderer.LegPolyline>
            {
                new GhostTrajectoryPolylineRenderer.LegPolyline { recordedUTs = new[] { 5.0, 15.0 } },
            };
            GhostTrajectoryPolylineRenderer.StampRelativeShadowMasks(
                absoluteOnly, new List<TrackSection> { sections[0] });
            Assert.Null(absoluteOnly[0].relativeShadowAnchor);

            // A moment on its own path between two stretches beside a station turns with them, as the marker does
            // there; a recording with a coverage contract of its own keeps it on its own path.
            TrackSection before = anchored, after = anchored;
            before.startUT = 0; before.endUT = 10;
            after.startUT = 10.04; after.endUT = 30;
            var blink = new List<TrackSection>
                { before, Section(SegmentEnvironment.ExoPropulsive, "Minmus", 10, 10.04), after };
            var around = new List<GhostTrajectoryPolylineRenderer.LegPolyline>
            {
                new GhostTrajectoryPolylineRenderer.LegPolyline { recordedUTs = new[] { 5.0, 10.01, 10.03, 20.0 } },
            };
            GhostTrajectoryPolylineRenderer.StampRelativeShadowMasks(around, blink);
            Assert.Equal(new[] { "station", "station", "station", "station" }, around[0].relativeShadowAnchor);
            GhostTrajectoryPolylineRenderer.StampRelativeShadowMasks(around, blink, ownCoverage: true);
            Assert.Equal(new[] { "station", null, null, "station" }, around[0].relativeShadowAnchor);
        }

        // ---- map marker / icon / Tracking Station placement ----

        [Fact]
        public void MapPlacement_OrbitOnlySamplesTakeTheOffset_UnturnedAnchorShadowAndLandingKeepTheKnob()
        {
            var rec = KerbinOrbitOnlyRecording();
            LoopTurnBack turnBack = TurnBackFor(rec, LoopOffsetSeconds);
            const double knob = 123.0;

            var samples = new GhostMapPlacementResolver.PlacementPlan
            {
                Source = GhostMapPlacementResolver.PlacementSource.Samples,
                BodyName = "Kerbin",
            };
            Assert.Equal(LoopOffsetSeconds,
                GhostMapPlacementResolver.ResolvePlacementShiftSeconds(samples, knob, turnBack));

            // A shadow placement follows its anchor: a live loop anchor or one outside the replay
            // set keeps the knob, an anchor drawn turned takes the offset.
            var shadow = samples;
            shadow.FromRelativeShadow = true;
            Assert.Equal(knob, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(shadow, knob, turnBack));
            shadow.ShadowAnchorRecordingId = "other-tree-station";
            Assert.Equal(knob, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(shadow, knob, turnBack));
            shadow.ShadowAnchorRecordingId = "orbit-piece";
            Assert.Equal(LoopOffsetSeconds,
                GhostMapPlacementResolver.ResolvePlacementShiftSeconds(shadow, knob, turnBack));

            var tail = samples;
            tail.Source = GhostMapPlacementResolver.PlacementSource.OrbitTail;
            Assert.Equal(0.0, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(tail, knob, turnBack));

            var slide = samples;
            slide.Source = GhostMapPlacementResolver.PlacementSource.TailSlide;
            Assert.Equal(LoopOffsetSeconds,
                GhostMapPlacementResolver.ResolvePlacementShiftSeconds(slide, knob, turnBack));

            // Non-loop (default turn-back) and a landing body keep the knob, as today.
            Assert.Equal(knob, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(
                samples, knob, default(LoopTurnBack)));
            rec.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, "Kerbin", 200, 300));
            Assert.Equal(knob, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(
                samples, knob, TurnBackFor(rec, LoopOffsetSeconds)));
        }

        [Fact]
        public void SampleLoopTurnBack_NonLoopHead_IsIdentity_LoopHead_CarriesTheOffset()
        {
            var rec = KerbinOrbitOnlyRecording();
            var list = new List<IPlaybackTrajectory> { rec };
            var cache = new LoopTurnBackBodiesCache();
            cache.BeginFrame();

            // A non-loop head is the live UT: offset 0, nothing turned.
            LoopTurnBack live = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                0, 1077650.0, 1077650.0, list, GhostPlaybackLogic.LoopUnitSet.Empty, cache);
            Assert.False(live.IsActive);
            Assert.Equal(0.0, live.BodyFixedShiftFor("Kerbin"));

            LoopTurnBack loop = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                0, 150.0 + LoopOffsetSeconds, 150.0, list, GhostPlaybackLogic.LoopUnitSet.Empty, cache);
            Assert.True(loop.IsActive);
            Assert.Equal(LoopOffsetSeconds, loop.BodyFixedShiftFor("Kerbin").Seconds, 6);
        }

        // ---- Space Center ----

        [Fact]
        public void Ksc_LoopPose_OrbitOnlyBody_IsTurnedBackWithItsSpin()
        {
            var rec = KerbinOrbitOnlyRecording();
            ParsekKSC.KscPoseResolution plain = KscPose(rec, 150.0, default(LoopTurnBack));
            ParsekKSC.KscPoseResolution turned = KscPose(rec, 150.0, TurnBackFor(rec, LoopOffsetSeconds));

            // The segment pose sits between lon 10 and 20 at t=0.5; the turned pose is the same
            // pose with both samples' longitudes shifted by the offset's spin.
            CelestialBody body = FakeBody();
            Vector3d expected = (Sphere(5.0, TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(10.0, LoopOffsetSeconds, body))
                + Sphere(5.0, TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(20.0, LoopOffsetSeconds, body))) * 0.5;
            Assert.True((turned.WorldPos - expected).magnitude < 1e-6,
                "turned pose " + turned.WorldPos + " expected " + expected);
            Assert.True((plain.WorldPos - turned.WorldPos).magnitude > 1.0);
            Assert.Contains(logLines, l => l.Contains("[Playback]") && l.Contains("Loop turn-back:")
                && l.Contains("rec=orbit-piece") && l.Contains("body=Kerbin") && l.Contains("surface=ksc"));
        }

        [Fact]
        public void Ksc_LoopPose_LandingBodyAndUnsourcedRelativePose_AreUntouched()
        {
            var landing = KerbinOrbitOnlyRecording();
            landing.TrackSections.Insert(0, Section(SegmentEnvironment.SurfaceStationary, "Kerbin", 0, 100));
            ParsekKSC.KscPoseResolution plain = KscPose(landing, 150.0, default(LoopTurnBack));
            ParsekKSC.KscPoseResolution looped = KscPose(landing, 150.0, TurnBackFor(landing, LoopOffsetSeconds));
            Assert.Equal(0.0, (plain.WorldPos - looped.WorldPos).magnitude);
            Assert.Equal(plain.WorldRot.x, looped.WorldRot.x);
            Assert.Equal(plain.WorldRot.y, looped.WorldRot.y);
            Assert.Equal(plain.WorldRot.z, looped.WorldRot.z);
            Assert.Equal(plain.WorldRot.w, looped.WorldRot.w);

            var pose = ParsekKSC.KscPoseResolution.Success(new Vector3d(1, 2, 3), Quaternion.identity, "relative", "a");
            var orbitOnly = KerbinOrbitOnlyRecording();
            Assert.True(ParsekKSC.ApplyKscLoopTurnBack(ref pose, orbitOnly,
                Section(SegmentEnvironment.ExoPropulsive, "Kerbin", 0, 10, ReferenceFrame.Relative), "Kerbin",
                TurnBackFor(orbitOnly, LoopOffsetSeconds), OriginBody, SphereTurn));
            Assert.Equal(0.0, (pose.WorldPos - new Vector3d(1, 2, 3)).magnitude);
        }

        // ---- source gates over the wiring ----

        private static string RepoRoot()
        {
            return Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
        }

        internal static string Src(params string[] parts)
        {
            var all = new List<string> { RepoRoot(), "Source", "Parsek" };
            all.AddRange(parts);
            return SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(Path.Combine(all.ToArray())));
        }

        private static int Count(string text, string literal)
        {
            return Regex.Matches(text, Regex.Escape(literal)).Count;
        }

        [Fact]
        public void Gate_FlightPositionerEntries_OpenTheTurnBackScope_RelativePlacementsFollowTheirAnchor()
        {
            Assert.Equal(3, Count(Src("Controllers", "ParsekFlightGhostPositioner.cs"), "BeginLoopTurnBack(state,"));
            Assert.Equal(1, Count(Src("Controllers", "ParsekFlightGhostPositioner.Loop.cs"), "BeginLoopTurnBack(state,"));
            Assert.Equal(1, Count(Src("Controllers", "ParsekFlightGhostPositioner.Orbit.cs"), "BeginLoopTurnBack(state,"));

            // Recorded-anchor Relative: the scope opens around the composition, the pose is turned
            // with its anchor, and the LateUpdate re-apply carries the same turn-back.
            string recorded = Src("Controllers", "ParsekFlightGhostPositioner.RecordedRelative.cs");
            Assert.Contains("BeginLoopTurnBack(state, ut, traj.RecordingId)", recorded);
            Assert.Equal(2, Count(recorded, "relativeLoopTurnBack = activeLoopTurnBack"));
            Assert.Contains("activeRelativeAnchorRecordingId =\n                GhostPlaybackLogic.TurnBackAnchorKey(target.Section);", recorded.Replace("\r\n", "\n"));
            string anchor = Src("Controllers", "ParsekFlightGhostPositioner.RelativeAnchor.cs");
            Assert.Contains("TurnRecordedAnchorPoseBack(turnBack, anchorPose, recordingId,", anchor);
            Assert.Contains("e.relativeLoopTurnBack", Src("Controllers", "ParsekFlightPlaybackHost.cs"));

            // Body-fixed primary: the shadow is placed under its section's anchor decision.
            Assert.Contains("BeginRelativeLoopTurnBack(state, playbackUT, target.RecordingId, target.Section)",
                Src("Controllers", "ParsekFlightGhostPositioner.BodyFixedPrimary.cs"));

            // The live-anchor loop path (LoopAnchorVesselId) rides a real vessel: never turned.
            string loop = Src("Controllers", "ParsekFlightGhostPositioner.Loop.cs");
            int liveStart = loop.IndexOf("void InterpolateAndPositionLoopRelative(", StringComparison.Ordinal);
            Assert.True(liveStart >= 0);
            string livePath = loop.Substring(liveStart);
            Assert.DoesNotContain("TurnRecordedAnchorPoseBack", livePath);
            Assert.DoesNotContain("BeginRelativeLoopTurnBack", livePath);
            Assert.DoesNotContain("AnchoredShiftFor", livePath);
        }

        [Fact]
        public void Gate_EngineStampsEveryPlacedState()
        {
            string engine = Src("Ghost", "GhostPlaybackEngine.cs");
            int lookup = engine.IndexOf("ghostStates.TryGetValue(i, out state)", StringComparison.Ordinal);
            int stamp = engine.IndexOf("BeginLoopTurnBackScope(i, traj, trajectories,", StringComparison.Ordinal);
            Assert.True(lookup >= 0 && stamp > lookup, "the scope opens after the entry's state lookup");
            Assert.Contains("StampNewStateLoopTurnBack(state)", Src("Ghost", "GhostPlaybackEngine.SpawnDestroy.cs"));
        }

        [Fact]
        public void Gate_PolylineDrawsEveryLegSampleThroughTheTurnBack()
        {
            string legDraw = Src("Display", "GhostTrajectoryPolylineRenderer.LegDraw.cs");
            Assert.Equal(2, Count(legDraw, "LegDrawPosition(leg, i, turnBackSeconds, turnBack,"));
            Assert.Equal(0, Count(legDraw, "leg.lats[i], leg.lons[i], leg.alts[i]"));
            string main = Src("Display", "GhostTrajectoryPolylineRenderer.cs");
            Assert.Equal(3, Count(main, "turnBackSeconds = ResolveLegTurnBackSeconds("));
            Assert.Equal(3, Count(main, "turnBack = ResolveLegLoopTurnBack("));
            // The leg the ship is on: asked once, for the turn and for whether it is drawn as flown.
            Assert.Equal(1, Count(main, "legTurnBack = ResolveLegLoopTurnBack("));
            Assert.Equal(1, Count(main, "turnBack = legTurnBack,"));
            Assert.Equal(2, Count(main, "turnBackSeconds: p.turnBackSeconds, turnBack: p.turnBack"));
            string head = Src("Display", "GhostTrajectoryPolylineRenderer.HeadPublish.cs");
            Assert.Contains("p.turnBackSeconds, p.turnBack, p.anchorSegments,", head);
            Assert.Contains("LegDrawPosition(leg, i, turnBackSeconds, turnBack,", head);
            Assert.Contains("StampRelativeShadowMasks(legs, rec.TrackSections, ",
                Src("Display", "GhostTrajectoryPolylineRenderer.Builder.cs"));
            Assert.Contains("turnBackSeconds: turnBackSeconds,", Src("MapRender", "TracedPathTreatment.cs"));
            Assert.Contains("turnBack: turnBack", Src("MapRender", "TracedPathTreatment.cs"));
        }

        [Fact]
        public void Gate_MapMarkersTrackingStationIconPassAndSpaceCenter_PassTheTurnBack()
        {
            // The single marker and the per-launch overlap copies.
            Assert.True(Count(Src("Controllers", "ParsekFlightMapMarkers.cs"), "ResolveSampleLoopTurnBack(") >= 2);
            Assert.True(Count(Src("Controllers", "ParsekTrackingStation.cs"), "ResolveCommittedSampleLoopTurnBack(") >= 2
                || Count(Src("Controllers", "ParsekTrackingStation.cs"), "ResolveSampleLoopTurnBack(") >= 2);
            string ksc = Src("Controllers", "ParsekKSC.cs");
            // Every InterpolateAndPositionKsc call names its recording index (the turn-back's key).
            Assert.Equal(4, Regex.Matches(ksc, @"kscPlaybackFrameSourceKey,\s*\w+,\s*recIdx\)").Count);
            Assert.Contains("loopTurnBack))", ksc);
            string kscPlayback = Src("Controllers", "ParsekKSC.Playback.cs");
            Assert.Equal(3, Count(kscPlayback, "&& ApplyKscLoopTurnBack(ref pose, rec,"));
        }

        [Fact]
        public void EngineStampsTheTurnedConicBody_OnEveryStatePath()
        {
            string src = Src("Ghost", "GhostPlaybackEngine.LoopTurnBack.cs");
            Assert.Contains("turnedConicScopeBodies = Reaim.ReaimedPieceTrajectory.TurnedConicBodiesOf(traj);", src);
            Assert.Contains("StampLoopTurnBack(primary, loopTurnBackScopeBodies, liveUT, turnedConicScopeBodies);", src);
            Assert.Contains("StampLoopTurnBack(copies[k], loopTurnBackScopeBodies, liveUT, turnedConicScopeBodies);", src);
            Assert.Contains("loopTurnBackScopeLiveUT,\n                turnedConicScopeBodies);", src.Replace("\r\n", "\n"));
        }
    }
}
