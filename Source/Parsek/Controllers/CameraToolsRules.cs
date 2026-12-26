using UnityEngine;

namespace Parsek
{
    /// <summary>The pure decisions of Camera Tools in a watch (docs/dev/design-far-watch.md 7.10).</summary>
    internal static class CameraToolsRules
    {
        // More than twice the way the ship can fly in the time, plus this, is another place: the
        // next lap of a loop, or a step to another ship.
        internal const double JumpSlackMeters = 500.0;

        /// <summary>
        /// The mod works from the active vessel, so in a watch it may run only while that is the
        /// camera drone, which flies with the watched ship.
        /// </summary>
        internal static bool MayRun(bool watching, bool droneIsActiveVessel, bool bridgeUsable)
        {
            return !watching || (droneIsActiveVessel && bridgeUsable);
        }

        /// <summary>
        /// The mod's revert points stock's camera at the active vessel even when the mod is off.
        /// In a watch that would only take the view off the watched ship, so it is skipped, unless
        /// stock's camera is stopped and the revert is what starts it again.
        /// </summary>
        internal static bool MayRevert(bool watching, bool toolActive, bool flightView, bool stockCameraRuns)
        {
            return !watching || toolActive || !flightView || !stockCameraRuns;
        }

        /// <summary>True for the modes whose camera stands in the world, not by the ship.</summary>
        internal static bool StandsInTheWorld(CameraToolsMode mode)
        {
            return mode == CameraToolsMode.Stationary || mode == CameraToolsMode.GroundPath;
        }

        internal static bool IsJump(double movedMeters, double speed, double elapsedSeconds)
        {
            return movedMeters > JumpSlackMeters + 2.0 * speed * System.Math.Max(0.0, elapsedSeconds);
        }

        /// <summary>
        /// How far the ship leaves a standing camera behind in one step: all it moved, but no
        /// faster than the mod's "Max Relative Vel." The mod applies that limit per physics tick,
        /// which a long frame or a warp exceeds at orbital speed, so the speeds are compared here
        /// and never a distance with a time: in the frame where the warp rate changes the ship has
        /// moved for longer than the clock says. As in the mod, a ship slower than half the limit is
        /// not limited, and a negative limit takes the camera ahead of the ship.
        /// </summary>
        internal static Vector3d StandingStep(Vector3d moved, double limit, double shipSpeed, double passingSpeed)
        {
            if (passingSpeed <= 0.0 || shipSpeed <= limit / 2.0 || passingSpeed <= limit)
                return moved;
            return moved * (limit / passingSpeed);
        }

        /// <summary>
        /// A point that stood still by a planet, in scene coordinates now. The planet's own scene
        /// position is a double and moves with every shift of the scene's origin, so the point
        /// needs no account of the shifts themselves.
        /// </summary>
        internal static Vector3d StandingPoint(Vector3d planetNow, Vector3d fromPlanet, Vector3d drift)
        {
            return planetNow + fromPlanet + drift;
        }

        /// <summary>
        /// The place a camera is held at, after a frame in which the mod or the player may have
        /// moved it: what it was moved by since it was set is added, so the double never takes over
        /// the camera's own float rounding.
        /// </summary>
        internal static Vector3d KeptPlace(Vector3d kept, Vector3 set, Vector3 now)
        {
            return kept + ((Vector3d)now - (Vector3d)set);
        }
    }
}
