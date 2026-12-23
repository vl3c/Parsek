using System.Collections.Generic;
using System.Globalization;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live check for the ground-science cluster restore (todo REWIND-RESTORED-WORLD-PHASE-3
    /// part A item 1, <see cref="GroundScienceClusterRestore"/>). Run it in FLIGHT, landed next
    /// to a station a rewind replay spawned (EVA-9 / EVA-10 shape: a placed controller and
    /// experiments, a commit, a rewind to before the placement, the end spawns). It starts from
    /// the PARTS, never from stock's cluster list, so the play-test failure (a station with no
    /// cluster at all) fails it: every loaded, landed, deployed part carrying
    /// <c>ModuleGroundExpControl</c> must have a stock cluster keyed by its own persistentId,
    /// every part that cluster lists must name it and carry a linked part's vessel type, and every loaded, landed, deployed
    /// experiment part within the controller's range must be linked to a controller whose
    /// cluster lists it. It only reads, and it skips with no loaded controller, so a batch can run
    /// it anywhere; lane RLH-3 builds the state and runs it. Ghost map
    /// vessels are never loaded, so the loaded filter keeps them out.
    /// </summary>
    public class GroundScienceRestoreTests
    {
        private const string Tag = "GroundScienceRestore";
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        [InGameTest(Category = "GroundScienceRestore", Scene = GameScenes.FLIGHT,
            Description = "Landed next to a replayed ground-science station: every loaded controller part has a stock cluster under its own id, and every experiment part in its range is linked to it.")]
        public void EverySpawnedStationHasALinkedCluster()
        {
            var ds = Expansions.Serenity.DeployedScience.Runtime.DeployedScience.Instance;
            if (ds == null || !Expansions.Serenity.DeployedScience.Runtime.DeployedScience.IsActive)
            {
                InGameAssert.Skip("stock DeployedScience is not active (Breaking Ground not installed, or not loaded yet)");
                return;
            }

            var controllers = new List<ModuleGroundExpControl>();
            var experiments = new List<ModuleGroundSciencePart>();
            List<Vessel> vessels = FlightGlobals.Vessels;
            for (int i = 0; vessels != null && i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null || !v.loaded || !v.Landed || v.parts == null)
                    continue;
                for (int p = 0; p < v.parts.Count; p++)
                {
                    Part part = v.parts[p];
                    if (part == null) continue;
                    ModuleGroundSciencePart module = part.FindModuleImplementing<ModuleGroundSciencePart>();
                    if (module == null || !module.DeployedOnGround) continue;
                    if (module is ModuleGroundExpControl control)
                        controllers.Add(control);
                    else
                        experiments.Add(module);
                }
            }
            if (controllers.Count == 0)
            {
                InGameAssert.Skip("no loaded, landed ground-science controller part here; land next to a replayed " +
                    "station (EVA-9 shape: place, commit, rewind before the placement, let it spawn)");
                return;
            }

            var problems = new List<string>();
            var clusterPartsByController = new Dictionary<uint, HashSet<uint>>();
            int clusterParts = 0, linked = 0;
            for (int c = 0; c < controllers.Count; c++)
            {
                uint controllerPid = controllers[c].part.persistentId;
                if (!ds.DeployedScienceClusters.TryGetValue(controllerPid, out var cluster) || cluster == null)
                {
                    problems.Add(string.Format(ic,
                        "controller part {0} on '{1}' has no stock cluster under its id",
                        controllerPid, controllers[c].vessel != null ? controllers[c].vessel.vesselName : "(null)"));
                    continue;
                }
                var node = new ConfigNode(GroundScienceClusterCopy.ClusterNodeName);
                cluster.Save(node);
                var ids = new HashSet<uint>(GroundScienceClusterCopy.ClusterPartIds(node));
                clusterPartsByController[controllerPid] = ids;
                foreach (uint id in ids)
                {
                    clusterParts++;
                    uint? link = ReadControlUnitId(id);
                    if (!link.HasValue)
                        problems.Add(string.Format(ic,
                            "cluster controller={0}: part {1} is not in the world or has no ground-science module",
                            controllerPid, id));
                    else if (link.Value != controllerPid)
                        problems.Add(string.Format(ic,
                            "cluster controller={0}: part {1} names controller {2}", controllerPid, id, link.Value));
                    else
                        linked++;
                    if (FlightGlobals.FindLoadedPart(id, out Part member) && member != null && member.vessel != null
                        && GroundScienceClusterRestore.ShouldRetypeLinkedPart(id, controllerPid, member.vessel.vesselType))
                        problems.Add(string.Format(ic,
                            "cluster controller={0}: part {1} is linked but its vessel keeps an unlinked part's type {2}",
                            controllerPid, id, member.vessel.vesselType));
                }
            }

            int inRange = 0;
            for (int e = 0; e < experiments.Count; e++)
            {
                ModuleGroundSciencePart exp = experiments[e];
                ModuleGroundExpControl near = NearestInRange(controllers, exp);
                if (near == null)
                    continue;
                inRange++;
                uint expPid = exp.part.persistentId;
                if (exp.ControlUnitId == 0)
                {
                    problems.Add(string.Format(ic,
                        "experiment part {0} is in range of controller {1} but linked to none", expPid,
                        near.part.persistentId));
                    continue;
                }
                if (!clusterPartsByController.TryGetValue(exp.ControlUnitId, out HashSet<uint> ids))
                {
                    problems.Add(string.Format(ic,
                        "experiment part {0} names controller {1}, which has no cluster here", expPid, exp.ControlUnitId));
                    continue;
                }
                if (!ids.Contains(expPid))
                    problems.Add(string.Format(ic,
                        "experiment part {0} names controller {1}, whose cluster does not list it", expPid, exp.ControlUnitId));
            }

            ParsekLog.Info(Tag, string.Format(ic,
                "Ground-science restore check: controllers={0} clusterParts={1} linked={2} experimentsInRange={3} problems={4}",
                controllers.Count, clusterParts, linked, inRange, problems.Count));
            for (int i = 0; i < problems.Count && i < 20; i++)
                ParsekLog.Warn(Tag, "Ground-science restore check: " + problems[i]);
            InGameAssert.IsTrue(problems.Count == 0,
                "ground-science stations not linked: " + string.Join("; ", problems.ToArray()));
        }

        private static ModuleGroundExpControl NearestInRange(List<ModuleGroundExpControl> controllers, ModuleGroundSciencePart exp)
        {
            ModuleGroundExpControl best = null;
            float bestDistance = float.MaxValue;
            for (int c = 0; c < controllers.Count; c++)
            {
                float d = UnityEngine.Vector3.Distance(controllers[c].transform.position, exp.part.transform.position);
                if (d <= controllers[c].controlUnitRange && d < bestDistance)
                {
                    best = controllers[c];
                    bestDistance = d;
                }
            }
            return best;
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
                    if (text != null && uint.TryParse(text, NumberStyles.Integer, ic, out uint id))
                        return id;
                }
            }
            return null;
        }
    }
}
