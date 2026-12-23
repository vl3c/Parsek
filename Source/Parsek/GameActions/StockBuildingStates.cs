using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// One stock destructible building as Parsek reads its state: its id, whether a live
    /// building is registered for it (<c>ProtoDestructible.dBuildingRefs</c>) and that
    /// building's intact flag, and the <c>intact</c> value of the save's
    /// <c>ScenarioDestructibles</c> node stock keeps (<c>ProtoDestructible.configNode</c>).
    /// </summary>
    internal struct StockBuildingProbe
    {
        public string Id;
        public bool Registered;
        public bool RegisteredIntact;
        public string SavedIntact;
    }

    /// <summary>
    /// Reads whether stock holds each building destroyed the way stock's own
    /// <c>ProtoDestructible.GetDamage</c> does (decompiled KSP 1.12.5): the first registered
    /// building's flag, else the <c>intact</c> the save's node holds. As with
    /// <see cref="StockFacilityLevels"/>, no building is registered in a load's first walks:
    /// <c>ScenarioDestructibles.OnAwake</c> clears <c>protoDestructibles</c>, <c>OnLoad</c>
    /// fills it from the save's nodes and the buildings register when the scene starts.
    /// </summary>
    internal static class StockBuildingStates
    {
        /// <summary>
        /// Pure: per building id, true when stock holds it destroyed; or null with
        /// <paramref name="deferral"/> while stock's scenario has not loaded. A building with
        /// neither reading is left out.
        /// </summary>
        internal static Dictionary<string, bool> ResolveDestroyed(
            IReadOnlyList<StockBuildingProbe> probes, out string deferral)
        {
            deferral = null;
            if (probes == null || probes.Count == 0)
            {
                deferral = "stock's building scenario holds no building yet";
                return null;
            }
            var result = new Dictionary<string, bool>(StringComparer.Ordinal);
            for (int i = 0; i < probes.Count; i++)
            {
                StockBuildingProbe p = probes[i];
                bool savedIntact;
                if (string.IsNullOrEmpty(p.Id))
                    continue;
                if (p.Registered)
                    result[p.Id] = !p.RegisteredIntact;
                else if (bool.TryParse(p.SavedIntact, out savedIntact))
                    result[p.Id] = !savedIntact;
            }
            return result;
        }

        /// <summary>One probe per building stock's scenario holds; empty while the scenario
        /// instance does not exist (the static dictionary then belongs to an earlier scene).</summary>
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static List<StockBuildingProbe> ReadLive()
        {
            var result = new List<StockBuildingProbe>();
            var protos = ScenarioDestructibles.protoDestructibles;
            if (ScenarioDestructibles.Instance == null || protos == null)
                return result;
            foreach (var kv in protos)
            {
                var proto = kv.Value;
                var probe = new StockBuildingProbe { Id = kv.Key };
                if (proto != null)
                {
                    DestructibleBuilding first = proto.dBuildingRefs != null && proto.dBuildingRefs.Count > 0
                        ? proto.dBuildingRefs[0]
                        : null;
                    if (first != null)
                    {
                        probe.Registered = true;
                        probe.RegisteredIntact = first.IsIntact;
                    }
                    if (proto.configNode != null)
                        probe.SavedIntact = proto.configNode.GetValue("intact");
                }
                result.Add(probe);
            }
            return result;
        }
    }
}
