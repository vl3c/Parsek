using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// Background Resource Processing (BRP) read by type name, so Parsek has no compile-time
    /// reference to it. Shapes read from its source, version 0.3.4
    /// (docs/dev/mod-compatibility-notes.md, "Background Resource Processing").
    ///
    /// <para>BRP keeps the tanks of an unloaded ship in its vessel module
    /// <c>BackgroundResourceProcessor</c>: a rate per tank, the clock <c>lastUpdate</c> the amounts
    /// are true at, and the time of the next change of a rate. The ship's own tank snapshots
    /// (<c>ProtoPartResourceSnapshot.amount</c>) are written only at such a change, so between two
    /// of them they are old. Three rules follow, each a no-op without the mod:
    /// <list type="bullet">
    /// <item>whoever reads or writes the tanks of an unloaded ship settles it first
    /// (<see cref="Settle"/>), and says so after a write (<see cref="NoteTanksChanged"/>), or a
    /// converter that stopped on a full tank never starts again;</item>
    /// <item>a Parsek time jump is not production time (<see cref="SkipJumpedSpan"/>);</item>
    /// <item>a recorded ship's snapshot carries the state of the moment it was taken or none
    /// (<see cref="RecordLoadedState"/>, <see cref="StripStaleState"/>), and the ship put back
    /// from it keeps that state under its new part ids (<see cref="RemapFlightIds"/>,
    /// <see cref="ShiftSpawnState"/>).</item>
    /// </list></para>
    /// </summary>
    internal static class BackgroundResourceBridge
    {
        internal const string Tag = "BackgroundResources";
        internal const string ModName = "Background Resource Processing";
        internal const string AssemblyName = "BackgroundResourceProcessing";
        /// <summary>The vessel module's class name, which is also its node name in a save.</summary>
        internal const string ModuleName = "BackgroundResourceProcessor";
        internal const string ModuleTypeName = "BackgroundResourceProcessing.BackgroundResourceProcessor";
        internal const string ProcessorTypeName = "BackgroundResourceProcessing.Core.ResourceProcessor";

        internal const string ProcessorField = "processor";
        internal const string MarkDirtyMethod = "MarkDirty";
        internal const string DirtyUpdateMethod = "OnDirtyLateUpdate";
        internal const string CompleteWorkMethod = "CompletePendingWork";
        internal const string RecordStateMethod = "DebugRecordVesselState";
        internal const string LastUpdateField = "lastUpdate";
        internal const string NextChangepointField = "nextChangepoint";
        internal const string UpdateStateMethod = "UpdateState";
        internal const string LinkSnapshotsMethod = "RecordProtoInventories";

        private const string ModulesNode = "VESSELMODULES";
        private const string InventoryNode = "INVENTORY";
        private const string ConverterNode = "CONVERTER";
        private const string ShadowNode = "SHADOW_STATE";
        private const string FlightIdKey = "flightId";

        /// <summary>How far the state's clock may stand from the snapshot's and still be its own.</summary>
        internal const double StateClockToleranceSeconds = 0.05;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>The members of the two types, or null for one that is gone.</summary>
        internal sealed class Members
        {
            internal Type ModuleType;
            internal FieldInfo Processor;
            internal MethodInfo MarkDirty;
            internal MethodInfo DirtyUpdate;
            internal MethodInfo CompleteWork;
            internal MethodInfo RecordState;
            internal FieldInfo LastUpdate;
            internal FieldInfo NextChangepoint;
            internal MethodInfo UpdateState;
            internal MethodInfo LinkSnapshots;

            internal bool Complete => ModuleType != null && Processor != null && MarkDirty != null
                && DirtyUpdate != null && CompleteWork != null && RecordState != null
                && LastUpdate != null && NextChangepoint != null && UpdateState != null
                && LinkSnapshots != null;

            internal static Members Read(Type moduleType, Type processorType)
            {
                return new Members
                {
                    ModuleType = moduleType,
                    Processor = AccessTools.DeclaredField(moduleType, ProcessorField),
                    MarkDirty = AccessTools.DeclaredMethod(moduleType, MarkDirtyMethod, Type.EmptyTypes),
                    DirtyUpdate = AccessTools.DeclaredMethod(moduleType, DirtyUpdateMethod, Type.EmptyTypes),
                    CompleteWork = AccessTools.DeclaredMethod(moduleType, CompleteWorkMethod, Type.EmptyTypes),
                    RecordState = AccessTools.DeclaredMethod(moduleType, RecordStateMethod, Type.EmptyTypes),
                    LastUpdate = processorType != null ? AccessTools.DeclaredField(processorType, LastUpdateField) : null,
                    NextChangepoint = processorType != null
                        ? AccessTools.DeclaredField(processorType, NextChangepointField) : null,
                    UpdateState = processorType != null
                        ? AccessTools.DeclaredMethod(processorType, UpdateStateMethod, new[] { typeof(double), typeof(bool) })
                        : null,
                    LinkSnapshots = processorType != null
                        ? AccessTools.DeclaredMethod(processorType, LinkSnapshotsMethod) : null
                };
            }
        }

        private static bool resolved;
        private static Members members;

        /// <summary>Whether the mod is loaded with every member this bridge names.</summary>
        internal static bool Available
        {
            get
            {
                if (!resolved) Resolve();
                return members != null;
            }
        }

        internal static void ResetForTesting(Members fake = null)
        {
            resolved = fake != null;
            members = fake;
        }

        private static void Resolve()
        {
            resolved = true;
            members = null;
            LoadedMod mod = LoadedMods.Find(AssemblyName);
            if (mod?.assembly == null) return;
            Type moduleType = mod.assembly.GetType(ModuleTypeName, false);
            if (moduleType == null)
            {
                ParsekLog.Warn(Tag, LoadedMods.DescribeMissingType(ModName, ModuleTypeName, AssemblyName));
                return;
            }
            Members found = Members.Read(moduleType, mod.assembly.GetType(ProcessorTypeName, false));
            if (!found.Complete)
            {
                ParsekLog.Warn(Tag, ModName + " " + mod.assembly.GetName().Version +
                    " has changed: a member Parsek reads is gone, tanks of unloaded ships are read as saved");
                return;
            }
            members = found;
            ParsekLog.Info(Tag, ModName + " found: version=" + mod.assembly.GetName().Version);
        }

        // ------------------------------------------------------------------ live ships

        private static object FindModule(Vessel vessel)
        {
            if (vessel == null || vessel.vesselModules == null) return null;
            for (int i = 0; i < vessel.vesselModules.Count; i++)
                if (members.ModuleType.IsInstanceOfType(vessel.vesselModules[i]))
                    return vessel.vesselModules[i];
            return null;
        }

        /// <summary>What <see cref="SettleModule"/> did.</summary>
        internal enum SettleOutcome
        {
            Settled,
            /// <summary>The amounts are true now, or the mod has not started on this ship.</summary>
            UpToDate,
            /// <summary>A change of the rates is due and not worked through yet: the old rates do not hold
            /// up to now. The mod does it on its next fixed updates.</summary>
            ChangeDue
        }

        /// <summary>
        /// Writes the amounts an unloaded ship's tanks hold at <paramref name="ut"/> into its tank
        /// snapshots, at the rates that hold now. Never moves a clock back.
        /// </summary>
        internal static SettleOutcome SettleModule(Members m, object module, Vessel vessel, double ut, bool throughDueChange)
        {
            // A solve in flight belongs to a change before now: its rates are the ones to use.
            m.CompleteWork.Invoke(module, null);
            object processor = m.Processor.GetValue(module);
            double last = (double)m.LastUpdate.GetValue(processor);
            if (!(last > 0.0) || !(ut > last))
                return SettleOutcome.UpToDate;
            if (!throughDueChange && (double)m.NextChangepoint.GetValue(processor) <= ut)
                return SettleOutcome.ChangeDue;
            m.LinkSnapshots.Invoke(processor, new object[] { vessel });
            m.UpdateState.Invoke(processor, new object[] { ut, true });
            return SettleOutcome.Settled;
        }

        /// <summary>
        /// Brings the tank snapshots of an unloaded ship up to now, before they are read or
        /// written. A second call at the same UT does nothing.
        /// </summary>
        internal static void Settle(Vessel vessel, string reader)
        {
            if (!Available || vessel == null || vessel.loaded) return;
            try
            {
                object module = FindModule(vessel);
                if (module == null) return;
                SettleOutcome outcome = SettleModule(members, module, vessel, Planetarium.GetUniversalTime(), false);
                if (outcome == SettleOutcome.UpToDate) return;
                ParsekLog.VerboseRateLimited(Tag, "settle-" + vessel.persistentId.ToString(ic) + "-" + outcome,
                    string.Format(ic, "Tanks settled: pid={0} for={1} outcome={2} ut={3:F1}",
                        vessel.persistentId, reader ?? "?", outcome, Planetarium.GetUniversalTime()));
            }
            catch (Exception ex)
            {
                WarnFailed("settle", vessel, ex);
            }
        }

        /// <summary>
        /// Tells the mod that Parsek changed an unloaded ship's tanks, so it works out the rates
        /// again on its next update.
        /// </summary>
        internal static void NoteTanksChanged(Vessel vessel, string writer)
        {
            if (!Available || vessel == null || vessel.loaded) return;
            try
            {
                object module = FindModule(vessel);
                if (module == null) return;
                RequestSolve(members, module);
                ParsekLog.Verbose(Tag, string.Format(ic, "Tanks changed by {0}: pid={1}, rates solved again",
                    writer ?? "?", vessel.persistentId));
            }
            catch (Exception ex)
            {
                WarnFailed("solve request", vessel, ex);
            }
        }

        /// <summary>
        /// Marks the module dirty and queues its solve at once: the mod does the second step in a
        /// LateUpdate that Unity does not call while no ship has a change waiting (its dispatcher
        /// disables itself then, and marking a ship dirty does not wake it).
        /// </summary>
        internal static void RequestSolve(Members m, object module)
        {
            m.MarkDirty.Invoke(module, null);
            m.DirtyUpdate.Invoke(module, null);
        }

        /// <summary>
        /// Takes a jumped span out of one ship's production: settled at the old time, its clock set
        /// to the new one, its rates solved again there. The queued change of the old clock is
        /// dropped with the solve request, so the mod never steps back over the jump.
        /// </summary>
        internal static bool SkipSpan(Members m, object module, Vessel vessel, double preJumpUT, double postJumpUT)
        {
            if (!(postJumpUT > preJumpUT)) return false;
            SettleModule(m, module, vessel, preJumpUT, true);
            object processor = m.Processor.GetValue(module);
            double last = (double)m.LastUpdate.GetValue(processor);
            if (!(last > 0.0) || last >= postJumpUT) return false;
            m.LastUpdate.SetValue(processor, postJumpUT);
            RequestSolve(m, module);
            return true;
        }

        /// <summary>A Parsek time jump is not production time: takes it out of every unloaded ship.</summary>
        internal static void SkipJumpedSpan(IList<Vessel> vessels, Func<uint, bool> isGhost, double preJumpUT,
            double postJumpUT, string jumpKind)
        {
            if (!Available || vessels == null) return;
            int skipped = 0, untouched = 0;
            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null || v.loaded || (isGhost != null && isGhost(v.persistentId))) continue;
                try
                {
                    object module = FindModule(v);
                    if (module != null && SkipSpan(members, module, v, preJumpUT, postJumpUT)) skipped++;
                    else untouched++;
                }
                catch (Exception ex)
                {
                    untouched++;
                    WarnFailed("jump", v, ex);
                }
            }
            ParsekLog.Info(Tag, string.Format(ic,
                "Jump taken out of background production ({0}): pre={1:F1} post={2:F1} ships={3} untouched={4}",
                jumpKind ?? "?", preJumpUT, postJumpUT, skipped, untouched));
        }

        /// <summary>
        /// After a ship is saved into a snapshot: drops a state the save did not refresh
        /// (<see cref="StripStaleState"/>). An unloaded ship's state is kept, its clock is its own.
        /// </summary>
        internal static void StripUnrecordedState(ConfigNode vesselNode, Vessel vessel, bool midUnload)
        {
            if (!Available || vessel == null || (!vessel.loaded && !midUnload)) return;
            if (StripStaleState(vesselNode, Planetarium.GetUniversalTime()))
                ParsekLog.VerboseRateLimited(Tag, "strip-" + vessel.persistentId.ToString(ic), string.Format(ic,
                    "Snapshot saved without background production state: pid={0} midUnload={1}",
                    vessel.persistentId, midUnload));
        }

        /// <summary>
        /// Before a ship is saved into a snapshot: a loaded one gets the state the mod itself makes
        /// before a game save, an unloaded one is settled.
        /// </summary>
        internal static void RecordLoadedState(Vessel vessel)
        {
            if (!Available || vessel == null) return;
            if (!vessel.loaded)
            {
                Settle(vessel, "snapshot");
                return;
            }
            try
            {
                object module = FindModule(vessel);
                if (module != null) members.RecordState.Invoke(module, null);
            }
            catch (Exception ex)
            {
                WarnFailed("record", vessel, ex);
            }
        }

        private static void WarnFailed(string what, Vessel vessel, Exception ex)
        {
            Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            ParsekLog.WarnRateLimited(Tag, "failed-" + what, string.Format(ic, "{0} failed: pid={1} {2}: {3}",
                what, vessel != null ? vessel.persistentId : 0u, inner.GetType().Name, inner.Message), 60.0);
        }

        // ------------------------------------------------------------------ vessel nodes

        private static ConfigNode StateNode(ConfigNode vesselNode)
        {
            return vesselNode?.GetNode(ModulesNode)?.GetNode(ModuleName);
        }

        /// <summary>
        /// Pure: drops the mod's state from a snapshot of a loaded ship taken at
        /// <paramref name="snapshotUT"/> when the state is of another moment, which is that of the
        /// last game save: the ship put back would get the production in between twice. Without a
        /// state the mod starts afresh, and stock catches up at the next visit. True when dropped.
        /// </summary>
        internal static bool StripStaleState(ConfigNode vesselNode, double snapshotUT)
        {
            ConfigNode state = StateNode(vesselNode);
            if (state == null || (!state.HasNode(InventoryNode) && !state.HasNode(ConverterNode)))
                return false;
            if (TryReadTime(state, LastUpdateField, out double last)
                && Math.Abs(last - snapshotUT) <= StateClockToleranceSeconds)
                return false;
            vesselNode.GetNode(ModulesNode).RemoveNode(ModuleName);
            return true;
        }

        /// <summary>
        /// Pure: carries regenerated part flightIDs (<paramref name="uidMap"/>: old -> new) into the
        /// tanks and converters of the mod's state, which names its parts by them. Returns the
        /// values rewritten.
        /// </summary>
        internal static int RemapFlightIds(ConfigNode vesselNode, Dictionary<uint, uint> uidMap)
        {
            ConfigNode state = StateNode(vesselNode);
            if (state == null || uidMap == null || uidMap.Count == 0) return 0;
            return RemapFlightIds(state.GetNodes(InventoryNode), uidMap)
                + RemapFlightIds(state.GetNodes(ConverterNode), uidMap);
        }

        private static int RemapFlightIds(ConfigNode[] nodes, Dictionary<uint, uint> uidMap)
        {
            int count = 0;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (!uint.TryParse(nodes[i].GetValue(FlightIdKey), NumberStyles.Integer, ic, out uint oldUid)
                    || !uidMap.TryGetValue(oldUid, out uint newUid))
                    continue;
                nodes[i].SetValue(FlightIdKey, newUid.ToString(ic));
                count++;
            }
            return count;
        }

        /// <summary>
        /// Pure: moves the clocks of the mod's state in a spawning vessel node over the jumped spans
        /// that lie after it. <paramref name="shift"/> gives the seconds to add to a clock (the rule
        /// of the stock converters' clocks, <c>ConverterJumpPolicy</c>). The stored sunlight is of
        /// the old time and goes; the mod works it out again. Returns the seconds added.
        /// </summary>
        internal static double ShiftSpawnState(ConfigNode vesselNode, Func<double, double> shift)
        {
            ConfigNode state = StateNode(vesselNode);
            if (state == null || shift == null || !TryReadTime(state, LastUpdateField, out double last) || !(last > 0.0))
                return 0.0;
            double removed = shift(last);
            if (!(removed > 0.0)) return 0.0;
            AddTime(state, LastUpdateField, removed);
            AddTime(state, NextChangepointField, removed);
            foreach (ConfigNode converter in state.GetNodes(ConverterNode))
                AddTime(converter, NextChangepointField, removed);
            state.RemoveNodes(ShadowNode);
            return removed;
        }

        private static void AddTime(ConfigNode node, string key, double seconds)
        {
            // "Infinity" (no change to come) stays.
            if (TryReadTime(node, key, out double time))
                node.SetValue(key, (time + seconds).ToString("R", ic));
        }

        private static bool TryReadTime(ConfigNode node, string key, out double time)
        {
            return double.TryParse(node.GetValue(key), NumberStyles.Float, ic, out time)
                && !double.IsNaN(time) && !double.IsInfinity(time);
        }
    }
}
