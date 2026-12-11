using System.Collections.Generic;
using System.Globalization;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live check for the ground-science cluster restore (todo REWIND-RESTORED-WORLD-PHASE-3
    /// item 1, <see cref="GroundScienceClusterRestore"/>). Run it in FLIGHT after a rewind replay
    /// spawned a ground-science station (EVA-9 / EVA-10 shape: a placed controller and
    /// experiments, a commit, a rewind to before the placement, the end spawns). Every stock
    /// cluster's controller must be a part in the world, and every cluster part's
    /// ground-science module must name that controller (a part pointing at a regenerated old id
    /// earns nothing). Single-run: it needs that state, which no batch builds.
    /// </summary>
    public class GroundScienceRestoreTests
    {
        private const string Tag = "GroundScienceRestore";

        [InGameTest(Category = "GroundScienceRestore", Scene = GameScenes.FLIGHT, AllowBatchExecution = false,
            Description = "After a rewind replay spawned a ground-science station: every stock cluster's controller is in the world and every cluster part's module names that controller.")]
        public void EverySpawnedStationHasALinkedCluster()
        {
            var ds = Expansions.Serenity.DeployedScience.Runtime.DeployedScience.Instance;
            if (ds == null || !Expansions.Serenity.DeployedScience.Runtime.DeployedScience.IsActive)
            {
                InGameAssert.Skip("stock DeployedScience is not active (Breaking Ground not installed, or not loaded yet)");
                return;
            }
            var clusters = ds.DeployedScienceClusters;
            if (clusters == null || clusters.Count == 0)
            {
                InGameAssert.Skip("no ground-science cluster in this game; place and replay a station first (EVA-9 shape)");
                return;
            }

            int checkedParts = 0, linked = 0;
            var problems = new List<string>();
            for (int i = 0; i < clusters.Count; i++)
            {
                var cluster = clusters.At(i);
                if (cluster == null) continue;
                var node = new ConfigNode(GroundScienceClusterCopy.ClusterNodeName);
                cluster.Save(node);
                uint controller = cluster.ControlModulePartId;
                if (!PartInWorld(controller))
                {
                    problems.Add(string.Format(CultureInfo.InvariantCulture,
                        "cluster controller={0} is not a part in the world", controller));
                    continue;
                }
                List<uint> ids = GroundScienceClusterCopy.ClusterPartIds(node);
                for (int p = 0; p < ids.Count; p++)
                {
                    checkedParts++;
                    uint? link = ReadControlUnitId(ids[p]);
                    if (!link.HasValue)
                    {
                        problems.Add(string.Format(CultureInfo.InvariantCulture,
                            "cluster controller={0}: part {1} is not in the world or has no ground-science module",
                            controller, ids[p]));
                        continue;
                    }
                    if (link.Value != controller)
                    {
                        problems.Add(string.Format(CultureInfo.InvariantCulture,
                            "cluster controller={0}: part {1} names controller {2}", controller, ids[p], link.Value));
                        continue;
                    }
                    linked++;
                }
            }
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Ground-science restore check: clusters={0} parts={1} linked={2} problems={3}",
                clusters.Count, checkedParts, linked, problems.Count));
            for (int i = 0; i < problems.Count && i < 20; i++)
                ParsekLog.Warn(Tag, "Ground-science restore check: " + problems[i]);
            InGameAssert.IsTrue(problems.Count == 0,
                "ground-science clusters not linked: " + string.Join("; ", problems.ToArray()));
            InGameAssert.IsTrue(checkedParts > 0, "no cluster part checked");
        }

        private static bool PartInWorld(uint pid)
        {
            if (FlightGlobals.FindLoadedPart(pid, out Part part) && part != null) return true;
            return FlightGlobals.FindUnloadedPart(pid, out ProtoPartSnapshot pps) && pps != null;
        }

        private static uint? ReadControlUnitId(uint pid)
        {
            if (FlightGlobals.FindLoadedPart(pid, out Part part) && part != null)
            {
                ModuleGroundSciencePart module = part.FindModuleImplementing<ModuleGroundSciencePart>();
                return module != null ? module.ControlUnitId : (uint?)null;
            }
            if (FlightGlobals.FindUnloadedPart(pid, out ProtoPartSnapshot pps) && pps?.modules != null)
            {
                for (int i = 0; i < pps.modules.Count; i++)
                {
                    ConfigNode values = pps.modules[i]?.moduleValues;
                    string text = values?.GetValue(GroundScienceClusterCopy.ControlUnitIdKey);
                    if (text != null && uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id))
                        return id;
                }
            }
            return null;
        }
    }
}
