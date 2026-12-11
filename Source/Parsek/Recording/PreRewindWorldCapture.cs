using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The pre-rewind world, captured just before a restored-world load replaces it (todo
    /// REWIND-RESTORED-WORLD-PHASE-3, design note section 6): the stock ground-science
    /// clusters (keyed by controller part pid) and the roster's crew KERBAL nodes (keyed by
    /// name). Memory only: armed by the plain rewind (<c>RewindLauncher.ExecuteRewindSaveLoad</c>)
    /// and the Re-Fly start (<c>RewindInvoker</c>) right before their <c>LoadGame</c>, kept by
    /// the restored-world <c>ParsekScenario.OnLoad</c> it was armed for, and dropped by the
    /// next load of any other kind (a Cold load, F9 and the Load menu never see it). A
    /// failed <c>LoadGame</c> drops it at once.
    /// </summary>
    internal static class PreRewindWorldCapture
    {
        internal const string Tag = "RestoredWorld";

        private static Dictionary<uint, ConfigNode> clusters;
        private static Dictionary<string, ConfigNode> kerbals;
        private static string captureContext;
        private static bool consumedByLoad;

        /// <summary>True while a capture is held (armed or kept by its restored-world load).</summary>
        internal static bool IsHeld => clusters != null || kerbals != null;

        /// <summary>True once the restored-world load the capture was armed for has started.</summary>
        internal static bool IsActive => IsHeld && consumedByLoad;

        /// <summary>Installs a capture (pure: no live reads). Replaces any held one.</summary>
        internal static void Install(
            IDictionary<uint, ConfigNode> clusterNodes,
            IDictionary<string, ConfigNode> kerbalNodes,
            string context)
        {
            clusters = new Dictionary<uint, ConfigNode>();
            if (clusterNodes != null)
                foreach (KeyValuePair<uint, ConfigNode> kv in clusterNodes)
                    if (kv.Key != 0 && kv.Value != null)
                        clusters[kv.Key] = kv.Value.CreateCopy();
            kerbals = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
            if (kerbalNodes != null)
                foreach (KeyValuePair<string, ConfigNode> kv in kerbalNodes)
                    if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null)
                        kerbals[kv.Key] = kv.Value.CreateCopy();
            captureContext = context ?? "(none)";
            consumedByLoad = false;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Pre-rewind world captured ({0}): clusters={1} crew={2}",
                captureContext, clusters.Count, kerbals.Count));
        }

        /// <summary>
        /// Live: captures the current game's stock clusters and crew roster before a
        /// restored-world <c>LoadGame</c>. Never throws: a failed read captures less.
        /// </summary>
        internal static void CaptureLive(string context)
        {
            Dictionary<uint, ConfigNode> clusterNodes = null;
            Dictionary<string, ConfigNode> kerbalNodes = null;
            try
            {
                clusterNodes = GroundScienceClusterCopy.ReadAllLiveClusterNodesCore();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Pre-rewind cluster capture failed (" + (context ?? "(none)") + "): "
                    + ex.GetType().Name + ": " + ex.Message);
            }
            try
            {
                kerbalNodes = ReadLiveCrewNodesCore();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Pre-rewind roster capture failed (" + (context ?? "(none)") + "): "
                    + ex.GetType().Name + ": " + ex.Message);
            }
            Install(clusterNodes, kerbalNodes, context);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Dictionary<string, ConfigNode> ReadLiveCrewNodesCore()
        {
            var result = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null)
                return result;
            foreach (ProtoCrewMember pcm in roster.Crew)
            {
                if (pcm == null || string.IsNullOrEmpty(pcm.name))
                    continue;
                var node = new ConfigNode("KERBAL");
                pcm.Save(node);
                result[pcm.name] = node;
            }
            return result;
        }

        /// <summary>
        /// Every <c>ParsekScenario.OnLoad</c> calls this first. The restored-world load the
        /// capture was armed for keeps it (marked active); any other load drops it.
        /// </summary>
        internal static void OnScenarioLoad(bool restoredWorldLoad, string context)
        {
            if (IsHeld && restoredWorldLoad && !consumedByLoad)
            {
                consumedByLoad = true;
                ParsekLog.Verbose(Tag, "Pre-rewind world capture kept by the restored-world load ("
                    + (captureContext ?? "(none)") + ")");
                return;
            }
            Drop(restoredWorldLoad ? "a second restored-world load" : (context ?? "next load"));
        }

        /// <summary>Drops a held capture.</summary>
        internal static void Drop(string reason)
        {
            if (IsHeld)
                ParsekLog.Verbose(Tag, "Pre-rewind world capture dropped (" + (captureContext ?? "(none)")
                    + "): " + (reason ?? "(none)"));
            clusters = null;
            kerbals = null;
            captureContext = null;
            consumedByLoad = false;
        }

        /// <summary>The captured cluster whose controller part pid is <paramref name="controllerPid"/>.</summary>
        internal static bool TryGetCluster(uint controllerPid, out ConfigNode node)
        {
            node = null;
            return IsActive && clusters != null && clusters.TryGetValue(controllerPid, out node) && node != null;
        }

        /// <summary>The captured KERBAL node of <paramref name="name"/>, only while the
        /// restored-world load the capture was armed for is in force.</summary>
        internal static bool TryGetKerbal(string name, out ConfigNode node)
        {
            node = null;
            return IsActive && kerbals != null && !string.IsNullOrEmpty(name)
                && kerbals.TryGetValue(name, out node) && node != null;
        }

        internal static void ResetForTesting()
        {
            clusters = null;
            kerbals = null;
            captureContext = null;
            consumedByLoad = false;
        }
    }
}
