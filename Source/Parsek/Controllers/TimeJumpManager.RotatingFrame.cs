using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>What the epoch-shift jump does with one loaded vessel it shifts.</summary>
    internal enum EpochShiftFrameVerdict
    {
        /// <summary>No rotating reference frame: the world is inertial, so the vessel's world
        /// state after the jump still is its epoch-shifted orbit.</summary>
        NoRotatingFrame,
        /// <summary>Already on rails: stock places it from its epoch-shifted orbit under the
        /// frame of the new clock.</summary>
        AlreadyPacked,
        /// <summary>On the surface: it stays where it is on the ground, as before.</summary>
        OnSurface,
        /// <summary>Inside the atmosphere: it keeps its place over the ground, as before (the
        /// epoch shift is approximate there anyway).</summary>
        InAtmosphere,
        /// <summary>In physics above the atmosphere while the frame rotates: put on rails
        /// before the shift so the shifted orbit, not the ground-fixed world state, carries it
        /// across the jump.</summary>
        PackForRotatingFrame,
    }

    internal static partial class TimeJumpManager
    {
        /// <summary>
        /// Fixed updates stock's unpack is held after an epoch-shift jump that packed vessels
        /// for a rotating frame (stock's own hold after an orbit set, <c>PostOrbitSet</c>). The
        /// first fixed update rebuilds <c>Planetarium.Zup</c> for the new clock and places every
        /// packed vessel from its orbit; the hold keeps <c>OrbitPhysicsManager.LateUpdate</c>
        /// from unpacking one at its pre-jump world position before that.
        /// </summary>
        internal const int EpochShiftRotatingFrameUnpackHoldFixedUpdates = 10;

        /// <summary>
        /// Pure. Whether the epoch-shift jump puts a loaded vessel on rails before it captures
        /// the vessel's state.
        /// <para>Why: while a rotating reference frame is active (some body has
        /// <c>inverseRotation</c> set, the world co-rotates with it), <c>Planetarium.Zup</c>
        /// follows the clock only at the next <c>CelestialBody.CBUpdate</c> (decompiled:
        /// <c>InverseRotAngle = rotationAngle - directRotAngle</c>, <c>rotationAngle</c> from the
        /// UT). The epoch shift computes the vessel's orbit under the pre-jump frame, which is
        /// right, but a vessel in physics (<c>OrbitDriver</c> TRACK_Phys) has its orbit rebuilt
        /// from its world position and velocity on every fixed update
        /// (<c>OrbitDriver.TrackRigidbody</c> -> <c>Orbit.UpdateFromStateVectors</c>, which reads
        /// the live <c>Planetarium.Zup</c>). The jump leaves that world state where it was, fixed
        /// to the turning ground, so after the frame catches up the orbit comes out turned about
        /// the body's axis by the body's rotation over the jump
        /// (<see cref="ComputeRotatingFrameTurnDegrees"/>; 66.8 deg for 4000 s at Kerbin). A packed
        /// vessel is placed from its orbit instead, so it keeps its orbit.</para>
        /// <para>Only a vessel above the atmosphere (or over an airless body) that is not on
        /// the surface and not already packed is packed: a landed or flying vessel keeps its
        /// place over the ground, as before.</para>
        /// </summary>
        internal static EpochShiftFrameVerdict DecideEpochShiftFrame(
            bool rotatingFrameActive, bool packed, bool onSurface,
            double altitude, bool bodyHasAtmosphere, double atmosphereDepth)
        {
            if (!rotatingFrameActive)
                return EpochShiftFrameVerdict.NoRotatingFrame;
            if (packed)
                return EpochShiftFrameVerdict.AlreadyPacked;
            if (onSurface)
                return EpochShiftFrameVerdict.OnSurface;
            // A non-finite altitude reads as inside: keep today's behaviour when unsure.
            if (bodyHasAtmosphere && !(altitude >= atmosphereDepth))
                return EpochShiftFrameVerdict.InAtmosphere;
            return EpochShiftFrameVerdict.PackForRotatingFrame;
        }

        /// <summary>
        /// Pure. How far (degrees, in [0, 360)) a body turns about its axis over
        /// <paramref name="jumpSeconds"/>: the angle by which an orbit is turned when a vessel
        /// in physics keeps its world state across an epoch-shift jump in that body's rotating
        /// frame. NaN on a non-finite or negative jump or a non-positive period.
        /// </summary>
        internal static double ComputeRotatingFrameTurnDegrees(double jumpSeconds, double rotationPeriodSeconds)
        {
            if (!IsFiniteValue(jumpSeconds) || jumpSeconds < 0.0
                || !IsFiniteValue(rotationPeriodSeconds) || rotationPeriodSeconds <= 0.0)
                return double.NaN;
            double turns = jumpSeconds / rotationPeriodSeconds;
            return (turns - Math.Floor(turns)) * 360.0;
        }

        /// <summary>The body whose rotating frame is active now, or null (the world is inertial).</summary>
        private static CelestialBody ReadRotatingFrameBody()
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null)
                return null;
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i] != null && bodies[i].inverseRotation)
                    return bodies[i];
            return null;
        }

        /// <summary>The "frame=" fields of the epoch-shift jump's start line.</summary>
        private static string FormatRotatingFrameFields(CelestialBody rotatingBody, double jumpSeconds)
        {
            if (rotatingBody == null)
                return "frame=inertial";
            double turn = ComputeRotatingFrameTurnDegrees(jumpSeconds, rotatingBody.rotationPeriod);
            return string.Format(ic, "frame=rotating body={0} turn={1:F2}deg",
                rotatingBody.bodyName, turn);
        }
    }
}
