using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Contracts;
using FinePrint.Contracts.Parameters;

namespace Parsek
{
    /// <summary>What a stock contract's stored id names.</summary>
    internal enum ContractIdKind
    {
        /// <summary>A vessel's <c>Vessel.id</c>.</summary>
        VesselGuid,
        /// <summary>A vessel's persistentId.</summary>
        VesselPid,
        /// <summary>A part's flightID.</summary>
        PartUid,
        /// <summary>A part's persistentId.</summary>
        PartPid,
    }

    /// <summary>The ids of the vessels in the world, as the contract remap reads them.</summary>
    internal sealed class ContractVesselWorld
    {
        internal readonly HashSet<uint> VesselPids = new HashSet<uint>();
        internal readonly HashSet<uint> PartUids = new HashSet<uint>();
        internal readonly HashSet<uint> PartPids = new HashSet<uint>();
        /// <summary>Vessel guid (N form) -> its parts' flightIDs.</summary>
        internal readonly Dictionary<string, List<uint>> Vessels =
            new Dictionary<string, List<uint>>(StringComparer.OrdinalIgnoreCase);

        internal void Add(Guid id, uint pid, IEnumerable<KeyValuePair<uint, uint>> partUidAndPid)
        {
            var uids = new List<uint>();
            foreach (KeyValuePair<uint, uint> p in partUidAndPid)
            {
                if (p.Key != 0u)
                {
                    uids.Add(p.Key);
                    PartUids.Add(p.Key);
                }
                if (p.Value != 0u) PartPids.Add(p.Value);
            }
            if (pid != 0u) VesselPids.Add(pid);
            if (id != Guid.Empty) Vessels[id.ToString("N", CultureInfo.InvariantCulture)] = uids;
        }
    }

    /// <summary>
    /// Keeps a stock contract pointed at its vessel when Parsek re-spawns that vessel under fresh
    /// ids (todo CONTRACT-TARGET-SHIP-LOST-AFTER-REWIND). Stock contracts store vessels and parts
    /// by id only, in the places <see cref="NodeKeys"/> lists (KSP 1.12.5 decompile, every
    /// ContractParameter and Contract subclass): a station / base / satellite contract whose
    /// target is not found fails with its penalty (<c>SpecificVesselParameter.TargetVesselSearch</c>
    /// -> <c>KillContract</c>), the others can never complete, or take an old part for a new one.
    /// The comet ids (<c>cometPersistentId</c>) are left out: Parsek never re-spawns a comet.
    ///
    /// One rule for every kind of id: an id that is in the world is kept; one that is not is
    /// replaced by an id <see cref="SpawnIdentityMap"/> joins to it that IS in the world; with no
    /// such id it is kept, so stock decides. Applied to the saved node of every contract that
    /// loads (<c>Contract.Load</c>: stock's own load and the ledger's restore) and to the loaded
    /// contracts when a vessel spawns.
    /// </summary>
    internal static class ContractVesselIdentity
    {
        internal const string Tag = "ContractIds";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Stock's save key -> what it holds. A key may repeat, or pack a '|' list
        /// (<c>StringUtilities.PackDelimitedString</c>).</summary>
        internal static readonly Dictionary<string, ContractIdKind> NodeKeys =
            new Dictionary<string, ContractIdKind>(StringComparer.Ordinal)
            {
                { "targetVesselID", ContractIdKind.VesselGuid },      // SpecificVesselParameter
                { "partIDs", ContractIdKind.PartUid },                // SpecificVesselParameter
                { "existingParts", ContractIdKind.PartUid },          // PartRequestParameter
                { "tested", ContractIdKind.PartUid },                 // Contracts.Parameters.PartTest
                { "part", ContractIdKind.PartUid },                   // AcquirePart, RecoverPart (PartTest: a part name)
                { "partID", ContractIdKind.PartUid },                 // RecoverAsset
                { "partPersistentId", ContractIdKind.PartPid },       // RepairPartParameter
                { "repairPartId", ContractIdKind.PartPid },           // VesselRepairContract
                { "vesselPersistentId", ContractIdKind.VesselPid },   // RepairPart-, ConstructionParameter
                { "roverVslId", ContractIdKind.VesselPid },           // RoverConstructionContract, RoverWayPointParameter
                { "constructionVslId", ContractIdKind.VesselPid },    // OrbitalConstructionContract
                { "repairVslId", ContractIdKind.VesselPid },          // VesselRepairContract
            };

