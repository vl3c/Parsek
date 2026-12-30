using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>One transform a mod clip moves. The poses are shared by every ghost of the part.</summary>
    internal sealed class ModClipTransform
    {
        public Transform t;
        public ConverterLoopPose rest;
        public ConverterLoopPose[] samples;
    }

    /// <summary>One material colour a mod clip animates, on the ghost's own material.</summary>
    internal sealed class ModClipColor
    {
        public Material material;
        public string property;
        public Color rest;
        public Color[] samples;
    }

    /// <summary>
    /// One clip of a mod module beside its deploy clip (<see cref="ModClipRow"/>) on a ghost. Its
    /// position (0 to 1) is a closed form of the playback UT over one segment, like
    /// <see cref="ModSpinBody"/>'s angle. A clip that never moved writes nothing.
    /// </summary>
    internal sealed class ModClipGhostInfo
    {
        public uint partPersistentId;
        public int slot;
        public ModClipKind kind;
        /// <summary>Held: shown only while the part is deployed.</summary>
        public bool onlyWhileDeployed;
        /// <summary>A full run of the clip forwards / back. A loop whose way back takes 0 stops where
        /// it stands.</summary>
        public double seconds = 1.0;
        public double returnSeconds = 1.0;
        /// <summary>What the clip waits after a deploy event: the deploy clip, or 0.</summary>
        public double deployDelay;
        /// <summary>Held: the level is a tank's fill (<see cref="ModClipRow.fillLevel"/>).</summary>
        public bool followsFill;
        /// <summary>Held: the saved number that means the clip's end.</summary>
        public float limit = 1f;
        /// <summary>Held: any level above 0 goes on to 1 (<see cref="ModClipRow.runsToEnd"/>).</summary>
        public bool runsToEnd;
        /// <summary>Held: writes nothing at 0 (<see cref="ModClipRow.takesOver"/>).</summary>
        public bool takesOver;
        /// <summary>Poses what is no clip of the model (<see cref="ModClipRow.builtApart"/>); null for none.</summary>
        public Action<double> write;
        public List<ModClipTransform> transforms = new List<ModClipTransform>();
        public List<ModClipColor> colors = new List<ModClipColor>();

        // The start snapshot's state, which a restarted event walk goes back to.
        public bool spawnDeployed;
        public float spawnLevel;

        public bool deployed;
        public float level;
        public double deployReadyUT;
        public double segmentStartUT;
        public double segmentStartPosition;
        public double segmentTarget;
        public bool looping;
        /// <summary>The position last written; NaN before the first write of a held clip.</summary>
        public double writtenPosition;
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>Pure: <see cref="ModClipGhostInfo.returnSeconds"/> of a row's clip.</summary>
        internal static double ModClipReturnSeconds(ModClipRow row, double clipSeconds, double seconds)
            => row.returnSpeed > 0f ? clipSeconds / row.returnSpeed : row.kind == ModClipKind.DeployLoop ? 0.0 : seconds;

        /// <summary>Pure: where a clip stands at <paramref name="ut"/>, 0 to 1.</summary>
        internal static double ModClipPositionAt(ModClipGhostInfo c, double ut)
        {
            double elapsed = ut - c.segmentStartUT;
            if (double.IsNaN(elapsed) || double.IsInfinity(elapsed) || elapsed < 0.0) elapsed = 0.0;
            if (c.looping)
            {
                double phase = (c.segmentStartPosition + elapsed / c.seconds) % 1.0;
                return phase < 0.0 ? phase + 1.0 : phase;
            }
            double travel = c.segmentTarget - c.segmentStartPosition;
            if (travel == 0.0) return c.segmentTarget;
            // A stopped loop finishes its turn at its own return speed.
            bool back = travel < 0.0 || c.kind == ModClipKind.DeployLoop;
            double moved = c.followsFill
                ? Math.Abs(travel) * elapsed / FillStepSeconds : elapsed / (back ? c.returnSeconds : c.seconds);
            double position = moved >= Math.Abs(travel)
                ? c.segmentTarget : c.segmentStartPosition + Math.Sign(travel) * moved;
            // The end of a loop's turn is its rest.
            return c.kind == ModClipKind.DeployLoop && position >= 1.0 ? 0.0 : position;
        }

        private static void SendModClip(ModClipGhostInfo c, double target, double ut, bool snap)
        {
            double from = snap ? target : ModClipPositionAt(c, ut);
            c.looping = false;
            c.segmentStartUT = ut;
            c.segmentStartPosition = from;
            c.segmentTarget = target;
        }

        /// <summary>What a tank's skin takes to its next recorded fill. The mod stands the clip at the
        /// fill itself and never plays it, so the clip's own length (42 s) says nothing.</summary>
        internal const double FillStepSeconds = 1.0;

        /// <summary>Pure: a held clip goes to a recorded level: at once when snapped, else at its own speed,
        /// and behind a deploy clip that is still running. One that runs to its end goes on from the level;
        /// a tank's skin takes one time for any step.</summary>
        internal static void SetModClipLevel(ModClipGhostInfo c, float level, double ut, bool snap)
        {
            c.level = level;
            if (c.runsToEnd)
            {
                SendModClip(c, level > 0f ? 1.0 : 0.0, ut, snap: true);
                c.segmentStartPosition = level;
                return;
            }
            if (c.onlyWhileDeployed && !c.deployed) return;
            SendModClip(c, level, c.onlyWhileDeployed ? Math.Max(ut, c.deployReadyUT) : ut, snap);
        }

        /// <summary>Pure: a play-once clip runs from its start and holds its end.</summary>
        internal static void PlayModClip(ModClipGhostInfo c, double ut, bool snap)
        {
            SendModClip(c, 1.0, ut, snap);
            if (!snap) c.segmentStartPosition = 0.0;
        }

        /// <summary>
        /// Pure: the part deployed or folded at <paramref name="ut"/>. Moves the loops and the held
        /// clips shown only while deployed; false for any other clip and for no change. A snapped
        /// loop takes UT 0 as its phase origin, so two pieces of one flight show one phase.
        /// </summary>
        internal static bool SetModClipDeployed(ModClipGhostInfo c, bool deployed, double ut, bool snap)
        {
            bool loop = c.kind == ModClipKind.DeployLoop;
            if ((!loop && !c.onlyWhileDeployed) || c.deployed == deployed) return false;
            c.deployed = deployed;
            c.deployReadyUT = snap ? ut : ut + c.deployDelay;
            if (!loop)
            {
                SendModClip(c, deployed ? c.level : 0.0, deployed ? c.deployReadyUT : ut, snap);
                return true;
            }
            double phase = snap ? 0.0 : ModClipPositionAt(c, ut);
            bool stops = c.returnSeconds <= 0.0;
            if (deployed)
            {
                c.looping = true;
                c.segmentStartUT = snap ? 0.0 : c.deployReadyUT;
                c.segmentStartPosition = stops ? phase : 0.0;
                return true;
            }
            SendModClip(c, stops ? phase : 0.0, ut, snap: true);
            if (stops || phase <= 0.0) return true;
            c.segmentStartPosition = phase;
            c.segmentTarget = 1.0;
            return true;
        }

        /// <summary>Pure: back to the start snapshot's state, moving nothing.</summary>
        internal static void ResetModClip(ModClipGhostInfo c)
        {
            c.deployed = false;
            c.level = 0f;
            c.deployReadyUT = 0.0;
            SendModClip(c, 0.0, 0.0, snap: true);
            SetModClipDeployed(c, c.spawnDeployed, 0.0, snap: true);
            if (c.kind == ModClipKind.Held) SetModClipLevel(c, c.spawnLevel, 0.0, snap: true);
        }

        private static List<ModClipGhostInfo> ModClipsOf(GhostPlaybackState state)
            => state?.synthesizedMotionInfos?.modClips;

        private static void ResetModClips(GhostPlaybackState state)
        {
            List<ModClipGhostInfo> clips = ModClipsOf(state);
            for (int i = 0; clips != null && i < clips.Count; i++)
                ResetModClip(clips[i]);
        }

        /// <summary>The start snapshot's deploy state and saved clip levels (applied with the other baselines).</summary>
        internal static int ApplyModClipBaseline(GhostPlaybackState state, uint pid, SnapshotPartBaseline baseline)
        {
            // A handed-over ghost keeps the older piece's build, whose dish may start folded.
            if (baseline.animateGenericDeployed == true) SetStowedObjectsHidden(state, pid, false);
            List<ModClipGhostInfo> clips = ModClipsOf(state);
            int applied = 0;
            for (int i = 0; clips != null && i < clips.Count; i++)
            {
                ModClipGhostInfo c = clips[i];
                if (c.partPersistentId != pid) continue;
                c.spawnDeployed = baseline.animateGenericDeployed == true;
                c.spawnLevel = 0f;
                for (int n = 0; baseline.modClipNumbers != null && n < baseline.modClipNumbers.Count; n++)
                    if (baseline.modClipNumbers[n].Key == c.slot)
                        c.spawnLevel = Math.Min(Math.Max(baseline.modClipNumbers[n].Value / c.limit, 0f), 1f);
                ResetModClip(c);
                // One that poses other parts too waits for the frame: their own baselines come after.
                if (c.write != null) c.writtenPosition = double.NaN;
                else if (c.kind == ModClipKind.Held) WriteModClip(c, ModClipPositionAt(c, 0.0));
                applied++;
            }
            return applied;
        }

        /// <summary>
        /// A recorded <see cref="PartEventType.ModuleClipPlayed"/>: a play-once clip starts, or a held
        /// clip goes to a level. An event at the trajectory's start is a state and snaps.
        /// </summary>
        internal static GhostPartEventOutcome ApplyModClipEvent(
            GhostPlaybackState state, PartEvent evt, double trajectoryStartUT)
        {
            List<ModClipGhostInfo> clips = ModClipsOf(state);
            if (clips == null) return GhostPartEventOutcome.NoFamilyState;
            bool snap = IsAtTrajectoryStart(evt, trajectoryStartUT);
            bool held = ModClipEvents.IsHeldLevel(evt.value);
            for (int i = 0; i < clips.Count; i++)
            {
                ModClipGhostInfo c = clips[i];
                if (c.partPersistentId != evt.partPersistentId || c.slot != evt.moduleIndex) continue;
                if (c.kind == ModClipKind.DeployLoop || (!held && c.kind == ModClipKind.Held))
                    return GhostPartEventOutcome.NoInfoForPart;
                if (c.kind == ModClipKind.PlayOnce)
                {
                    // A level on it is a split's seed: played before the piece began.
                    if (held && (evt.value <= 0f || c.segmentTarget > 0.0)) return GhostPartEventOutcome.AlreadyInState;
                    PlayModClip(c, evt.ut, snap || held);
                    // Two such clips can pose the same transforms (a drill's two ways down): the
                    // one played last is written last.
                    clips.RemoveAt(i);
                    clips.Add(c);
                    return GhostPartEventOutcome.Applied;
                }
                // The start's seed of a run on its way tells when the snapshot's level was read.
                bool changed = c.level != evt.value || (c.runsToEnd && ModClipEvents.IsRunning(evt.value));
                if (changed) SetModClipLevel(c, evt.value, evt.ut, snap);
                return changed ? GhostPartEventOutcome.Applied : GhostPartEventOutcome.AlreadyInState;
            }
            return GhostPartEventOutcome.NoInfoForPart;
        }

        private static bool IsAtTrajectoryStart(PartEvent evt, double trajectoryStartUT)
            => !double.IsNaN(trajectoryStartUT) && evt.ut <= trajectoryStartUT;

        /// <summary>
        /// The start seed of a start-marked mod deploy the start snapshot could not place (two
        /// sensors on one bay that disagree): the bay stands open, it does not open now. A motion
        /// already running on the ghost is left alone. On a part with several clips the event's own counts.
        /// </summary>
        internal static bool IsDeployStartSeed(GhostPlaybackState state, PartEvent evt, double trajectoryStartUT)
            => IsAtTrajectoryStart(evt, trajectoryStartUT)
                && state?.deployableInfos != null
                && state.deployableInfos.TryGetValue(evt.partPersistentId, out DeployableGhostInfo info)
                && (info = SelectDeployableClip(info, DeployClipIndexOf(evt))) != null
                && info.startSeedSnaps && !info.transitionActive;

        /// <summary>
        /// What follows a mod part's deploy without an event of its own: the loops, the clips shown
        /// only while deployed, and the objects a stowed dish does not show.
        /// </summary>
        internal static void ApplyDeployLinkedMods(GhostPlaybackState state, PartEvent evt, double trajectoryStartUT)
        {
            bool extended = evt.eventType == PartEventType.DeployableExtended;
            if (extended || evt.eventType == PartEventType.ShroudJettisoned)
                SetStowedObjectsHidden(state, evt.partPersistentId, false);
            if (!extended && evt.eventType != PartEventType.DeployableRetracted) return;

            List<ModClipGhostInfo> clips = ModClipsOf(state);
            int moved = 0;
            bool snap = IsAtTrajectoryStart(evt, trajectoryStartUT);
            FollowDeployWithPoses(state, evt, extended, snap);
            for (int i = 0; clips != null && i < clips.Count; i++)
                if (clips[i].partPersistentId == evt.partPersistentId
                    && SetModClipDeployed(clips[i], extended, evt.ut, snap)) moved++;
            if (moved > 0)
                ParsekLog.VerboseRateLimited("GhostPartEvents", "mod-clip-deploy-" + evt.partPersistentId,
                    $"Deploy-linked clips pid={evt.partPersistentId}: {moved} " +
                    $"{(extended ? "started" : "ended")} at ut={evt.ut.ToString("F2", CultureInfo.InvariantCulture)} " +
                    $"snap={snap}", 1.0);
        }

        /// <summary>Hides or shows the objects a part does not show while stowed
        /// (<see cref="DeployableGhostInfo.stowedObjects"/>); a broken part keeps them hidden.</summary>
        internal static bool SetStowedObjectsHidden(GhostPlaybackState state, uint pid, bool hidden)
        {
            if (state?.deployableInfos == null
                || !state.deployableInfos.TryGetValue(pid, out DeployableGhostInfo info)
                || info?.stowedObjects == null || info.stowedObjectsHidden == hidden) return false;
            info.stowedObjectsHidden = hidden;
            WriteStowedObjects(info);
            return true;
        }

        /// <summary>Unity half: the objects draw when the part neither is broken nor still folded as launched.</summary>
        private static void WriteStowedObjects(DeployableGhostInfo info)
        {
            if (info.stowedObjects != null)
                SetTransformsActive(info.stowedObjects, !info.breakSubtreeHidden && !info.stowedObjectsHidden);
        }

        /// <summary>Every part back to the objects its start snapshot shows.</summary>
        private static void RestartStowedObjects(GhostPlaybackState state)
        {
            if (state?.deployableInfos == null) return;
            foreach (KeyValuePair<uint, DeployableGhostInfo> kvp in state.deployableInfos)
                if (kvp.Value?.stowedObjects != null)
                    SetStowedObjectsHidden(state, kvp.Key, kvp.Value.spawnStowedObjectsHidden);
        }

        /// <summary>Poses every clip whose position moved since its last write.</summary>
        private static void DriveModClips(GhostPlaybackState state, SynthesizedMotionGhostInfos synth, double currentUT)
        {
            int moved = 0;
            for (int i = 0; synth.modClips != null && i < synth.modClips.Count; i++)
            {
                double position = ModClipPositionAt(synth.modClips[i], currentUT);
                if (position == synth.modClips[i].writtenPosition) continue;
                WriteModClip(synth.modClips[i], position);
                moved++;
            }
            if (moved > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", "mod-clip-drive-" + (state.vesselName ?? "unknown"),
                    $"Mod part clips driven: {moved} (vessel='{state.vesselName ?? "unknown"}')", 10.0);
        }

        /// <summary>Pure: the two samples around a position and the share of the second.</summary>
        internal static void ResolveModClipSample(double position, int count, out int from, out int to, out float share)
        {
            double at = Math.Min(Math.Max(position, 0.0), 1.0) * (count - 1);
            from = Math.Min((int)at, count - 1);
            to = Math.Min(from + 1, count - 1);
            share = (float)(at - from);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void WriteModClip(ModClipGhostInfo c, double position)
        {
            c.writtenPosition = position;
            c.write?.Invoke(position);
            if (c.takesOver && position <= 0.0) return;
            // A clip nothing plays leaves the model as it is; only a held one is posed at 0.
            bool rest = position <= 0.0 && c.kind != ModClipKind.Held;
            for (int i = 0; i < c.transforms.Count; i++)
            {
                ModClipTransform m = c.transforms[i];
                if (m.t == null) continue;
                ConverterLoopPose pose = m.rest;
                if (!rest)
                {
                    ResolveModClipSample(position, m.samples.Length, out int a, out int b, out float share);
                    pose.pos = Vector3.Lerp(m.samples[a].pos, m.samples[b].pos, share);
                    pose.rot = Quaternion.Slerp(m.samples[a].rot, m.samples[b].rot, share);
                    pose.scale = Vector3.Lerp(m.samples[a].scale, m.samples[b].scale, share);
                }
                m.t.localPosition = pose.pos;
                m.t.localRotation = pose.rot;
                m.t.localScale = pose.scale;
            }
            for (int i = 0; i < c.colors.Count; i++)
            {
                ModClipColor m = c.colors[i];
                if (m.material == null) continue;
                Color color = m.rest;
                if (!rest)
                {
                    ResolveModClipSample(position, m.samples.Length, out int a, out int b, out float share);
                    color = Color.Lerp(m.samples[a], m.samples[b], share);
                }
                m.material.SetColor(m.property, color);
            }
        }

        /// <summary>The Unity half of a loop cycle's reset: every clip that moved goes back to rest. The
        /// snapshot baseline that follows sets the held ones.</summary>
        private static int RestoreModClips(SynthesizedMotionGhostInfos synth)
        {
            int restored = 0;
            for (int i = 0; synth.modClips != null && i < synth.modClips.Count; i++)
            {
                if (synth.modClips[i].writtenPosition == 0.0) continue;
                WriteModClip(synth.modClips[i], 0.0);
                restored++;
            }
            return restored;
        }
    }
}
