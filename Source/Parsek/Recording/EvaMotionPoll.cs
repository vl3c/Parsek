using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace Parsek
{
    /// <summary>One kerbal's motion as last recorded, and a change that has not yet lasted long enough.</summary>
    internal struct EvaMotionTrack
    {
        public EvaMotion recorded;
        public EvaMotion pending;
        public double pendingSinceUT;
        /// <summary>The state name the motion was settled for, and that motion.</summary>
        public string stateName;
        public EvaMotion stateMotion;
        /// <summary>That state is on a ship's hull, in magnetic boots.</summary>
        public bool onHull;
    }

    /// <summary>
    /// Records what a kerbal on EVA does with his body (design:
    /// docs/parsek-flight-recorder-design.md section 4.16): one
    /// <see cref="PartEventType.EvaMotionChanged"/> at each change, nothing in between. Shared by the
    /// active and the background recorder. The first poll of a recording writes the motion the kerbal is
    /// in, with how long he has been in it, so no seed is needed.
    /// </summary>
    internal static class EvaMotionPoll
    {
        /// <summary>
        /// The event to append at this poll, or null. <paramref name="elapsedInState"/> matters only to
        /// the first event of a kerbal (<see cref="EvaMotionElapsed"/>).
        /// </summary>
        internal static PartEvent? Track(
            uint pid, string partName, EvaMotion now, double elapsedInState, double ut,
            Dictionary<uint, EvaMotionTrack> tracks)
        {
            if (now == EvaMotion.Unknown) return null;
            tracks.TryGetValue(pid, out EvaMotionTrack track);

            if (track.recorded == EvaMotion.Unknown)
            {
                track.recorded = now;
                track.pending = EvaMotion.Unknown;
                tracks[pid] = track;
                return Event(pid, partName, now, EvaMotionElapsed.Encode(elapsedInState), ut);
            }
            if (now == track.recorded)
            {
                if (track.pending != EvaMotion.Unknown)
                {
                    track.pending = EvaMotion.Unknown;
                    tracks[pid] = track;
                }
                return null;
            }

            if (track.pending != now)
            {
                track.pending = now;
                track.pendingSinceUT = ut;
            }
            if (EvaMotionRules.IsDebounced(now) && ut - track.pendingSinceUT < EvaMotionRules.ShortStateSeconds)
            {
                tracks[pid] = track;
                return null;
            }

            double startUT = track.pendingSinceUT;
            track.recorded = now;
            track.pending = EvaMotion.Unknown;
            tracks[pid] = track;
            return Event(pid, partName, now, 0, startUT);
        }

        private static PartEvent Event(uint pid, string partName, EvaMotion motion, int elapsed, double ut)
            => new PartEvent
            {
                ut = ut,
                partPersistentId = pid,
                eventType = PartEventType.EvaMotionChanged,
                partName = partName,
                value = (int)motion,
                moduleIndex = elapsed,
            };

        /// <summary>Reads the live kerbal and appends the change, if any, to <paramref name="events"/>.</summary>
        internal static void Poll(
            KerbalEVA eva, uint pid, string partName, double ut,
            Dictionary<uint, EvaMotionTrack> tracks, List<PartEvent> events, string logTag)
        {
            KFSMState state = eva.fsm != null ? eva.fsm.CurrentState : null;
            if (state == null) return;

            tracks.TryGetValue(pid, out EvaMotionTrack track);
            EvaMotion motion;
            if (track.stateName == state.name && !EvaMotionRules.FollowsInput(state.name))
                motion = track.stateMotion;
            else
            {
                EvaMotionReading reading = Read(eva);
                reading.onHull = EvaMotionRules.IsOnHull(state.name, track.onHull);
                motion = EvaMotionRules.Resolve(state.name, reading);
                track.onHull = reading.onHull;
                track.stateName = state.name;
                track.stateMotion = motion;
                tracks[pid] = track;
                if (motion == EvaMotion.Unknown)
                    ParsekLog.VerboseRateLimited(logTag, "eva-motion-unknown-" + state.name,
                        $"Kerbal state '{state.name}' has no motion to replay; pid={pid}", 60.0);
            }

            PartEvent? evt = Track(pid, partName, motion, eva.fsm.TimeAtCurrentState, ut, tracks);
            if (!evt.HasValue) return;
            events.Add(evt.Value);
            ParsekLog.VerboseRateLimited(logTag, "eva-motion-" + pid + "-" + motion, string.Format(
                CultureInfo.InvariantCulture,
                "Part event: EvaMotionChanged '{0}' pid={1} motion={2} ut={3:F2} elapsed={4:F2} state='{5}'",
                partName, pid, motion, evt.Value.ut, EvaMotionElapsed.Decode(evt.Value.moduleIndex), state.name), 1.0);
        }

        private static EvaMotionReading Read(KerbalEVA eva)
        {
            Transform t = eva.transform;
            Vessel v = eva.vessel;
            Vector3 up = v != null ? (Vector3)v.upAxis : t.up;
            Vector3 walk = Field(ref walkInputRef, "tgtRpos", eva);
            Vector3 lean = Field(ref ladderInputRef, "ladderTgtRPos", eva);
            Vector3 chute = Field(ref chuteInputRef, "parachuteInput", eva);
            return new EvaMotionReading
            {
                inputForward = Vector3.Dot(walk, t.forward),
                inputRight = Vector3.Dot(walk, t.right),
                headingDelta = Field(ref headingRef, "deltaHdg", eva),
                horizontalSpeed = v != null ? v.horizontalSrfSpeed : 0.0,
                walkSpeed = Field(ref walkSpeedRef, "tgtSpeed", eva),
                landedOrSplashed = v != null && v.LandedOrSplashed,
                splashed = v != null && v.Splashed && !v.Landed,
                faceUp = Vector3.Dot(t.forward, up) > 0f,
                idleVariant = Field(ref idleIndexRef, "idleAnimationsIndex", eva),
                controlPanelVariant = eva.Animations != null ? eva.Animations.controlPanelAnimSelector : 0,
                leanUp = Vector3.Dot(lean, t.up),
                leanLeft = Vector3.Dot(lean, -t.right),
                chuteForward = chute.x,
                chuteRight = chute.y,
            };
        }

        // Stock's own inputs, protected or private on KerbalEVA. A field a game version does not have
        // reads as its default, once and logged: the motion is then the plain one (forward, turn left).
        private static AccessTools.FieldRef<KerbalEVA, Vector3> walkInputRef;
        private static AccessTools.FieldRef<KerbalEVA, Vector3> ladderInputRef;
        private static AccessTools.FieldRef<KerbalEVA, Vector3> chuteInputRef;
        private static AccessTools.FieldRef<KerbalEVA, float> headingRef;
        private static AccessTools.FieldRef<KerbalEVA, float> walkSpeedRef;
        private static AccessTools.FieldRef<KerbalEVA, int> idleIndexRef;
        private static AccessTools.FieldRef<KerbalEVA, bool> helmetRef;
        private static AccessTools.FieldRef<KerbalEVA, bool> neckRingRef;
        private static readonly HashSet<string> missingFields = new HashSet<string>();

        /// <summary>What a kerbal wears on his head now: stock's own saved switches, not whether the meshes are
        /// drawn, which a view from his own eyes may change. The helmet is on when they cannot be read.</summary>
        internal static void ReadHelmet(KerbalEVA eva, out bool helmet, out bool ring)
        {
            helmet = Field(ref helmetRef, "isHelmetEnabled", eva) || helmetRef == null;
            ring = Field(ref neckRingRef, "isNeckRingEnabled", eva);
        }

        private static T Field<T>(ref AccessTools.FieldRef<KerbalEVA, T> access, string name, KerbalEVA eva)
        {
            if (access == null)
            {
                if (missingFields.Contains(name)) return default(T);
                try
                {
                    access = AccessTools.FieldRefAccess<KerbalEVA, T>(name);
                }
                catch (Exception ex)
                {
                    missingFields.Add(name);
                    ParsekLog.Warn("Recorder", $"KerbalEVA field '{name}' cannot be read ({ex.GetType().Name}); " +
                        "the motions that hang on it are recorded as the plain ones");
                    return default(T);
                }
            }
            return access(eva);
        }
    }
}