        /// <summary>The same ids by the field that holds them in a loaded contract.</summary>
        internal static readonly Dictionary<string, ContractIdKind> FieldNames =
            new Dictionary<string, ContractIdKind>(StringComparer.Ordinal)
            {
                { "targetVesselID", ContractIdKind.VesselGuid },
                { "partIDs", ContractIdKind.PartUid },
                { "existingParts", ContractIdKind.PartUid },
                { "testedParts", ContractIdKind.PartUid },
                { "partsToRecover", ContractIdKind.PartUid },
                { "partID", ContractIdKind.PartUid },
                { "partPersistentId", ContractIdKind.PartPid },
                { "repairPartId", ContractIdKind.PartPid },
                { "vesselPersistentId", ContractIdKind.VesselPid },
                { "roverVslId", ContractIdKind.VesselPid },
                { "roverVesselId", ContractIdKind.VesselPid },
                { "constructionVesselId", ContractIdKind.VesselPid },
                { "repairVesselId", ContractIdKind.VesselPid },
            };

        // ------------------------------------------------------------------ the rule (pure)

        /// <summary>The id to store for <paramref name="id"/> in this world (itself when it is in
        /// the world, or when nothing joined to it is).</summary>
        internal static uint Resolve(uint id, ContractIdKind kind, ContractVesselWorld world)
        {
            HashSet<uint> live = kind == ContractIdKind.VesselPid ? world.VesselPids
                : kind == ContractIdKind.PartPid ? world.PartPids : world.PartUids;
            if (id == 0u || live.Contains(id))
                return id;
            List<uint> same = kind == ContractIdKind.VesselPid ? SpawnIdentityMap.SameVesselPids(id)
                : kind == ContractIdKind.PartPid ? SpawnIdentityMap.SamePartPids(id)
                : SpawnIdentityMap.SamePartUids(id);
            for (int i = 0; i < same.Count; i++)
                if (live.Contains(same[i]))
                    return same[i];
            return id;
        }

        /// <summary><see cref="Resolve(uint, ContractIdKind, ContractVesselWorld)"/> for a vessel guid.</summary>
        internal static string ResolveGuid(string guid, ContractVesselWorld world)
        {
            string known = VesselLaunchIdentity.KnownGuidOrNull(guid);
            if (known == null || world.Vessels.ContainsKey(known))
                return guid;
            List<string> same = SpawnIdentityMap.SameVesselGuids(known);
            for (int i = 0; i < same.Count; i++)
                if (world.Vessels.ContainsKey(same[i]))
                    return same[i];
            return guid;
        }

        /// <summary>
        /// A target found by guid alone (a spawn older than the part rows): stock's later
        /// searches (<c>SpecificVesselScan</c>, after a dock or an undock) read the part ids only,
        /// so a list that names no part in the world takes the found vessel's.
        /// </summary>
        internal static bool TryAdoptTargetParts(string guid, IList<uint> partUids, ContractVesselWorld world)
        {
            string known = VesselLaunchIdentity.KnownGuidOrNull(guid);
            if (known == null || partUids == null || !world.Vessels.TryGetValue(known, out List<uint> parts)
                || parts.Count == 0)
                return false;
            for (int i = 0; i < partUids.Count; i++)
                if (world.PartUids.Contains(partUids[i]))
                    return false;
            partUids.Clear();
            for (int i = 0; i < parts.Count; i++) partUids.Add(parts[i]);
            return true;
        }

        /// <summary>
        /// Rewrites the ids of a saved contract node and of its <c>PARAM</c> tree. Returns how
        /// many ids changed; a node with none changed is untouched. Pure over the node.
        /// </summary>
        internal static int RewriteNode(ConfigNode node, ContractVesselWorld world)
        {
            if (node == null || world == null)
                return 0;
            int changed = 0;
            for (int i = 0; i < node.values.Count; i++)
            {
                ConfigNode.Value v = node.values[i];
                if (v == null || !NodeKeys.TryGetValue(v.name, out ContractIdKind kind))
                    continue;
                string next = kind == ContractIdKind.VesselGuid
                    ? ResolveGuid(v.value, world) : RewriteIds(v.value, kind, world);
                if (string.Equals(next, v.value, StringComparison.Ordinal))
                    continue;
                v.value = next;
                changed++;
            }
            changed += AdoptTargetParts(node, world);
            foreach (ConfigNode param in node.GetNodes("PARAM"))
                changed += RewriteNode(param, world);
            return changed;
        }

