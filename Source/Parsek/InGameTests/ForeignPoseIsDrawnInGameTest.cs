using System;
using System.Globalization;
using Parsek.InGameTests.Helpers;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A map vessel owned by a foreign lane shows its icon where the lane says the ghost is, through
    /// the same placement pass, writer and line Postfix as an own ghost, inside one synchronous body
    /// (no physics step between its steps):
    /// <list type="number">
    /// <item>the lane gives a pose on the ground of the active body: Placed, the stock icon (OBJ) at
    /// that pose, no stock line, no plain marker, and a physics-tick drive keeps it there;</item>
    /// <item>the lane says the ghost has ended: no icon;</item>
    /// <item>the lane says it has not started: hidden, no icon;</item>
    /// <item>nobody answers for it: no icon, as before a lane could answer.</item>
    /// </list>
    /// Needs no race save.
    /// </summary>
    public class ForeignPoseIsDrawnInGameTest
    {
        private const string Tag = "TestRunner";
        private const double OffsetMeters = 100.0;

        [InGameTest(Category = "GhostMap", Scene = GameScenes.FLIGHT,
            Description = "A foreign lane's ghost standing on the ground shows the stock icon at the pose its lane gives, with no stock line, and no icon once the lane says it ended, has not started, or no longer answers")]
        public void ForeignPoseIsDrawn()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (HighLogic.CurrentGame == null || HighLogic.CurrentGame.flightState == null
                || active == null || active.mainBody == null)
            {
                InGameAssert.Skip("Needs a current game and an active vessel with a main body in FLIGHT");
                return;
            }

            CelestialBody body = active.mainBody;
            double ut = Planetarium.GetUniversalTime();
            string suffix = Guid.NewGuid().ToString("N").Substring(0, 8);
            double lat = active.latitude + OffsetMeters / body.Radius * (180.0 / Math.PI);
            if (lat > 90.0)
                lat = 90.0;
            double lon = active.longitude;
            var owner = new GhostMapVesselOwner("foreign-pose-test", "foreign-pose-" + suffix);
            var lane = new ForeignGhostPoseWitness(owner, body, lat, lon, body.TerrainAltitude(lat, lon));

            IForeignGhostPose priorProvider = GhostMapVessels.RegisterForeignPoseProvider(lane);
            Vessel ghost = null;
            uint pid = 0u;
            try
            {
                InGameAssert.IsTrue(lane.TryBuildVessel(
                        GhostMapPresence.GhostVesselNamePrefix + "Parsek Foreign Pose " + suffix, ut,
                        "ForeignPoseIsDrawn", out GhostMapVesselLoad load),
                    "the foreign lane's map vessel must load");
                ghost = load.Vessel;
                pid = ghost.persistentId;
                InGameAssert.IsTrue(ghost.orbitRenderer != null && ghost.orbitDriver != null,
                    "the map vessel must have its orbit renderer and driver");
                IconRevealDriveInGameTest.EnsureOrbitLine(ghost.orbitRenderer);

                // 1. A pose on the ground.
                GhostIconMode onGround = Step(ghost, ut);
                InGameAssert.IsTrue(lane.Asked > 0, "the placement pass must ask the lane for its ghost");
                InGameAssert.IsTrue(onGround == GhostIconMode.Placed,
                    "a foreign ghost with a recorded pose must be Placed, was " + onGround);
                InGameAssert.IsTrue(ghost.orbitRenderer.drawIcons == OrbitRendererBase.DrawIcons.OBJ,
                    "a Placed foreign ghost shows the stock icon, was " + ghost.orbitRenderer.drawIcons);
                InGameAssert.IsFalse(ghost.orbitRenderer.OrbitLine.active,
                    "the carrier orbit of a foreign ghost is never drawn");
                InGameAssert.IsFalse(GhostMapPresence.ShouldDrawNonProtoMarkerForGhost(pid),
                    "no plain marker beside the stock icon");
                double tolerance = AssertAtPose(ghost, body, lane, "after the pass");
                ghost.orbitDriver.updateFromParameters();
                AssertAtPose(ghost, body, lane, "after a physics-tick drive");

                // 2. Ended, 3. not started, 4. nobody answers.
                lane.Kind = GhostIconPoseKind.PastEnd;
                AssertNoIcon(ghost, ut, "ended", GhostIconMode.Fallback);
                lane.Kind = GhostIconPoseKind.Recorded;
                InGameAssert.IsTrue(Step(ghost, ut) == GhostIconMode.Placed, "the icon must come back with the pose");
                lane.Kind = GhostIconPoseKind.BeforeStart;
                AssertNoIcon(ghost, ut, "not started", GhostIconMode.Hidden);
                GhostMapVessels.UnregisterForeignPoseProvider(lane);
                int asked = lane.Asked;
                AssertNoIcon(ghost, ut, "no provider", GhostIconMode.Fallback);
                InGameAssert.AreEqual(asked, lane.Asked, "an unregistered lane is not asked");

                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "ForeignPoseIsDrawn: pid={0} body={1} onGround={2} tolerance={3:F3}m asked={4}",
                    pid, body.bodyName, onGround, tolerance, asked));
            }
            finally
            {
                ForeignGhostPoseWitness.RemoveVessel(ghost, pid, Tag);
                GhostMapVessels.UnregisterForeignPoseProvider(lane);
                if (priorProvider != null)
                    GhostMapVessels.RegisterForeignPoseProvider(priorProvider);
            }
            InGameAssert.IsFalse(GhostMapVessels.IsGhostMapVessel(pid), "the cleanup must unregister the ghost");
        }

        // The pass, then stock's renderer step as the line Postfix leaves it.
        private static GhostIconMode Step(Vessel ghost, double ut)
        {
            InGameAssert.IsTrue(GhostIconPlacementPass.TryPlaceOneForTesting(ghost, ut, out GhostIconMode mode),
                "the placement pass addon must be running");
            GhostOrbitLinePatch.Postfix(ghost.orbitRenderer);
            return mode;
        }

        private static void AssertNoIcon(Vessel ghost, double ut, string label, GhostIconMode expected)
        {
            GhostIconMode mode = Step(ghost, ut);
            InGameAssert.IsTrue(mode == expected, label + ": mode must be " + expected + ", was " + mode);
            InGameAssert.IsTrue(ghost.orbitRenderer.drawIcons == OrbitRendererBase.DrawIcons.NONE,
                label + ": no stock icon, was " + ghost.orbitRenderer.drawIcons);
            InGameAssert.IsFalse(ghost.orbitRenderer.OrbitLine.active, label + ": no stock line");
        }

        // Both what the map icon reads (the vessel's CoMD) and the transform.
        private static double AssertAtPose(
            Vessel ghost, CelestialBody body, ForeignGhostPoseWitness lane, string label)
        {
            Vector3d expected = body.position + lane.BodyRelativeNow;
            double maxAxis = Math.Max(Math.Abs(expected.x), Math.Max(Math.Abs(expected.y), Math.Abs(expected.z)));
            double tolerance = InGameFixtureMath.SceneFloatGridToleranceMeters(maxAxis);
            InGameAssert.IsLessThan((ghost.CoMD - expected).magnitude, tolerance,
                label + ": the icon sits at the lane's pose");
            InGameAssert.IsLessThan(((Vector3d)ghost.transform.position - expected).magnitude, tolerance,
                label + ": the vessel's transform sits at the lane's pose");
            return tolerance;
        }
    }
}
