using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Production apply-writer bundle used by <see cref="RouteOrchestrator.ApplyDelivery"/>.
    /// Owns the per-resource actual-transferred totals and the inventory
    /// success counter so the <see cref="ApplyDeliveryContext"/> delegates
    /// stay zero-allocation closures around this single object. Created fresh
    /// per delivery.
    /// </summary>
    /// <remarks>
    /// Extracted from <see cref="RouteOrchestrator"/> as a file-scope class so
    /// the 1500+ LOC orchestrator file can be split along its three natural
    /// seams (env, capacity probe, writers). All KSP-state mutation funnels
    /// through this class; the policy gates (<see cref="RouteOrchestrator.ShouldDeliverToResource"/>,
    /// <see cref="RouteOrchestrator.StockMovesResource(string)"/>) are reused
    /// across-file via internal static surface.
    /// </remarks>
    internal sealed class LiveDeliveryWriters
    {
        private const string Tag = RouteOrchestrator.Tag;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly Route route;
        private readonly Vessel vessel;
        private readonly DeliveryPlan plan;
        // Injected by the orchestrator (ApplyDelivery) — captured once per
        // delivery and shared with <see cref="LiveDeliveryCapacityProbe"/> so
        // the writer mutates the SAME branch (loaded vs unloaded) that the
        // probe reported free capacity against. Re-evaluating
        // <see cref="RouteOrchestrator.EndpointStoreIsLiveParts(Vessel)"/>
        // per call would diverge if the destination loads or unloads mid-tick.
        internal readonly bool isLoaded;
        // The destination's own parts on the captured branch (null = every part). The SAME
        // scope instance the orchestrator handed the capacity probe, so the writer fills only
        // the tanks and slots the probe counted - never a craft docked to the destination
        // (ROUTE-DELIVERY-INTO-DOCKED-VISITOR).
        private readonly EndpointPartScope partScope;
        private readonly Dictionary<string, double> actualPerResource;
        private readonly Dictionary<string, int> actualUnitsPerPart =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private int inventoryUnitsStored;

        internal LiveDeliveryWriters(Route route, Vessel vessel, DeliveryPlan plan, bool isLoaded,
            EndpointPartScope partScope = null)
        {
            this.route = route;
            this.vessel = vessel;
            this.plan = plan;
            this.isLoaded = isLoaded;
            this.partScope = EndpointPartScope.ForBranch(partScope, isLoaded, nameof(LiveDeliveryWriters));
            // A mod may keep an unloaded ship's tanks to itself between two changes.
            if (!isLoaded) BackgroundResourceBridge.Settle(this.vessel, nameof(LiveDeliveryWriters));
            this.actualPerResource = new Dictionary<string, double>(
                plan.Resources?.Count ?? 0, StringComparer.Ordinal);
            this.inventoryUnitsStored = 0;
        }

        internal void WriteResource(string resourceName, double amount)
        {
            if (string.IsNullOrEmpty(resourceName) || amount <= 0.0)
                return;

            // Snapshot the destination tank pool BEFORE the write so the delivery
            // log can show what the tanks held before vs after, plus capacity.
            // Read over the SAME deliverable-tank set the writer mutates (same
            // loaded/unloaded branch + flow-state / unmovable-resource gate), so tankAfter -
            // tankBefore equals the written amount and the numbers are coherent.
            double tankBefore, capacity;
            ReadResourceTotals(resourceName, out tankBefore, out capacity);

            double actual = 0.0;
            try
            {
                // Use the orchestrator-captured isLoaded so probe/writer agree
                // on which branch (loaded vs unloaded) to mutate. See class
                // doc on <see cref="isLoaded"/> for why a per-call evaluation
                // here would race the probe's snapshot.
                if (isLoaded)
                {
                    actual = WriteResourceLoaded(resourceName, amount);
                }
                else
                {
                    actual = WriteResourceUnloaded(resourceName, amount);
                    if (actual > 0.0) BackgroundResourceBridge.NoteTanksChanged(vessel, nameof(LiveDeliveryWriters));
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"WriteResource({resourceName}, {amount.ToString("R", IC)}) threw {ex.GetType().Name}: {ex.Message}");
                actual = 0.0;
            }

            if (actual > 0.0)
            {
                if (actualPerResource.TryGetValue(resourceName, out double existing))
                    actualPerResource[resourceName] = existing + actual;
                else
                    actualPerResource[resourceName] = actual;
                RouteCargoMoves.NoteResource(vessel, resourceName, actual);
            }

            // Re-read the same deliverable-tank pool AFTER the write so the log
            // reports an independently-measured after-state (rather than just
            // before+written), which also surfaces any divergence. Capacity does
            // not change across a write, so reuse the before-read's value.
            double tankAfter;
            ReadResourceTotals(resourceName, out tankAfter, out _);

            // Delivery verification (playtest follow-up): the actual resource write
            // into the destination tank was previously silent (only exceptions
            // logged), so a delivery cycle could not be confirmed to have moved fuel.
            // Log requested-vs-written plus the tank pool before/after and its
            // capacity. Bounded (one resource per route per cycle), so Info is
            // appropriate. written==0 means the tank was full (tankBefore==capacity),
            // unmovable, or the resource is absent on the destination (capacity==0).
            ParsekLog.Info(Tag,
                $"Delivery write: route={route?.Id ?? "<none>"} dest={vessel?.vesselName ?? "<none>"} " +
                $"pid={(vessel != null ? vessel.persistentId : 0u).ToString(IC)} " +
                $"resource={resourceName} requested={amount.ToString("R", IC)} " +
                $"written={actual.ToString("R", IC)} " +
                $"tankBefore={tankBefore.ToString("R", IC)} tankAfter={tankAfter.ToString("R", IC)} " +
                $"capacity={capacity.ToString("R", IC)} path={(isLoaded ? "loaded" : "unloaded")} " +
                $"parts={EndpointPartScope.Describe(partScope)}");
        }

        /// <summary>
        /// Sums the currently-stored amount and total capacity of
        /// <paramref name="resourceName"/> across the destination tanks the
        /// writer would deliver into: the same loaded/unloaded branch and the
        /// same flow-state / unmovable-resource gate as <see cref="WriteResourceLoaded"/> /
        /// <see cref="WriteResourceUnloaded"/>. Reading over exactly the
        /// deliverable pool keeps the "tank before / after" delivery log coherent
        /// (after - before equals the written amount) and read-only.
        /// </summary>
        private void ReadResourceTotals(string resourceName, out double stored, out double capacity)
        {
            stored = 0.0;
            capacity = 0.0;
            if (string.IsNullOrEmpty(resourceName)) return;
            try
            {
                if (isLoaded)
                    ReadResourceTotalsLoaded(resourceName, ref stored, ref capacity);
                else
                    ReadResourceTotalsUnloaded(resourceName, ref stored, ref capacity);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"ReadResourceTotals({resourceName}) threw {ex.GetType().Name}: {ex.Message}");
                stored = 0.0;
                capacity = 0.0;
            }
        }

        private void ReadResourceTotalsLoaded(string resourceName, ref double stored, ref double capacity)
        {
            if (vessel.parts == null) return;
            for (int i = 0; i < vessel.parts.Count; i++)
            {
                if (!EndpointPartScope.Includes(partScope, i)) continue;
                Part p = vessel.parts[i];
                if (p == null || p.Resources == null) continue;
                PartResource pr = p.Resources.Get(resourceName);
                if (pr == null) continue;
                bool moves = RouteOrchestrator.StockMovesResource(pr.info);
                if (!RouteOrchestrator.ShouldDeliverToResource(pr.flowState, moves)) continue;
                stored += pr.amount;
                capacity += pr.maxAmount;
            }
        }

        private void ReadResourceTotalsUnloaded(string resourceName, ref double stored, ref double capacity)
        {
            ProtoVessel pv = vessel.protoVessel;
            if (pv == null || pv.protoPartSnapshots == null) return;
            bool moves = RouteOrchestrator.StockMovesResource(resourceName);
            for (int i = 0; i < pv.protoPartSnapshots.Count; i++)
            {
                if (!EndpointPartScope.Includes(partScope, i)) continue;
                ProtoPartSnapshot pps = pv.protoPartSnapshots[i];
                if (pps == null || pps.resources == null) continue;
                for (int j = 0; j < pps.resources.Count; j++)
                {
                    ProtoPartResourceSnapshot prs = pps.resources[j];
                    if (prs == null) continue;
                    if (!string.Equals(prs.resourceName, resourceName, StringComparison.Ordinal)) continue;
                    if (!RouteOrchestrator.ShouldDeliverToResource(prs.flowState, moves)) continue;
                    stored += prs.amount;
                    capacity += prs.maxAmount;
                }
            }
        }

        internal double ReadActualResource(string resourceName)
        {
            if (string.IsNullOrEmpty(resourceName)) return 0.0;
            return actualPerResource.TryGetValue(resourceName, out double v) ? v : 0.0;
        }

        internal void WriteInventory(InventoryPayloadItem item, InventorySlotAddress slot, int units)
        {
            if (item == null || !slot.IsValid || units <= 0) return;

            int storedUnits = 0;
            bool topUp = false;
            try
            {
                // Use the orchestrator-captured isLoaded so probe/writer agree
                // on which branch (loaded vs unloaded) to mutate. See class
                // doc on <see cref="isLoaded"/> for why a per-call evaluation
                // here would race the probe's snapshot.
                if (isLoaded)
                {
                    storedUnits = WriteInventoryLoaded(item, slot, units, out topUp);
                }
                else
                {
                    storedUnits = WriteInventoryUnloaded(item, slot, units, out topUp);
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"WriteInventory(part={item.PartName}, slot={slot}, units={units.ToString(IC)}) " +
                    $"threw {ex.GetType().Name}: {ex.Message}");
                storedUnits = 0;
            }

            if (storedUnits > 0)
                RouteCargoMoves.NoteStoredParts(vessel, item.PartName, storedUnits, topUp ? 0 : 1);

            inventoryUnitsStored += storedUnits;
            string hash = item.IdentityHash ?? string.Empty;
            actualUnitsPerPart.TryGetValue(hash, out int storedBefore);
            actualUnitsPerPart[hash] = storedBefore + storedUnits;

            // Bounded (a manifest holds a handful of lines per delivery),
            // mirrors the pickup side's "Inventory remove" Info line so a cargo
            // item's pickup and delivery are both traceable in the log; carries
            // the module-qualified slot address and the units stored/planned.
            ParsekLog.Info(Tag,
                $"Inventory store: route={route?.Id ?? "<none>"} dest={vessel?.vesselName ?? "<none>"} " +
                $"pid={(vessel != null ? vessel.persistentId : 0u).ToString(IC)} " +
                $"part={item.PartName ?? "<none>"} slot={slot} " +
                $"units={storedUnits.ToString(IC)}/{units.ToString(IC)} path={(isLoaded ? "loaded" : "unloaded")} " +
                $"topUp={(topUp ? "1" : "0")}");
            if (storedUnits < units)
            {
                ParsekLog.Warn(Tag,
                    $"Inventory store: fewer units than planned part={item.PartName ?? "<none>"} " +
                    $"slot={slot} planned={units.ToString(IC)} stored={storedUnits.ToString(IC)} " +
                    $"path={(isLoaded ? "loaded" : "unloaded")}");
            }
        }

        /// <summary>
        /// Total UNITS actually stored across every inventory write of this
        /// delivery (a planned line stores up to its stack size in one slot),
        /// so the actual is unit-accurate, not a line count.
        /// </summary>
        internal int ReadInventoryActualCount() => inventoryUnitsStored;

        /// <summary>The units of <see cref="ReadInventoryActualCount"/> with one identity hash.</summary>
        internal int ReadActualInventory(string identityHash)
        {
            return actualUnitsPerPart.TryGetValue(identityHash ?? string.Empty, out int units) ? units : 0;
        }

        /// <summary>
        /// Distributes <paramref name="amount"/> across the destination
        /// vessel's parts that hold the named resource. Walks parts in
        /// vessel order and fills each up to its <c>maxAmount</c> until the
        /// requested amount is satisfied or capacity runs out.
        /// </summary>
        private double WriteResourceLoaded(string resourceName, double amount)
        {
            double remaining = amount;
            double total = 0.0;
            if (vessel.parts == null) return 0.0;

            for (int i = 0; i < vessel.parts.Count && remaining > 0.0; i++)
            {
                if (!EndpointPartScope.Includes(partScope, i)) continue;
                Part p = vessel.parts[i];
                if (p == null || p.Resources == null) continue;
                PartResource pr = p.Resources.Get(resourceName);
                if (pr == null) continue;
                // Mirror the probe's flowState gate AND suppress unmovable
                // resources at the seam. ShouldDeliverToResource is the
                // single policy point shared with the unloaded writer and
                // both probe paths so capacity/actual stay symmetric.
                bool moves = RouteOrchestrator.StockMovesResource(pr.info);
                if (!RouteOrchestrator.ShouldDeliverToResource(pr.flowState, moves)) continue;
                double free = pr.maxAmount - pr.amount;
                if (free <= 0.0) continue;
                double delta = free < remaining ? free : remaining;
                pr.amount += delta;
                remaining -= delta;
                total += delta;
            }
            return total;
        }

        /// <summary>
        /// Unloaded-vessel resource fill. Same distribution as the loaded
        /// path but writes <c>ProtoPartResourceSnapshot.amount</c>; the
        /// next time the vessel loads, the live <c>PartResource</c> values
        /// initialize from the proto snapshots so the delivered amounts
        /// become visible.
        /// </summary>
        private double WriteResourceUnloaded(string resourceName, double amount)
        {
            double remaining = amount;
            double total = 0.0;
            ProtoVessel pv = vessel.protoVessel;
            if (pv == null || pv.protoPartSnapshots == null) return 0.0;

            // unmovable-resource gate is per-resource definition, not per-tank — look
            // it up once outside the part loop so we don't hammer the
            // library for every proto-part. flowState stays per-snapshot.
            bool moves = RouteOrchestrator.StockMovesResource(resourceName);

            for (int i = 0; i < pv.protoPartSnapshots.Count && remaining > 0.0; i++)
            {
                if (!EndpointPartScope.Includes(partScope, i)) continue;
                ProtoPartSnapshot pps = pv.protoPartSnapshots[i];
                if (pps == null || pps.resources == null) continue;
                for (int j = 0; j < pps.resources.Count && remaining > 0.0; j++)
                {
                    ProtoPartResourceSnapshot prs = pps.resources[j];
                    if (prs == null) continue;
                    if (!string.Equals(prs.resourceName, resourceName, StringComparison.Ordinal)) continue;
                    // Mirror the probe + loaded-writer gate. Closed proto
                    // tanks and unmovable resources never receive a write.
                    if (!RouteOrchestrator.ShouldDeliverToResource(prs.flowState, moves)) continue;
                    double free = prs.maxAmount - prs.amount;
                    if (free <= 0.0) continue;
                    double delta = free < remaining ? free : remaining;
                    prs.amount += delta;
                    remaining -= delta;
                    total += delta;
                }
            }
            return total;
        }

        /// <summary>
        /// Loaded-path inventory store. Resolves the exact
        /// <see cref="ModuleInventoryPart"/> the probe assigned (vessel part
        /// index + module index, same loaded branch), converts the
        /// STOREDPART ConfigNode payload to a <see cref="ProtoPartSnapshot"/>
        /// via the canonical KSP <c>(ConfigNode, ProtoVessel, Game)</c>
        /// constructor (see B0 finding below), and delegates to stock
        /// <c>StoreCargoPartAtSlot</c>.
        ///
        /// B0 finding: <see cref="ProtoPartSnapshot(ConfigNode, ProtoVessel, Game)"/>
        /// is the canonical stock constructor — verified against decompiled
        /// <c>Assembly-CSharp.dll</c> (StoredPart.Load line 103,
        /// ModuleInventoryPart.OnLoad line 3073). The constructor expects a
        /// PART-shaped node (i.e. the inner PART subnode of a STOREDPART),
        /// not the STOREDPART wrapper itself. Our payload is a STOREDPART
        /// ConfigNode (see <see cref="VesselSnapshotOps.BuildInventoryPayloadItem"/>),
        /// so we extract the inner PART node before constructing.
        /// </summary>
        private int WriteInventoryLoaded(
            InventoryPayloadItem item, InventorySlotAddress slot, int units, out bool topUp)
        {
            topUp = false;
            if (item.StoredPartSnapshot == null) return 0;
            ModuleInventoryPart module = ResolveLoadedInventoryModule(slot);
            if (module == null) return 0;

            // An occupied slot: the planner put these units on the stack there. Stock's
            // StoreCargoPartAtSlot would throw the stack away and store one unit instead, so the
            // stack is raised the way stock raises it (StoreCargoPartAtSlot's caller in
            // ModuleInventoryPart): UpdateStackAmountAtSlot, which clamps to the stack capacity.
            if (module.storedParts != null
                && module.storedParts.TryGetValue(slot.SlotIndex, out StoredPart stack) && stack != null)
            {
                topUp = true;
                if (!IsSameKind(item, LiveInventoryPickupWriter.ComputeLoadedStoredPartHash(stack), slot))
                    return 0;
                int before = stack.quantity;
                using (ParsekInventoryWrites.Begin())
                    module.UpdateStackAmountAtSlot(slot.SlotIndex, before + units);
                return Math.Max(0, stack.quantity - before);
            }

            ProtoPartSnapshot pps = BuildProtoPartSnapshotForDelivery(
                item.StoredPartSnapshot, vessel.protoVessel);
            if (pps == null) return 0;

            // Parsek's own write: the foreign-transfer recorder must not read the slot
            // events it fires as a kerbal's transfer.
            using (ParsekInventoryWrites.Begin())
            {
                if (!module.StoreCargoPartAtSlot(pps, slot.SlotIndex)) return 0;
            }

            // Stock returns true even when nothing was stored (a null
            // partInfo silently no-ops), so read the slot back for the real
            // success signal instead of trusting the return value.
            if (module.storedParts == null
                || !module.storedParts.TryGetValue(slot.SlotIndex, out StoredPart storedPart)
                || storedPart == null)
            {
                return 0;
            }

            // StoreCargoPartAtSlot always stores quantity 1; raise the stack
            // to the planned unit count via the stock stack mutator, which
            // clamps to the StoredPart's stackCapacity (taken from the
            // snapshot's moduleCargoStackableQuantity) and fires the stock
            // inventory-changed events. Read the resulting quantity back so
            // the reported actual is what the slot really holds.
            if (units > 1)
            {
                using (ParsekInventoryWrites.Begin())
                    module.UpdateStackAmountAtSlot(slot.SlotIndex, units);
            }
            return storedPart.quantity > 0 ? storedPart.quantity : 0;
        }

        /// <summary>
        /// Resolves the probe-assigned (part index, module index) back to the
        /// live <see cref="ModuleInventoryPart"/> instance, on the SAME loaded
        /// branch and collections the probe walked. Returns null (with a Warn,
        /// the delivery is then reported as a failed store) when the address
        /// no longer resolves — a mid-tick part loss or module change between
        /// probe and write.
        /// </summary>
        private ModuleInventoryPart ResolveLoadedInventoryModule(InventorySlotAddress slot)
        {
            if (vessel == null || vessel.parts == null
                || slot.PartIndex >= vessel.parts.Count)
            {
                ParsekLog.Warn(Tag,
                    $"ResolveLoadedInventoryModule: part index out of range for slot={slot} " +
                    $"partCount={(vessel?.parts != null ? vessel.parts.Count : 0).ToString(IC)}");
                return null;
            }
            if (!EndpointPartScope.Includes(partScope, slot.PartIndex))
            {
                ParsekLog.Warn(Tag,
                    $"ResolveLoadedInventoryModule: slot={slot} is on a part outside the destination's " +
                    $"own parts (scope={EndpointPartScope.Describe(partScope)}); refusing the store");
                return null;
            }
            Part p = vessel.parts[slot.PartIndex];
            if (p == null || p.Modules == null || slot.ModuleIndex >= p.Modules.Count
                || !(p.Modules[slot.ModuleIndex] is ModuleInventoryPart module))
            {
                ParsekLog.Warn(Tag,
                    $"ResolveLoadedInventoryModule: module at slot={slot} is missing or not a " +
                    $"ModuleInventoryPart on part={p?.partInfo?.name ?? "<none>"}");
                return null;
            }
            return module;
        }

        /// <summary>
        /// Unloaded-path inventory store. Appends a deep-cloned STOREDPART
        /// ConfigNode under the probe-assigned proto
        /// <see cref="ModuleInventoryPart"/> module's persistent
        /// <c>STOREDPARTS</c> child (proto part index + module index, same
        /// unloaded branch the probe walked), matching the on-disk shape stock
        /// writes via <c>StoredPart.Save</c>. The slot index is persisted as
        /// the <c>slotIndex</c> value so stock's <c>OnLoad</c> (legacy and
        /// modern paths) restores the slot position when the vessel next loads.
        /// </summary>
        private int WriteInventoryUnloaded(
            InventoryPayloadItem item, InventorySlotAddress slot, int units, out bool topUp)
        {
            topUp = false;
            if (item.StoredPartSnapshot == null) return 0;
            // Branch parity with the loaded writer, which refuses a payload
            // without an inner PART node (BuildProtoPartSnapshotForDelivery
            // returns null). Appending it here would persist a PART-less
            // STOREDPART that stock's StoredPart.Load reconstructs with a
            // null snapshot.
            if (item.StoredPartSnapshot.GetNode("PART") == null) return 0;

            ProtoPartModuleSnapshot mod = ResolveUnloadedInventoryModule(slot);
            if (mod == null) return 0;
            ConfigNode mv = mod.moduleValues;
            ConfigNode storedParts = mv.GetNode("STOREDPARTS");
            if (storedParts == null) storedParts = mv.AddNode("STOREDPARTS");

            ConfigNode stack = FindStoredPartAtSlot(storedParts, slot.SlotIndex);
            if (stack != null)
            {
                topUp = true;
                return IsSameKind(item, VesselSnapshotOps.ComputeInventoryPayloadKindKey(stack), slot)
                    ? TopUpUnloadedStack(stack, units)
                    : 0;
            }

            storedParts.AddNode(BuildUnloadedStoredPartNode(
                item.StoredPartSnapshot, slot.SlotIndex, units));
            return units;
        }

        // A slot that holds another kind of part than the plan put there is left as it is.
        private static bool IsSameKind(InventoryPayloadItem item, string storedKind, InventorySlotAddress slot)
        {
            if (string.Equals(item.IdentityHash, storedKind, StringComparison.Ordinal))
                return true;
            ParsekLog.Warn(Tag,
                $"Inventory store: slot={slot} holds another kind of part than {item.PartName ?? "<none>"}; storing nothing");
            return false;
        }

        /// <summary>The STOREDPART child of <paramref name="storedParts"/> in slot
        /// <paramref name="slotIndex"/>, or null.</summary>
        internal static ConfigNode FindStoredPartAtSlot(ConfigNode storedParts, int slotIndex)
        {
            foreach (ConfigNode node in storedParts.GetNodes("STOREDPART"))
                if (ReadInt(node, "slotIndex", -1) == slotIndex)
                    return node;
            return null;
        }

        /// <summary>
        /// Puts up to <paramref name="units"/> more on a persisted stack, no more than its
        /// <c>stackCapacity</c> (stock's <c>UpdateStackAmountAtSlot</c> clamp), and returns how
        /// many went on it.
        /// </summary>
        internal static int TopUpUnloadedStack(ConfigNode storedPart, int units)
        {
            int before = ReadInt(storedPart, "quantity", 1);
            int after = Math.Min(before + units, ReadInt(storedPart, "stackCapacity", 1));
            if (after <= before)
                return 0;
            storedPart.SetValue("quantity", after.ToString(IC), createIfNotFound: true);
            return after - before;
        }

        internal static int ReadInt(ConfigNode node, string name, int absent)
        {
            return int.TryParse(node.GetValue(name), NumberStyles.Integer, IC, out int value) ? value : absent;
        }

        /// <summary>
        /// Unloaded twin of <see cref="ResolveLoadedInventoryModule"/>: resolves
        /// the probe-assigned (part index, module index) back to the proto
        /// ModuleInventoryPart snapshot, on the SAME unloaded branch and
        /// collections the probe walked. Returns null (with a Warn, the
        /// delivery is then reported as a failed store) when the address no
        /// longer resolves.
        /// </summary>
        private ProtoPartModuleSnapshot ResolveUnloadedInventoryModule(InventorySlotAddress slot)
        {
            ProtoVessel pv = vessel != null ? vessel.protoVessel : null;
            if (pv == null || pv.protoPartSnapshots == null
                || slot.PartIndex >= pv.protoPartSnapshots.Count)
            {
                ParsekLog.Warn(Tag,
                    $"ResolveUnloadedInventoryModule: proto part index out of range for slot={slot} " +
                    $"protoPartCount={(pv?.protoPartSnapshots != null ? pv.protoPartSnapshots.Count : 0).ToString(IC)}");
                return null;
            }

            if (!EndpointPartScope.Includes(partScope, slot.PartIndex))
            {
                ParsekLog.Warn(Tag,
                    $"ResolveUnloadedInventoryModule: slot={slot} is on a part outside the destination's " +
                    $"own parts (scope={EndpointPartScope.Describe(partScope)}); refusing the store");
                return null;
            }
            ProtoPartSnapshot pps = pv.protoPartSnapshots[slot.PartIndex];
            if (pps == null || pps.modules == null || slot.ModuleIndex >= pps.modules.Count)
            {
                ParsekLog.Warn(Tag,
                    $"ResolveUnloadedInventoryModule: proto module index out of range for slot={slot} " +
                    $"part={pps?.partName ?? "<none>"}");
                return null;
            }
            ProtoPartModuleSnapshot mod = pps.modules[slot.ModuleIndex];
            if (mod == null || mod.moduleName != "ModuleInventoryPart" || mod.moduleValues == null)
            {
                ParsekLog.Warn(Tag,
                    $"ResolveUnloadedInventoryModule: proto module at slot={slot} is missing or not a " +
                    $"ModuleInventoryPart on part={pps.partName ?? "<none>"}");
                return null;
            }
            return mod;
        }

        /// <summary>
        /// Clones the recorded STOREDPART payload into the node the unloaded
        /// writer appends under the proto module's <c>STOREDPARTS</c>:
        /// <c>slotIndex</c> is overridden to the planner-assigned slot (the
        /// payload preserves its origin slot) and <c>quantity</c> to the
        /// per-slot unit count (the payload carries the whole manifest
        /// quantity, which may span several slots). This is the exact shape
        /// stock <c>StoredPart.Save</c> writes, so the next vessel load
        /// reconstructs the stack via the normal <c>StoredPart.Load</c> path —
        /// byte-symmetric with what the loaded writer's
        /// StoreCargoPartAtSlot + UpdateStackAmountAtSlot pair persists.
        /// </summary>
        internal static ConfigNode BuildUnloadedStoredPartNode(
            ConfigNode storedPartSnapshot, int slot, int units)
        {
            ConfigNode storedPartCopy = storedPartSnapshot.CreateCopy();
            storedPartCopy.name = "STOREDPART";
            storedPartCopy.RemoveValues("slotIndex");
            storedPartCopy.AddValue("slotIndex", slot.ToString(IC));
            storedPartCopy.RemoveValues("quantity");
            storedPartCopy.AddValue("quantity", units.ToString(IC));
            return storedPartCopy;
        }

        // Internal so the in-game stack-store / probe-admission tests can pick
        // a concrete inventory module to target on the live vessel.
        internal static ModuleInventoryPart FindFirstInventoryModule(Vessel v)
        {
            if (v == null || v.parts == null) return null;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null || p.Modules == null) continue;
                for (int j = 0; j < p.Modules.Count; j++)
                {
                    if (p.Modules[j] is ModuleInventoryPart m) return m;
                }
            }
            return null;
        }

        /// <summary>
        /// Convert a STOREDPART ConfigNode (the Parsek-canonical payload
        /// shape) to a <see cref="ProtoPartSnapshot"/> via the stock
        /// <c>(ConfigNode, ProtoVessel, Game)</c> constructor. Stock
        /// <c>StoredPart.Load</c> reads the inner PART child node and feeds
        /// it to the same constructor with <c>(node.GetNode("PART"), null, null)</c>;
        /// we replicate that exactly here. Returns <c>null</c> when the
        /// STOREDPART payload has no inner PART node (defensive — every
        /// VesselSnapshotOps-built payload includes one).
        /// </summary>
        internal static ProtoPartSnapshot BuildProtoPartSnapshotForDelivery(
            ConfigNode storedPartNode, ProtoVessel hostProtoVessel)
        {
            if (storedPartNode == null) return null;
            ConfigNode partNode = storedPartNode.GetNode("PART");
            if (partNode == null) return null;
            // Stock passes Game=null at StoredPart.Load:103 and at
            // ModuleInventoryPart.OnLoad:3073. We mirror that.
            return new ProtoPartSnapshot(partNode, hostProtoVessel, null);
        }
    }
}
