using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What the first flight of Heat Control and Lithobrake Exploration Technologies found: a
    /// folding radiator with a mirrored model, and lamps that are a clip of the light itself.</summary>
    [Collection("Sequential")]
    public class MirroredTrackerAndClipLampTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public MirroredTrackerAndClipLampTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            // What the clip read finds in the mod's models.
            LightOnlyClips.LampModuleForTesting = (part, module) =>
                part.StartsWith("LETbay2mOct", StringComparison.Ordinal) && module == LightOnlyClips.BayClip
                || part == "LETlander2mX3" && module == 1 ? "ModuleAnimateGeneric" : null;
        }

        public void Dispose()
        {
            LightOnlyClips.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>Stock's own loop (decompiled ModuleDeployablePart.CalculateTracking) in the plane the
        /// pivot turns in: the angle off the target it comes to rest at, from a start 30 degrees off.</summary>
        private static double RestAngleOfStock(double scaleX, double scaleZ, double offset)
        {
            double pivot = 30.0;
            for (int i = 0; i < 4000; i++)
            {
                double toTarget = -pivot * Math.PI / 180.0;
                double y = offset + Math.Atan2(Math.Sin(toTarget) / scaleX, Math.Cos(toTarget) / scaleZ) * 180.0 / Math.PI;
                pivot += y * 0.01;
            }
            return Math.IEEERemainder(pivot, 360.0);
        }

        // catches: the ghost facing the target where stock settles facing away from it (PP-95,
        // radiator-conformal-3: 179.3 degrees apart).
        [Theory]
        [InlineData(1.0, 0f)]
        [InlineData(8.0, 0f)]
        [InlineData(1.0, 90f)]
        [InlineData(-0.122, 0f)]
        [InlineData(-0.122, 90f)]
        public void ATrackerRestsWhereStockLeavesIt(double scale, float offset)
        {
            var s = new SunTrackingGhostInfo { alignmentOffsetDegrees = offset, mirrored = scale < 0 };
            double ghost = GhostPlaybackLogic.WithAlignmentOffset(0f, GhostPlaybackLogic.StockTrackingOffset(s));
            double apart = Math.IEEERemainder(ghost - RestAngleOfStock(scale, scale, offset), 360.0);
            Assert.True(Math.Abs(apart) < 0.5, $"{apart} degrees apart");
        }

        // The pivot of KIU's left solar panels as the flight of PP-145 measured it: how far the real one
        // and the ghost stood off the neutral pose, and the same Sun seen by the fixed ghost.
        // catches: a tracker under a mirrored parent turning the other way (Lanyue, z mirrored: 58 degrees
        // to the wrong side) or measured from the wrong neutral pose (Tianhe, y mirrored: 54 for 126).
        [Theory]
        [InlineData(0f, 0f, 0.7071068f, -0.7071068f, 1f, 1f, -1f)]
        [InlineData(-0.5f, -0.5f, -0.5f, 0.5f, 1f, -1f, 1f)]
        [InlineData(-0.5f, -0.5f, -0.5f, 0.5f, 1f, 1f, 1f)]
        [InlineData(0.1f, 0.7f, -0.1f, 0.7f, 1f, -1f, -1f)]
        public void ATrackerUnderAMirroredParent_FacesTheSun(
            float x, float y, float z, float w, float sx, float sy, float sz)
        {
            var signs = new Vector3(sx, sy, sz);
            var neutral = new Quaternion(x, y, z, w);
            float norm = Mathf.Sqrt(x * x + y * y + z * z + w * w);
            neutral = new Quaternion(x / norm, y / norm, z / norm, w / norm);
            var s = new SunTrackingGhostInfo { neutralRotation = neutral, parentSigns = signs };
            Quaternion world = GhostPlaybackLogic.MirroredTurn(neutral, signs);
            var sun = new Vector3(0.3f, 0.8f, -0.52f);
            Assert.True(GhostPlaybackLogic.TryComputeAimAngleDegrees(
                sun, world * Vector3.up, world * Vector3.forward, out float aim, out _, out _));

            float half = GhostPlaybackLogic.SunTrackingTurn(s, aim) * Mathf.Deg2Rad / 2f;
            Quaternion pivot = neutral * new Quaternion(0f, (float)Math.Sin(half), 0f, (float)Math.Cos(half));
            // The scene's own geometry: the parent's scale on the turned pivot.
            Vector3 forward = Vector3.Scale(signs, pivot * new Vector3(0f, 0f, sz));
            Vector3 side = Vector3.Scale(signs, pivot * new Vector3(sx, 0f, 0f));
            Assert.True(Vector3.Dot(forward, sun) > 0f, "the panel turns its back to the Sun");
            Assert.Equal(0f, Vector3.Dot(side, sun), 1e-3f);
        }

        [Theory]
        [InlineData(0f, 0.5f)]
        [InlineData(0.5f, 1.25f)]
        [InlineData(0.99999f, 2f)]
        [InlineData(1f, 2f)]
        public void AClipLampFadesBetweenItsEnds(float fraction, float range)
            => Assert.Equal(range, GhostPlaybackLogic.DeployClipLampLevel(0.5f, 2f, fraction), 3e-4f);

        // catches: a clip that only fades a lamp reported as nothing to show.
        [Fact]
        public void AnInfoWithALampOnly_HasSomethingToShow()
            => Assert.True(GhostPlaybackLogic.HasDeployablePose(new DeployableGhostInfo
            {
                transforms = new List<DeployableTransformState>(),
                lamps = new List<DeployClipLamp> { new DeployClipLamp() },
            }));

        private static Recording Visit(string part, PartEventType type, int moduleIndex, params string[] modules)
        {
            var vessel = new ConfigNode("VESSEL");
            ConfigNode node = vessel.AddNode("PART");
            node.AddValue("name", part);
            node.AddValue("persistentId", "7");
            foreach (string m in modules) node.AddNode("MODULE").AddValue("name", m);
            var rec = new Recording { RecordingId = "visit", GhostVisualSnapshot = vessel };
            rec.TrackSections.Add(new TrackSection
            {
                startUT = 0, endUT = 100, environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 5, eventType = type, partName = part, partPersistentId = 7, moduleIndex = moduleIndex,
            });
            return rec;
        }

        private static readonly string[] BayModules = { "ModuleAnimateGeneric", "ModuleAnimateGeneric", "ModuleCargoBay" };

        // catches: a look into a bay with its lamp on kept as a flight.
        [Theory]
        [InlineData("LETbay2mOct1", PartEventType.CargoBayOpened, 0)]
        [InlineData("LETbay2mOct2", PartEventType.CargoBayClosed, 0)]
        [InlineData("LETlander2mX3", PartEventType.DeployableExtended, 1)]
        public void SwitchingTheLamp_IsNoFlight(string part, PartEventType type, int moduleIndex)
        {
            Recording visit = Visit(part, type, moduleIndex,
                part == "LETlander2mX3" ? new[] { "ModuleCommand", "ModuleAnimateGeneric" } : BayModules);
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpSegment(visit, false, out string reason), reason);
            Assert.Contains(logLines, l => l.Contains("[SwitchSegment]") && l.Contains("lightClips=1"));
            Assert.False(GhostingTriggerClassifier.ChangesTheVessel(visit));
        }

        // catches: the doors of those bays, or another bay, taken for a lamp.
        [Theory]
        [InlineData("LETbay2mOct1", PartEventType.DeployableExtended, 1)]
        [InlineData("LETbay2mExp", PartEventType.CargoBayOpened, 0)]
        public void OpeningDoors_IsStillKept(string part, PartEventType type, int moduleIndex)
        {
            Recording visit = Visit(part, type, moduleIndex, BayModules);
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpSegment(visit, false, out string reason));
            Assert.StartsWith("part-event:", reason);
            Assert.True(GhostingTriggerClassifier.ChangesTheVessel(visit));
        }
    }
}
