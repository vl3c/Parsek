using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// Mission Rewatch's return to the Space Center (design-mission-rewatch.md 6.3): stock's
    /// scene request nulls <c>FlightGlobals.currentMainBody</c>, but the camera drone is still
    /// the active vessel until the flight scene unloads, so every later physics step of the
    /// request's frame runs stock <c>FlightGlobals.FixedUpdate</c> (decompiled 1.12.5: returns
    /// only when <c>activeVessel</c> is null, else <c>UpdateInformation</c> writes the drone's
    /// body back). The frame's Updates then never see the null, and terrain mods that reload a
    /// body only when they see the main body change (Parallax) leave the KSC ground unloaded.
    /// This skips that one method for the rest of the request's frame only.
    /// </summary>
    [HarmonyPatch(typeof(FlightGlobals), "FixedUpdate")]
    internal static class RewatchReturnMainBodyPatch
    {
        private static int skipFrame = -1;

        /// <summary>Arms the skip for the current frame (the frame of the return's scene request).</summary>
        internal static void ArmForThisFrame()
        {
            skipFrame = ReadFrameCountCore();
            ParsekLog.Info("Rewatch", "Return load: stock FlightGlobals.FixedUpdate held for the rest of frame "
                + skipFrame.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        /// <summary>Pure: skip while the armed frame is the current one.</summary>
        internal static bool ShouldSkip(int armedFrame, int currentFrame)
        {
            return armedFrame >= 0 && armedFrame == currentFrame;
        }

        internal static void ResetForTesting()
        {
            skipFrame = -1;
        }

        static bool Prefix()
        {
            if (skipFrame < 0) return true;
            if (ShouldSkip(skipFrame, ReadFrameCountCore()))
            {
                ParsekLog.VerboseRateLimited("Rewatch", "return-fixedupdate-held",
                    "Return load: skipped a stock FlightGlobals.FixedUpdate in the request's frame", 5.0);
                return false;
            }
            skipFrame = -1;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCountCore() => UnityEngine.Time.frameCount;
    }
}
