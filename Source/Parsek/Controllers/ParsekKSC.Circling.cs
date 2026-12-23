namespace Parsek
{
    // The Space Center ghost of a route ship that circles between the two parts of its departure burn
    // (GhostPlaybackLogic.TryGetCirclingOrbit, docs/dev/plans/plan-route-catch-up-hop.md section 4).
    public partial class ParsekKSC
    {
        private readonly LoopCirclingLog circlingLog = new LoopCirclingLog("ksc");

        /// <summary>
        /// Carries a pose resolved at the instant the clock stands at round the circling orbit
        /// (<see cref="LoopCirclingCarry"/>). A default or non-circling <paramref name="loopTurnBack"/>
        /// changes nothing. Always true: the pose stays resolved. Pure over the lookups.
        /// </summary>
        private static bool ApplyKscCircling(
            ref KscPoseResolution pose, Recording rec, in LoopTurnBack loopTurnBack,
            KscBodyStateLookup bodyStateLookup, KscTailTurnLookup tailTurnLookup)
        {
            LoopCircling circling = loopTurnBack.Circling;
            if (circling == null || bodyStateLookup == null
                || !bodyStateLookup(circling.Orbit.bodyName, out Vector3d bodyPos, out double mu))
                return true;
            var turn = default(GhostPlaybackLogic.TailPlanetTurn);
            BodyFixedTurn shift = LoopCircling.OrbitTurn(loopTurnBack, circling.Orbit.bodyName);
            if (!shift.IsNone && (tailTurnLookup == null
                    || !tailTurnLookup(circling.Orbit.bodyName, shift, out turn)))
                return true;
            if (!LoopCirclingCarry.TryCreate(circling, mu, turn, out LoopCirclingCarry carry))
                return true;
            pose.WorldPos = carry.Place(bodyPos, pose.WorldPos);
            pose.WorldRot = carry.Turn(pose.WorldRot);
            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimited("KSCGhost", "ksc-circling-" + rec.RecordingId,
                    LoopCircling.FormatDrawn("ksc", rec.RecordingId, circling,
                        (pose.WorldPos - bodyPos).magnitude), 5.0);
            return true;
        }

        /// <summary>
        /// The section a pose is read from: once the ship has circled away from its start station
        /// (<see cref="LoopTurnBack.ShadowSections"/>) a Relative section is read as the Absolute one
        /// its body-fixed shadow makes, where the shadow covers <paramref name="targetUT"/>. Pure.
        /// </summary>
        private static TrackSection? KscSectionOrShadow(
            TrackSection? section, double targetUT, in LoopTurnBack loopTurnBack)
        {
            if (!loopTurnBack.ShadowSections || !section.HasValue
                || section.Value.referenceFrame != ReferenceFrame.Relative
                || !ParsekFlight.BodyFixedPrimaryCoversPlaybackUT(section.Value, targetUT, out _, out _))
                return section;
            TrackSection shadow = section.Value;
            shadow.referenceFrame = ReferenceFrame.Absolute;
            shadow.frames = shadow.bodyFixedFrames;
            return shadow;
        }

        /// <summary>
        /// The effects of one positioned Space Center ghost this frame. The recorded engine burns while
        /// the clock stands between the two parts of a burn, the circling ship's does not: its plumes,
        /// thrusters and sound stop, and come back at the recorded power when the clock runs on.
        /// </summary>
        internal static void ApplyKscFrameFx(GhostPlaybackState state, bool suppressVisualFx)
        {
            bool circling = state?.circling != null;
            if (suppressVisualFx || circling)
                GhostPlaybackLogic.StopAllRcsEmissions(state);
            else
                GhostPlaybackLogic.RestoreAllRcsEmissions(state);
            if (state == null || (!circling && !state.visualFxSuppressed))
                return;
            state.visualFxSuppressed = circling;
            if (circling)
            {
                GhostPlaybackLogic.StopAllEngineFx(state);
                GhostPlaybackLogic.MuteAllAudio(state);
            }
            else
            {
                GhostPlaybackLogic.RestoreActiveEngineFx(state);
                GhostPlaybackLogic.UnmuteAllAudio(state);
            }
        }
    }
}
