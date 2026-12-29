using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>The glowing materials of a lamp. Lamps that light one lens share one of these, and it
    /// shows the lamp switched last, as each of the real modules writes the lens when it switches.</summary>
    internal sealed class ModLampGlow
    {
        public string property = "_EmissiveColor";
        public List<ColorChangerMaterialState> materials;
        /// <summary>The <see cref="ModLampGhostInfo.lamp"/> the glow shows.</summary>
        public int shownLamp;
        /// <summary>The share of the way to the lit colour last written; NaN before the first write.</summary>
        public float writtenLevel = float.NaN;
    }

    /// <summary>
    /// One lamp of a ghost part that is switched by its own number (<see cref="ModPartLamps"/>). Whether it
    /// is lit, and how brightly, is a closed form of the playback UT, so a loop, a time jump and a scrub
    /// back all show what the recording has there.
    /// </summary>
    internal sealed class ModLampGhostInfo
    {
        public uint partPersistentId;
        /// <summary>The <c>moduleIndex</c> of its events: 0 when its module is the part's stock lamp.</summary>
        public int lamp;
        /// <summary>Its number in a saved part, where every such module is listed by its place; 0 for a lamp
        /// saved as the part's stock colour changer.</summary>
        public int savedLamp;
        public List<Light> lights;
        /// <summary>Each light's intensity when lit.</summary>
        public List<float> onIntensities;
        public ModLampGlow glow;

        /// <summary>Its LightOn value is a flash pattern (Aviation Lights), which no other lamp's is.</summary>
        public bool flashes;
        public float flashOn, flashOff, interval;

        /// <summary>A ModuleLight's fade (<see cref="GhostPlaybackLogic.ResolveLightFade"/>); 0 for a lamp that snaps.</summary>
        public float brightenSpeed, dimSpeed;
        public bool animationDim;
        /// <summary>How long a clip takes to light the lamp evenly, and to darken it; 0 for a lamp lit without
        /// one.</summary>
        public float clipSeconds;

        /// <summary>The start snapshot's state, which a restarted event walk goes back to.</summary>
        public bool spawnOn;
        public float spawnValue;

        public bool on;
        public float value;
        /// <summary>When it was switched: the start of its pattern or its fade. NaN: a fade long over.</summary>
        public double sinceUT = double.NaN;
        public float fromLevel;

        /// <summary>The intensity share last written to the lights; NaN before the first write.</summary>
        public float writtenLevel = float.NaN;
        public bool writtenEnabled;
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>A numbered lamp's Unity lights light nothing beyond this distance from the camera, the
        /// limit of a ghost kerbal's animation too. Its lens glows on.</summary>
        internal const double ModLampLightMaxDistance = 1000.0;

        /// <summary>Above this warp rate a flashing lamp is drawn steadily lit: its flashes, about one a
        /// second, would fall between frames and flicker at random.</summary>
        internal const float ModLampMaxFlashWarp = 4f;

        private const int NavFlash = 1, NavDoubleFlash = 2, NavInterval = 3;

        private static List<ModLampGhostInfo> ModLampsOf(GhostPlaybackState state)
            => state?.synthesizedMotionInfos?.modLamps;

        /// <summary>The lamp of a part that events with this <c>moduleIndex</c> switch; null when none.</summary>
        internal static ModLampGhostInfo ModLampOf(GhostPlaybackState state, uint pid, int lamp)
        {
            List<ModLampGhostInfo> lamps = ModLampsOf(state);
            for (int i = 0; lamps != null && i < lamps.Count; i++)
                if (lamps[i].partPersistentId == pid && lamps[i].lamp == lamp) return lamps[i];
            return null;
        }

        /// <summary>
        /// Pure: whether Aviation Lights' <c>ModuleNavLight</c> is lit this long after it was switched to
        /// a pattern (decompiled <c>UpdateMode</c> and <c>UpdateOnFlight</c>). Each starts with its dark
        /// time: Flash off then on; DoubleFlash off, on, on-time dark, on; Interval the same time dark and
        /// lit. Any other value is steadily lit.
        /// </summary>
        internal static bool NavLampLit(
            float pattern, double elapsed, float flashOn, float flashOff, float interval)
        {
            int kind = (int)pattern;
            if (kind != NavFlash && kind != NavDoubleFlash && kind != NavInterval) return true;
            double on = Math.Max(kind == NavInterval ? interval : flashOn, 0.01f);
            double off = Math.Max(kind == NavInterval ? interval : flashOff, 0.01f);
            double period = kind == NavDoubleFlash ? off + 3.0 * on : off + on;
            double t = elapsed - Math.Floor(elapsed / period) * period;
            if (double.IsNaN(t) || t < off) return false;
            return kind != NavDoubleFlash || t < off + on || t >= off + 2.0 * on;
        }

        /// <summary>Pure: what a lamp shows at <paramref name="ut"/>.</summary>
        internal static LightFadeFrame ModLampFrameAt(ModLampGhostInfo l, double ut, float warpRate)
        {
            if (l.clipSeconds > 0f) return ResolveClipFade(l.on, ut - l.sinceUT, l.fromLevel, l.clipSeconds);
            if (!l.flashes)
                return ResolveLightFade(l.on, ut - l.sinceUT, l.fromLevel, l.brightenSpeed, l.dimSpeed, l.animationDim);
            bool lit = l.on && (warpRate > ModLampMaxFlashWarp
                || NavLampLit(l.value, ut - l.sinceUT, l.flashOn, l.flashOff, l.interval));
            return new LightFadeFrame { level = lit ? 1f : 0f, lightsEnabled = lit, lensFraction = 1f, settled = true };
        }

        /// <summary>Pure: the light and the lens of a lamp a clip lights: both go evenly from where they stood
        /// to lit or dark. An unknown time is the end.</summary>
        internal static LightFadeFrame ResolveClipFade(bool on, double elapsed, float fromLevel, float clipSeconds)
        {
            double share = elapsed >= 0.0 ? elapsed / clipSeconds : 1.0;
            double level = on ? Math.Min(fromLevel + share, 1.0) : Math.Max(fromLevel - share, 0.0);
            return new LightFadeFrame
            {
                level = (float)level, lightsEnabled = level > 0.0, lensFraction = (float)(on ? level : 1.0 - level),
                settled = level == (on ? 1.0 : 0.0),
            };
        }

        /// <summary>Pure: switches a lamp, from what it shows now. <paramref name="snap"/>: it is a state,
        /// not a change, so nothing fades; a pattern still counts from <paramref name="ut"/>.</summary>
        internal static void SendModLamp(ModLampGhostInfo l, bool on, float value, double ut, bool snap)
        {
            l.fromLevel = snap || l.flashes ? 0f : ModLampFrameAt(l, ut, 1f).level;
            l.on = on;
            l.value = value;
            l.sinceUT = snap && !(l.flashes && on) ? double.NaN : ut;
            if (l.glow != null) l.glow.shownLamp = l.lamp;
        }

        /// <summary>The numbered lamps the start snapshot saves lit. A pattern then counts from UT 0, so
        /// every start and every lap flashes alike.</summary>
        internal static int ApplyModLampBaseline(GhostPlaybackState state, uint pid, SnapshotPartBaseline baseline)
        {
            List<ModLampGhostInfo> lamps = ModLampsOf(state);
            int applied = 0;
            for (int i = 0; lamps != null && i < lamps.Count; i++)
            {
                ModLampGhostInfo l = lamps[i];
                if (l.partPersistentId != pid) continue;
                l.spawnOn = l.savedLamp == 0 && baseline.colorChangerOn == true;
                l.spawnValue = 0f;
                for (int n = 0; baseline.modLamps != null && n < baseline.modLamps.Count; n++)
                {
                    if (baseline.modLamps[n].Key != l.savedLamp) continue;
                    l.spawnOn = true;
                    l.spawnValue = baseline.modLamps[n].Value;
                }
                if (l.spawnOn) applied++;
            }
            ResetModLamps(lamps, pid);
            return applied;
        }

        /// <summary>No lamp is lit at the start until the snapshot baselines say so: a ghost handed to the
        /// next piece keeps none of the piece before's.</summary>
        internal static void ForgetSpawnModLamps(GhostPlaybackState state)
        {
            List<ModLampGhostInfo> lamps = ModLampsOf(state);
            for (int i = 0; lamps != null && i < lamps.Count; i++) lamps[i].spawnOn = false;
            ResetModLamps(lamps);
        }

        /// <summary>Unity-free: every lamp back to the start snapshot's state. A lens several lamps share
        /// shows a lit one, as it does after the real part loads.</summary>
        internal static void ResetModLamps(List<ModLampGhostInfo> lamps, uint? pid = null)
        {
            for (int pass = 0; lamps != null && pass < 2; pass++)
                for (int i = 0; i < lamps.Count; i++)
                    if (lamps[i].spawnOn == (pass == 1) && (!pid.HasValue || lamps[i].partPersistentId == pid.Value))
                        SendModLamp(lamps[i], lamps[i].spawnOn, lamps[i].spawnValue, 0.0, snap: true);
        }

        /// <summary>
        /// A recorded LightOn / LightOff of a lamp switched by number. False when it is the part's stock
        /// lamp, which the lights keyed by part show. An event at the trajectory's start is a state and
        /// does not fade.
        /// </summary>
        internal static bool TryApplyModLampEvent(
            GhostPlaybackState state, PartEvent evt, double trajectoryStartUT, out GhostPartEventOutcome outcome)
        {
            ModLampGhostInfo l = ModLampOf(state, evt.partPersistentId, evt.moduleIndex);
            outcome = ModLampsOf(state) == null ? GhostPartEventOutcome.NoFamilyState : GhostPartEventOutcome.NoInfoForPart;
            if (l == null) return ModPartModuleTable.IsNumberedLamp(evt.moduleIndex);
            bool on = evt.eventType == PartEventType.LightOn;
            float value = on && l.flashes ? evt.value : 0f;
            if (l.on == on && l.value == value)
            {
                outcome = GhostPartEventOutcome.AlreadyInState;
                return true;
            }
            SendModLamp(l, on, value, evt.ut, IsAtTrajectoryStart(evt, trajectoryStartUT));
            outcome = GhostPartEventOutcome.Applied;
            return true;
        }

        /// <summary>Shows every numbered lamp as it is at <paramref name="currentUT"/>. A pure function of
        /// the UT, so a second call in a frame writes nothing.</summary>
        internal static void UpdateModLamps(GhostPlaybackState state, double currentUT)
        {
            if (ModLampsOf(state) != null) UpdateModLamps(state, currentUT, CurrentWarpRate());
        }

        internal static void UpdateModLamps(GhostPlaybackState state, double currentUT, float warpRate)
        {
            List<ModLampGhostInfo> lamps = ModLampsOf(state);
            bool near = !(state.lastRenderDistance > ModLampLightMaxDistance);
            int written = 0;
            for (int i = 0; lamps != null && i < lamps.Count; i++)
            {
                ModLampGhostInfo l = lamps[i];
                LightFadeFrame frame = ModLampFrameAt(l, currentUT, warpRate);
                bool enabled = near && frame.lightsEnabled && frame.level > 0f;
                if (enabled != l.writtenEnabled || (enabled && frame.level != l.writtenLevel) || float.IsNaN(l.writtenLevel))
                {
                    WriteModLampLights(l, enabled, frame.level);
                    written++;
                }
                if (l.glow == null || l.glow.shownLamp != l.lamp) continue;
                float glow = l.flashes ? frame.level : l.on ? frame.lensFraction : 1f - frame.lensFraction;
                if (glow == l.glow.writtenLevel) continue;
                WriteModLampGlow(l.glow, glow);
                written++;
            }
            if (written > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", "mod-lamp-drive-" + (state.vesselName ?? "unknown"),
                    string.Format(CultureInfo.InvariantCulture,
                        "Mod lamps driven: {0} write(s) of {1} lamp(s) near={2} warp={3:0.#} (vessel='{4}')",
                        written, lamps.Count, near, warpRate, state.vesselName ?? "unknown"), 10.0);
        }

        /// <summary>Switches the numbered lamps' lights off on a ghost whose part events stop being drawn;
        /// the next <see cref="UpdateModLamps(GhostPlaybackState, double)"/> lights them again.</summary>
        internal static void DarkenModLamps(GhostPlaybackState state)
        {
            List<ModLampGhostInfo> lamps = ModLampsOf(state);
            for (int i = 0; lamps != null && i < lamps.Count; i++)
                if (lamps[i].writtenEnabled) WriteModLampLights(lamps[i], false, 0f);
        }

        /// <summary>Forgets the lens writes, after something else wrote the ghost's materials.</summary>
        private static void InvalidateModLampGlows(GhostPlaybackState state)
        {
            List<ModLampGhostInfo> lamps = ModLampsOf(state);
            for (int i = 0; lamps != null && i < lamps.Count; i++)
                if (lamps[i].glow != null) lamps[i].glow.writtenLevel = float.NaN;
        }

        private static void WriteModLampLights(ModLampGhostInfo l, bool enabled, float level)
        {
            l.writtenEnabled = enabled;
            l.writtenLevel = level;
            for (int i = 0; l.lights != null && i < l.lights.Count; i++)
                if (l.lights[i] != null) WriteLight(l.lights[i], enabled, enabled, l.onIntensities[i] * level);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteModLampGlow(ModLampGlow glow, float level)
        {
            glow.writtenLevel = level;
            for (int i = 0; glow.materials != null && i < glow.materials.Count; i++)
                if (glow.materials[i].material != null)
                    glow.materials[i].material.SetColor(glow.property,
                        Color.Lerp(glow.materials[i].offColor, glow.materials[i].onColor, level));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float CurrentWarpRate() => TimeWarp.fetch != null ? TimeWarp.CurrentRate : 1f;
    }
}