        private static int AdoptTargetParts(ConfigNode node, ContractVesselWorld world)
        {
            string guid = node.GetValue("targetVesselID");
            if (guid == null)
                return 0;
            var uids = new List<uint>();
            foreach (string s in (node.GetValue("partIDs") ?? "").Split('|'))
                if (uint.TryParse(s, NumberStyles.None, IC, out uint uid)) uids.Add(uid);
            if (!TryAdoptTargetParts(guid, uids, world))
                return 0;
            node.SetValue("partIDs", string.Join("|", uids.ConvertAll(u => u.ToString(IC)).ToArray()), true);
            return 1;
        }

        private static string RewriteIds(string raw, ContractIdKind kind, ContractVesselWorld world)
        {
            if (string.IsNullOrEmpty(raw))
                return raw;
            string[] items = raw.Split('|');
            bool changed = false;
            for (int i = 0; i < items.Length; i++)
            {
                if (!uint.TryParse(items[i], NumberStyles.None, IC, out uint id))
                    continue;
                uint next = Resolve(id, kind, world);
                if (next == id) continue;
                items[i] = next.ToString(IC);
                changed = true;
            }
            return changed ? string.Join("|", items) : raw;
        }

        /// <summary>Every id field of one loaded contract or parameter, base types included.</summary>
        internal static int RewriteFields(object owner, ContractVesselWorld world)
        {
            if (owner == null || world == null)
                return 0;
            int changed = 0;
            for (Type t = owner.GetType(); t != null && t != typeof(object); t = t.BaseType)
            {
                foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public
                    | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (!FieldNames.TryGetValue(f.Name, out ContractIdKind kind))
                        continue;
                    if (f.FieldType == typeof(uint) && kind != ContractIdKind.VesselGuid)
                    {
                        uint id = (uint)f.GetValue(owner);
                        uint next = Resolve(id, kind, world);
                        if (next == id) continue;
                        f.SetValue(owner, next);
                        changed++;
                    }
                    else if (f.FieldType == typeof(Guid) && kind == ContractIdKind.VesselGuid)
                    {
                        string was = ((Guid)f.GetValue(owner)).ToString("N", IC);
                        string next = ResolveGuid(was, world);
                        if (string.Equals(next, was, StringComparison.OrdinalIgnoreCase)
                            || !Guid.TryParse(next, out Guid parsed))
                            continue;
                        f.SetValue(owner, parsed);
                        changed++;
                    }
                    else if (f.GetValue(owner) is List<uint> list)
                    {
                        for (int i = 0; i < list.Count; i++)
                        {
                            uint next = Resolve(list[i], kind, world);
                            if (next == list[i]) continue;
                            list[i] = next;
                            changed++;
                        }
                    }
                }
            }
            return changed;
        }

        // ------------------------------------------------------------------ live

        /// <summary>The node <c>Contract.Load</c> should read: the caller's own when no id moved,
        /// else a rewritten copy (the caller's node may be a ledger snapshot). Never throws.</summary>
        internal static ConfigNode ForLoad(ConfigNode node, string contractType)
        {
            if (node == null)
                return null;
            try
            {
                if (!SceneHasVessels() || !NamesAnyMovedId(node))
                    return node;
                ConfigNode copy = node.CreateCopy();
                int changed = RewriteNode(copy, ReadWorld());
                if (changed == 0)
                    return node;
                ParsekLog.Info(Tag, string.Format(IC,
                    "Contract ids moved to the re-spawned vessel: contract={0} type={1} at=load changed={2}",
                    node.GetValue("guid") ?? "(none)", contractType ?? "(none)", changed));
                return copy;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Contract ids not checked at load: " + ex.GetType().Name + ": " + ex.Message);
                return node;
            }
        }

        /// <summary>Cheap test before the world is read: does the node store an id a spawn row or
        /// link row joins to another? Pure.</summary>
        internal static bool NamesAnyMovedId(ConfigNode node)
        {
            for (int i = 0; i < node.values.Count; i++)
            {
                ConfigNode.Value v = node.values[i];
                if (v == null || string.IsNullOrEmpty(v.value) || !NodeKeys.TryGetValue(v.name, out ContractIdKind kind))
                    continue;
                if (kind == ContractIdKind.VesselGuid)
                {
                    if (SpawnIdentityMap.SameVesselGuids(v.value).Count > 0) return true;
                    continue;
                }
                foreach (string s in v.value.Split('|'))
                {
                    if (!uint.TryParse(s, NumberStyles.None, IC, out uint id))
                        continue;
                    List<uint> same = kind == ContractIdKind.VesselPid ? SpawnIdentityMap.SameVesselPids(id)
                        : kind == ContractIdKind.PartPid ? SpawnIdentityMap.SamePartPids(id)
                        : SpawnIdentityMap.SamePartUids(id);
                    if (same.Count > 0) return true;
                }
            }
            foreach (ConfigNode param in node.GetNodes("PARAM"))
                if (NamesAnyMovedId(param)) return true;
            return false;
        }

