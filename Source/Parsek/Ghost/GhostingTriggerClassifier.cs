namespace Parsek
{
    /// <summary>
    /// Classifies recording events to determine whether they require ghost visual updates
    /// (re-ghosting). Used by the chain walker to decide which recordings need ghost rebuilds
    /// when walking a recording tree.
    /// </summary>
    internal static class GhostingTriggerClassifier
    {
        /// <summary>
        /// Returns true if the given part event type changes vessel geometry or visual state
        /// enough to require a ghost rebuild. Returns false only for purely cosmetic events
        /// (lights, thermal animations) that do not affect ghost structure.
        /// Conservative: unknown future event types return true.
        /// </summary>
        internal static bool IsGhostingTrigger(PartEventType type)
        {
            switch (type)
            {
                // Cosmetic-only events — no ghost rebuild needed
                case PartEventType.LightOn:
                case PartEventType.LightOff:
                case PartEventType.LightBlinkEnabled:
                case PartEventType.LightBlinkDisabled:
                case PartEventType.LightBlinkRate:
                case PartEventType.ThermalAnimationHot:
                case PartEventType.ThermalAnimationCold:
                case PartEventType.ThermalAnimationMedium:
                // P8: the converter running-loop, the EVA jetpack pose/plume and the EVA
                // ragdoll flag are all cosmetic overlays on a ghost that already exists —
                // none of them adds, removes or re-parents a part, so none needs a rebuild.
                // DeployableBroken is the ONE P8 member on the other side of the line: it
                // HIDES a mesh subtree, which is a geometry change.
                case PartEventType.ConverterActivated:
                case PartEventType.ConverterDeactivated:
                case PartEventType.ConvertersChanged:
                case PartEventType.EvaJetpackDeployed:
                case PartEventType.EvaJetpackStowed:
                case PartEventType.EvaJetpackThrustStarted:
                case PartEventType.EvaJetpackThrustStopped:
                case PartEventType.EvaRagdollStarted:
                case PartEventType.EvaRagdollEnded:
                // A mod part's own spin, clip or pose moves transforms the ghost already has.
                case PartEventType.ModuleSpinStarted:
                case PartEventType.ModuleSpinStopped:
                case PartEventType.ModuleClipPlayed:
                case PartEventType.ModulePoseSet:
                case PartEventType.DeployLimitSet:
                // Particles on a part the ghost already has.
                case PartEventType.DrainValveOpened:
                case PartEventType.DrainValveClosed:
                // A clip on the kerbal's own bones.
                case PartEventType.EvaMotionChanged:
                // His helmet and neck ring, meshes the ghost already has.
                case PartEventType.KerbalHelmetSet:
                // Other materials on the meshes the ghost already has.
                case PartEventType.PartRepainted:
                // A science run is a Log entry; nothing on the ghost changes.
                case PartEventType.ScienceExperimentRun:
                    return false;

                // All structural / mechanical / deployment events — trigger ghost rebuild
                case PartEventType.Decoupled:
                case PartEventType.Destroyed:
                case PartEventType.ParachuteDeployed:
                case PartEventType.ParachuteCut:
                case PartEventType.ShroudJettisoned:
                case PartEventType.EngineIgnited:
                case PartEventType.EngineShutdown:
                case PartEventType.EngineThrottle:
                case PartEventType.ParachuteDestroyed:
                case PartEventType.DeployableExtended:
                case PartEventType.DeployableRetracted:
                case PartEventType.GearDeployed:
                case PartEventType.GearRetracted:
                case PartEventType.CargoBayOpened:
                case PartEventType.CargoBayClosed:
                case PartEventType.FairingJettisoned:
                case PartEventType.RCSActivated:
                case PartEventType.RCSStopped:
                case PartEventType.RCSThrottle:
                case PartEventType.RCSNozzles:
                case PartEventType.Docked:
                case PartEventType.Undocked:
                case PartEventType.InventoryPartPlaced:
                case PartEventType.InventoryPartRemoved:
                case PartEventType.RoboticMotionStarted:
                case PartEventType.RoboticPositionSample:
                case PartEventType.RoboticMotionStopped:
                case PartEventType.RoboticSpinRate:
                case PartEventType.DockedEndSwitched:
                case PartEventType.ParachuteSemiDeployed:
                case PartEventType.ParachuteRepacked:
                case PartEventType.DeployableBroken:
                // Wheel damage swaps the intact wheel mesh for the busted one: a geometry change,
                // the same side of the line as DeployableBroken.
                case PartEventType.WheelBroken:
                case PartEventType.WheelRepaired:
                    return true;

                default:
                    // Conservative: unknown future event types are treated as ghosting triggers
                    ParsekLog.Verbose("ChainWalker",
                        $"IsGhostingTrigger: unknown PartEventType {type} ({(int)type}), treating as trigger");
                    return true;
            }
        }

        /// <summary>
        /// Returns true if the given branch point type represents a vessel-claiming event
        /// (one where parts transfer between vessels, requiring ghost updates on both sides).
        /// Returns false for boundary-only events (launch, terminal, breakup) that don't
        /// transfer parts.
        /// Conservative: unknown future types return false (non-claiming by default).
        /// </summary>
        internal static bool IsClaimingBranchPoint(BranchPointType type)
        {
            switch (type)
            {
                // Claiming events — parts transfer between vessels
                case BranchPointType.Dock:
                case BranchPointType.Board:
                case BranchPointType.Undock:
                case BranchPointType.EVA:
                case BranchPointType.JointBreak:
                    return true;

                // Non-claiming events — boundary markers only
                case BranchPointType.Launch:
                case BranchPointType.Terminal:
                case BranchPointType.Breakup:
                case BranchPointType.VesselSwitchContinuation:
                // The placing kerbal's vessel is unchanged; the placed part is a new vessel.
                case BranchPointType.GroundPartPlaced:
                // The foreign vessel is claimed by its own member recording's transfer
                // SegmentEvent (background-event scan); the branch point names no target.
                case BranchPointType.InventoryTransfer:
                    return false;

                default:
                    ParsekLog.Verbose("ChainWalker",
                        $"IsClaimingBranchPoint: unknown BranchPointType {(int)type}, returning false");
                    return false;
            }
        }

        /// <summary>
        /// Returns true if the given segment event type changes vessel structure enough
        /// to require a ghost rebuild. Returns false for crew/controller state changes
        /// that don't affect visual geometry.
        /// Conservative: unknown future types return true.
        /// </summary>
        internal static bool IsGhostingSegmentEvent(SegmentEventType type)
        {
            switch (type)
            {
                // Structural changes — require ghost rebuild
                case SegmentEventType.PartDestroyed:
                case SegmentEventType.PartRemoved:
                case SegmentEventType.PartAdded:
                    return true;

                // Non-structural state changes — no ghost rebuild
                case SegmentEventType.ControllerChange:
                case SegmentEventType.ControllerDisabled:
                case SegmentEventType.ControllerEnabled:
                case SegmentEventType.CrewLost:
                case SegmentEventType.CrewTransfer:
                case SegmentEventType.TimeJump:  // recording discontinuity marker, not a physical state change
                case SegmentEventType.FlagPickedUp:  // the kerbal's own shape does not change; the flag is its own vessel
                case SegmentEventType.CrossBodyTeleport:  // a split-rule fence, not a change of the vessel's shape
                case SegmentEventType.HeldPartPose:       // a part the kerbal holds while placing it; drawn beside him, not part of him
                case SegmentEventType.HeldPartReleased:
                case SegmentEventType.CableHeld:          // a line or cable drawn between two ships, no part of either
                case SegmentEventType.CableReleased:
                    return false;

                default:
                    // Conservative: unknown future segment event types are treated as triggers
                    ParsekLog.Verbose("ChainWalker",
                        $"IsGhostingSegmentEvent: unknown SegmentEventType {type} ({(int)type}), treating as trigger");
                    return true;
            }
        }

        /// <summary>
        /// Scans a recording's part events and segment events for any that would trigger
        /// a ghost rebuild. Returns true if at least one ghosting trigger is found.
        /// Handles null event lists gracefully.
        /// </summary>
        internal static bool HasGhostingTriggerEvents(Recording rec)
        {
            bool result = false;
            int partCount = 0;
            int segCount = 0;

            if (rec.PartEvents != null)
            {
                partCount = rec.PartEvents.Count;
                for (int i = 0; i < rec.PartEvents.Count; i++)
                {
                    if (IsGhostingTrigger(rec.PartEvents[i].eventType))
                    {
                        result = true;
                        break;
                    }
                }
            }

            if (!result && rec.SegmentEvents != null)
            {
                segCount = rec.SegmentEvents.Count;
                for (int i = 0; i < rec.SegmentEvents.Count; i++)
                {
                    if (IsGhostingSegmentEvent(rec.SegmentEvents[i].type))
                    {
                        result = true;
                        break;
                    }
                }
            }
            else if (rec.SegmentEvents != null)
            {
                segCount = rec.SegmentEvents.Count;
            }

            ParsekLog.VerboseOnChange("ChainWalker",
                identity: $"trigger|{rec.RecordingId}",
                stateKey: $"{result}|{partCount}|{segCount}",
                message: $"HasGhostingTriggerEvents: rec={rec.RecordingId} found={result} (scanned {partCount} part events, {segCount} segment events)");

            return result;
        }

        /// <summary>
        /// The chain walker's check, whether a recording claims its vessel: as
        /// <see cref="HasGhostingTriggerEvents"/>, but a mod part's lights that are an animation clip
        /// (<see cref="LightOnlyClips"/>) are lights, and a trailer hitch (<see cref="HitchBend"/>) settles
        /// by itself: neither claims anything (design 12.6). Asked afresh
        /// on every walk; it changes no recording. The optimizer keeps asking the other one, which
        /// counts such a clip as the deploy it is recorded as: with this answer it would join or cut
        /// rows that are already committed.
        /// </summary>
        internal static bool ChangesTheVessel(Recording rec)
        {
            if (!HasGhostingTriggerEvents(rec))
                return false;

            if (rec.SegmentEvents != null)
                for (int i = 0; i < rec.SegmentEvents.Count; i++)
                    if (IsGhostingSegmentEvent(rec.SegmentEvents[i].type))
                        return true;

            if (rec.PartEvents != null)
                for (int i = 0; i < rec.PartEvents.Count; i++)
                    if (IsGhostingTrigger(rec.PartEvents[i].eventType)
                        && !HitchBend.IsSwing(rec.PartEvents[i])
                        && !LightOnlyClips.IsLightEvent(rec.PartEvents[i], rec))
                        return true;

            ParsekLog.VerboseOnChange("ChainWalker",
                identity: $"lights-or-swing-only|{rec.RecordingId}",
                stateKey: "lights-or-swing-only",
                message: $"ChangesTheVessel: rec={rec.RecordingId} only switched lights that are an animation clip, or swung a trailer hitch - claims nothing");
            return false;
        }
    }
}
