using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Kerbin Environmental Institute hook (free science of the space center), resolved by type
    /// name so Parsek has no compile-time reference to the mod. Shapes read from its source,
    /// version 1.2.10.7 (docs/dev/mod-compatibility-notes.md, "Kerbin Environmental Institute"):
    /// <c>private void KEI.KEI.GainScience(List&lt;ScienceExperiment&gt;, bool)</c> and
    /// <c>private void KEI.KEI.GainCompletedScience(List&lt;ScienceExperiment&gt;)</c>, the only
    /// two methods that pay. Each calls stock's <c>SubmitScienceData</c> once per experiment and
    /// space center area, all in one frame.
    /// </summary>
    internal static class KerbinInstituteCompat
    {
        internal const string Tag = "KEI";
        internal const string ModName = "Kerbin Environmental Institute";
        internal const string AssemblyName = "KEI";
        internal const string TypeName = "KEI.KEI";
        internal const string BatchSite = "kei-science";
        internal const string GainMethod = "GainScience";
        internal const string GainCompletedMethod = "GainCompletedScience";

        internal static readonly string[] PayMethods = { GainMethod, GainCompletedMethod };

        internal static Type ResolveType()
        {
            return AccessTools.TypeByName(TypeName);
        }

        /// <summary>The declared methods named in <see cref="PayMethods"/>; <paramref name="missing"/>
        /// gets the names with none.</summary>
        internal static List<MethodBase> FindPayMethods(Type type, List<string> missing)
        {
            var found = new List<MethodBase>();
            for (int i = 0; i < PayMethods.Length; i++)
            {
                int before = found.Count;
                if (type != null)
                    foreach (MethodInfo m in AccessTools.GetDeclaredMethods(type))
                        if (m.Name == PayMethods[i])
                            found.Add(m);
                if (found.Count == before && missing != null)
                    missing.Add(PayMethods[i]);
            }
            return found;
        }

        /// <summary>Opens the batch of one mod call; false when Parsek is off in this save.</summary>
        internal static bool OpenBatch()
        {
            if (ParsekGameModeGate.CheckInert("KerbinInstitute.OpenBatch")) return false; // S9 game-mode gate
            LiveRecalcBatch.Begin(BatchSite);
            return true;
        }

        internal static void CloseBatch(bool opened)
        {
            if (opened)
                LiveRecalcBatch.End(BatchSite, LedgerOrchestrator.RecalculateAndPatchForLiveTimelineEvent);
        }
    }

    /// <summary>
    /// One career recalculation for all the science the mod pays in one call (todo
    /// KEI-SCIENCE-RECALC-PER-RESULT). Each result is a Space Center ledger row, and each row
    /// used to recalculate the whole career, as a ship recovery did before
    /// <see cref="LiveRecalcBatch"/>. The finalizer closes the batch also when the mod throws.
    /// </summary>
    [HarmonyPatch]
    internal static class KerbinInstituteScienceBatchPatch
    {
        static bool Prepare()
        {
            Type type = KerbinInstituteCompat.ResolveType();
            if (type != null)
            {
                // Harmony throws on a patch class whose TargetMethods is empty.
                if (KerbinInstituteCompat.FindPayMethods(type, null).Count > 0)
                    return true;
                ParsekLog.Warn(KerbinInstituteCompat.Tag, KerbinInstituteCompat.ModName
                    + " is loaded but none of its paying methods was found"
                    + " - the career is recalculated once per result they pay");
                return false;
            }
            ParsekLog.VerboseRateLimited(KerbinInstituteCompat.Tag, "absent",
                LoadedMods.DescribeMissingType(KerbinInstituteCompat.ModName, KerbinInstituteCompat.TypeName,
                    KerbinInstituteCompat.AssemblyName) + " - its science hook is skipped", 60.0);
            return false;
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            var missing = new List<string>();
            List<MethodBase> found = KerbinInstituteCompat.FindPayMethods(
                KerbinInstituteCompat.ResolveType(), missing);
            if (missing.Count > 0)
                ParsekLog.Warn(KerbinInstituteCompat.Tag, KerbinInstituteCompat.ModName
                    + " is loaded but these methods were not found: " + string.Join(", ", missing.ToArray())
                    + " - the career is recalculated once per result they pay");
            ParsekLog.Info(KerbinInstituteCompat.Tag, "Science batch resolved on " + found.Count + " method(s)");
            return found;
        }

        static void Prefix(out bool __state)
        {
            __state = KerbinInstituteCompat.OpenBatch();
        }

        static void Finalizer(bool __state)
        {
            KerbinInstituteCompat.CloseBatch(__state);
        }
    }
}
