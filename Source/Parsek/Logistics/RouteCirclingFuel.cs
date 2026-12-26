using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek.Logistics
{
    /// <summary>
    /// The extra propellant a run burns when it circles on the way until the next station is in
    /// place (docs/dev/plans/plan-route-catch-up-hop.md 5). The start station pays for it, once a
    /// run, when the run's first window fires. The recorded flight's own propellant stays free, so
    /// a run that does not circle costs nothing here.
    /// </summary>
    internal static class RouteCirclingFuel
    {
        /// <summary>Metres per second of exhaust per second of specific impulse, as KSP's engines
        /// use it.</summary>
        internal const double StandardGravity = 9.80665;

        // Units; less than this is nothing, so a lap that costs only a rounding never holds a run
        // whose start station is dry. The same limit a stop's room has (design 6.5 rule 1).
        internal const double SmallestAmount = 0.01;

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>One engine or RCS module that fired on the leg.</summary>
        internal struct FiredModule : IEquatable<FiredModule>
        {
            public uint PartId;
            public string PartName;
            /// <summary>Its position among the part's engine (or RCS) modules.</summary>
            public int ModuleIndex;
            public bool Rcs;

            public bool Equals(FiredModule other)
                => PartId == other.PartId && ModuleIndex == other.ModuleIndex && Rcs == other.Rcs;

            public override bool Equals(object obj) => obj is FiredModule m && Equals(m);

            public override int GetHashCode()
                => unchecked((int)PartId * 31 + ModuleIndex * 2 + (Rcs ? 1 : 0));
        }

        /// <summary>One propellant of an engine: its share by volume and its density (t per unit).</summary>
        internal struct EnginePropellant
        {
            public string Name;
            public double Ratio;
            public double Density;
        }

        /// <summary>An engine as the installed part has it.</summary>
        internal sealed class EngineFacts
        {
            public double VacuumIsp;
            /// <summary>Its share of the burn among several (kN).</summary>
            public double Thrust;
            public readonly List<EnginePropellant> Propellants = new List<EnginePropellant>();
        }

        /// <summary>Test seam: the engine of a fired module, null when it does not resolve.</summary>
        internal static Func<FiredModule, EngineFacts> EngineForTesting;

        /// <summary>
        /// What cycle <paramref name="cycle"/> of <paramref name="unit"/> burns on top of its
        /// recorded flight: the circling of the way out and of the leg after it. Null when the run
        /// does not circle, or nothing can be charged for it (no engine resolves). <paramref name="ahead"/>
        /// = asked before the run loads, again and again, so it is not logged.
        /// </summary>
        internal static Dictionary<string, double> ForRun(
            Route route, in GhostPlaybackLogic.LoopUnit unit, long cycle, bool ahead = false)
        {
            if (!RouteRunCargo.OriginPays(route))
                return null;
            Dictionary<string, double> total = null;
            if (unit.Launches.TryGetCircling(cycle, false, out LadderCircling circling, out CirclingDeparture departure))
                AddLeg(route, cycle, "out", circling, departure, !ahead, ref total);
            if (unit.Launches.TryGetCircling(cycle, true, out circling, out departure))
                AddLeg(route, cycle, "on", circling, departure, !ahead, ref total);
            return total;
        }

        private static void AddLeg(Route route, long cycle, string leg,
            LadderCircling circling, CirclingDeparture table, bool log, ref Dictionary<string, double> total)
        {
            if (!(circling.DeltaV > 0.0))
                return;
            Dictionary<string, double> amounts =
                TryReadShip(table, circling.AtUT, out double massTons, out List<FiredModule> fired, out string why)
                    ? Amounts(massTons, circling.DeltaV, ResolveEngines(fired, out why))
                    : null;
            if (amounts == null)
            {
                if (log)
                    ParsekLog.Info(RouteOrchestrator.Tag,
                        $"CirclingFuel: route {RouteIds.Short(route.Id)} cycle={cycle.ToString(IC)} leg={leg} " +
                        $"dv={circling.DeltaV.ToString("F2", IC)} not charged: {why ?? "no propellant with mass"}");
                return;
            }
            if (total == null)
                total = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, double> kv in amounts)
                total[kv.Key] = (total.TryGetValue(kv.Key, out double had) ? had : 0.0) + kv.Value;
            if (log)
                ParsekLog.Info(RouteOrchestrator.Tag,
                    $"CirclingFuel: route {RouteIds.Short(route.Id)} cycle={cycle.ToString(IC)} leg={leg} " +
                    $"dv={circling.DeltaV.ToString("F2", IC)} mass={massTons.ToString("F3", IC)}t " +
                    $"engines={fired.Count.ToString(IC)} fuel={Describe(amounts)}");
        }

        /// <summary>
        /// The rocket equation: a ship of <paramref name="massTons"/> that changes its speed by
        /// <paramref name="deltaV"/> uses <c>m * (1 - exp(-dv / ve))</c> tons, split among the
        /// engines by their mass flow at full thrust and among an engine's propellants by its own
        /// mixture. A propellant without mass (electric charge) is not counted. Null when no engine
        /// has a usable impulse. Pure.
        /// </summary>
        internal static Dictionary<string, double> Amounts(
            double massTons, double deltaV, IReadOnlyList<EngineFacts> engines)
        {
            if (!(massTons > 0.0) || double.IsInfinity(massTons) || !(deltaV > 0.0) || engines == null)
                return null;
            double thrust = 0.0, flow = 0.0;
            var flowByResource = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < engines.Count; i++)
            {
                EngineFacts e = engines[i];
                double mixture = 0.0;
                foreach (EnginePropellant p in e.Propellants)
                    if (p.Ratio > 0.0 && p.Density > 0.0)
                        mixture += p.Ratio * p.Density;
                if (!(e.VacuumIsp > 0.0) || !(e.Thrust > 0.0) || !(mixture > 0.0))
                    continue;
                double engineFlow = e.Thrust / (e.VacuumIsp * StandardGravity);
                thrust += e.Thrust;
                flow += engineFlow;
                // Units per ton of this engine's mixture are ratio / mixture.
                foreach (EnginePropellant p in e.Propellants)
                    if (p.Ratio > 0.0 && p.Density > 0.0)
                        flowByResource[p.Name] = (flowByResource.TryGetValue(p.Name, out double had) ? had : 0.0)
                            + engineFlow * p.Ratio / mixture;
            }
            if (!(flow > 0.0))
                return null;
            double tons = massTons * (1.0 - Math.Exp(-deltaV * flow / thrust));
            var amounts = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, double> kv in flowByResource)
            {
                double units = tons * kv.Value / flow;
                if (units > SmallestAmount)
                    amounts[kv.Key] = units;
            }
            return amounts.Count == 0 ? null : amounts;
        }

        /// <summary>
        /// The ship as it left the station of the leg: its mass (dry parts of the snapshot plus the
        /// resources it set out with) and what fired on the leg. The ship's rows can be cut
        /// (the optimizer): the one with a start manifest, nearest before the first burn, tells the
        /// mass. An RCS module counts only on a leg no engine fired on.
        /// </summary>
        internal static bool TryReadShip(
            CirclingDeparture table, double atUT, out double massTons, out List<FiredModule> fired, out string why)
        {
            massTons = 0.0;
            fired = null;
            why = "the leg's recording is unknown";
            if (table?.Ship == null)
                return false;
            Recording start = null;
            foreach (Recording rec in table.Ship)
            {
                if (rec?.StartResources != null && rec.StartUT <= atUT && SnapshotOf(rec) != null
                    && rec.EndUT >= table.LegStartUT && (start == null || rec.StartUT > start.StartUT))
                    start = rec;
            }
            why = "no snapshot with a start manifest";
            if (start == null)
                return false;
            massTons = ShipMassTons(SnapshotOf(start), start.StartResources, DensityOf);
            why = "the snapshot has no mass";
            if (!(massTons > 0.0))
                return false;

            var parts = new Dictionary<uint, string>();
            // A module that burns more than once counts once.
            var engines = new HashSet<FiredModule>();
            var thrusters = new HashSet<FiredModule>();
            foreach (Recording rec in table.Ship)
            {
                if (rec?.PartEvents == null || rec.PartEvents.Count == 0
                    || rec.StartUT > table.LegEndUT || rec.EndUT < table.LegStartUT)
                    continue;
                ReadPartNames(SnapshotOf(rec), parts);
                foreach (PartEvent e in rec.PartEvents)
                {
                    if (e.ut < table.LegStartUT || e.ut > table.LegEndUT
                        || MeasuredOrbit.ReadFiringEdge(e, out bool rcs) != MeasuredOrbit.FiringEdge.Open
                        || !parts.TryGetValue(e.partPersistentId, out string name))
                        continue;
                    var module = new FiredModule
                    {
                        PartId = e.partPersistentId, PartName = name, ModuleIndex = e.moduleIndex, Rcs = rcs,
                    };
                    (rcs ? thrusters : engines).Add(module);
                }
            }
            fired = new List<FiredModule>(engines.Count > 0 ? engines : thrusters);
            why = "no engine fired on the leg";
            return fired.Count > 0;
        }

        private static ConfigNode SnapshotOf(Recording rec) => rec.GhostVisualSnapshot ?? rec.VesselSnapshot;

        private static void ReadPartNames(ConfigNode snapshot, Dictionary<uint, string> into)
        {
            ConfigNode[] parts = snapshot?.GetNodes("PART");
            for (int i = 0; i < (parts?.Length ?? 0); i++)
                if (uint.TryParse(parts[i].GetValue("persistentId"), NumberStyles.Integer, IC, out uint pid))
                    into[pid] = parts[i].GetValue("name");
        }

        /// <summary>Dry mass of the snapshot's parts plus <paramref name="aboard"/>, in tons. Pure.</summary>
        internal static double ShipMassTons(
            ConfigNode snapshot, Dictionary<string, ResourceAmount> aboard, Func<string, double> densityOf)
        {
            double mass = 0.0;
            ConfigNode[] parts = snapshot?.GetNodes("PART");
            for (int i = 0; i < (parts?.Length ?? 0); i++)
                if (double.TryParse(parts[i].GetValue("mass"), NumberStyles.Float, IC, out double dry) && dry > 0.0)
                    mass += dry;
            if (!(mass > 0.0) || aboard == null)
                return mass;
            foreach (KeyValuePair<string, ResourceAmount> kv in aboard)
                if (kv.Value.amount > 0.0)
                    mass += kv.Value.amount * densityOf(kv.Key);
            return mass;
        }

        private static List<EngineFacts> ResolveEngines(List<FiredModule> fired, out string why)
        {
            why = null;
            var facts = new List<EngineFacts>();
            foreach (FiredModule module in fired)
            {
                EngineFacts engine = EngineForTesting != null ? EngineForTesting(module) : ReadEngine(module);
                if (engine != null)
                    facts.Add(engine);
                else
                    why = "engine of " + (module.PartName ?? "?") + " does not resolve";
            }
            return facts;
        }

        /// <summary>
        /// The charge <paramref name="wanted"/> without what the station has no tank for: the ship
        /// flies on what it had aboard then, as the recorded flight did. Null when nothing is left.
        /// Pure.
        /// </summary>
        internal static Dictionary<string, double> OfTanks(Dictionary<string, double> wanted, Func<string, bool> hasTank)
        {
            Dictionary<string, double> kept = null;
            if (wanted == null)
                return null;
            foreach (KeyValuePair<string, double> kv in wanted)
                if (hasTank(kv.Key))
                    (kept ?? (kept = new Dictionary<string, double>(StringComparer.Ordinal)))[kv.Key] = kv.Value;
            return kept;
        }

        /// <summary>"LiquidFuel=1.2 Oxidizer=1.5" in name order, for the log.</summary>
        internal static string Describe(Dictionary<string, double> amounts)
        {
            if (amounts == null || amounts.Count == 0)
                return "none";
            var names = new List<string>(amounts.Keys);
            names.Sort(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++)
                names[i] += "=" + amounts[names[i]].ToString("F3", IC);
            return string.Join(" ", names.ToArray());
        }

        // ---------------- the installed parts ----------------

        /// <summary>Test seam: a resource's density, tons per unit.</summary>
        internal static Func<string, double> DensityForTesting;

        private static double DensityOf(string resource)
            => DensityForTesting != null ? DensityForTesting(resource) : ReadDensity(resource);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadDensity(string resource)
        {
            PartResourceDefinition definition = PartResourceLibrary.Instance?.GetDefinition(resource);
            return definition != null ? definition.density : 0.0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static EngineFacts ReadEngine(FiredModule module)
        {
            Part prefab = PartLoader.getPartInfoByName(module.PartName)?.partPrefab;
            if (prefab == null)
                return null;
            int index = 0;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                if (module.Rcs)
                {
                    if (prefab.Modules[m] is ModuleRCS rcs && index++ == module.ModuleIndex)
                        return FactsOf(rcs.atmosphereCurve, rcs.thrusterPower, rcs.propellants);
                }
                else if (prefab.Modules[m] is ModuleEngines engine && index++ == module.ModuleIndex)
                {
                    return FactsOf(engine.atmosphereCurve, engine.maxThrust, engine.propellants);
                }
            }
            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static EngineFacts FactsOf(FloatCurve impulse, float thrust, List<Propellant> propellants)
        {
            if (impulse == null || propellants == null)
                return null;
            var facts = new EngineFacts { VacuumIsp = impulse.Evaluate(0f), Thrust = thrust };
            foreach (Propellant p in propellants)
                facts.Propellants.Add(new EnginePropellant { Name = p.name, Ratio = p.ratio, Density = DensityOf(p.name) });
            return facts.VacuumIsp > 0.0 && facts.Propellants.Count > 0 ? facts : null;
        }

        internal static void ResetForTesting()
        {
            EngineForTesting = null;
            DensityForTesting = null;
        }
    }
}
