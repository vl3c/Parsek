using System;
using System.Collections;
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
    /// of them they are old. Four rules follow, each a no-op without the mod:
    /// <list type="bullet">
    /// <item>whoever reads or writes the tanks of an unloaded ship settles it first
    /// (<see cref="Settle"/>), and says so after a write (<see cref="NoteTanksChanged"/>), or a
    /// converter that stopped on a full tank never starts again;</item>
    /// <item>the mod must hold the snapshots a ship has after it unloads (<see cref="NoteUnloaded"/>):
    /// stock makes a new <c>ProtoVessel</c> once the mod has looked at it;</item>
    /// <item>a Parsek time jump is working time (<see cref="ConverterJumpPolicy"/>). It leaves changes
    /// of the rates overdue, more than the mod works off in one fixed update, and its own next step
    /// from any other cause (a solve asked for, a load, a change of sphere) would run the old rates
    /// over the whole jump. So a settle first runs them one by one (<see cref="WorkOffDueChanges"/>);</item>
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

        internal const string InventoryTypeName = "BackgroundResourceProcessing.Core.ResourceInventory";
        internal const string DispatcherTypeName = "BackgroundResourceProcessing.Addons.EventDispatcher";

        internal const string ProcessorField = "processor";
        internal const string MarkDirtyMethod = "MarkDirty";
        internal const string DirtyUpdateMethod = "OnDirtyLateUpdate";
        internal const string CompleteWorkMethod = "CompletePendingWork";
        internal const string ChangepointMethod = "OnChangepoint";
        internal const string UnregisterMethod = "UnregisterChangepointCallbacks";
        internal const string RecordStateMethod = "DebugRecordVesselState";
        internal const string LastUpdateField = "lastUpdate";
        internal const string NextChangepointField = "nextChangepoint";
        internal const string UpdateStateMethod = "UpdateState";
        internal const string LinkSnapshotsMethod = "RecordProtoInventories";
        internal const string InventoriesField = "inventories";
        internal const string LinkNeededField = "snapshotsDirty";
        internal const string FlightIdField = "FlightId";
        internal const string ModuleIdField = "ModuleId";
        internal const string ResourceNameProperty = "ResourceName";
        internal const string AmountField = "Amount";
        internal const string OriginalAmountField = "OriginalAmount";
        internal const string SnapshotProperty = "Snapshot";

        private const string ModulesNode = "VESSELMODULES";
        private const string InventoryNode = "INVENTORY";
        private const string ConverterNode = "CONVERTER";
        private const string ShadowNode = "SHADOW_STATE";
        private const string FlightIdKey = "flightId";

        /// <summary>How far the state's clock may stand from the snapshot's and still be its own.</summary>
        internal const double StateClockToleranceSeconds = 0.05;

        /// <summary>A clock further ahead than this is that of a ship copied back from a later time.</summary>
        internal const double ClockAheadSeconds = 1.0;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>The members of the three types, or null for one that is gone.</summary>
        internal sealed class Members
        {
            internal Type ModuleType;
            internal FieldInfo Processor;
            internal MethodInfo MarkDirty;
            internal MethodInfo DirtyUpdate;
            internal MethodInfo CompleteWork;
            internal MethodInfo RecordState;
            internal MethodInfo Changepoint;
            internal MethodInfo Unregister;
            internal FieldInfo LastUpdate;
            internal FieldInfo NextChangepoint;
            internal MethodInfo UpdateState;
            internal MethodInfo LinkSnapshots;
            internal FieldInfo Inventories;
            internal FieldInfo LinkNeeded;
            internal FieldInfo FlightId;
            internal FieldInfo ModuleId;
            internal PropertyInfo ResourceName;
            internal FieldInfo Amount;
            internal FieldInfo OriginalAmount;
            internal PropertyInfo Snapshot;

            internal bool Complete => ModuleType != null && Processor != null && MarkDirty != null
                && DirtyUpdate != null && CompleteWork != null && RecordState != null
                && Changepoint != null && Unregister != null
                && LastUpdate != null && NextChangepoint != null && UpdateState != null
                && LinkSnapshots != null && Inventories != null && LinkNeeded != null
                && FlightId != null && ModuleId != null && ResourceName != null
                && Amount != null && OriginalAmount != null && Snapshot != null;

            internal static Members Read(Type moduleType, Type processorType, Type inventoryType,
                Type dispatcherType)
            {
                return new Members
                {
                    ModuleType = moduleType,
                    Processor = AccessTools.DeclaredField(moduleType, ProcessorField),
                    MarkDirty = AccessTools.DeclaredMethod(moduleType, MarkDirtyMethod, Type.EmptyTypes),
                    DirtyUpdate = AccessTools.DeclaredMethod(moduleType, DirtyUpdateMethod, Type.EmptyTypes),
                    CompleteWork = AccessTools.DeclaredMethod(moduleType, CompleteWorkMethod, Type.EmptyTypes),
                    RecordState = AccessTools.DeclaredMethod(moduleType, RecordStateMethod, Type.EmptyTypes),
                    Changepoint = AccessTools.DeclaredMethod(moduleType, ChangepointMethod, new[] { typeof(double) }),
                    Unregister = dispatcherType != null
                        ? AccessTools.DeclaredMethod(dispatcherType, UnregisterMethod, new[] { moduleType }) : null,
                    LastUpdate = Field(processorType, LastUpdateField),
                    NextChangepoint = Field(processorType, NextChangepointField),
                    UpdateState = processorType != null
                        ? AccessTools.DeclaredMethod(processorType, UpdateStateMethod, new[] { typeof(double), typeof(bool) })
                        : null,
                    LinkSnapshots = processorType != null
                        ? AccessTools.DeclaredMethod(processorType, LinkSnapshotsMethod) : null,
                    Inventories = Field(processorType, InventoriesField),
                    LinkNeeded = Field(processorType, LinkNeededField),
                    FlightId = Field(inventoryType, FlightIdField),
                    ModuleId = Field(inventoryType, ModuleIdField),
                    ResourceName = Property(inventoryType, ResourceNameProperty),
                    Amount = Field(inventoryType, AmountField),
                    OriginalAmount = Field(inventoryType, OriginalAmountField),
                    Snapshot = Property(inventoryType, SnapshotProperty)
                };
            }

            private static FieldInfo Field(Type type, string name)
                => type != null ? AccessTools.DeclaredField(type, name) : null;

            private static PropertyInfo Property(Type type, string name)
                => type != null ? AccessTools.DeclaredProperty(type, name) : null;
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
            Members found = Members.Read(moduleType, mod.assembly.GetType(ProcessorTypeName, false),
                mod.assembly.GetType(InventoryTypeName, false), mod.assembly.GetType(DispatcherTypeName, false));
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
            /// <summary>More changes of the rates are due than one settle works off: the amounts are those
            /// of an earlier moment. The mod does the rest on its next fixed updates.</summary>
            ChangeDue,
            /// <summary>The ship was copied back from a later time: its production starts now.</summary>
            ClockWasAhead
        }

        /// <summary>The most changes of rates one settle works off. The mod itself does 4 a fixed update.</summary>
        internal const int MaxDueChanges = 200;

        /// <summary>
        /// Runs the changes of the rates that are due by <paramref name="ut"/>, each at its own time, the
        /// way the mod's dispatcher does, but at once. The dispatcher's entry goes first: left there, it
        /// would run the first change again after the later ones. Stops when a change stays due twice
        /// running (the mod's step failed; once is its own way to ask for a second look). Returns how
        /// many ran.
        /// </summary>
        internal static int WorkOffDueChanges(Members m, object module, double ut)
        {
            object processor = m.Processor.GetValue(module);
            int changes = 0;
            for (int stuck = 0; changes < MaxDueChanges && stuck < 2; changes++)
            {
                double next = (double)m.NextChangepoint.GetValue(processor);
                if (!(next <= ut)) break;
                m.Unregister.Invoke(null, new[] { module });
                m.Changepoint.Invoke(module, new object[] { next });
                m.CompleteWork.Invoke(module, null);
                stuck = (double)m.NextChangepoint.GetValue(processor) > next ? 0 : stuck + 1;
            }
            return changes;
        }

        /// <summary>
        /// Writes the amounts an unloaded ship's tanks hold at <paramref name="ut"/> into its tank
        /// snapshots, at the rates that hold now. The amounts are never stepped back.
        /// </summary>
        internal static SettleOutcome SettleModule(Members m, object module, Vessel vessel, double ut)
        {
            // A solve in flight belongs to a change before now: its rates are the ones to use.
            m.CompleteWork.Invoke(module, null);
            object processor = m.Processor.GetValue(module);
            double last = (double)m.LastUpdate.GetValue(processor);
            if (last > ut + ClockAheadSeconds)
            {
                m.LastUpdate.SetValue(processor, ut);
                RequestSolve(m, module);
                return SettleOutcome.ClockWasAhead;
            }
            if (!(last > 0.0) || !(ut > last))
                return SettleOutcome.UpToDate;
            int changes = WorkOffDueChanges(m, module, ut);
            if (changes > 0)
            {
                uint pid = vessel != null ? vessel.persistentId : 0u;
                ParsekLog.VerboseRateLimited(Tag, "due-" + pid.ToString(ic), string.Format(ic,
                    "Due changes of rates worked off: pid={0} changes={1} from={2:F1} to={3:F1}", pid, changes, last, ut));
            }
            if ((double)m.NextChangepoint.GetValue(processor) <= ut)
                return SettleOutcome.ChangeDue;
            // The last change was due right now.
            if (!(ut > (double)m.LastUpdate.GetValue(processor)))
                return SettleOutcome.Settled;
            m.LinkSnapshots.Invoke(processor, new object[] { vessel });
            // True: a tank became full or empty in this step. The mod only compares the tanks before
            // and after a step of its own, so it would miss this change and keep the old rates.
            if ((bool)m.UpdateState.Invoke(processor, new object[] { ut, true }))
                RequestSolve(m, module);
            return SettleOutcome.Settled;
        }

        /// <summary>
        /// Points the mod at the snapshots a ship has after an unload. The mod looks for them once
        /// per scene, and on an unload it looks before stock makes the new <c>ProtoVessel</c>, so it
        /// holds none or old ones. Only right at the unload are its amounts and the snapshots the
        /// same; linked later, what it made in between would be overwritten, in the tanks and in
        /// the modules it counts as tanks (a lab's data and science).
        /// </summary>
        internal static void NoteUnloaded(Vessel vessel)
        {
            if (vessel == null || !Available || vessel.protoVessel == null) return;
            try
            {
                object module = FindModule(vessel);
                if (module == null) return;
                LinkAfterUnload(members, module, vessel);
                ParsekLog.Verbose(Tag, string.Format(ic, "Tanks linked after the unload: pid={0}",
                    vessel.persistentId));
            }
            catch (Exception ex)
            {
                WarnFailed("link", vessel, ex);
            }
        }

        internal static void LinkAfterUnload(Members m, object module, Vessel vessel)
        {
            object processor = m.Processor.GetValue(module);
            m.LinkNeeded.SetValue(processor, true);
            m.LinkSnapshots.Invoke(processor, new object[] { vessel });
        }

        /// <summary>The mod's tanks that are a resource of a part, each with the ship's own snapshot of it.</summary>
        private static List<KeyValuePair<object, ProtoPartResourceSnapshot>> Tanks(
            Members m, object processor, List<ProtoPartSnapshot> parts)
        {
            var tanks = new List<KeyValuePair<object, ProtoPartResourceSnapshot>>();
            if (parts == null) return tanks;
            var byId = new Dictionary<uint, ProtoPartSnapshot>();
            for (int i = 0; i < parts.Count; i++)
                if (parts[i] != null) byId[parts[i].flightID] = parts[i];
            foreach (object inventory in (IEnumerable)m.Inventories.GetValue(processor))
            {
                if (inventory == null || m.ModuleId.GetValue(inventory) != null
                    || !byId.TryGetValue((uint)m.FlightId.GetValue(inventory), out ProtoPartSnapshot part)
                    || part.resources == null)
                    continue;
                var name = (string)m.ResourceName.GetValue(inventory, null);
                for (int i = 0; i < part.resources.Count; i++)
                    if (part.resources[i] != null && part.resources[i].resourceName == name)
                    {
                        tanks.Add(new KeyValuePair<object, ProtoPartResourceSnapshot>(inventory, part.resources[i]));
                        break;
                    }
            }
            return tanks;
        }

        /// <summary>
        /// Brings the tank snapshots of an unloaded ship up to now, before they are read or
        /// written. A second call at the same UT does nothing. True when there was something to do.
        /// </summary>
        internal static bool Settle(Vessel vessel, string reader)
        {
            if (!Available || vessel == null || vessel.loaded) return false;
            try
            {
                object module = FindModule(vessel);
                if (module == null) return false;
                SettleOutcome outcome = SettleModule(members, module, vessel,
                    Planetarium.GetUniversalTime());
                if (outcome == SettleOutcome.UpToDate) return false;
                ParsekLog.VerboseRateLimited(Tag, "settle-" + vessel.persistentId.ToString(ic) + "-" + outcome,
                    string.Format(ic, "Tanks settled: pid={0} for={1} outcome={2} ut={3:F1}",
                        vessel.persistentId, reader ?? "?", outcome, Planetarium.GetUniversalTime()));
                return true;
            }
            catch (Exception ex)
            {
                WarnFailed("settle", vessel, ex);
                return false;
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
                bool solved = TakeOverAmounts(members, module, vessel, vessel.protoVessel?.protoPartSnapshots,
                    Planetarium.GetUniversalTime());
                ParsekLog.Verbose(Tag, string.Format(ic, "Tanks changed by {0}: pid={1}, {2}",
                    writer ?? "?", vessel.persistentId,
                    solved ? "rates solved again" : "left to the change of rates that is due"));
            }
            catch (Exception ex)
            {
                WarnFailed("solve request", vessel, ex);
            }
        }

        /// <summary>
        /// Gives the mod the amounts the ship's tank snapshots hold after a write, as its own
        /// <c>AddResource</c> does, and has the rates solved again. The solve reads the mod's own
        /// amounts, and no time passes before it, so without this it would still see the full or
        /// empty tank from before the write.
        /// <para>False, and nothing done, while a change of the rates from before
        /// <paramref name="ut"/> is still due (<see cref="SettleOutcome.ChangeDue"/>): a solve asked for
        /// now would drop it and run the old rates up to now. The mod's step for that change starts from
        /// the tank snapshots, so it sees the write by itself.</para>
        /// </summary>
        internal static bool TakeOverAmounts(Members m, object module, Vessel vessel,
            List<ProtoPartSnapshot> parts, double ut)
        {
            m.CompleteWork.Invoke(module, null);
            object processor = m.Processor.GetValue(module);
            if ((double)m.NextChangepoint.GetValue(processor) <= ut && (double)m.LastUpdate.GetValue(processor) < ut)
                return false;
            m.LinkSnapshots.Invoke(processor, new object[] { vessel });
            foreach (KeyValuePair<object, ProtoPartResourceSnapshot> tank in Tanks(m, processor, parts))
            {
                m.Amount.SetValue(tank.Key, tank.Value.amount);
                m.OriginalAmount.SetValue(tank.Key, tank.Value.amount);
            }
            RequestSolve(m, module);
            return true;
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
