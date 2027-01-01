using System;

namespace Parsek.InGameTests.Helpers
{
    /// <summary>
    /// A foreign lane with one ghost standing at a fixed place on a body: the pose provider the
    /// icon placement pass asks, and the ghost's map vessel built and removed the way a lane does
    /// it (the orbit build on a carrier orbit seeded at the pose; <c>Die</c> inside a teardown
    /// scope, then unregister).
    /// </summary>
    internal sealed class ForeignGhostPoseWitness : IForeignGhostPose
    {
        private readonly GhostMapVesselOwner owner;
        private readonly CelestialBody body;
        private readonly double latitude;
        private readonly double longitude;
        private readonly double altitude;

        /// <summary>What the lane says about its ghost now.</summary>
        internal GhostIconPoseKind Kind = GhostIconPoseKind.Recorded;

        /// <summary>How often the placement pass asked for this ghost.</summary>
        internal int Asked;

        internal ForeignGhostPoseWitness(
            GhostMapVesselOwner owner, CelestialBody body, double latitude, double longitude, double altitude)
        {
            this.owner = owner;
            this.body = body;
            this.latitude = latitude;
            this.longitude = longitude;
            this.altitude = altitude;
        }

        /// <summary>The place minus the body's centre, in this frame's world axes.</summary>
        internal Vector3d BodyRelativeNow
        {
            get { return body.GetWorldSurfacePosition(latitude, longitude, altitude) - body.position; }
        }

        public bool TryGetPose(GhostMapVesselOwner asked, double ut, out ForeignGhostPose pose)
        {
            pose = default(ForeignGhostPose);
            if (asked.LaneId != owner.LaneId || asked.RecordingId != owner.RecordingId)
                return false;
            Asked++;
            pose.Kind = Kind;
            pose.Body = body;
            pose.BodyRelative = BodyRelativeNow;
            pose.SampleUT = ut;
            return true;
        }

        public bool IsFilteredOut(GhostMapVesselOwner asked) => false;

        /// <summary>
        /// Builds the ghost's map vessel at the place: the carrier orbit an own ghost on the pad
        /// gets, through <see cref="GhostMapVessels.TryLoadGhostProtoVessel"/> under this lane.
        /// </summary>
        internal bool TryBuildVessel(string vesselName, double ut, string context, out GhostMapVesselLoad load)
        {
            Vector3d relative = BodyRelativeNow;
            Vector3d seed = GhostIconPlacement.ComputeCarrierSeedVelocity(
                relative, Vector3d.zero, body.angularVelocity, out _);
            var orbit = new Orbit();
            OrbitReseed.FromWorldPosAndRecordedVelocity(orbit, body, body.position + relative, seed, ut);
            InGameAssert.IsFalse(OrbitReseed.HasNonFiniteOrbitElement(orbit, out string nonFinite),
                "the carrier orbit must be finite: " + nonFinite);
            return GhostMapVessels.TryLoadGhostProtoVessel(
                orbit, vesselName, VesselType.Ship, owner, context, out load);
        }

        /// <summary>Removes the ghost's map vessel and what the icon passes keep per pid. Never throws.</summary>
        internal static void RemoveVessel(Vessel ghost, uint pid, string logTag)
        {
            if (ghost != null)
            {
                GhostMapVessels.BeginTeardown();
                try { ghost.Die(); }
                catch (Exception ex)
                {
                    ParsekLog.Warn(logTag, "Foreign ghost cleanup: Die() threw: " + ex.Message);
                }
                finally { GhostMapVessels.EndTeardown(); }
            }
            if (pid == 0u)
                return;
            GhostMapVessels.Unregister(pid);
            GhostMapPresence.ghostsWithSuppressedIcon.Remove(pid);
            GhostIconPlacement.Forget(pid);
            GhostIconPlacedWriter.Forget(pid);
        }
    }
}
