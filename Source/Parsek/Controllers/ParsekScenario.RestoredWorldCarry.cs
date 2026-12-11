using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    public partial class ParsekScenario
    {
        /// <summary>
        /// Installs the restored-world carry the loaded node holds when the policy cell says the
        /// save owns it (a cold load). See <see cref="LoadStateCategory.RestoredWorldCarry"/>.
        /// </summary>
        private static void LoadRestoredWorldCarry(ConfigNode node, LoadKind kind)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.Decide(kind, LoadStateCategory.RestoredWorldCarry);
            if (decision.Action == LoadReconcileAction.Save)
            {
                RestoredWorldCarry.LoadFrom(node, out Dictionary<string, ConfigNode> kerbals,
                    out Dictionary<uint, ConfigNode> clusters, out int skipped);
                if (skipped > 0)
                    ParsekLog.Warn(RestoredWorldCarry.Tag, string.Format(CultureInfo.InvariantCulture,
                        "Restored-world carry load ({0}): skipped {1} malformed entr{2}",
                        kind, skipped, skipped == 1 ? "y" : "ies"));
                RestoredWorldCarry.Replace(kerbals, clusters, "load " + kind);
                return;
            }
            ParsekLog.Verbose(RestoredWorldCarry.Tag, string.Format(CultureInfo.InvariantCulture,
                "Load ({0}): restored-world carry kept from memory ({1}): kerbals={2} clusters={3}",
                kind, decision.Action, RestoredWorldCarry.KerbalCount, RestoredWorldCarry.ClusterCount));
        }

        /// <summary>
        /// Updates the restored-world carry at a restored-world load (plain rewind, Re-Fly start,
        /// Discard Re-fly), right after the unrecorded pass: the capture this load holds wins, an
        /// older carried entry stays while a committed hire or station still needs it. Never
        /// throws: a failure keeps the carry as it was.
        /// </summary>
        internal static void ApplyRestoredWorldCarry(string context)
        {
            try
            {
                RestoredWorldCarry.Update(
                    PreRewindWorldCapture.HeldKerbals(),
                    PreRewindWorldCapture.HeldClusters(),
                    CollectCommittedHireNames(EffectiveState.ComputeELS()),
                    IsOnRestoredRosterCore,
                    CollectCommittedClusterControllers(EffectiveState.ComputeERS()),
                    context);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RestoredWorldCarry.Tag,
                    "Restored-world carry (" + context + ") threw (non-fatal), carry kept: "
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>The kerbal names of every committed hire row (pure).</summary>
        internal static List<string> CollectCommittedHireNames(IReadOnlyList<GameAction> actions)
        {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (actions == null)
                return names;
            for (int i = 0; i < actions.Count; i++)
            {
                GameAction a = actions[i];
                if (a == null || a.Type != GameActionType.KerbalHire || string.IsNullOrEmpty(a.KerbalName))
                    continue;
                if (seen.Add(a.KerbalName))
                    names.Add(a.KerbalName);
            }
            return names;
        }

        /// <summary>The recorded controller part id of every committed recording's station copy (pure).</summary>
        internal static List<uint> CollectCommittedClusterControllers(IReadOnlyList<Recording> recordings)
        {
            var keys = new List<uint>();
            var seen = new HashSet<uint>();
            if (recordings == null)
                return keys;
            for (int i = 0; i < recordings.Count; i++)
            {
                ConfigNode cluster = recordings[i]?.GroundScienceClusterNode;
                if (cluster == null)
                    continue;
                if (uint.TryParse(cluster.GetValue(GroundScienceClusterCopy.ControlModulePartIdKey),
                        NumberStyles.Integer, CultureInfo.InvariantCulture, out uint key)
                    && key != 0 && seen.Add(key))
                    keys.Add(key);
            }
            return keys;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsOnRestoredRosterCore(string name)
        {
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            return roster != null && roster[name] != null;
        }
    }
}
