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
    /// leaves Relative sections and their body-fixed shadows alone, and is the identity for a
    /// non-loop replay. Pure cells over the shared seams plus source gates over the wiring.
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

        private static GhostPlaybackLogic.LoopTurnBack TurnBackFor(Recording rec, double offset)
        {
            var list = new List<IPlaybackTrajectory> { rec };
            return new GhostPlaybackLogic.LoopTurnBack(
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

        private static bool SphereTurn(string bodyName, double shiftSeconds, out GhostPlaybackLogic.TailPlanetTurn turn)
        {
            double turnedLon = TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(0.0, shiftSeconds, FakeBody());
            return GhostPlaybackLogic.TryBuildTailPlanetTurn(
                new Vector3d(0, SphereRadius, 0), Sphere(0.0, 0.0), Sphere(0.0, turnedLon), out turn);
        }

        private static ParsekKSC.KscPoseResolution KscPose(
            Recording rec, double targetUT, GhostPlaybackLogic.LoopTurnBack turnBack)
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

        [Fact]
        public void Polyline_LegDrawLongitude_ZeroIsTheRecordedLongitude_ElseTheTurnedOne()
        {
            CelestialBody body = FakeBody();
            Assert.Equal(37.25, GhostTrajectoryPolylineRenderer.LegDrawLongitude(37.25, null, 0, 0.0, body));
            double turned = GhostTrajectoryPolylineRenderer.LegDrawLongitude(37.25, null, 0, LoopOffsetSeconds, body);
            Assert.Equal(
                TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(37.25, LoopOffsetSeconds, body), turned);
            Assert.NotEqual(37.25, turned);
        }

        [Fact]
        public void Polyline_RelativeShadowSample_KeepsItsLongitude()
        {
            CelestialBody body = FakeBody();
            var mask = new[] { false, true };
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.LegPointTurnBackSeconds(mask, 1, LoopOffsetSeconds));
            Assert.Equal(LoopOffsetSeconds,
                GhostTrajectoryPolylineRenderer.LegPointTurnBackSeconds(mask, 0, LoopOffsetSeconds));
            Assert.Equal(12.0, GhostTrajectoryPolylineRenderer.LegDrawLongitude(12.0, mask, 1, LoopOffsetSeconds, body));
        }

        [Fact]
        public void Polyline_RelativeShadowMask_MarksOnlyRelativeShadowSamples()
        {
            var sections = new List<TrackSection>
            {
                Section(SegmentEnvironment.ExoPropulsive, "Minmus", 0, 10),
                Section(SegmentEnvironment.ExoPropulsive, "Minmus", 10, 20, ReferenceFrame.Relative),
            };
            var legs = new List<GhostTrajectoryPolylineRenderer.LegPolyline>
            {
                new GhostTrajectoryPolylineRenderer.LegPolyline { recordedUTs = new[] { 5.0, 10.0, 15.0, 20.0 } },
                new GhostTrajectoryPolylineRenderer.LegPolyline { recordedUTs = new[] { 1.0, 2.0 } },
            };
            GhostTrajectoryPolylineRenderer.StampRelativeShadowMasks(legs, sections);
            Assert.Equal(new[] { false, false, true, true }, legs[0].relativeShadow);
            Assert.Null(legs[1].relativeShadow);

            // No Relative section anywhere: no mask.
            var absoluteOnly = new List<GhostTrajectoryPolylineRenderer.LegPolyline>
            {
                new GhostTrajectoryPolylineRenderer.LegPolyline { recordedUTs = new[] { 5.0, 15.0 } },
            };
            GhostTrajectoryPolylineRenderer.StampRelativeShadowMasks(
                absoluteOnly, new List<TrackSection> { sections[0] });
            Assert.Null(absoluteOnly[0].relativeShadow);
        }

        // ---- map marker / icon / Tracking Station placement ----

        [Fact]
        public void MapPlacement_OrbitOnlySamplesTakeTheOffset_ShadowAndLandingKeepTheKnob()
        {
            var rec = KerbinOrbitOnlyRecording();
            GhostPlaybackLogic.LoopTurnBack turnBack = TurnBackFor(rec, LoopOffsetSeconds);
            const double knob = 123.0;

            var samples = new GhostMapPlacementResolver.PlacementPlan
            {
                Source = GhostMapPlacementResolver.PlacementSource.Samples,
                BodyName = "Kerbin",
            };
            Assert.Equal(LoopOffsetSeconds,
                GhostMapPlacementResolver.ResolvePlacementShiftSeconds(samples, knob, turnBack));

            var shadow = samples;
            shadow.FromRelativeShadow = true;
            Assert.Equal(knob, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(shadow, knob, turnBack));

            var tail = samples;
            tail.Source = GhostMapPlacementResolver.PlacementSource.OrbitTail;
            Assert.Equal(0.0, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(tail, knob, turnBack));

            var slide = samples;
            slide.Source = GhostMapPlacementResolver.PlacementSource.TailSlide;
            Assert.Equal(LoopOffsetSeconds,
                GhostMapPlacementResolver.ResolvePlacementShiftSeconds(slide, knob, turnBack));

            // Non-loop (default turn-back) and a landing body keep the knob, as today.
            Assert.Equal(knob, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(
                samples, knob, default(GhostPlaybackLogic.LoopTurnBack)));
            rec.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, "Kerbin", 200, 300));
            Assert.Equal(knob, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(
                samples, knob, TurnBackFor(rec, LoopOffsetSeconds)));
        }

        [Fact]
        public void SampleLoopTurnBack_NonLoopHead_IsIdentity_LoopHead_CarriesTheOffset()
        {
            var rec = KerbinOrbitOnlyRecording();
            var list = new List<IPlaybackTrajectory> { rec };
            var cache = new GhostPlaybackLogic.LoopTurnBackBodiesCache();
            cache.BeginFrame();

            // A non-loop head is the live UT: offset 0, nothing turned.
            GhostPlaybackLogic.LoopTurnBack live = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                0, 1077650.0, 1077650.0, list, GhostPlaybackLogic.LoopUnitSet.Empty, cache);
            Assert.False(live.IsActive);
            Assert.Equal(0.0, live.TurnBackOnlyFor("Kerbin"));

            GhostPlaybackLogic.LoopTurnBack loop = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                0, 150.0 + LoopOffsetSeconds, 150.0, list, GhostPlaybackLogic.LoopUnitSet.Empty, cache);
            Assert.True(loop.IsActive);
            Assert.Equal(LoopOffsetSeconds, loop.TurnBackOnlyFor("Kerbin"), 6);
        }

        // ---- Space Center ----

        [Fact]
        public void Ksc_LoopPose_OrbitOnlyBody_IsTurnedBackWithItsSpin()
        {
            var rec = KerbinOrbitOnlyRecording();
            ParsekKSC.KscPoseResolution plain = KscPose(rec, 150.0, default(GhostPlaybackLogic.LoopTurnBack));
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
        public void Ksc_LoopPose_LandingBodyAndRelativeSection_AreUntouched()
        {
            var landing = KerbinOrbitOnlyRecording();
            landing.TrackSections.Insert(0, Section(SegmentEnvironment.SurfaceStationary, "Kerbin", 0, 100));
            ParsekKSC.KscPoseResolution plain = KscPose(landing, 150.0, default(GhostPlaybackLogic.LoopTurnBack));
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

        private static string Src(params string[] parts)
        {
            var all = new List<string> { RepoRoot(), "Source", "Parsek" };
            all.AddRange(parts);
            return File.ReadAllText(Path.Combine(all.ToArray()));
        }

        private static int Count(string text, string literal)
        {
            return Regex.Matches(text, Regex.Escape(literal)).Count;
        }

        [Fact]
        public void Gate_FlightPositionerEntries_OpenTheTurnBackScope_RelativeFilesNeverReadIt()
        {
            Assert.Equal(2, Count(Src("Controllers", "ParsekFlightGhostPositioner.cs"), "BeginLoopTurnBack(state,"));
            Assert.Equal(1, Count(Src("Controllers", "ParsekFlightGhostPositioner.Loop.cs"), "BeginLoopTurnBack(state,"));
            Assert.Equal(1, Count(Src("Controllers", "ParsekFlightGhostPositioner.Orbit.cs"), "BeginLoopTurnBack(state,"));
            foreach (string file in new[]
            {
                "ParsekFlightGhostPositioner.RecordedRelative.cs",
                "ParsekFlightGhostPositioner.RelativeAnchor.cs",
                "ParsekFlightGhostPositioner.BodyFixedPrimary.cs",
            })
            {
                string text = Src("Controllers", file);
                Assert.DoesNotContain("LoopTurnBack", text);
                Assert.DoesNotContain("loopReplayOffset", text);
            }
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
            Assert.Equal(2, Count(legDraw, "LegDrawLongitude(leg.lons[i], leg.relativeShadow, i, turnBackSeconds, body)"));
            Assert.Equal(0, Count(legDraw, "leg.lats[i], leg.lons[i], leg.alts[i]"));
            string main = Src("Display", "GhostTrajectoryPolylineRenderer.cs");
            Assert.Equal(3, Count(main, "turnBackSeconds = ResolveLegTurnBackSeconds("));
            Assert.Equal(2, Count(main, "turnBackSeconds: p.turnBackSeconds"));
            Assert.Contains("p.turnBackSeconds)", Src("Display", "GhostTrajectoryPolylineRenderer.HeadPublish.cs"));
            Assert.Contains("StampRelativeShadowMasks(legs, rec.TrackSections)",
                Src("Display", "GhostTrajectoryPolylineRenderer.Builder.cs"));
            Assert.Contains("turnBackSeconds: turnBackSeconds", Src("MapRender", "TracedPathTreatment.cs"));
        }

        [Fact]
        public void Gate_MapMarkersTrackingStationIconPassAndSpaceCenter_PassTheTurnBack()
        {
            Assert.Contains("ResolveSampleLoopTurnBack(", Src("Controllers", "ParsekFlightMapMarkers.cs"));
            Assert.True(Count(Src("Controllers", "ParsekTrackingStation.cs"), "ResolveCommittedSampleLoopTurnBack(") >= 2
                || Count(Src("Controllers", "ParsekTrackingStation.cs"), "ResolveSampleLoopTurnBack(") >= 2);
            string ksc = Src("Controllers", "ParsekKSC.cs");
            // Every InterpolateAndPositionKsc call names its recording index (the turn-back's key).
            Assert.Equal(4, Regex.Matches(ksc, @"kscPlaybackFrameSourceKey,\s*\w+,\s*recIdx\)").Count);
            Assert.Contains("loopTurnBack))", ksc);
            string kscPlayback = Src("Controllers", "ParsekKSC.Playback.cs");
            Assert.Equal(3, Count(kscPlayback, "&& ApplyKscLoopTurnBack(ref pose, rec,"));
        }
    }
}
