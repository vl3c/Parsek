namespace Parsek
{
    public enum PartEventType
    {
        Decoupled,            // 0
        Destroyed,            // 1
        ParachuteDeployed,    // 2
        ParachuteCut,         // 3
        ShroudJettisoned,     // 4
        EngineIgnited,        // 5
        EngineShutdown,       // 6
        EngineThrottle,       // 7
        ParachuteDestroyed,   // 8 - deployed chute destroyed (aero forces)
        DeployableExtended,   // 9 - solar panel / antenna / radiator fully deployed
        DeployableRetracted,  // 10 - solar panel / antenna / radiator fully retracted
        LightOn,              // 11 - light turned on
        LightOff,             // 12 - light turned off
        GearDeployed,         // 13 - landing gear / leg fully deployed
        GearRetracted,        // 14 - landing gear / leg fully retracted
        CargoBayOpened,       // 15 - cargo bay / service bay doors opened
        CargoBayClosed,       // 16 - cargo bay / service bay doors closed
        FairingJettisoned,    // 17 - procedural fairing deployed/jettisoned
        RCSActivated,         // 18 - RCS module started firing (value = normalized power 0-1)
        RCSStopped,           // 19 - RCS module stopped firing
        RCSThrottle,          // 20 - RCS aggregate power changed while firing
        Docked,               // 21 - docking port coupled (chain segment boundary)
        Undocked,             // 22 - docking port undocked (chain segment boundary)
        LightBlinkEnabled,    // 23 - light blink mode enabled (value = blinkRate)
        LightBlinkDisabled,   // 24 - light blink mode disabled
        LightBlinkRate,       // 25 - light blink rate changed (value = blinkRate)
        InventoryPartPlaced,  // 26 - inventory deployable placed into the world
        InventoryPartRemoved, // 27 - inventory deployable removed from the world
        RoboticMotionStarted, // 28 - robotic module started moving (value = sampled position)
        RoboticPositionSample, // 29 - robotic module motion sample (value = sampled position)
        RoboticMotionStopped, // 30 - robotic module stopped moving (value = sampled position)
        ThermalAnimationHot,  // 31 - ModuleAnimateHeat entered hot visual state
        ThermalAnimationCold, // 32 - ModuleAnimateHeat returned to cold visual state
        ParachuteSemiDeployed, // 33 - parachute entered semi-deployed (streamer) state
        // Explicit value for serialization stability. Values 0-33 are contiguous;
        // new values must be explicitly numbered.
        ThermalAnimationMedium = 34, // ModuleAnimateHeat entered medium visual state
        // A CUT chute was repacked back to STOWED by an EVA kerbal (stock
        // ModuleParachute.Repack: cap re-shown, canopy hidden). Distinct from
        // ParachuteCut, which hides the cap permanently — before this member
        // existed the recorder collapsed STOWED/ACTIVE/CUT into one state and a
        // repack emitted ParachuteCut, so a repacked chute rendered as an empty
        // can for the rest of playback.
        ParachuteRepacked = 35,

        // ------------------------------------------------------------------
        // P8 (part-event fidelity). Members 36-44, explicit and append-only.
        //
        // FORWARD-COMPAT NOTE, verified rather than assumed: neither reader gates
        // these out destructively. TrajectorySidecarBinary.ReadPartEventList raw-casts
        // `(PartEventType)reader.ReadInt32()`, so an OLDER build reading a newer .prec
        // materialises an undefined member and carries it; the legacy text codec gates on
        // Enum.IsDefined and skips it. Every reachable consumer of an unrecognised member
        // degrades conservatively (ApplyPartEvents: unhandled switch arm;
        // IsPermanentVisualStateEvent: false; IsGhostingTrigger: true + a Verbose line),
        // which is why members 34/35 shipped without a schema-generation bump and why
        // these do too. See RecordedSignalFixTests
        // .BinarySidecar_RawCastsAnUndefinedPartEventType_AndEveryConsumerDegradesGracefully.
        // ------------------------------------------------------------------

        /// A ModuleDeployablePart entered BROKEN. Deliberately its OWN member rather
        /// than a value-flagged DeployableRetracted: BROKEN renders differently (the
        /// break subtree is HIDDEN, not posed stowed), and a value flag would poison
        /// every boolean consumer that reads the deployable family — the split-seed
        /// reducer (family 3), the snapshot baseline resolver, the S2 interpolator and
        /// the sun-tracking gate all ask "extended or not?" and none of them can answer
        /// "gone". Seeded VERBATIM through the reducer, exactly like the parachute trio.
        /// REVERSIBLE: stock eventRepairExternal returns the panel to RETRACTED, so a
        /// later DeployableRetracted un-hides the subtree.
        DeployableBroken = 36,

        /// First BaseConverter on the part became active (ModuleResourceConverter or
        /// ModuleResourceHarvester — cachedConverters is List&lt;BaseConverter&gt;). Drives
        /// the ModuleAnimationGroup running-loop animation on playback (drill spinning,
        /// ISRU churning).
        ConverterActivated = 37,
        /// Last BaseConverter on the part went inactive: the running loop stops.
        ConverterDeactivated = 38,

        /// KerbalEVA jetpack extended (KerbalEVA.JetpackDeployed true).
        EvaJetpackDeployed = 39,
        /// KerbalEVA jetpack stowed.
        EvaJetpackStowed = 40,
        /// KerbalEVA jetpack began sustained thrust (value = 1.0). DEBOUNCED on the same
        /// frame threshold as RCS — KerbalEVA.JetpackIsThrusting is rewritten every
        /// FixedUpdate from a fuel-flow comparison and flickers on a single tap.
        EvaJetpackThrustStarted = 41,
        /// KerbalEVA jetpack thrust ended.
        EvaJetpackThrustStopped = 42,

        /// KerbalEVA went ragdoll. EVENTS ONLY — the ragdoll POSE is deliberately not
        /// recorded or replayed (it is a physics outcome with no clip to sample, so a
        /// replayed pose would be invention). The events gate the thrust plume and mark
        /// the timeline.
        EvaRagdollStarted = 43,
        /// KerbalEVA recovered from ragdoll.
        EvaRagdollEnded = 44,

        // ------------------------------------------------------------------
        // Wheel damage (members 45-46, explicit and append-only). Additive enum
        // members, so no schema-generation bump: the forward-compat argument of the
        // P8 block above applies unchanged (an older build carries the raw int
        // through the binary sidecar and every consumer degrades conservatively).
        // ------------------------------------------------------------------

        /// A ModuleWheelDamage wheel broke (stock isDamaged went true): stock hides
        /// the intact wheel mesh (undamagedTransformName) and shows the busted one
        /// (damagedTransformName); playback does the same swap. REVERSIBLE: an EVA
        /// engineer's repair (EventRepairExternal) clears the flag, which the recorder
        /// writes as WheelRepaired. A wheel that explodes outright is a Destroyed
        /// event, not this one.
        WheelBroken = 45,
        /// A broken ModuleWheelDamage wheel was repaired: the intact mesh is back and
        /// the busted one hidden again.
        WheelRepaired = 46,

        // ------------------------------------------------------------------
        // Science (member 47, explicit and append-only; additive, no schema bump, the P8
        // forward-compat argument above applies).
        // ------------------------------------------------------------------

        /// The player ran a science experiment on this part (stock
        /// <c>GameEvents.OnExperimentDeployed</c>, the moment the data is gathered).
        /// <c>moduleIndex</c> is the index of the part's <c>ModuleScienceExperiment</c> that
        /// ran it (-1 when none matched), <c>value</c> the stock <c>ExperimentSituations</c>
        /// flag the vessel was in. It has no ghost visual: it exists for the mission Log.
        ScienceExperimentRun = 47,

        // ------------------------------------------------------------------
        // RCS nozzles (member 48, explicit and append-only; additive, no schema bump, the P8
        // forward-compat argument above applies: an older build carries the raw int and its
        // applier leaves it unhandled, so its ghost keeps every nozzle at the mean).
        // ------------------------------------------------------------------

        /// <summary>
        /// Which nozzles of an RCS module are firing (todo RCS-PER-NOZZLE-RECORDING).
        /// <c>value</c> is the lit-nozzle mask as an exact integer in a float: bit i is the
        /// module's thruster i (stock's <c>thrusterTransforms</c> / <c>thrustForces</c> index),
        /// written only for a module of 2 to 24 nozzles and never 0. Written at the same UT as,
        /// and before, the <c>RCSActivated</c> that starts a firing span, and afterwards whenever
        /// the lit set changes (<c>FlightRecorder.ProcessRcsDebounce</c>). It carries no power:
        /// the lit nozzles share the recorded mean. No mask (an older recording, a module of one
        /// nozzle or more than 24) draws every nozzle at the mean, as before.
        /// </summary>
        RCSNozzles = 48,

        // ------------------------------------------------------------------
        // Mod part spin (members 49-50, explicit and append-only; additive, no schema bump, the
        // P8 forward-compat argument above applies: an older build carries the raw int and its
        // applier leaves it unhandled, so its ghost's centrifuge stands still).
        // ------------------------------------------------------------------

        /// <summary>
        /// A part's own spin module (Station Parts Expansion Redux's centrifuge <c>Rotating</c>)
        /// was switched on. One event per start, never sampled angles: the ghost derives the angle
        /// from the UT. <c>value</c> 1 = the recorder saw the start, so the parts ramp up from it;
        /// 0 = already turning at full rate (a start seed, a split seed, a reconcile after rails).
        /// Not a RoboticMotionStarted: a split parks every robotic servo, and a converter event
        /// means a running ISRU or drill to the mission Log.
        /// </summary>
        ModuleSpinStarted = 49,
        /// <summary>The spin was switched off: <c>value</c> 1 ramps down from the event, 0 = already stopped.</summary>
        ModuleSpinStopped = 50,
        /// <summary>
        /// A mod part module's own clip beside its deploy clip was played (DMagic's laser, drill and
        /// sample clips). <c>moduleIndex</c> is the clip's slot in the module's table row
        /// (<see cref="ModPartModuleRow.clips"/>), <c>value</c> the level 0 to 1 the clip was sent to
        /// and holds, or <see cref="ModClipEvents.PlayedOnce"/> for one run through. One event per
        /// change, never sampled poses. Not a deploy event: the part's deploy state is another thing.
        /// </summary>
        ModuleClipPlayed = 51,
        /// <summary>
        /// A transform a mod part module moves by code was sent to another target (Firespitter's wing
        /// flaps and slats, air brake and tilting engines). <c>moduleIndex</c> is the pose's place among
        /// all poses of the part (<see cref="ModPartPoses.FirstOrdinal"/>), <c>value</c> the target: signed
        /// degrees, or 0 / 1 for one with two ends. One event per change, never sampled angles.
        /// A KerBalloons balloon writes its state: 0 packed, 1 filling or full, 2 gone, plus the share of
        /// its size it was let out from (<see cref="KerBalloonModule"/>). A lab's robot arm writes the place it
        /// goes to, -1 to 2 (<see cref="MepLabArm"/>).
        /// </summary>
        ModulePoseSet = 52,
        /// <summary>
        /// A kerbal on EVA started to do something else with his body: walk, run, jump, climb, swim, plant
        /// a flag, run an experiment. <c>value</c> is the <see cref="EvaMotion"/>, <c>moduleIndex</c> how
        /// far into it he already was (<see cref="EvaMotionElapsed"/>; 0 for a change that was seen). One
        /// event per change, never sampled poses: the ghost plays the game's own clip from the event's UT.
        /// </summary>
        EvaMotionChanged = 53,

        // ------------------------------------------------------------------
        // Infernal Robotics (members 54-55, explicit and append-only; additive, no schema bump, the
        // P8 forward-compat argument above applies: an older build leaves both unhandled, so its
        // ghost's rotor stands and its arm keeps the end it hung by).
        // ------------------------------------------------------------------

        /// <summary>
        /// A servo that turns without end (InfernalRoboticsServo.IsRotor) spins at this speed from
        /// here on: value = signed RPM of its joint value. Follows the RoboticMotionStarted that
        /// carries the angle, repeats on a change of speed, and ends at the RoboticMotionStopped.
        /// </summary>
        RoboticSpinRate = 54,

        /// <summary>
        /// An arm docked at both ends let go of one inside the same vessel and hangs by the other
        /// (DockedEndSwitch): partPersistentId = the part that holds, partName = the details.
        /// </summary>
        DockedEndSwitched = 55,

        /// <summary>
        /// A part was painted in flight. <c>partName</c> holds the paint (<see cref="PartPaint"/>: which mod's,
        /// and the values it saves on the part), not the part's name. One event per finished repaint, dated at
        /// its last change (<see cref="PartPaintPoll"/>).
        /// </summary>
        PartRepainted = 56,

        /// <summary>
        /// The Deploy Limit slider of a cargo bay's or an animated part's clip was moved in flight, and stock
        /// put the clip at the new stop at once (ModuleAnimateGeneric.FixedUpdate, state CLAMPED).
        /// <c>value</c> = the clip time it rests at; moduleIndex = the clip's module, or
        /// <see cref="DeployLimitEvents.BayClipIndex"/> for the clip of a cargo bay. One event per finished
        /// move, dated at its last change (<see cref="DeployLimitPoll"/>); an opened or closed the move
        /// caused stands right after it, at the same UT.
        /// </summary>
        DeployLimitSet = 57,

        /// <summary>
        /// A kerbal outside a ship took his helmet or neck ring off or put it on: <c>value</c> is what is
        /// drawn of the two from here on (<see cref="KerbalHelmet"/>). A build without the number leaves the
        /// kerbal as he was.
        /// </summary>
        KerbalHelmetSet = 58,

        /// <summary>
        /// On a part with several converters (a drill, an ISRU) another one was started or stopped while
        /// at least one ran before and after, so there is no ConverterActivated / ConverterDeactivated:
        /// <c>value</c> is which of them run from here on (<see cref="ConverterSet"/>), below zero when they
        /// switched themselves. Nothing on the
        /// ghost changes; it tells a visit that touched the part from one that did not.
        /// </summary>
        ConvertersChanged = 59,

        /// <summary>
        /// A drain valve (stock FTE-1) lets something out of its tank from here on. <c>value</c> = its drain
        /// rate in percent of the tank for each second (1 to 20), below zero when nobody touched it: a
        /// recorder found it open, or one of two resources ran out. Written again when the rate or what it
        /// drains is set while it is open. moduleIndex = which plume stock plays
        /// (<see cref="DrainValveEvents"/>). One event per act (<see cref="DrainValvePoll"/>).
        /// </summary>
        DrainValveOpened = 60,

        /// <summary>
        /// The drain valve is shut from here on: <c>value</c> 0 by the player, -1 by itself on an empty tank,
        /// -2 when the recorder stopped watching the ship while it was still open.
        /// </summary>
        DrainValveClosed = 61
    }

    /// <summary>
    /// The RCS nozzle mask's shared limit (<see cref="PartEventType.RCSNozzles"/>), in a type that
    /// references nothing, so the recorder and the ghost can both read it.
    /// </summary>
    internal static class RcsNozzleMask
    {
        /// <summary>The most nozzles a mask holds: bit 23 is the highest a float keeps exact.</summary>
        internal const int MaxNozzles = 24;
    }

    internal enum HeatLevel { Cold, Medium, Hot }

    public struct PartEvent
    {
        public double ut;
        public uint partPersistentId;
        public PartEventType eventType;
        public string partName;
        public float value;       // throttle 0-1 for engine events; 0 for others
        public int moduleIndex;   // index of ModuleEngines on part (0 for single-engine parts)

        public override string ToString()
        {
            return $"UT={ut:F2} event={eventType} part='{partName ?? "?"}' pid={partPersistentId} " +
                   $"midx={moduleIndex} value={value:F3}";
        }
    }
}