        /// <summary>
        /// A vessel Parsek spawned is in the world: the loaded contracts that name its old ids
        /// take the new ones, and a target search that was held for it (or that found nothing
        /// yet) runs again. Never throws.
        /// </summary>
        internal static void OnVesselSpawned(string vesselGuid, uint vesselPid, string context)
        {
            SpawnIdentityMap.NoteVesselPid(vesselGuid, vesselPid);
            try
            {
                OnVesselSpawnedCore(vesselGuid, context);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Loaded contracts not checked after a spawn (" + (context ?? "(none)") + "): "
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void OnVesselSpawnedCore(string vesselGuid, string context)
        {
            if (ContractSystem.Instance == null || ContractSystem.Instance.Contracts == null)
                return;
            ContractVesselWorld world = null;
            var contracts = new List<Contract>(ContractSystem.Instance.Contracts);
            int moved = 0, searched = 0;
            foreach (Contract contract in contracts)
            {
                if (contract == null || contract.IsFinished())
                    continue;
                if (world == null) world = ReadWorld();
                int changed = RewriteFields(contract, world);
                foreach (ContractParameter p in contract.AllParameters)
                {
                    changed += RewriteFields(p, world);
                    if (!(p is SpecificVesselParameter target) || target.targetVessel != null)
                        continue;
                    string guid = target.targetVesselID.ToString("N", IC);
                    TryAdoptTargetParts(guid, target.partIDs, world);
                    if (!TargetInWorld(guid, target.partIDs, world))
                        continue;
                    target.TargetVesselSearch(true);
                    searched++;
                }
                if (changed == 0)
                    continue;
                moved++;
                ParsekLog.Info(Tag, string.Format(IC,
                    "Contract ids moved to the re-spawned vessel: contract={0} type={1} at=spawn changed={2}",
                    contract.ContractGuid, contract.GetType().Name, changed));
            }
            ParsekLog.Verbose(Tag, string.Format(IC,
                "Contracts checked after a spawn ({0}): vesselGuid={1} contracts={2} moved={3} targetsFound={4}",
                context ?? "(none)", vesselGuid ?? "(none)", contracts.Count, moved, searched));
        }

        /// <summary>True when stock's target search finds a vessel: by guid, else by any part. Pure.</summary>
        internal static bool TargetInWorld(string guid, IList<uint> partUids, ContractVesselWorld world)
        {
            string known = VesselLaunchIdentity.KnownGuidOrNull(guid);
            if (known != null && world.Vessels.ContainsKey(known))
                return true;
            if (partUids != null)
                for (int i = 0; i < partUids.Count; i++)
                    if (world.PartUids.Contains(partUids[i])) return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SceneHasVessels() => HighLogic.LoadedSceneHasPlanetarium && FlightGlobals.fetch != null;

        /// <summary>The vessels in the world, dead ones left out. A ghost map vessel adds only its
        /// own fresh ids, which no contract stores.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static ContractVesselWorld ReadWorld()
        {
            var world = new ContractVesselWorld();
            if (FlightGlobals.fetch == null || FlightGlobals.Vessels == null)
                return world;
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v == null || v.state == Vessel.State.DEAD)
                    continue;
                var parts = new List<KeyValuePair<uint, uint>>();
                if (v.loaded && v.parts != null)
                {
                    foreach (Part p in v.parts)
                        if (p != null) parts.Add(new KeyValuePair<uint, uint>(p.flightID, p.persistentId));
                }
                else if (v.protoVessel?.protoPartSnapshots != null)
                {
                    foreach (ProtoPartSnapshot p in v.protoVessel.protoPartSnapshots)
                        if (p != null) parts.Add(new KeyValuePair<uint, uint>(p.flightID, p.persistentId));
                }
                world.Add(v.id, v.persistentId, parts);
            }
            return world;
        }
    }
}
