using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek.Display
{
    /// <summary>
    /// Whether another mod is flying the map camera and has switched the game's orbit lines off
    /// meanwhile (the mod Seamless, <c>Patches/SeamlessPatches.cs</c>). Such a mod reaches the lines
    /// KSP draws; the flight paths Parsek draws itself and the replays' orbit lines, which Parsek
    /// decides every frame, read this and stay off with them. Nothing is latched: the answer is the
    /// mod's own state, read once per frame.
    /// </summary>
    internal static class MapPictureHold
    {
        /// <summary>The line decision's reason in the log while the lines are held off.</summary>
        internal const string Reason = "another-mod-flies-the-map-camera";

        /// <summary>Names the mod that hides the lines now, null when none does. Set when its patch is
        /// applied; null without such a mod.</summary>
        private static Func<string> source;

        /// <summary>Test seam for the current frame (Unity's <c>Time.frameCount</c> otherwise).</summary>
        internal static Func<int> FrameForTesting;

        private static string current;
        private static int readFrame = -1;

        internal static void SetSource(Func<string> read)
        {
            source = read;
            readFrame = -1;
        }

        internal static bool LinesHidden => HiddenBy() != null;

        internal static string HiddenBy()
        {
            if (source == null)
                return null;
            int frame = FrameForTesting != null ? FrameForTesting() : UnityFrameCount();
            if (frame != readFrame)
            {
                readFrame = frame;
                current = source();
            }
            return current;
        }

        // Kept out of its caller: outside Unity the JIT refuses a method whose body calls an ECall.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int UnityFrameCount() => Time.frameCount;

        internal static void ResetForTesting()
        {
            source = null;
            FrameForTesting = null;
            current = null;
            readFrame = -1;
        }
    }
}
