using System;
using System.Collections.Generic;
using Parsek.Display;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo LOOP-BODY-FIXED-PHASE-MISMATCH, owner ruling 2026-12-09 "Burn stays with its orbit",
    /// review follow-up: every placement tied to another trajectory uses the turn of the
    /// trajectory it is tied to. A Relative placement (the recorded anchor pose, a Relative
    /// section's body-fixed primary or shadow) turns iff its anchor is drawn turned: the anchor
    /// replays on a loop clock and the body is orbit-only for the anchor's own replay set. A live
    /// loop anchor (a real vessel, no recording id) and an anchor drawn on the live clock are
    /// never turned. Each surface (flight mesh, map marker, polyline, Space Center) reads that one
    /// decision.
    /// </summary>
    [Collection("Sequential")]
    public class LoopTurnBackAnchoredTests : IDisposable
    {
        private const double MinmusSiderealSeconds = 40400.0;
        private const double LoopOffsetSeconds = 1077471.259;
        private const double SphereRadius = 1000.0;
        private const double Knob = 123.0;

        private readonly List<string> logLines = new List<string>();

        public LoopTurnBackAnchoredTests()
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

        // ---- fixtures ----

        private static TrajectoryPoint Pt(double ut, string body, double lon)
        {
            return new TrajectoryPoint
            {
                ut = ut, bodyName = body, latitude = 5.0, longitude = lon, altitude = 0.0,
                rotation = Quaternion.identity,
            };
        }

        private static TrackSection Abs(SegmentEnvironment env, string body, double startUT, double endUT)
        {
            return new TrackSection
            {
                environment = env,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = startUT,
                endUT = endUT,
                frames = new List<TrajectoryPoint> { Pt(startUT, body, 10.0), Pt(endUT, body, 20.0) },
            };
        }

        // A Relative section: anchor-local metre offsets in frames, the body-fixed shadow in
        // bodyFixedFrames, both covering [startUT, endUT].
        private static TrackSection Rel(string body, double startUT, double endUT, string anchorRecordingId)
        {
            return new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Relative,
                startUT = startUT,
                endUT = endUT,
                anchorRecordingId = anchorRecordingId,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = startUT, bodyName = body, latitude = 3.0, longitude = 4.0, altitude = 0.0, rotation = Quaternion.identity },
                    new TrajectoryPoint { ut = endUT, bodyName = body, latitude = 3.0, longitude = 4.0, altitude = 0.0, rotation = Quaternion.identity },
                },
                bodyFixedFrames = new List<TrajectoryPoint> { Pt(startUT, body, 30.0), Pt(endUT, body, 40.0) },
            };
        }

        // A station (or a parent vessel) in orbit around `body`: orbit-only for itself.
        private static Recording Orbiter(string id, string body, bool loop = false)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = id,
                TerminalStateValue = TerminalState.Orbiting,
                EndpointBodyName = body,
                LoopPlayback = loop,
            };
            rec.TrackSections.Add(Abs(SegmentEnvironment.ExoBallistic, body, 100, 300));
            rec.Points.Add(Pt(100, body, 10.0));
            rec.Points.Add(Pt(300, body, 20.0));
            return rec;
        }

        // A vessel that coasts on its own, then flies a Relative stretch anchored to `anchorId`.
        private static Recording Partner(string id, string body, string anchorId)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = id,
                TerminalStateValue = TerminalState.Orbiting,
                EndpointBodyName = body,
            };
            rec.TrackSections.Add(Abs(SegmentEnvironment.ExoBallistic, body, 100, 200));
            rec.TrackSections.Add(Rel(body, 200, 300, anchorId));
            rec.Points.Add(Pt(100, body, 10.0));
            rec.Points.Add(Pt(200, body, 20.0));
            rec.Points.AddRange(rec.TrackSections[1].frames);
            return rec;
        }

        private static GhostPlaybackLogic.LoopUnitSet Unit(params int[] members)
        {
            var owner = new Dictionary<int, int>();
            foreach (int m in members) owner[m] = members[0];
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit>
                {
                    { members[0], new GhostPlaybackLogic.LoopUnit(members[0], members, 100, 300, LoopOffsetSeconds, 0) },
                },
                owner);
        }

        private static LoopTurnBack TurnBackOf(int index, List<IPlaybackTrajectory> list,
            GhostPlaybackLogic.LoopUnitSet units, LoopTurnBackBodiesCache cache = null)
        {
            cache = cache ?? new LoopTurnBackBodiesCache();
            cache.BeginFrame();
            return new LoopTurnBack(LoopOffsetSeconds,
                GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, index, list, units));
        }

        // ---- the decision ----

        [Fact]
        public void ChaserAndStation_InOneLoopUnit_BothTurn_TheDockingStaysOnTheStation()
        {
            var list = new List<IPlaybackTrajectory> { Orbiter("station", "Minmus"), Partner("chaser", "Minmus", "station") };
            var units = Unit(0, 1);
            var cache = new LoopTurnBackBodiesCache();
            LoopTurnBack station = TurnBackOf(0, list, units, cache);
            LoopTurnBack chaser = TurnBackOf(1, list, units, cache);

            Assert.Equal(LoopOffsetSeconds, station.ShiftFor("Minmus", Knob));
            Assert.Equal(LoopOffsetSeconds, chaser.AnchoredShiftFor("station", "Minmus", Knob));
            Assert.Equal(station.ShiftFor("Minmus", Knob), chaser.AnchoredShiftFor("station", "Minmus", Knob));
            Assert.Equal(LoopOffsetSeconds, chaser.AnchoredBodyFixedShiftFor("station", "Minmus"));
            // Non-loop: nothing turns.
            Assert.Equal(Knob, default(LoopTurnBack).AnchoredShiftFor("station", "Minmus", Knob));
        }

        [Fact]
        public void Chaser_AnchorDrawnOnTheLiveClock_FollowsItUnturned()
        {
            // The station is another tree's ghost, drawn as its own non-loop ghost (not turned).
            var list = new List<IPlaybackTrajectory> { Orbiter("station", "Minmus"), Partner("chaser", "Minmus", "station") };
            var units = Unit(1);
            LoopTurnBack chaser = TurnBackOf(1, list, units);

            Assert.Equal(Knob, chaser.AnchoredShiftFor("station", "Minmus", Knob));
            Assert.Equal(0.0, chaser.AnchoredBodyFixedShiftFor("station", "Minmus"));
            // The chaser's own Absolute stretch is still turned with its orbit.
            Assert.Equal(LoopOffsetSeconds, chaser.ShiftFor("Minmus", Knob));
        }

        [Fact]
        public void Chaser_AnchorInItsOwnStandaloneLoop_ReadsTheAnchorsOwnBodies()
        {
            var orbiting = Orbiter("station", "Minmus", loop: true);
            var list = new List<IPlaybackTrajectory> { orbiting, Partner("chaser", "Minmus", "station") };
            Assert.True(GhostPlaybackEngine.ShouldLoopPlayback(orbiting));
            Assert.Equal(LoopOffsetSeconds, TurnBackOf(1, list, Unit(1)).AnchoredShiftFor("station", "Minmus", Knob));

            // A looping station that lands on Minmus keeps Minmus on the ground in its own set, so
            // the chaser's placement beside it stays unturned even though the chaser's set alone
            // would call Minmus orbit-only.
            var landed = Orbiter("station", "Minmus", loop: true);
            landed.TerminalStateValue = TerminalState.Landed;
            list[0] = landed;
            LoopTurnBack chaser = TurnBackOf(1, list, Unit(1));
            Assert.Equal(Knob, chaser.AnchoredShiftFor("station", "Minmus", Knob));
            Assert.Equal(LoopOffsetSeconds, chaser.ShiftFor("Minmus", Knob));
        }

        [Fact]
        public void LiveLoopAnchor_OrUnknownAnchor_IsNeverTurned()
        {
            var list = new List<IPlaybackTrajectory> { Orbiter("station", "Minmus"), Partner("chaser", "Minmus", "station") };
            LoopTurnBack chaser = TurnBackOf(1, list, Unit(0, 1));
            Assert.Equal(Knob, chaser.AnchoredShiftFor("", "Minmus", Knob));
            Assert.Equal(Knob, chaser.AnchoredShiftFor(null, "Minmus", Knob));
            Assert.Equal(Knob, chaser.AnchoredShiftFor("someone-else", "Minmus", Knob));
            Assert.Equal(string.Empty, GhostPlaybackLogic.NormalizeTurnBackAnchorId("  "));
            Assert.Equal("station", GhostPlaybackLogic.NormalizeTurnBackAnchorId(" station "));
        }

        // Another mission's station the loop keeps no time with: the ship is drawn on its own samples beside it.
        // catches: a looped ship up to a planet's width away from its own coast while it comes in at such a station.
        [Fact]
        public void BesideAnotherMissionsStation_TheShipTurnsWithItsOwnCoast_ButNotBesideALoopsLiveAnchor()
        {
            Recording chaser = Partner("chaser", "Minmus", null);
            TrackSection beside = chaser.TrackSections[1];
            beside.anchorVesselId = 77u;
            chaser.TrackSections[1] = beside;
            string key = GhostPlaybackLogic.TurnBackAnchorKey(beside);
            Assert.Equal(LoopOffsetSeconds, TurnBackOf(0, new List<IPlaybackTrajectory> { chaser }, Unit(0)).AnchoredShiftFor(key, "Minmus", Knob));

            chaser.LoopAnchorVesselId = 77u;
            Assert.Equal(Knob, TurnBackOf(0, new List<IPlaybackTrajectory> { chaser }, Unit(0)).AnchoredShiftFor(key, "Minmus", Knob));
        }

        [Fact]
        public void ParentAndDebris_BodyFixedPrimaryTurnsLikeTheParent()
        {
            var parent = Orbiter("parent", "Minmus", loop: true);
            var debris = new Recording
            {
                RecordingId = "debris",
                VesselName = "debris",
                IsDebris = true,
                ParentAnchorRecordingId = "parent",
                LoopSyncParentIdx = 0,
                TerminalStateValue = TerminalState.Orbiting,
                EndpointBodyName = "Minmus",
            };
            debris.TrackSections.Add(Rel("Minmus", 150, 250, "parent"));
            debris.TrackSections.Add(Abs(SegmentEnvironment.ExoBallistic, "Minmus", 250, 300));
            var list = new List<IPlaybackTrajectory> { parent, debris };
            var cache = new LoopTurnBackBodiesCache();
            LoopTurnBack parentTb = TurnBackOf(0, list, null, cache);
            LoopTurnBack debrisTb = TurnBackOf(1, list, null, cache);

            // The primary (the Relative section's shadow) and the Absolute tail after it both take
            // the parent's turn, so the debris never parts from its parent nor jumps at the tail.
            Assert.Equal(parentTb.ShiftFor("Minmus", 0.0), debrisTb.AnchoredShiftFor("parent", "Minmus", 0.0));
            Assert.Equal(LoopOffsetSeconds, debrisTb.AnchoredShiftFor("parent", "Minmus", 0.0));
            Assert.Equal(LoopOffsetSeconds, debrisTb.ShiftFor("Minmus", 0.0));
        }

        [Fact]
        public void EvaKerbal_RecordedRelativeToItsVessel_TurnsWithTheVessel()
        {
            var vessel = Orbiter("vessel", "Minmus");
            var kerbal = Partner("kerbal", "Minmus", "vessel");
            kerbal.EvaCrewName = "Jebediah Kerman";
            var list = new List<IPlaybackTrajectory> { vessel, kerbal };
            var units = Unit(0, 1);
            var cache = new LoopTurnBackBodiesCache();
            LoopTurnBack vesselTb = TurnBackOf(0, list, units, cache);
            LoopTurnBack kerbalTb = TurnBackOf(1, list, units, cache);
            Assert.Equal(vesselTb.ShiftFor("Minmus", 0.0), kerbalTb.AnchoredShiftFor("vessel", "Minmus", 0.0));
            Assert.Equal(LoopOffsetSeconds, kerbalTb.AnchoredBodyFixedShiftFor("vessel", "Minmus"));
        }

        [Fact]
        public void ChainedAnchor_ThePoseBelowARelativeAnchor_ReadsThatAnchorsOwnDecision()
        {
            // A chaser (its own standalone loop) docks at a relay (a loop unit) that is itself
            // recorded relative to a station (another standalone loop). The chaser's anchor pose
            // is built from the station's body-fixed samples, so it follows the station as the
            // station's own set draws it, which the relay's set has resolved.
            var station = Orbiter("station", "Minmus", loop: true);
            var relay = Partner("relay", "Minmus", "station");
            var chaser = Partner("chaser", "Minmus", "relay");
            chaser.LoopPlayback = true;
            var list = new List<IPlaybackTrajectory> { station, relay, chaser };
            LoopTurnBack chaserTb = TurnBackOf(2, list, Unit(1));
            Assert.Equal(LoopOffsetSeconds, chaserTb.AnchoredShiftFor("relay", "Minmus", Knob));
            Assert.Equal(LoopOffsetSeconds, chaserTb.AnchoredShiftFor("station", "Minmus", Knob));
        }

        [Fact]
        public void DrawnWithMap_NamesMembersAndAnchors_AndSurvivesMutualAnchors()
        {
            // Two vessels recorded relative to each other, each a standalone loop: resolving one
            // resolves the other through the cache without recursing forever.
            var a = Partner("a", "Minmus", "b");
            a.LoopPlayback = true;
            var b = Partner("b", "Minmus", "a");
            b.LoopPlayback = true;
            var list = new List<IPlaybackTrajectory> { a, b };
            var cache = new LoopTurnBackBodiesCache();
            cache.BeginFrame();
            LoopTurnBackBodies aBodies = GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, 0, list, null);
            LoopTurnBackBodies bBodies = GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, 1, list, null);
            Assert.Same(aBodies, aBodies.DrawnBodiesFor("a"));
            Assert.Same(bBodies, aBodies.DrawnBodiesFor("b"));
            Assert.Same(aBodies, bBodies.DrawnBodiesFor("a"));
            Assert.Null(aBodies.DrawnBodiesFor("nobody"));
            Assert.Equal(0, cache.IndexOfRecording("a", list));
            Assert.Equal(1, cache.IndexOfRecording("b", list));
            Assert.Equal(-1, cache.IndexOfRecording("nobody", list));
        }

        // ---- the resolver names the body-fixed source of an anchor pose ----

        private static TrajectoryPoint XyzPoint(double ut, double x, double y, double z)
        {
            return new TrajectoryPoint
            {
                ut = ut, latitude = x, longitude = y, altitude = z, bodyName = "Minmus",
                rotation = Quaternion.identity,
            };
        }

        [Fact]
        public void RecordedAnchorPose_NamesTheRecordingWhoseBodyFixedSamplesBuiltIt()
        {
            var tree = new RecordingTree { Id = "tree" };
            var station = new Recording
            {
                RecordingId = "station", TreeId = tree.Id, VesselName = "station",
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
            };
            station.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                environment = SegmentEnvironment.ExoBallistic,
                startUT = 0, endUT = 10,
                frames = new List<TrajectoryPoint> { XyzPoint(0, 100, 0, 0), XyzPoint(10, 110, 0, 0) },
                checkpoints = new List<OrbitSegment>(),
            });
            var chaser = new Recording
            {
                RecordingId = "chaser", TreeId = tree.Id, VesselName = "chaser",
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
            };
            chaser.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                environment = SegmentEnvironment.ExoBallistic,
                startUT = 0, endUT = 10,
                anchorRecordingId = "station",
                frames = new List<TrajectoryPoint> { XyzPoint(0, 1, 0, 0), XyzPoint(10, 1, 0, 0) },
                checkpoints = new List<OrbitSegment>(),
            });
            tree.AddOrReplaceRecording(station);
            tree.AddOrReplaceRecording(chaser);
            var context = new RelativeAnchorResolverContext(
                tree, focusRecordingId: "eva", focusTreeId: tree.Id,
                absoluteWorldPositionResolver: p => new Vector3d(p.latitude, p.longitude, p.altitude),
                bodyWorldRotationResolver: p => Quaternion.identity);

            Assert.True(RelativeAnchorResolver.TryResolveAnchorPose(
                context, "station", 5.0, new HashSet<string>(), out AnchorPose direct, out _));
            Assert.Equal("station", direct.BodyFixedRecordingId);
            Assert.Equal("Minmus", direct.BodyFixedBodyName);

            // A single-sample anchor stretch (before and after the same sample) names it too.
            var beacon = new Recording
            {
                RecordingId = "beacon", TreeId = tree.Id, VesselName = "beacon",
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
            };
            beacon.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                environment = SegmentEnvironment.ExoBallistic,
                startUT = 5, endUT = 5,
                frames = new List<TrajectoryPoint> { XyzPoint(5, 100, 0, 0) },
                checkpoints = new List<OrbitSegment>(),
            });
            tree.AddOrReplaceRecording(beacon);
            Assert.True(RelativeAnchorResolver.TryResolveAnchorPose(
                context, "beacon", 5.0, new HashSet<string>(), out AnchorPose single, out _));
            Assert.Equal("beacon", single.BodyFixedRecordingId);
            Assert.Equal("Minmus", single.BodyFixedBodyName);

            // A pose composed through a Relative anchor carries the body-fixed source below it.
            Assert.True(RelativeAnchorResolver.TryResolveAnchorPose(
                context, "chaser", 5.0, new HashSet<string>(), out AnchorPose chained, out _));
            Assert.Equal("chaser", chained.ResolvedRecordingId);
            Assert.Equal("station", chained.BodyFixedRecordingId);
            Assert.Equal("Minmus", chained.BodyFixedBodyName);

            // A live-bound anchor rides a real vessel: no body-fixed source, never turned.
            var live = new RelativeAnchorResolverContext(
                tree, focusRecordingId: "eva", focusTreeId: tree.Id,
                absoluteWorldPositionResolver: p => new Vector3d(p.latitude, p.longitude, p.altitude),
                bodyWorldRotationResolver: p => Quaternion.identity,
                tryResolveLiveLaunchMatchedAnchorPose: (r, ut) => (new Vector3d(1, 2, 3), Quaternion.identity));
            Assert.True(RelativeAnchorResolver.TryResolveAnchorPose(
                live, "station", 5.0, new HashSet<string>(), out AnchorPose bound, out _));
            Assert.Null(bound.BodyFixedRecordingId);
        }

        // ---- map marker / Tracking Station / icon placement: the mesh's decision ----

        [Fact]
        public void MapPlacement_RelativeShadow_FollowsItsAnchor_AsTheMeshDoes()
        {
            var station = Orbiter("station", "Minmus");
            var chaser = Partner("chaser", "Minmus", "station");
            int cached = -1;
            GhostMapPlacementResolver.PlacementPlan plan = GhostMapPlacementResolver.Plan(chaser, 250.0, ref cached);
            Assert.Equal(GhostMapPlacementResolver.SampleFrames.BodyFixedShadow, plan.Frames);
            Assert.True(plan.FromRelativeShadow);
            Assert.Equal("station", plan.ShadowAnchorRecordingId);

            var list = new List<IPlaybackTrajectory> { station, chaser };
            LoopTurnBack inUnit = TurnBackOf(1, list, Unit(0, 1));
            Assert.Equal(inUnit.AnchoredShiftFor("station", "Minmus", Knob),
                GhostMapPlacementResolver.ResolvePlacementShiftSeconds(plan, Knob, inUnit));
            Assert.Equal(LoopOffsetSeconds, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(plan, Knob, inUnit));

            LoopTurnBack liveStation = TurnBackOf(1, list, Unit(1));
            Assert.Equal(Knob, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(plan, Knob, liveStation));
            Assert.Equal(Knob, GhostMapPlacementResolver.ResolvePlacementShiftSeconds(plan, Knob, default(LoopTurnBack)));
        }

        [Fact]
        public void MapPlacement_FlatEndpointSubstitutedFromAShadow_NamesThatSectionsAnchor()
        {
            var chaser = Partner("chaser", "Minmus", "station");
            TrackSection rel = chaser.TrackSections[1];
            int cached = -1;
            GhostMapPlacementResolver.PlacementPlan plan = GhostMapPlacementResolver.PlanFromSamples(
                rel.frames, chaser.TrackSections, 250.0, ref cached, GhostMapPlacementResolver.SampleFrames.FlatPoints);
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.None, plan.Refusal);
            Assert.True(plan.FromRelativeShadow);
            Assert.Equal("station", plan.ShadowAnchorRecordingId);

            // An Absolute flat sample names no anchor.
            cached = -1;
            GhostMapPlacementResolver.PlacementPlan own = GhostMapPlacementResolver.PlanFromSamples(
                chaser.TrackSections[0].frames, chaser.TrackSections, 150.0, ref cached,
                GhostMapPlacementResolver.SampleFrames.FlatPoints);
            Assert.False(own.FromRelativeShadow);
            Assert.Null(own.ShadowAnchorRecordingId);
        }

        // ---- polyline ----

        [Fact]
        public void Polyline_ShadowSample_FollowsItsAnchor_OwnSampleTheLegsTurn()
        {
            var list = new List<IPlaybackTrajectory> { Orbiter("station", "Minmus"), Partner("chaser", "Minmus", "station") };
            LoopTurnBack inUnit = TurnBackOf(1, list, Unit(0, 1));
            LoopTurnBack liveStation = TurnBackOf(1, list, Unit(1));
            var anchors = new[] { null, "station", "" };
            const double legSeconds = 777.0;

            Assert.Equal(legSeconds, GhostTrajectoryPolylineRenderer.LegPointTurnBackSeconds(anchors, 0, legSeconds, inUnit, "Minmus"));
            Assert.Equal(LoopOffsetSeconds, GhostTrajectoryPolylineRenderer.LegPointTurnBackSeconds(anchors, 1, legSeconds, inUnit, "Minmus"));
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.LegPointTurnBackSeconds(anchors, 1, legSeconds, liveStation, "Minmus"));
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.LegPointTurnBackSeconds(anchors, 2, legSeconds, inUnit, "Minmus"));
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.LegPointTurnBackSeconds(anchors, 1, legSeconds, default(LoopTurnBack), "Minmus"));
            // The polyline sample and the map marker read the same decision.
            Assert.Equal(inUnit.AnchoredBodyFixedShiftFor("station", "Minmus"),
                GhostTrajectoryPolylineRenderer.LegPointTurnBackSeconds(anchors, 1, legSeconds, inUnit, "Minmus"));
        }

        // ---- Space Center ----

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

        private static CelestialBody FakeBody()
        {
            return (CelestialBody)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(CelestialBody));
        }

        private static bool SphereTurn(string bodyName, BodyFixedTurn shiftSeconds, out GhostPlaybackLogic.TailPlanetTurn turn)
        {
            double turnedLon = TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(0.0, shiftSeconds.Seconds, FakeBody());
            return GhostPlaybackLogic.TryBuildTailPlanetTurn(
                new Vector3d(0, SphereRadius, 0), Sphere(0.0, 0.0), Sphere(0.0, turnedLon), out turn);
        }

        private static ParsekKSC.KscPoseResolution KscPose(Recording rec, double targetUT, LoopTurnBack turnBack,
            ParsekKSC.KscRecordedAnchorLookup anchorLookup = null)
        {
            int cachedIndex = 0;
            int cachedKey = ParsekKSC.KscFlatPointFrameSourceKey;
            Assert.True(ParsekKSC.TryInterpolateKscPlaybackPose(
                rec, ref cachedIndex, ref cachedKey, targetUT, SphereLookup,
                anchorLookup ?? ((Recording r, TrackSection s, int i, double ut, out ParsekKSC.KscAnchorFrame a) =>
                {
                    a = default(ParsekKSC.KscAnchorFrame);
                    return false;
                }),
                out ParsekKSC.KscPoseResolution pose, OriginBody, SphereTurn,
                replayOffsetSeconds: -LoopOffsetSeconds, loopTurnBack: turnBack));
            return pose;
        }

        [Fact]
        public void Ksc_ChaserResolvedAgainstItsStation_TurnsWithIt_OrStaysWithAnUnturnedOne()
        {
            var station = Orbiter("station", "Kerbin");
            var chaser = Partner("chaser", "Kerbin", "station");
            var list = new List<IPlaybackTrajectory> { station, chaser };
            const double ut = 250.0;

            // The anchor lookup hands back the station's recorded (unturned) pose at the UT, as
            // the resolver does, naming the station as its body-fixed source.
            ParsekKSC.KscPoseResolution stationPlain = KscPose(station, ut, default(LoopTurnBack));
            ParsekKSC.KscRecordedAnchorLookup lookup =
                (Recording r, TrackSection s, int i, double t, out ParsekKSC.KscAnchorFrame a) =>
                {
                    a = new ParsekKSC.KscAnchorFrame(stationPlain.WorldPos, stationPlain.WorldRot, "station", "Kerbin");
                    return true;
                };

            var cache = new LoopTurnBackBodiesCache();
            var units = Unit(0, 1);
            ParsekKSC.KscPoseResolution stationTurned = KscPose(station, ut, TurnBackOf(0, list, units, cache));
            ParsekKSC.KscPoseResolution chaserPlain = KscPose(chaser, ut, default(LoopTurnBack), lookup);
            ParsekKSC.KscPoseResolution chaserTurned = KscPose(chaser, ut, TurnBackOf(1, list, units, cache), lookup);

            double recordedGap = (chaserPlain.WorldPos - stationPlain.WorldPos).magnitude;
            Assert.True(recordedGap > 1.0);
            Assert.True((stationTurned.WorldPos - stationPlain.WorldPos).magnitude > 1.0, "the station turned");
            Assert.True(Math.Abs((chaserTurned.WorldPos - stationTurned.WorldPos).magnitude - recordedGap) < 1e-6,
                "the chaser stays at its recorded offset from the turned station");
            Assert.True((chaserTurned.WorldPos - stationTurned.WorldPos
                - (chaserPlain.WorldPos - stationPlain.WorldPos)).magnitude > 1e-3, "the offset turned with it");

            // The station drawn on the live clock: the chaser follows it unturned.
            ParsekKSC.KscPoseResolution chaserLive = KscPose(chaser, ut, TurnBackOf(1, list, Unit(1)), lookup);
            Assert.Equal(0.0, (chaserLive.WorldPos - chaserPlain.WorldPos).magnitude);
            Assert.Contains(logLines, l => l.Contains("Loop turn-back:") && l.Contains("rec=chaser")
                && l.Contains("surface=ksc"));
        }

        [Fact]
        public void Ksc_BodyFixedPrimary_TurnsLikeItsParent_LiveAnchorPoseNever()
        {
            var parent = Orbiter("parent", "Kerbin", loop: true);
            var child = Partner("child", "Kerbin", "parent");
            child.ParentAnchorRecordingId = "parent";
            child.LoopSyncParentIdx = 0;
            var list = new List<IPlaybackTrajectory> { parent, child };
            const double ut = 250.0;

            ParsekKSC.KscPoseResolution plain = KscPose(child, ut, default(LoopTurnBack));
            Assert.Equal("body-fixed-primary", plain.Branch);
            ParsekKSC.KscPoseResolution turned = KscPose(child, ut, TurnBackOf(1, list, null));
            // The primary sits between lon 30 and 40 at t=0.5; turned it is the same pose with both
            // samples' longitudes shifted by the offset's spin, as the parent's own samples are.
            CelestialBody body = FakeBody();
            Vector3d expected = (Sphere(5.0, TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(30.0, LoopOffsetSeconds, body))
                + Sphere(5.0, TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(40.0, LoopOffsetSeconds, body))) * 0.5;
            Assert.True((turned.WorldPos - expected).magnitude < 1e-6, "turned " + turned.WorldPos + " expected " + expected);

            // A Relative pose with no body-fixed source (a live or inertial anchor) is never turned.
            var pose = ParsekKSC.KscPoseResolution.Success(new Vector3d(1, 2, 3), Quaternion.identity, "relative", "parent");
            Assert.True(ParsekKSC.ApplyKscLoopTurnBack(ref pose, child, child.TrackSections[1], "Kerbin",
                TurnBackOf(1, list, null), OriginBody, SphereTurn));
            Assert.Equal(0.0, (pose.WorldPos - new Vector3d(1, 2, 3)).magnitude);
        }
    }
}
