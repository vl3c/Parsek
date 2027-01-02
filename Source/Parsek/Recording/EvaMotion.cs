using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What a kerbal on EVA is doing with his body, as a replay has to draw it: the
    /// <c>value</c> of a <see cref="PartEventType.EvaMotionChanged"/> event. The numbers are saved, so
    /// members are only ever added, each with its own number. A build that does not know a number keeps
    /// drawing the motion before it (<see cref="KerbalMotionTimeline"/>).
    /// </summary>
    internal enum EvaMotion
    {
        Unknown = 0,
        Idle = 1,
        // The fidgets stock plays about every ten seconds, in the order of RandomIdleAnims.
        IdleA = 2,
        IdleB = 3,
        IdleC = 4,
        IdleD = 5,
        IdleF = 6,
        IdleG = 7,
        IdleI = 8,

        WalkForward = 10,
        WalkBack = 11,
        StrafeLeft = 12,
        StrafeRight = 13,
        TurnLeft = 14,
        TurnRight = 15,
        Run = 16,
        /// <summary>The low gravity skip. One motion for the whole run of hops, not one per step.</summary>
        Bound = 17,

        JumpStill = 20,
        JumpForward = 21,
        LandStill = 22,
        LandForward = 23,
        /// <summary>Off the ground: falling, drifting, flying the jetpack, or under a half-open canopy.</summary>
        Float = 24,
        Ragdoll = 25,
        GetUpFaceUp = 26,
        GetUpFaceDown = 27,
        SwimUpFaceUp = 28,
        SwimUpFaceDown = 29,
        SwimIdle = 30,
        SwimForward = 31,

        LadderGrabGrounded = 32,
        LadderGrabSuspended = 33,
        LadderIdle = 34,
        LadderUp = 35,
        LadderDown = 36,
        LadderLeanUp = 37,
        LadderLeanDown = 38,
        LadderLeanLeft = 39,
        LadderLeanRight = 40,
        LadderPushOff = 41,
        Clamber = 42,

        PlantFlag = 43,
        Seated = 44,
        ControlPanelA = 45,
        ControlPanelB = 46,
        ControlPanelC = 47,
        RockSample = 48,

        WeldGunDraw = 50,
        WeldGunPutAway = 51,
        Weld = 52,
        WeldSuspended = 53,

        Golf = 54,
        Banana = 55,
        Wingnut = 56,

        Chute = 57,
        ChuteLeanForward = 58,
        ChuteLeanBack = 59,
        ChuteLeanLeft = 60,
        ChuteLeanRight = 61,
    }

    /// <summary>The live readings a motion hangs on beside the kerbal's state name.</summary>
    internal struct EvaMotionReading
    {
        /// <summary>Stock's walk input along the kerbal's forward and right (<c>tgtRpos</c>).</summary>
        public float inputForward;
        public float inputRight;
        /// <summary>Stock's <c>deltaHdg</c>: positive turns right.</summary>
        public float headingDelta;
        public double horizontalSpeed;
        /// <summary>The speed his own walk asks for (<c>tgtSpeed</c>). On a hull in orbit
        /// <see cref="horizontalSpeed"/> is the ship's.</summary>
        public float walkSpeed;
        /// <summary>He stands on a ship's hull with magnetic boots (<see cref="EvaMotionRules.IsOnHull"/>).</summary>
        public bool onHull;
        public bool landedOrSplashed;
        public bool splashed;
        /// <summary>The kerbal's chest points up (stock's Dot(forward, up) &gt; 0).</summary>
        public bool faceUp;
        public int idleVariant;
        public int controlPanelVariant;
        /// <summary>Lean input on a ladder: along up, and to the left.</summary>
        public float leanUp;
        public float leanLeft;
        /// <summary>Stock's <c>parachuteInput</c>: x forward, y right.</summary>
        public float chuteForward;
        public float chuteRight;
    }

    /// <summary>
    /// Which <see cref="EvaMotion"/> a <c>KerbalEVA</c> state is: pure, over the state's name and the live
    /// readings. The names and the thresholds are stock's (<c>KerbalEVA.SetupFSM</c> and the states'
    /// OnEnter methods, KSP 1.12.5, decompiled).
    /// </summary>
    internal static class EvaMotionRules
    {
        internal const string SeatedStateName = "Seated (Command)";

        // The states G3 Magnet Boots adds to KerbalEVA. They play stock's own clips.
        internal const string HullIdleStateName = "Idle (On Hull)";
        internal const string HullWalkStateName = "Walk (On Hull)";
        internal const string HullJumpStateName = "Jumping (On Hull)";

        /// <summary>
        /// Whether a kerbal entering <paramref name="stateName"/> stands on a hull with magnetic boots:
        /// in the boots' own states, and in the stock construction states he enters from them, which
        /// stock otherwise plays floating off the ground.
        /// </summary>
        internal static bool IsOnHull(string stateName, bool wasOnHull)
        {
            switch (stateName)
            {
                case HullIdleStateName:
                case HullWalkStateName:
                case HullJumpStateName:
                    return true;
                case "Entering construction mode":
                case "Exiting construction mode":
                case "Weld Turn to face Part":
                case "Welding part":
                    return wasOnHull;
                default:
                    return false;
            }
        }

        /// <summary>jump_OnEnter: slower than this, the jump is the one on the spot.</summary>
        internal const double JumpStillSpeed = 0.2;
        /// <summary>land_OnEnter: slower than this, the landing is the one on the spot.</summary>
        internal const double LandStillSpeed = 0.1;
        /// <summary>A lean is recorded past half of full input, so a wobble of the stick writes nothing.</summary>
        internal const float LeanThreshold = 0.5f;

        /// <summary>
        /// A state that can come and go within a few frames while the kerbal does something else (a foot
        /// leaving the ground on a bump, the stop between two steps): recorded only once it has lasted
        /// <see cref="ShortStateSeconds"/>, stamped with its true start.
        /// </summary>
        internal static bool IsDebounced(EvaMotion motion)
        {
            switch (motion)
            {
                case EvaMotion.Idle:
                case EvaMotion.Float:
                case EvaMotion.TurnLeft:
                case EvaMotion.TurnRight:
                case EvaMotion.WalkBack:
                case EvaMotion.StrafeLeft:
                case EvaMotion.StrafeRight:
                case EvaMotion.LadderIdle:
                case EvaMotion.LadderLeanUp:
                case EvaMotion.LadderLeanDown:
                case EvaMotion.LadderLeanLeft:
                case EvaMotion.LadderLeanRight:
                case EvaMotion.ChuteLeanForward:
                case EvaMotion.ChuteLeanBack:
                case EvaMotion.ChuteLeanLeft:
                case EvaMotion.ChuteLeanRight:
                    return true;
                default:
                    return false;
            }
        }

        internal const double ShortStateSeconds = 0.15;

        /// <summary>True when the motion hangs on input that changes while the state stays the same, so it
        /// is read every frame; every other motion is settled when its state is entered.</summary>
        internal static bool FollowsInput(string stateName)
        {
            switch (stateName)
            {
                case "Walk (FPS)":
                case "Run (FPS)":
                case HullWalkStateName:
                case "Ladder (Lean)":
                case "Fully Deployed Parachute":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The motion of each state by its stock name; the ones that read more than the name take
        /// the live readings.</summary>
        private static readonly Dictionary<string, Func<EvaMotionReading, EvaMotion>> ByState =
            new Dictionary<string, Func<EvaMotionReading, EvaMotion>>(StringComparer.Ordinal)
            {
                { "Idle (Grounded)", r => EvaMotion.Idle },
                { "Idle_b (Grounded)", r => IdleVariant(r.idleVariant) },
                { "Walk (Arcade)", r => EvaMotion.WalkForward },
                { "Walk (FPS)", r => Direction(r, EvaMotion.WalkForward) },
                { "Run (Arcade)", r => EvaMotion.Run },
                { "Run (FPS)", r => Direction(r, EvaMotion.Run) },
                { "Turn to Heading", Turn },
                { "Flag-plant Terrain Acquire", Turn },
                { "Weld Turn to face Part", r => r.landedOrSplashed || r.onHull ? Turn(r) : EvaMotion.Float },
                { "Low G Bound (Grounded - Arcade)", r => EvaMotion.Bound },
                { "Low G Bound (Grounded - FPS)", r => EvaMotion.Bound },
                { "Low G Bound (floating)", r => EvaMotion.Bound },
                // A kerbal on a claw is held limp, as a ragdoll is.
                { "Ragdoll", r => EvaMotion.Ragdoll },
                { "Grappled", r => EvaMotion.Ragdoll },
                { "Recover", GetUp },
                { "Jumping", r => r.horizontalSpeed < JumpStillSpeed ? EvaMotion.JumpStill : EvaMotion.JumpForward },
                { "Landing", r => r.horizontalSpeed < LandStillSpeed ? EvaMotion.LandStill : EvaMotion.LandForward },
                { "Idle (Floating)", r => EvaMotion.Float },
                { "Semi Deployed Parachute", r => EvaMotion.Float },
                { "Fully Deployed Parachute", ChuteLean },
                { "Swim (Idle)", r => EvaMotion.SwimIdle },
                { "Swim (fwd)", r => EvaMotion.SwimForward },
                { "Ladder (Acquire)", r => r.landedOrSplashed ? EvaMotion.LadderGrabGrounded : EvaMotion.LadderGrabSuspended },
                { "Ladder (Idle)", r => EvaMotion.LadderIdle },
                { "Ladder (End Reached)", r => EvaMotion.LadderIdle },
                { "Ladder (Lean)", LadderLean },
                { "Ladder (Climb)", r => EvaMotion.LadderUp },
                { "Ladder (Descend)", r => EvaMotion.LadderDown },
                { "Ladder (Pushoff)", r => EvaMotion.LadderPushOff },
                // One clip runs through all three.
                { "Clamber (P1)", r => EvaMotion.Clamber },
                { "Clamber (P2)", r => EvaMotion.Clamber },
                { "Clamber (P3)", r => EvaMotion.Clamber },
                { "Planting Flag", r => EvaMotion.PlantFlag },
                { SeatedStateName, r => EvaMotion.Seated },
                { "Control Panel Identified", ControlPanel },
                { "Picking Roc Sample", r => EvaMotion.RockSample },
                { "Entering construction mode", r => EvaMotion.WeldGunDraw },
                { "Exiting construction mode", r => EvaMotion.WeldGunPutAway },
                { "Welding part", r => r.landedOrSplashed || r.onHull ? EvaMotion.Weld : EvaMotion.WeldSuspended },
                { "Playing Golf", r => EvaMotion.Golf },
                { "Smashing Banana", r => EvaMotion.Banana },
                { "Spinning Wingnut", r => EvaMotion.Wingnut },
                { HullIdleStateName, r => EvaMotion.Idle },
                { HullWalkStateName, r => Direction(r, EvaMotion.WalkForward) },
                { HullJumpStateName, r => r.walkSpeed < JumpStillSpeed ? EvaMotion.JumpStill : EvaMotion.JumpForward },
            };

        /// <summary><see cref="EvaMotion.Unknown"/> for a state this build does not know (a mod's own, or
        /// none yet), which records nothing.</summary>
        internal static EvaMotion Resolve(string stateName, EvaMotionReading reading)
            => stateName != null && ByState.TryGetValue(stateName, out Func<EvaMotionReading, EvaMotion> motionOf)
                ? motionOf(reading) : EvaMotion.Unknown;

        private static EvaMotion GetUp(EvaMotionReading r)
        {
            if (!r.landedOrSplashed) return EvaMotion.Float;
            if (r.splashed) return r.faceUp ? EvaMotion.SwimUpFaceUp : EvaMotion.SwimUpFaceDown;
            return r.faceUp ? EvaMotion.GetUpFaceUp : EvaMotion.GetUpFaceDown;
        }

        private static EvaMotion ControlPanel(EvaMotionReading r)
            => r.controlPanelVariant == 1 ? EvaMotion.ControlPanelB
                : r.controlPanelVariant == 2 ? EvaMotion.ControlPanelC : EvaMotion.ControlPanelA;

        private static EvaMotion IdleVariant(int index)
            => index >= 0 && index <= EvaMotion.IdleI - EvaMotion.IdleA ? EvaMotion.IdleA + index : EvaMotion.Idle;

        private static EvaMotion Turn(EvaMotionReading r)
            => r.headingDelta > 0f ? EvaMotion.TurnRight : EvaMotion.TurnLeft;

        private static EvaMotion Direction(EvaMotionReading r, EvaMotion forward)
        {
            float along = Math.Abs(r.inputForward);
            float across = Math.Abs(r.inputRight);
            if (along <= 0.01f && across <= 0.01f) return forward;
            if (along >= across) return r.inputForward > 0f ? forward : EvaMotion.WalkBack;
            return r.inputRight > 0f ? EvaMotion.StrafeRight : EvaMotion.StrafeLeft;
        }

        private static EvaMotion LadderLean(EvaMotionReading r)
        {
            float up = Math.Abs(r.leanUp);
            float side = Math.Abs(r.leanLeft);
            if (up < LeanThreshold && side < LeanThreshold) return EvaMotion.LadderIdle;
            if (up >= side) return r.leanUp > 0f ? EvaMotion.LadderLeanUp : EvaMotion.LadderLeanDown;
            return r.leanLeft > 0f ? EvaMotion.LadderLeanLeft : EvaMotion.LadderLeanRight;
        }

        private static EvaMotion ChuteLean(EvaMotionReading r)
        {
            float along = Math.Abs(r.chuteForward);
            float side = Math.Abs(r.chuteRight);
            if (along < LeanThreshold && side < LeanThreshold) return EvaMotion.Chute;
            if (along >= side)
                return r.chuteForward > 0f ? EvaMotion.ChuteLeanForward : EvaMotion.ChuteLeanBack;
            return r.chuteRight > 0f ? EvaMotion.ChuteLeanRight : EvaMotion.ChuteLeanLeft;
        }
    }

    /// <summary>How far into a motion the kerbal already was, as an event's <c>moduleIndex</c>: hundredths
    /// of a second. 0 on a change the recorder saw; more on a recording's first event and on the one an
    /// optimizer split repeats, so a flag half planted at a cut is not planted again from the start.</summary>
    internal static class EvaMotionElapsed
    {
        internal const int Max = 100 * 3600;

        internal static int Encode(double seconds)
        {
            if (double.IsNaN(seconds) || seconds <= 0.0) return 0;
            double hundredths = Math.Round(seconds * 100.0);
            return hundredths >= Max ? Max : (int)hundredths;
        }

        internal static double Decode(int moduleIndex) => moduleIndex <= 0 ? 0.0 : moduleIndex / 100.0;
    }
}
