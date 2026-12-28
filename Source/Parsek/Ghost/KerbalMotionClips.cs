namespace Parsek
{
    /// <summary>
    /// Which clip stock plays for each <see cref="EvaMotion"/>, and how: pure. Fades, starts and speeds are
    /// stock's (<c>KerbalEVA</c>'s OnEnter methods and the prefab's <c>KerbalAnimationState</c> values,
    /// KSP 1.12.5, decompiled).
    /// </summary>
    internal static class KerbalMotionClips
    {
        /// <summary>How one motion is played.</summary>
        internal struct Play
        {
            public KerbalClip clip;
            public float fade;
            public float startSeconds;
            public float speed;
            /// <summary>Repeats; otherwise it holds its last frame.</summary>
            public bool loops;
            /// <summary>Stock lets a jump, a landing and a getting up play to their end over the next
            /// motion, unless that one stops every layer.</summary>
            public bool runsOn;
            public bool stopsAll;
        }

        internal static bool Knows(EvaMotion motion) => Of(motion).clip != KerbalClip.None;

        internal static bool PlaysOnce(EvaMotion motion) => !Of(motion).loops;

        internal static Play Of(EvaMotion motion)
        {
            switch (motion)
            {
                case EvaMotion.Idle: return Loop(KerbalClip.idle, 0.2f);
                case EvaMotion.IdleA: return Fidget(KerbalClip.idle_a);
                case EvaMotion.IdleB: return Fidget(KerbalClip.idle_b);
                case EvaMotion.IdleC: return Fidget(KerbalClip.idle_c);
                case EvaMotion.IdleD: return Fidget(KerbalClip.idle_d);
                case EvaMotion.IdleF: return Fidget(KerbalClip.idle_f);
                case EvaMotion.IdleG: return Fidget(KerbalClip.idle_g);
                case EvaMotion.IdleI: return Fidget(KerbalClip.idle_i);
                case EvaMotion.WalkForward: return Loop(KerbalClip.walkFwd, 0.2f);
                case EvaMotion.WalkBack: return Loop(KerbalClip.walkBack, 0.2f);
                case EvaMotion.StrafeLeft: return Loop(KerbalClip.strafeLeft, 0.2f);
                case EvaMotion.StrafeRight: return Loop(KerbalClip.strafeRight, 0.2f);
                case EvaMotion.TurnLeft: return Loop(KerbalClip.turnLeft, 0.3f);
                case EvaMotion.TurnRight: return Loop(KerbalClip.turnRight, 0.3f);
                case EvaMotion.Run: return Loop(KerbalClip.run, 0.3f);
                case EvaMotion.Bound: return Loop(KerbalClip.walkLowGee, 0.4f);
                // Stock fades into a jump on the spot before the jump itself moves.
                case EvaMotion.JumpStill: return From(-0.2f, RunOn(KerbalClip.JumpStillStart, 0.2f, true));
                case EvaMotion.JumpForward: return From(0.2f, RunOn(KerbalClip.JumpFwdStart, 0.2f, true));
                case EvaMotion.LandStill: return From(0.1f, RunOn(KerbalClip.JumpStillEnd, 0.2f, false));
                case EvaMotion.LandForward: return From(0.3f, RunOn(KerbalClip.JumpFwdEnd, 0.2f, false));
                case EvaMotion.Float: return Loop(KerbalClip.suspendedIdle, 1.2f);
                // Stock hands the body to the physics here. The ghost has no joints to throw about, so
                // he goes limp in the floating pose while his recorded path tumbles him.
                case EvaMotion.Ragdoll: return new Play { clip = KerbalClip.suspendedIdle, fade = 0.3f };
                case EvaMotion.GetUpFaceUp: return RunOn(KerbalClip.standUpFaceUp, 0.5f, false);
                case EvaMotion.GetUpFaceDown: return RunOn(KerbalClip.standUpFaceDown, 0.5f, false);
                case EvaMotion.SwimUpFaceUp: return RunOn(KerbalClip.swimUpFaceUp, 0.5f, false);
                case EvaMotion.SwimUpFaceDown: return RunOn(KerbalClip.swimUpFaceDown, 0.5f, false);
                case EvaMotion.SwimIdle: return Loop(KerbalClip.swimIdle, 0.5f);
                case EvaMotion.SwimForward: return Loop(KerbalClip.swimFwd, 0.3f);
                case EvaMotion.LadderGrabGrounded: return Once(KerbalClip.ladderGrabGrounded);
                case EvaMotion.LadderGrabSuspended: return Once(KerbalClip.ladderGrabSuspended);
                case EvaMotion.LadderIdle:
                case EvaMotion.LadderLeanUp:
                case EvaMotion.LadderLeanDown:
                case EvaMotion.LadderLeanLeft:
                case EvaMotion.LadderLeanRight:
                case EvaMotion.LadderPushOff:
                    return StopAll(Loop(KerbalClip.ladderIdle, 0.2f));
                case EvaMotion.LadderUp: return StopAll(Loop(KerbalClip.ladderClimb, 0.2f));
                case EvaMotion.LadderDown: return StopAll(Loop(KerbalClip.ladderDescend, 0.2f));
                case EvaMotion.Clamber:
                    Play clamber = RunOn(KerbalClip.clamber, 0.05f, false);
                    clamber.speed = 0.7f;
                    return clamber;
                case EvaMotion.PlantFlag: return Once(KerbalClip.flagPlant);
                case EvaMotion.Seated: return StopAll(Loop(KerbalClip.seatIdle, 0.3f));
                case EvaMotion.ControlPanelA: return Once(KerbalClip.controlpanel_a);
                case EvaMotion.ControlPanelB: return Once(KerbalClip.controlpanel_b);
                case EvaMotion.ControlPanelC: return Once(KerbalClip.controlpanel_c);
                case EvaMotion.RockSample: return Once(KerbalClip.rockSample);
                // The gun is drawn over whatever the kerbal stands or floats in (AddOverlays).
                case EvaMotion.WeldGunDraw:
                case EvaMotion.WeldGunPutAway: return Loop(KerbalClip.idle, 0.2f);
                case EvaMotion.Weld: return new Play { clip = KerbalClip.weld, fade = 0.2f, speed = 1f };
                case EvaMotion.WeldSuspended: return new Play { clip = KerbalClip.weldSuspended, fade = 0.2f, speed = 1f };
                case EvaMotion.Golf: return Once(KerbalClip.playingGolf);
                case EvaMotion.Banana: return Once(KerbalClip.smashBanana);
                case EvaMotion.Wingnut: return Once(KerbalClip.spinWingnut);
                case EvaMotion.Chute:
                case EvaMotion.ChuteLeanForward:
                case EvaMotion.ChuteLeanBack:
                case EvaMotion.ChuteLeanLeft:
                case EvaMotion.ChuteLeanRight:
                    return StopAll(Loop(KerbalClip.chuteIdle, 1.2f));
                default: return default(Play);
            }
        }

        private static Play Loop(KerbalClip clip, float fade)
            => new Play { clip = clip, fade = fade, speed = 1f, loops = true };

        private static Play Fidget(KerbalClip clip)
            => new Play { clip = clip, fade = 0.15f, speed = 1f, loops = true, stopsAll = true };

        private static Play Once(KerbalClip clip)
            => new Play { clip = clip, fade = 0.2f, speed = 1f, stopsAll = true };

        private static Play RunOn(KerbalClip clip, float fade, bool stopsAll)
            => new Play { clip = clip, fade = fade, speed = 1f, runsOn = true, stopsAll = stopsAll };

        private static Play From(float startSeconds, Play play)
        {
            play.startSeconds = startSeconds;
            return play;
        }

        private static Play StopAll(Play play)
        {
            play.stopsAll = true;
            return play;
        }
    }
}
