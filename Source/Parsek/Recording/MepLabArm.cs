using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// What Parsek knows of the robot arm of Orbital Material Science's exposure lab (MEP-825,
    /// <c>MEP_Module</c> 0.10.0). The module plays three clips by fixed names and flips its state only when a
    /// clip has ended, so the clip that runs, and which way, says where the arm goes. Its four places lie on one
    /// line: jammed on the way out, at rest, at work, jammed on the way back. Between two neighbours there is
    /// one clip, and the module never goes from one end to the other without passing the places between.
    /// </summary>
    internal static class MepLabArm
    {
        internal const string ModuleName = ModPartModuleTable.MepLabModuleName;

        /// <summary>The recorded value of each place; the rest is no event and no entry.</summary>
        internal const float JammedOut = -1f, Rest = 0f, AtWork = 1f, JammedBack = 2f;

        /// <summary>The clips in the order of the line, and the places each one starts and ends at.</summary>
        internal static readonly string[] Clips = { "ErrorOnStart", "StartExperiment", "ErrorOnStop" };
        private static readonly float[] ClipStart = { Rest, Rest, JammedBack };
        private static readonly float[] ClipEnd = { JammedOut, AtWork, AtWork };

        /// <summary>
        /// Pure: where the arm goes or stands. <paramref name="playingSpeed"/> is the speed of the clip of that
        /// index while it runs and null while it does not; null for the state alone. Null when the state is
        /// none of the module's.
        /// </summary>
        internal static float? Place(string labState, Func<int, float?> playingSpeed)
        {
            for (int c = 0; playingSpeed != null && c < Clips.Length; c++)
            {
                float speed = playingSpeed(c) ?? 0f;
                if (speed != 0f) return speed > 0f ? ClipEnd[c] : ClipStart[c];
            }
            switch (labState?.Trim())
            {
                case "NOT_READY":
                case "READY": return Rest;
                case "RUNNING": return AtWork;
                case "ERROR_ON_START": return JammedOut;
                case "ERROR_ON_STOP": return JammedBack;
                default: return null;
            }
        }

        /// <summary>The arm of a live module, for a read every physics frame.</summary>
        internal static Func<float?> BindPlace(object module, ModPartMember state)
        {
            Animation[] models = FindModels(module as PartModule);
            Func<int, float?> playing = models == null ? (Func<int, float?>)null : c => PlayingSpeed(models[c], Clips[c]);
            return () => Place(state.ReadText(module), playing);
        }

        private static Animation[] FindModels(PartModule module)
        {
            try
            {
                return module != null ? FindClipModels(module) : null;
            }
            catch (Exception ex)
            {
                // The state still answers, at the end of each clip; a part without a model must not stop the recorder.
                ParsekLog.VerboseRateLimited("Recorder", "mep-lab-arm-clips",
                    $"Lab arm: no animation to read ({ex.GetType().Name})", 60.0);
                return null;
            }
        }

        // The module plays each clip on the first animation of the model that has it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Animation[] FindClipModels(PartModule module)
        {
            var found = new Animation[Clips.Length];
            for (int c = 0; c < found.Length; c++)
            {
                Animation[] animations = module.part.FindModelAnimators(Clips[c]);
                if (animations != null && animations.Length > 0) found[c] = animations[0];
            }
            return found;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float? PlayingSpeed(Animation model, string clip)
            => model != null && model.IsPlaying(clip) ? model[clip].speed : (float?)null;

        /// <summary>
        /// Pure: a place on the line in seconds from the rest, the way the ghost measures it, so that one
        /// second of playback is one second of any of the clips. <paramref name="seconds"/>: the length of each clip.
        /// </summary>
        internal static double SecondsAt(double place, double[] seconds)
            => place < Rest ? place * seconds[0]
                : place <= AtWork ? place * seconds[1]
                : seconds[1] + (place - AtWork) * seconds[2];

        /// <summary>Pure: which clip shows a point of the line, and where it stands in it, 0 to 1.</summary>
        internal static int ClipAt(double at, double[] seconds, out double position)
        {
            if (at < 0.0)
            {
                position = Math.Min(-at / seconds[0], 1.0);
                return 0;
            }
            if (at <= seconds[1])
            {
                position = at / seconds[1];
                return 1;
            }
            position = Math.Max(1.0 - (at - seconds[1]) / seconds[2], 0.0);
            return 2;
        }
    }
}
