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
            if (!TryResolvePlaybackWorldPosition(
                    index, traj, state, ut, out Vector3d recorded, beforeCircling: true))
                recorded = state.ghost.transform.position;
            else
                recorded += PlacedMassShift(state.ghost);
            Vector3d worldPos = carry.Place(body.position, recorded);
            state.ghost.transform.position = worldPos;
            StampPositionedThisFrame(state);
            state.ghost.transform.rotation = carry.Turn(state.ghost.transform.rotation);
            RegisterBodyFixedPoseEntry(state.ghost, body, worldPos, traj.RecordingId, ut,
                attitudeAligned: false, coast: default(GhostCoastPlacement));
            double radius = carry.Radius;
            state.SetInterpolated(new InterpolationResult((Vector3)carry.Velocity, body.bodyName, radius - body.Radius));
            if (ParsekLog.WritesVerbose)
                ParsekLog.VerboseRateLimited("Playback", "circling|flight|" + (traj.RecordingId ?? "<no-rec>"),
                    () => LoopCircling.FormatDrawn("flight", ParsekFlightPlaybackLane.ShortRecordingId(traj.RecordingId), circling, radius), 5.0);
        }

        private bool TryResolveCirclingWorldPosition(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT,
            LoopCircling circling, LaunchCutClock unstampedCut, out Vector3d worldPos)
        {
            if (!TryResolvePlaybackWorldPosition(
                    index, traj, state, playbackUT, out worldPos, unstampedCut, beforeCircling: true))
                return false;
            if (TryResolveCirclingCarry(
                    circling, WorldPositionLoopTurnBack(state, playbackUT, unstampedCut: unstampedCut),
                    out CelestialBody body, out LoopCirclingCarry carry))
                worldPos = carry.Place(body.position, worldPos);
            return true;
        }

        private static bool TryResolveCirclingCarry(
            LoopCircling circling, LoopTurnBack turnBack, out CelestialBody body, out LoopCirclingCarry carry)
        {
            carry = default(LoopCirclingCarry);
            body = FindBodyByNameOrNull(ParsekFlight.PlaybackBodies(), circling.Orbit.bodyName);
            if (body == null)
                return false;
            GhostPlaybackLogic.TryResolveTailPlanetTurn(
                body, turnBack.CirclingOrbitTurn(circling), out GhostPlaybackLogic.TailPlanetTurn turn);
            return GhostPlaybackLogic.TryCreateCirclingCarry(circling, body.gravParameter, turn, out carry);
        }

        // Read from the loop clock like ResolveQueryCoastLeadSeconds: a query has no state, or a hidden
        // ghost's, which carries no stamp.
        private LoopCircling ResolveQueryCircling(
            int index, IPlaybackTrajectory traj, double playbackUT, out bool shadowSections)
        {
            shadowSections = false;
            GhostPlaybackLogic.LoopUnitSet units = lane.cachedLoopUnits;
            if (traj == null || units == null || units.OwnerByIndex.Count == 0 || Planetarium.fetch == null)
                return null;
            double nowUT = Planetarium.GetUniversalTime();
            shadowSections = GhostPlaybackLogic.DrawsFromOwnSamples(index, traj, nowUT, playbackUT, units);
            // Asked whatever that answer is, as the draw asks it (GhostPlaybackEngine.SetCirclingScope): a ship
            // that circles inside its approach to a station has not circled away from one.
            return GhostPlaybackLogic.TryGetCirclingOrbit(
                    index, traj, nowUT, playbackUT, units, out LoopCircling circling, CoastLeadClock.Flight)
                ? circling : null;
        }
    }
}
