using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A route ship between the two parts of its departure burn (docs/dev/plans/
    /// plan-route-catch-up-hop.md section 4): the loop clock stands at <see cref="HoldUT"/> while
    /// the ship flies whole laps of <see cref="Orbit"/>. Immutable; null for every placement that
    /// does not circle.
    /// </summary>
    internal sealed class LoopCircling
    {
        /// <summary>The orbit flown (<see cref="LoopInsert.Orbit"/>), in the recording's stored
        /// element frame.</summary>
        internal readonly OrbitSegment Orbit;
        /// <summary>The recorded instant the clock stands at.</summary>
        internal readonly double HoldUT;
        /// <summary>The seconds flown since the clock stopped.</summary>
        internal readonly double LeadSeconds;
        internal readonly double LapSeconds;

        internal LoopCircling(in LoopInsert insert, double leadSeconds)
        {
            Orbit = insert.Orbit;
            HoldUT = insert.AtUT;
            LeadSeconds = leadSeconds;
            LapSeconds = insert.LapSeconds;
        }

        /// <summary>The UT <see cref="Orbit"/> is read at.</summary>
        internal double OrbitUT => HoldUT + LeadSeconds;

        /// <summary>
        /// The turn with the body that makes the circling orbit leave the place the ship is drawn at
        /// when the clock stops: the ship's body-fixed samples are drawn
        /// <see cref="LoopTurnBack.BodyFixedShiftFor"/> back from the ground's turn, an orbit the whole
        /// replay offset. None where the samples are drawn as they stood in space; one value for the
        /// whole wait, since shift and offset grow by the same seconds. Pure.
        /// </summary>
        internal static BodyFixedTurn OrbitTurn(in LoopTurnBack turnBack, string bodyName)
        {
            if (!turnBack.IsActive)
                return default(BodyFixedTurn);
            BodyFixedTurn samples = turnBack.BodyFixedShiftFor(bodyName);
            return samples.WithSeconds(samples.Seconds - turnBack.ReplayOffsetSeconds);
        }

        /// <summary>The log line of a ghost drawn while it circles, one form for every scene.
        /// <paramref name="radiusMeters"/> is its distance from the body's centre. Pure.</summary>
        internal static string FormatDrawn(
            string scene, string recordingId, LoopCircling circling, double radiusMeters)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "circling: scene={0} rec={1} holdUT={2:F2} leadS={3:F2} lap={4:F3} radius={5:F0}",
                scene, recordingId, circling.HoldUT, circling.LeadSeconds,
                circling.LapSeconds > 0.0 ? circling.LeadSeconds / circling.LapSeconds : 0.0, radiusMeters);
        }
    }

    /// <summary>The Info lines of one scene when a ghost starts and stops circling, once each.</summary>
    internal sealed class LoopCirclingLog
    {
        private readonly string scene;
        private readonly HashSet<string> circling = new HashSet<string>(StringComparer.Ordinal);

        internal LoopCirclingLog(string scene)
        {
            this.scene = scene;
        }

        /// <summary>Notes what the scene draws recording <paramref name="recordingId"/> with this
        /// frame; <paramref name="now"/> is null when it does not circle.</summary>
        internal void Note(string recordingId, LoopCircling now)
        {
            if (now == null && circling.Count == 0)
                return;
            string id = recordingId ?? "<no-rec>";
            if (now != null)
            {
                if (circling.Add(id))
                    ParsekLog.Info("Playback", string.Format(CultureInfo.InvariantCulture,
                        "circling starts: scene={0} rec={1} holdUT={2:F2} lap={3:F2}s for {4:F2}s",
                        scene, id, now.HoldUT, now.LapSeconds, now.Orbit.endUT - now.Orbit.startUT));
            }
            else if (circling.Remove(id))
            {
                ParsekLog.Info("Playback", "circling ends: scene=" + scene + " rec=" + id);
            }
        }
    }

    /// <summary>
    /// The way from the place a ghost is drawn at when the clock stops to its place on the circling
    /// orbit: a move along the orbit together with a turn about the orbit's normal by as much as the
    /// velocity turned. At lead 0 and after whole laps it is no move at all, so the recorded pose,
    /// with whatever small error its samples have, is met on both sides without a step; the attitude is
    /// held against velocity and radial, and debris keeps its place beside the ship. World axes, body
    /// relative. Pure once built.
    /// </summary>
    internal struct LoopCirclingCarry
    {
        private Vector3d from, to, normal;
        private double angleRad;

        /// <summary>The velocity on the orbit now.</summary>
        internal Vector3d Velocity { get; private set; }
        /// <summary>The distance from the body's centre on the orbit now.</summary>
        internal double Radius => to.magnitude;

        /// <summary>False when the orbit cannot be propagated. <paramref name="turn"/> is
        /// <see cref="LoopCircling.OrbitTurn"/> about the body's axis. Pure apart from the Zup read of
        /// <see cref="BallisticExtrapolator.TryPropagate"/>.</summary>
        internal static bool TryCreate(
            LoopCircling circling, double gravParameter, in GhostPlaybackLogic.TailPlanetTurn turn,
            out LoopCirclingCarry carry)
        {
            carry = default(LoopCirclingCarry);
            if (circling == null
                || !GhostPlaybackLogic.TryComputeTailWorldOffset(
                    circling.Orbit, gravParameter, circling.HoldUT, out Vector3d p0, out Vector3d v0)
                || !GhostPlaybackLogic.TryComputeTailWorldOffset(
                    circling.Orbit, gravParameter, circling.OrbitUT, out Vector3d p1, out Vector3d v1))
                return false;
            carry.from = turn.Apply(Vector3d.zero, p0);
            carry.to = turn.Apply(Vector3d.zero, p1);
            Vector3d along0 = turn.Apply(Vector3d.zero, v0);
            carry.Velocity = turn.Apply(Vector3d.zero, v1);
            carry.normal = Vector3d.Cross(carry.from, along0).normalized;
            carry.angleRad = Math.Atan2(
                Vector3d.Dot(carry.normal, Vector3d.Cross(along0, carry.Velocity)),
                Vector3d.Dot(along0, carry.Velocity));
            return carry.normal.sqrMagnitude > 0.5 && !double.IsNaN(carry.angleRad);
        }

        /// <summary>The place now of what is drawn at <paramref name="drawnWorld"/> while the clock
        /// stands. Pure.</summary>
        internal Vector3d Place(Vector3d bodyWorld, Vector3d drawnWorld)
            => bodyWorld + to
                + GhostPlaybackLogic.RotateAboutAxis(drawnWorld - bodyWorld - from, normal, angleRad);

        /// <summary>The same for a world attitude. Pure.</summary>
        internal Quaternion Turn(Quaternion drawnWorld)
            => TrajectoryMath.PureMultiply(
                TrajectoryMath.PureAngleAxis((float)(angleRad * (180.0 / Math.PI)), (Vector3)normal), drawnWorld);
    }
}
