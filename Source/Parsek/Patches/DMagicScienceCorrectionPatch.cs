using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// DMagic Orbital Science replaces what stock paid for recovered asteroid science with its
    /// own figure: <c>private void DMagic.Scenario.DMRecoveryWatcher.RecoveryWatcher(float,
    /// ScienceSubject, ProtoVessel, bool)</c>, a listener of <c>OnScienceRecieved</c> at the
    /// Space Center and Tracking Station, calls <c>AddScience(own - paid,
    /// ScienceTransmission)</c>. This names the subject around that call, so the correction is
    /// filed on the same award and flight and shrinks or goes with it
    /// (<see cref="GameAction.AwardCorrection"/>). Resolved by name from the mod's source
    /// (docs/dev/mod-compatibility-notes.md, "DMagic Orbital Science"); without the mod
    /// <see cref="Prepare"/> answers false and Harmony skips the class.
    /// </summary>
    [HarmonyPatch]
    internal static class DMagicScienceCorrectionPatch
    {
        internal const string Tag = "DMagicScience";
        internal const string AssemblyName = "DMagic";
        internal const string WatcherTypeName = "DMagic.Scenario.DMRecoveryWatcher";
        internal const string HandlerMethod = "RecoveryWatcher";

        static bool Prepare()
        {
            if (AccessTools.TypeByName(WatcherTypeName) != null)
                return true;
            ParsekLog.VerboseRateLimited(Tag, "absent",
                LoadedMods.DescribeMissingType("DMagic Orbital Science", WatcherTypeName, AssemblyName)
                + " - its science correction hook is skipped", 60.0);
            return false;
        }

        static MethodBase TargetMethod()
        {
            MethodInfo method = ResolveHandler(AccessTools.TypeByName(WatcherTypeName));
            if (method == null)
                ParsekLog.Warn(Tag, "DMagic Orbital Science is loaded but DMRecoveryWatcher." + HandlerMethod
                    + "(float, ScienceSubject, ProtoVessel, bool) was not found - its asteroid science "
                    + "corrections stay when a rewind or Re-Fly takes the science back. Harmony will skip this patch.");
            else
                ParsekLog.Info(Tag, "Science correction hook resolved");
            return method;
        }

        /// <summary>The mod's handler on <paramref name="watcher"/>, or null when its shape
        /// changed.</summary>
        internal static MethodInfo ResolveHandler(Type watcher)
        {
            if (watcher == null)
                return null;
            return AccessTools.DeclaredMethod(watcher, HandlerMethod,
                new[] { typeof(float), typeof(ScienceSubject), typeof(ProtoVessel), typeof(bool) });
        }

        internal static void Prefix(ScienceSubject __1, out int __state)
        {
            __state = 0;
            if (ParsekGameModeGate.CheckInert("DMagicScienceCorrectionPatch.Prefix")) return; // S9 game-mode gate
            __state = ConversionCauseScope.OpenScienceCorrection(
                __1 != null ? __1.id : null, TransactionReasons.ScienceTransmission.ToString());
        }

        internal static Exception Finalizer(Exception __exception, int __state)
        {
            ConversionCauseScope.Close(__state);
            return __exception;
        }
    }
}
