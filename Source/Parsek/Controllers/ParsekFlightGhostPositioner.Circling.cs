using UnityEngine;

namespace Parsek
{
    // A route ship on its circling orbit (LoopCircling): placed where it was recorded when the clock
    // stopped, then carried round.
    internal sealed partial class ParsekFlightGhostPositioner : ICirclingGhostPositioner
    {
        void ICirclingGhostPositioner.CarryRoundCirclingOrbit(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut)
        {
            LoopCircling circling = state?.circling;
            if (circling == null || state.ghost == null || traj == null
                || !TryResolveCirclingCarry(circling, GhostPlaybackLogic.StateLoopTurnBack(state),
                    out CelestialBody body, out LoopCirclingCarry carry))
                return;
            // Read in double: the ghost's own transform is a float, and the place it was just put at
            // can be a whole orbit away from the camera.
            if (!TryResolveRecordedWorldPosition(
                    index, traj, state, ut, out Vector3d recorded, null, state.shadowSections))
                recorded = state.ghost.transform.position;
            Vector3d worldPos = carry.Place(body.position, recorded);
            state.ghost.transform.position = worldPos;
            state.ghost.transform.rotation = carry.Turn(state.ghost.transform.rotation);
            RegisterBodyFixedPoseEntry(state.ghost, body, worldPos, traj.RecordingId, ut,
                attitudeAligned: false, coast: default(GhostCoastPlacement));
            double altitude = carry.Radius - body.Radius;
            state.SetInterpolated(new InterpolationResult((Vector3)carry.Velocity, body.bodyName, altitude));
            if (ParsekLog.WritesVerbose)
                ParsekLog.VerboseRateLimited("Playback", "circling|flight|" + (traj.RecordingId ?? "<no-rec>"),
                    () => LoopCircling.FormatDrawn("flight", ShortRecordingId(traj.RecordingId), circling, altitude), 5.0);
        }

        private static bool TryResolveCirclingCarry(
            LoopCircling circling, LoopTurnBack turnBack, out CelestialBody body, out LoopCirclingCarry carry)
        {
            carry = default(LoopCirclingCarry);
            body = FindBodyByNameOrNull(ParsekFlight.PlaybackBodies(), circling.Orbit.bodyName);
            if (body == null)
                return false;
            GhostPlaybackLogic.TryResolveTailPlanetTurn(
                body, LoopCircling.OrbitTurn(turnBack, body.bodyName), out GhostPlaybackLogic.TailPlanetTurn turn);
            return LoopCirclingCarry.TryCreate(circling, body.gravParameter, turn, out carry);
        }

        // Read from the loop clock like ResolveQueryCoastLeadSeconds: a query has no state, or a hidden
        // ghost's, which carries no stamp.
        private LoopCircling ResolveQueryCircling(
            int index, IPlaybackTrajectory traj, double playbackUT, out bool shadowSections)
        {
            shadowSections = false;
            GhostPlaybackLogic.LoopUnitSet units = host?.cachedLoopUnits;
            if (traj == null || units == null || units.OwnerByIndex.Count == 0 || Planetarium.fetch == null)
                return null;
            double nowUT = Planetarium.GetUniversalTime();
            shadowSections = GhostPlaybackLogic.HasCircledAwayFromStart(index, traj, nowUT, playbackUT, units);
            return shadowSections && GhostPlaybackLogic.TryGetCirclingOrbit(
                    index, traj, nowUT, playbackUT, units, out LoopCircling circling, CoastLeadClock.Flight)
                ? circling : null;
        }
    }
}
