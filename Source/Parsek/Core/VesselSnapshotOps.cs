using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Pure snapshot operations over vessel ConfigNode data: resource and
    /// inventory manifest extraction, inventory payload identity (the kind key),
    /// per-part identity regeneration and remapping, the crew-in-snapshot
    /// helpers (crew names, strip / remove, duplicate and missing-crew planning),
    /// the situation family (classify, correct an unsafe sit, write it), and the
    /// spawn-node writers and checks: the deliberate position-override stamp,
    /// the surface-relative rotation node, finite-metadata validation, the
    /// canonical surface orbit and the spawn-readiness / orbital normalization,
    /// and the asteroid / comet ("rock") part identification and size class.
    ///
    /// <para>Nothing here touches live KSP state (no FlightGlobals, no live
    /// Vessel, no roster; a CelestialBody argument is read for its name and
    /// rotation only) or the recording model (the TerminalState enum is the
    /// one piece of recording vocabulary it reads), which is what lets the
    /// ledger, the logistics stack, the route-proof capture and the UI call it
    /// without reaching into the spawner. Members that need either of those
    /// stay in <see cref="VesselSpawner"/> (so do ExtractCrewManifest, whose
    /// default trait lookup reads the roster, and
    /// RemoveDuplicateCrewFromSnapshotCore, which reads the crew list through
    /// CrewReservationManager).</para>
    /// </summary>
    internal static class VesselSnapshotOps
    {
        /// <summary>
        /// Pure: when the ship left by the launch time stock saved with it ("lct"), not after
        /// <paramref name="endUT"/>. False where the snapshot has none that fits.
        /// </summary>
        internal static bool TryReadLaunchTime(ConfigNode snapshot, double endUT, out double launchUT)
        {
            launchUT = double.NaN;
            return snapshot != null
                && double.TryParse(snapshot.GetValue("lct"), NumberStyles.Float, CultureInfo.InvariantCulture, out launchUT)
                && launchUT > 0.0 && launchUT <= endUT;
        }

        /// <summary>
        /// Pure: true only when the snapshot has an "attN = nodeId, index" row for the node and
        /// its index is negative (stock writes -1 for an empty node).
        /// </summary>
        internal static bool IsAttachNodeEmptyInSnapshot(ConfigNode partNode, string nodeId)
        {
            int idx;
            return TryReadAttachNodeIndexInSnapshot(partNode, nodeId, out idx) && idx < 0;
        }

        /// <summary>
        /// Pure: the snapshot PART index on the "attN = nodeId, index" row (negative when the
        /// node is empty). False when the part has no such row or its index does not parse.
        /// </summary>
        internal static bool TryReadAttachNodeIndexInSnapshot(ConfigNode partNode, string nodeId, out int index)
        {
            index = -1;
            if (partNode == null || string.IsNullOrEmpty(nodeId)) return false;
            string[] rows = partNode.GetValues("attN");
            if (rows == null) return false;
            for (int i = 0; i < rows.Length; i++)
            {
                if (string.IsNullOrEmpty(rows[i])) continue;
                string[] fields = rows[i].Split(',');
                if (fields.Length < 2) continue;
                if (!string.Equals(fields[0].Trim(), nodeId, System.StringComparison.Ordinal)) continue;
                return int.TryParse(fields[1].Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out index);
            }
            return false;
        }

        /// <summary>
        /// Walk PART > RESOURCE nodes in a vessel snapshot ConfigNode and return
        /// a dictionary of resource names to summed amount/maxAmount.
        /// Excludes ElectricCharge and IntakeAir (noise, not meaningful cargo).
        /// Returns null if input is null, has no parts, or no resources found.
        /// </summary>
        internal static Dictionary<string, ResourceAmount> ExtractResourceManifest(ConfigNode vesselSnapshot)
        {
            return ExtractResourceManifest(vesselSnapshot, null);
        }

        internal static Dictionary<string, ResourceAmount> ExtractResourceManifest(
            ConfigNode vesselSnapshot,
            ICollection<uint> partPersistentIds)
        {
            if (vesselSnapshot == null) return null;

            var parts = vesselSnapshot.GetNodes("PART");
            if (parts.Length == 0) return null;

            var manifest = new Dictionary<string, ResourceAmount>();
            int includedPartCount = 0;

            for (int i = 0; i < parts.Length; i++)
            {
                if (!ShouldIncludePartByPersistentId(parts[i], partPersistentIds))
                    continue;

                includedPartCount++;
                AddResourceNodesToManifest(parts[i].GetNodes("RESOURCE"), manifest);
            }

            if (manifest.Count == 0) return null;

            ParsekLog.Verbose("Spawner",
                $"ExtractResourceManifest: {manifest.Count} resource type(s) from {includedPartCount} part(s)");

            return manifest;
        }
        /// <summary>
        /// Walk PART > MODULE nodes in a vessel snapshot ConfigNode and return
        /// a dictionary of stored inventory item names to summed count/slotsTaken.
        /// Also outputs total inventory slot capacity across all ModuleInventoryPart modules.
        /// Returns null if input is null, has no parts, or no inventory items found.
        /// </summary>
        internal static Dictionary<string, InventoryItem> ExtractInventoryManifest(
            ConfigNode vesselSnapshot, out int totalInventorySlots)
        {
            totalInventorySlots = 0;

            if (vesselSnapshot == null) return null;

            var parts = vesselSnapshot.GetNodes("PART");
            if (parts.Length == 0) return null;

            var manifest = new Dictionary<string, InventoryItem>();
            int moduleCount = 0;

            for (int i = 0; i < parts.Length; i++)
            {
                var modules = parts[i].GetNodes("MODULE");
                for (int j = 0; j < modules.Length; j++)
                {
                    if (modules[j].GetValue("name") != "ModuleInventoryPart") continue;
                    moduleCount++;

                    string slotsStr = modules[j].GetValue("InventorySlots");
                    if (slotsStr != null)
                    {
                        if (int.TryParse(slotsStr, NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out int slots))
                            totalInventorySlots += slots;
                    }

                    var storedPartsNode = modules[j].GetNode("STOREDPARTS");
                    if (storedPartsNode == null) continue;

                    var storedParts = storedPartsNode.GetNodes("STOREDPART");
                    for (int k = 0; k < storedParts.Length; k++)
                    {
                        string partName = storedParts[k].GetValue("partName");
                        if (string.IsNullOrEmpty(partName)) continue;

                        int quantity = 1;
                        string qtyStr = storedParts[k].GetValue("quantity");
                        if (qtyStr != null)
                        {
                            if (int.TryParse(qtyStr, NumberStyles.Integer,
                                CultureInfo.InvariantCulture, out int parsedQty))
                                quantity = parsedQty;
                        }

                        if (manifest.ContainsKey(partName))
                        {
                            // Struct — indexer returns a copy. Read-modify-write.
                            var item = manifest[partName];
                            item.count += quantity;
                            item.slotsTaken += 1;
                            manifest[partName] = item;
                        }
                        else
                        {
                            manifest[partName] = new InventoryItem { count = quantity, slotsTaken = 1 };
                        }
                    }
                }
            }

            if (manifest.Count == 0)
            {
                totalInventorySlots = 0;
                return null;
            }

            ParsekLog.Verbose("Spawner",
                $"ExtractInventoryManifest: {manifest.Count} item type(s), {totalInventorySlots} total slot(s) across {moduleCount} inventory module(s)");

            return manifest;
        }

        /// <summary>
        /// One-token summary of the parts stored in a vessel snapshot's inventories, for a
        /// spawn log line: <c>storedParts=0</c>, or <c>storedParts=3 [evaChute x1, solarPanels5 x2]</c>
        /// (the total quantity, then each part name with its summed quantity, ordinal order).
        /// A spawn that lost or duplicated a stored part reads differently here. Logs nothing.
        /// </summary>
        internal static string FormatStoredPartsForLog(ConfigNode vesselSnapshot)
        {
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int total = 0;
            ConfigNode[] parts = vesselSnapshot != null ? vesselSnapshot.GetNodes("PART") : new ConfigNode[0];
            for (int i = 0; i < parts.Length; i++)
            {
                ConfigNode[] modules = parts[i].GetNodes("MODULE");
                for (int j = 0; j < modules.Length; j++)
                {
                    if (modules[j].GetValue("name") != "ModuleInventoryPart") continue;
                    ConfigNode stored = modules[j].GetNode("STOREDPARTS");
                    if (stored == null) continue;
                    ConfigNode[] items = stored.GetNodes("STOREDPART");
                    for (int k = 0; k < items.Length; k++)
                    {
                        string partName = items[k].GetValue("partName");
                        if (string.IsNullOrEmpty(partName)) continue;
                        int quantity = 1;
                        string qtyStr = items[k].GetValue("quantity");
                        if (qtyStr != null
                            && int.TryParse(qtyStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                            quantity = parsed;
                        counts.TryGetValue(partName, out int prior);
                        counts[partName] = prior + quantity;
                        total += quantity;
                    }
                }
            }
            if (counts.Count == 0)
                return "storedParts=0";
            var sb = new StringBuilder();
            sb.Append("storedParts=").Append(total.ToString(CultureInfo.InvariantCulture)).Append(" [");
            bool first = true;
            foreach (KeyValuePair<string, int> kv in counts)
            {
                if (!first) sb.Append(", ");
                first = false;
                sb.Append(kv.Key).Append(" x").Append(kv.Value.ToString(CultureInfo.InvariantCulture));
            }
            sb.Append(']');
            return sb.ToString();
        }

        internal static List<InventoryPayloadItem> ExtractInventoryPayloadItems(
            ConfigNode vesselSnapshot,
            ICollection<uint> partPersistentIds = null)
        {
            if (vesselSnapshot == null) return null;

            ConfigNode[] parts = vesselSnapshot.GetNodes("PART");
            if (parts.Length == 0) return null;

            var byIdentity = new Dictionary<string, InventoryPayloadItem>();
            int moduleCount = 0;
            int storedPartCount = 0;

            for (int i = 0; i < parts.Length; i++)
            {
                if (!ShouldIncludePartByPersistentId(parts[i], partPersistentIds))
                    continue;

                ConfigNode[] modules = parts[i].GetNodes("MODULE");
                for (int j = 0; j < modules.Length; j++)
                {
                    if (modules[j].GetValue("name") != "ModuleInventoryPart") continue;
                    moduleCount++;

                    ConfigNode storedPartsNode = modules[j].GetNode("STOREDPARTS");
                    if (storedPartsNode == null) continue;

                    ConfigNode[] storedParts = storedPartsNode.GetNodes("STOREDPART");
                    for (int k = 0; k < storedParts.Length; k++)
                    {
                        InventoryPayloadItem item = BuildInventoryPayloadItem(storedParts[k]);
                        if (item == null)
                            continue;

                        storedPartCount++;
                        if (byIdentity.TryGetValue(item.IdentityHash, out InventoryPayloadItem existing))
                        {
                            existing.Quantity += item.Quantity;
                            existing.SlotsTaken += item.SlotsTaken;
                        }
                        else
                        {
                            byIdentity[item.IdentityHash] = item;
                        }
                    }
                }
            }

            if (byIdentity.Count == 0) return null;

            var items = new List<InventoryPayloadItem>(byIdentity.Values);
            items.Sort((a, b) => string.Compare(a.IdentityHash, b.IdentityHash, StringComparison.Ordinal));

            ParsekLog.Verbose("Spawner",
                $"ExtractInventoryPayloadItems: {items.Count} payload identity(s), " +
                $"{storedPartCount} stored part node(s) across {moduleCount} inventory module(s)");

            return items;
        }

        /// <summary>
        /// Canonical KIND string for a stored inventory part. Hashed by
        /// <see cref="ComputeInventoryPayloadKindKey"/>; exposed separately so
        /// tests and diagnostics can read the derivation instead of a hex digest.
        ///
        /// <para>Operator ruling (2026-09-02): parts inside an inventory are
        /// GENERIC. Identity matters for a mission-defining part only while it is
        /// PART OF A VESSEL; a vessel core pocketed into an inventory has ended
        /// its mission and from then on is cargo like any other. Supply routes
        /// therefore match stored parts BY KIND, never by an individual
        /// fingerprint.</para>
        ///
        /// <para>The kind is exactly three things: the part name as stored
        /// (dot-form), the selected part variant
        /// (<see cref="ResolveStoredPartVariantName"/>), and per stored resource
        /// its name plus a FILL BUCKET (empty / partial / full,
        /// <see cref="ClassifyResourceFillBucket"/>) so float drift cannot split
        /// one kind in two. Nothing else counts. Module state is ignored ENTIRELY
        /// apart from the variant selection, which is what the defect
        /// LOGISTICS-INVENTORY-IDENTITY-HASH-BREAKS-ON-A-LIVE-CARGO-MOVE turned
        /// on: stock's ModuleInventoryPart.StoreCargoPartAtSlot(Part, int)
        /// re-serializes a LIVE part on every in-flight move, so any module that
        /// writes a computed value in OnSave (ModuleGroundExpControl's canComm is
        /// the witnessed one) mutates the node in transit. Slot index, quantity,
        /// stack capacity and every ProtoPartSnapshot transient are ignored by
        /// construction - they never enter the string.</para>
        ///
        /// <para>ElectricCharge and IntakeAir are excluded, matching
        /// <see cref="ExtractStoredPartResourceManifest"/>: both drain on their
        /// own and would split a kind for no player-visible reason.</para>
        /// </summary>
        internal static string BuildInventoryPayloadKindCanonicalString(ConfigNode storedPart)
        {
            if (storedPart == null)
                return null;

            string partName = storedPart.GetValue("partName");
            if (string.IsNullOrEmpty(partName))
            {
                ConfigNode[] inner = storedPart.GetNodes("PART");
                for (int i = 0; i < inner.Length && string.IsNullOrEmpty(partName); i++)
                    partName = inner[i].GetValue("name");
            }

            StringBuilder canonical = new StringBuilder();
            canonical.Append("inventory-kind:v1\n");
            canonical.Append("part=").Append(partName ?? "").Append('\n');
            canonical.Append("variant=").Append(ResolveStoredPartVariantName(storedPart)).Append('\n');

            Dictionary<string, ResourceAmount> resources =
                ExtractStoredPartResourceManifest(storedPart);
            if (resources != null && resources.Count > 0)
            {
                var names = new List<string>(resources.Keys);
                names.Sort(StringComparer.Ordinal);
                for (int i = 0; i < names.Count; i++)
                {
                    ResourceAmount ra = resources[names[i]];
                    canonical.Append("res=").Append(names[i]).Append(':')
                             .Append(ClassifyResourceFillBucket(ra.amount, ra.maxAmount))
                             .Append('\n');
                }
            }

            return canonical.ToString();
        }

        /// <summary>
        /// Resolves the stored part's selected variant. Stock writes the variant
        /// in up to three places on a cargo part and a given serialization shape
        /// may carry only some of them, so this takes the FIRST populated source
        /// in a fixed order: the STOREDPART's own <c>variantName</c> (then the
        /// legacy <c>variant</c> spelling), the inner PART's
        /// <c>moduleVariantName</c>, then ModulePartVariants' <c>selectedVariant</c>.
        /// They agree when more than one is present, so the order only decides
        /// which source supplies the value, never what the value is. Returns the
        /// empty string for a variant-less part (most cargo).
        /// </summary>
        internal static string ResolveStoredPartVariantName(ConfigNode storedPart)
        {
            if (storedPart == null)
                return "";

            string direct = NormalizeVariantValue(storedPart.GetValue("variantName"));
            if (direct.Length > 0)
                return direct;
            direct = NormalizeVariantValue(storedPart.GetValue("variant"));
            if (direct.Length > 0)
                return direct;

            ConfigNode[] parts = storedPart.GetNodes("PART");
            for (int i = 0; i < parts.Length; i++)
            {
                string moduleVariant = NormalizeVariantValue(parts[i].GetValue("moduleVariantName"));
                if (moduleVariant.Length > 0)
                    return moduleVariant;
            }

            for (int i = 0; i < parts.Length; i++)
            {
                ConfigNode[] modules = parts[i].GetNodes("MODULE");
                for (int j = 0; j < modules.Length; j++)
                {
                    if (!string.Equals(modules[j].GetValue("name"), "ModulePartVariants",
                            StringComparison.Ordinal))
                    {
                        continue;
                    }
                    string selected = NormalizeVariantValue(modules[j].GetValue("selectedVariant"));
                    if (selected.Length > 0)
                        return selected;
                }
            }

            return "";
        }

        private static string NormalizeVariantValue(string value)
        {
            return string.IsNullOrEmpty(value) ? "" : value.Trim();
        }

        private static string NullIfEmpty(string value)
        {
            return string.IsNullOrEmpty(value) ? null : value;
        }

        /// <summary>
        /// Buckets one stored resource's fill so float drift (a battery that lost
        /// a fraction of a unit in transit, a tank rounded on re-serialization)
        /// cannot split one kind into two. Under 1% of max reads <c>empty</c>,
        /// over 99% reads <c>full</c>, everything between reads <c>partial</c>. A
        /// resource with no capacity reads <c>empty</c>.
        /// </summary>
        internal static string ClassifyResourceFillBucket(double amount, double maxAmount)
        {
            if (maxAmount <= 0.0)
                return "empty";

            double ratio = amount / maxAmount;
            if (ratio < 0.01)
                return "empty";
            if (ratio > 0.99)
                return "full";
            return "partial";
        }

        /// <summary>
        /// SHA-256 hex digest of <see cref="BuildInventoryPayloadKindCanonicalString"/>.
        /// This is the ONLY notion of stored-part matching in the logistics stack;
        /// <see cref="ComputeInventoryPayloadIdentityHash"/> is an alias kept for
        /// the call sites and in-game cell names that predate the kind ruling.
        /// </summary>
        internal static string ComputeInventoryPayloadKindKey(ConfigNode storedPart)
        {
            string canonical = BuildInventoryPayloadKindCanonicalString(storedPart);
            if (canonical == null)
                return null;

            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = Encoding.UTF8.GetBytes(canonical);
                byte[] hash = sha.ComputeHash(bytes);
                StringBuilder hex = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    hex.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return hex.ToString();
            }
        }

        /// <summary>
        /// Alias for <see cref="ComputeInventoryPayloadKindKey"/>. The name (and
        /// the serialized <c>identityHash</c> key it feeds) predate the 2026-09-02
        /// kind ruling and are kept so no persisted format changes; the VALUE is
        /// the kind key, not a per-instance fingerprint.
        /// </summary>
        internal static string ComputeInventoryPayloadIdentityHash(ConfigNode storedPart)
        {
            return ComputeInventoryPayloadKindKey(storedPart);
        }

        /// <summary>
        /// Self-heals an inventory manifest read back from a save. Every item
        /// that carries its own STOREDPART snapshot gets its kind key RECOMPUTED
        /// from that snapshot, overwriting whatever string the save held; an item
        /// with no snapshot keeps the stored string (nothing to derive from).
        /// Items that then share a kind are merged - quantities and slots sum,
        /// the first item's snapshot survives - and the result is re-sorted
        /// ordinally, so a loaded manifest is shaped exactly like one
        /// <see cref="ExtractInventoryPayloadItems"/> just built.
        ///
        /// <para>This is what makes pre-2026-09-02 saves and committed fixtures
        /// match live inventories without a migration path or a schema-generation
        /// bump: those saves persisted the OLD per-instance fingerprint, which no
        /// longer matches anything the live code computes. Recomputing at load
        /// costs one SHA-256 per item and removes the whole migration question.</para>
        ///
        /// <para>Returns null for a null or empty input so callers keep the sparse
        /// "absent vs empty" distinction the codecs rely on.</para>
        /// </summary>
        internal static List<InventoryPayloadItem> NormalizeLoadedInventoryPayloadItems(
            List<InventoryPayloadItem> items, string context)
        {
            if (items == null || items.Count == 0)
                return null;

            int recomputed = 0;
            int kept = 0;
            int changed = 0;

            var byKind = new Dictionary<string, InventoryPayloadItem>(StringComparer.Ordinal);
            var ordered = new List<InventoryPayloadItem>(items.Count);
            int merged = 0;

            for (int i = 0; i < items.Count; i++)
            {
                InventoryPayloadItem item = items[i];
                if (item == null)
                    continue;

                if (item.StoredPartSnapshot != null)
                {
                    string kind = ComputeInventoryPayloadKindKey(item.StoredPartSnapshot);
                    if (!string.IsNullOrEmpty(kind))
                    {
                        recomputed++;
                        if (!string.Equals(kind, item.IdentityHash, StringComparison.Ordinal))
                            changed++;
                        item.IdentityHash = kind;
                    }
                    else
                    {
                        kept++;
                    }
                }
                else
                {
                    kept++;
                }

                if (string.IsNullOrEmpty(item.IdentityHash))
                {
                    ordered.Add(item);
                    continue;
                }

                if (byKind.TryGetValue(item.IdentityHash, out InventoryPayloadItem existing))
                {
                    existing.Quantity += item.Quantity;
                    existing.SlotsTaken += item.SlotsTaken;
                    merged++;
                    continue;
                }

                byKind[item.IdentityHash] = item;
                ordered.Add(item);
            }

            ordered.Sort((a, b) => string.Compare(
                a?.IdentityHash ?? "", b?.IdentityHash ?? "", StringComparison.Ordinal));

            ParsekLog.Verbose("Spawner",
                $"InventoryKindKeyRefresh: node={context ?? "<none>"} " +
                $"items={items.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"recomputed={recomputed.ToString(CultureInfo.InvariantCulture)} " +
                $"kept={kept.ToString(CultureInfo.InvariantCulture)} " +
                $"changed={changed.ToString(CultureInfo.InvariantCulture)} " +
                $"merged={merged.ToString(CultureInfo.InvariantCulture)}");

            return ordered.Count > 0 ? ordered : null;
        }

        private static bool ShouldIncludePartByPersistentId(
            ConfigNode partNode,
            ICollection<uint> partPersistentIds)
        {
            if (partPersistentIds == null || partPersistentIds.Count == 0)
                return true;

            return TryGetPartPersistentId(partNode, out uint pid)
                && partPersistentIds.Contains(pid);
        }

        internal static bool TryGetPartPersistentId(ConfigNode partNode, out uint pid)
        {
            pid = 0;
            if (partNode == null)
                return false;

            string pidStr = partNode.GetValue("persistentId");
            return pidStr != null
                && uint.TryParse(pidStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out pid)
                && pid != 0;
        }

        private static InventoryPayloadItem BuildInventoryPayloadItem(ConfigNode storedPart)
        {
            if (storedPart == null)
                return null;

            string partName = storedPart.GetValue("partName");
            if (string.IsNullOrEmpty(partName))
                return null;

            int quantity = 1;
            string qtyStr = storedPart.GetValue("quantity");
            if (qtyStr != null
                && int.TryParse(qtyStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedQty))
            {
                quantity = parsedQty;
            }

            ConfigNode snapshot = storedPart.CreateCopy();
            snapshot.name = "STOREDPART";

            return new InventoryPayloadItem
            {
                IdentityHash = ComputeInventoryPayloadIdentityHash(snapshot),
                PartName = partName,
                // Same resolver the kind key uses, so two items that share a kind
                // cannot disagree about the variant they display.
                VariantName = NullIfEmpty(ResolveStoredPartVariantName(storedPart)),
                Quantity = quantity,
                SlotsTaken = 1,
                StoredResources = ExtractStoredPartResourceManifest(storedPart),
                StoredPartSnapshot = snapshot
            };
        }

        private static Dictionary<string, ResourceAmount> ExtractStoredPartResourceManifest(
            ConfigNode storedPart)
        {
            if (storedPart == null)
                return null;

            var manifest = new Dictionary<string, ResourceAmount>();
            AddResourceNodesToManifest(storedPart.GetNodes("RESOURCE"), manifest);

            ConfigNode[] partNodes = storedPart.GetNodes("PART");
            for (int i = 0; i < partNodes.Length; i++)
                AddResourceNodesToManifest(partNodes[i].GetNodes("RESOURCE"), manifest);

            return manifest.Count > 0 ? manifest : null;
        }

        private static void AddResourceNodesToManifest(
            ConfigNode[] resourceNodes,
            Dictionary<string, ResourceAmount> manifest)
        {
            if (resourceNodes == null || manifest == null)
                return;

            for (int j = 0; j < resourceNodes.Length; j++)
            {
                string name = resourceNodes[j].GetValue("name");
                if (string.IsNullOrEmpty(name)) continue;
                if (name == "ElectricCharge" || name == "IntakeAir") continue;

                double amount = 0;
                double maxAmount = 0;
                string amountStr = resourceNodes[j].GetValue("amount");
                string maxStr = resourceNodes[j].GetValue("maxAmount");
                if (amountStr != null)
                    double.TryParse(amountStr, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out amount);
                if (maxStr != null)
                    double.TryParse(maxStr, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out maxAmount);

                if (manifest.ContainsKey(name))
                {
                    var ra = manifest[name];
                    ra.amount += amount;
                    ra.maxAmount += maxAmount;
                    manifest[name] = ra;
                }
                else
                {
                    manifest[name] = new ResourceAmount { amount = amount, maxAmount = maxAmount };
                }
            }
        }

        /// <summary>
        /// Collect all non-zero part persistentId values from PART sub-nodes. (#237)
        /// Used to identify stale entries for removal from the global PID registry.
        /// </summary>
        internal static List<uint> CollectPartPersistentIds(ConfigNode vesselNode)
        {
            var ids = new List<uint>();
            if (vesselNode == null) return ids;
            foreach (ConfigNode partNode in vesselNode.GetNodes("PART"))
            {
                string pidStr = partNode.GetValue("persistentId");
                if (pidStr != null
                    && uint.TryParse(pidStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint pid)
                    && pid != 0)
                {
                    ids.Add(pid);
                }
            }
            return ids;
        }

        /// <summary>
        /// Reads a vessel snapshot's ROOT PART <c>flightID</c> (the <c>uid</c> value of the
        /// PART node the snapshot's <c>root</c> index names). Returns false when the node has
        /// no usable root index or the named part carries no non-zero <c>uid</c>.
        ///
        /// <para>A part <c>flightID</c> is assigned per LAUNCH and is not baked into the
        /// <c>.craft</c>, so unlike <c>persistentId</c> it identifies a physical vessel. This
        /// is how a route connection window records WHICH vessel its endpoint was
        /// (<c>RouteConnectionWindow.EndpointRootPartUId</c>) - the endpoint's own
        /// <c>Vessel</c> is destroyed by <c>Part.Couple</c> moments later.</para>
        /// </summary>
        internal static bool TryReadRootPartFlightId(ConfigNode vesselNode, out uint flightId)
        {
            flightId = 0u;
            if (vesselNode == null) return false;
            if (!int.TryParse(vesselNode.GetValue("root"), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int rootIndex))
            {
                return false;
            }
            ConfigNode[] partNodes = vesselNode.GetNodes("PART");
            if (partNodes == null || rootIndex < 0 || rootIndex >= partNodes.Length)
                return false;
            string uidStr = partNodes[rootIndex].GetValue("uid");
            return uidStr != null
                && uint.TryParse(uidStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out flightId)
                && flightId != 0u;
        }

        /// <summary>
        /// Pure: does <paramref name="vesselNode"/> hold a PART whose <c>uid</c> (the part's
        /// flightID, assigned per launch) is <paramref name="flightId"/>? False for a null node
        /// or a zero id.
        /// </summary>
        internal static bool ContainsPartFlightId(ConfigNode vesselNode, uint flightId)
        {
            if (vesselNode == null || flightId == 0u) return false;
            ConfigNode[] partNodes = vesselNode.GetNodes("PART");
            if (partNodes == null) return false;
            for (int i = 0; i < partNodes.Length; i++)
            {
                if (partNodes[i] != null
                    && uint.TryParse(partNodes[i].GetValue("uid"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out uint uid)
                    && uid == flightId)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Regenerate per-part identity fields (persistentId, flightID) on all PART sub-nodes.
        /// Two numbers stay as launched. <c>launchID</c>: stock reads it only to tell whether a
        /// ship is newer than a contract that asks for a new one
        /// (<c>VesselUtilities.VesselLaunchedAfterID</c>), and a returning ship is not.
        /// <c>mid</c> (<c>Part.missionID</c>): stock reads it to tell whether two ships left the
        /// pad together, and pays no Rendezvous, Docking, StationConstruction, BaseConstruction or
        /// crew transfer record between them. A part with no usable <c>mid</c> gets
        /// <paramref name="missionId"/>.
        /// Returns old→new persistentId mapping for robotics patching. (#234)
        /// When <paramref name="uidMap"/> is non-null it receives the old -> new part flightID
        /// (<c>uid</c>) mapping, for the dock records that name parts by flightID.
        /// Delegate injection allows pure unit testing without KSP runtime.
        /// </summary>
        internal static Dictionary<uint, uint> RegeneratePartIdentities(
            ConfigNode spawnNode,
            Func<uint> generatePersistentId,
            Func<uint> generateFlightId,
            uint missionId,
            Dictionary<uint, uint> uidMap = null)
        {
            var pidMap = new Dictionary<uint, uint>();
            if (spawnNode == null) return pidMap;

            string mid = missionId.ToString(CultureInfo.InvariantCulture);

            foreach (ConfigNode partNode in spawnNode.GetNodes("PART"))
            {
                // Track old→new persistentId for robotics reference patching
                string oldPidStr = partNode.GetValue("persistentId");
                if (oldPidStr != null
                    && uint.TryParse(oldPidStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint oldPid)
                    && oldPid != 0)
                {
                    uint newPid = generatePersistentId();
                    pidMap[oldPid] = newPid;
                    partNode.SetValue("persistentId", newPid.ToString(CultureInfo.InvariantCulture), true);
                }
                else
                {
                    // Part has no valid persistentId — assign a fresh one without mapping
                    uint newPid = generatePersistentId();
                    partNode.SetValue("persistentId", newPid.ToString(CultureInfo.InvariantCulture), true);
                }

                uint newUid = generateFlightId();
                if (uidMap != null
                    && uint.TryParse(partNode.GetValue("uid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint oldUid)
                    && oldUid != 0)
                    uidMap[oldUid] = newUid;
                partNode.SetValue("uid", newUid.ToString(CultureInfo.InvariantCulture), true);
                if (!uint.TryParse(partNode.GetValue("mid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint oldMid)
                    || oldMid == 0)
                    partNode.SetValue("mid", mid, true);
            }

            return pidMap;
        }

        /// <summary>The different mission numbers (<c>mid</c>) on the node's parts, in part order, for a
        /// log line ("4711", "4711,99", "none"). Pure.</summary>
        internal static string DescribeMissionNumbers(ConfigNode vesselNode)
        {
            var numbers = new List<string>();
            foreach (ConfigNode partNode in vesselNode.GetNodes("PART"))
            {
                string number = partNode.GetValue("mid");
                if (!string.IsNullOrEmpty(number) && !numbers.Contains(number))
                    numbers.Add(number);
            }
            return numbers.Count == 0 ? "none" : string.Join(",", numbers.ToArray());
        }

        /// <summary>The lowest and highest <c>launchID</c> on the node's parts, for a log line
        /// ("7", "7..9", "none"). Pure.</summary>
        internal static string DescribeLaunchNumbers(ConfigNode vesselNode)
        {
            uint low = uint.MaxValue, high = 0;
            foreach (ConfigNode partNode in vesselNode.GetNodes("PART"))
                if (uint.TryParse(partNode.GetValue("launchID"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out uint number))
                {
                    low = Math.Min(low, number);
                    high = Math.Max(high, number);
                }
            if (low > high)
                return "none";
            return low == high
                ? low.ToString(CultureInfo.InvariantCulture)
                : string.Format(CultureInfo.InvariantCulture, "{0}..{1}", low, high);
        }

        /// <summary>
        /// Remap part persistentId references in ModuleRoboticController (KAL-1000) ConfigNodes
        /// after per-part identity regeneration. Returns count of PIDs remapped. (#238)
        /// </summary>
        internal static int PatchRoboticsReferences(ConfigNode spawnNode, Dictionary<uint, uint> pidMap)
        {
            if (spawnNode == null || pidMap == null || pidMap.Count == 0) return 0;

            int remapCount = 0;
            foreach (ConfigNode partNode in spawnNode.GetNodes("PART"))
            {
                foreach (ConfigNode moduleNode in partNode.GetNodes("MODULE"))
                {
                    if (moduleNode.GetValue("name") != "ModuleRoboticController")
                        continue;

                    foreach (ConfigNode axesNode in moduleNode.GetNodes("CONTROLLEDAXES"))
                    {
                        foreach (ConfigNode axisNode in axesNode.GetNodes("AXIS"))
                        {
                            RemapPidValue(axisNode, "persistentId", pidMap, ref remapCount);
                            foreach (ConfigNode symNode in axisNode.GetNodes("SYMPARTS"))
                                RemapPidValue(symNode, "symPersistentId", pidMap, ref remapCount);
                        }
                    }

                    foreach (ConfigNode actionsNode in moduleNode.GetNodes("CONTROLLEDACTIONS"))
                    {
                        foreach (ConfigNode actionNode in actionsNode.GetNodes("ACTION"))
                        {
                            RemapPidValue(actionNode, "persistentId", pidMap, ref remapCount);
                        }
                    }
                }
            }
            return remapCount;
        }

        /// <summary>
        /// Carries regenerated part persistentIds (<paramref name="pidMap"/>: old -> new, from
        /// <see cref="RegeneratePartIdentities"/>) into the target of every strut and fuel line
        /// (<c>PARTDATA</c> <c>tpersID</c>). Stock <c>CompoundPart.onStartComplete</c> finds the
        /// target by <c>craftID</c> and <c>missionID</c>, and by this persistentId when the two
        /// parts are of different launches: a stale one leaves a strut between two docked modules
        /// loose. A zero value or one the map does not hold is left alone. Returns the values
        /// rewritten. Pure.
        /// </summary>
        internal static int RemapCompoundPartTargets(ConfigNode spawnNode, Dictionary<uint, uint> pidMap)
        {
            if (spawnNode == null || pidMap == null || pidMap.Count == 0) return 0;
            int count = 0;
            foreach (ConfigNode partNode in spawnNode.GetNodes("PART"))
                foreach (ConfigNode dataNode in partNode.GetNodes("PARTDATA"))
                    RemapPidValue(dataNode, "tpersID", pidMap, ref count);
            return count;
        }

        /// <summary>
        /// Carries regenerated part flightIDs (<paramref name="uidMap"/>: old -> new, from
        /// <see cref="RegeneratePartIdentities"/>) into every stock external command seat's
        /// <c>occupantID</c>. Stock <c>KerbalSeat.OnSave</c> writes the seated kerbal's part
        /// <c>flightID</c> there and <c>OnStart</c> resolves it through the vessel's
        /// flightID indexer, so a stale value loads the seat empty (Board offered again, the
        /// seat no longer a control source). A zero value or one the map does not hold is
        /// left alone. Returns the values rewritten. Pure.
        /// </summary>
        internal static int RemapSeatOccupantUids(ConfigNode spawnNode, Dictionary<uint, uint> uidMap)
        {
            if (spawnNode == null || uidMap == null || uidMap.Count == 0) return 0;
            int count = 0;
            foreach (ConfigNode partNode in spawnNode.GetNodes("PART"))
            {
                foreach (ConfigNode moduleNode in partNode.GetNodes("MODULE"))
                {
                    if (moduleNode.GetValue("name") != "KerbalSeat")
                        continue;
                    string raw = moduleNode.GetValue("occupantID");
                    if (raw == null
                        || !uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint oldUid)
                        || oldUid == 0u)
                        continue;
                    RemapPidValue(moduleNode, "occupantID", uidMap, ref count);
                }
            }
            return count;
        }

        /// <summary>
        /// Carries regenerated part flightIDs (<paramref name="uidMap"/>: old -> new) into the
        /// <c>container</c> value of every <c>ScienceData</c> node a part module saves (stock
        /// <c>ScienceData.Save</c> writes the holding part's <c>flightID</c> there, and
        /// <c>ModuleDataTransmitter.ReturnDataToContainer</c> looks the part up by it: with a
        /// stale value an aborted transmission of a spawned vessel's data finds no part and the
        /// data is lost). A value the map does not hold is left alone. Returns the values
        /// rewritten. Pure.
        /// </summary>
        internal static int RemapScienceDataContainerUids(ConfigNode spawnNode, Dictionary<uint, uint> uidMap)
        {
            if (spawnNode == null || uidMap == null || uidMap.Count == 0) return 0;
            int count = 0;
            foreach (ConfigNode partNode in spawnNode.GetNodes("PART"))
                foreach (ConfigNode moduleNode in partNode.GetNodes("MODULE"))
                    foreach (ConfigNode dataNode in moduleNode.GetNodes("ScienceData"))
                        RemapPidValue(dataNode, "container", uidMap, ref count);
            return count;
        }

        /// <summary>The KIU Pack's landing hook and recovery net (plugin KIUNetRecovery, source read,
        /// commit 7466cc9).</summary>
        internal const string NetHookModuleName = "LHZHookProbe";
        internal const string NetControllerModuleName = "LHZNetController";

        /// <summary>
        /// Carries regenerated part ids into a booster caught in the KIU Pack's recovery net. The hook
        /// that holds it names the net's part by <c>persistentId</c> and the roots of both former ships
        /// by <c>flightID</c>; the net names the hooks on its ropes by <c>persistentId</c>, in lists.
        /// With stale ones the net finds no caught booster and its release does nothing. A value the
        /// maps do not hold is left alone. Returns the values rewritten. Pure.
        /// </summary>
        internal static int RemapNetRecoveryIds(
            ConfigNode spawnNode, Dictionary<uint, uint> pidMap, Dictionary<uint, uint> uidMap)
        {
            if (spawnNode == null || pidMap == null || uidMap == null) return 0;
            int count = 0;
            foreach (ConfigNode partNode in spawnNode.GetNodes("PART"))
                foreach (ConfigNode moduleNode in partNode.GetNodes("MODULE"))
                {
                    string name = moduleNode.GetValue("name");
                    if (name == NetHookModuleName)
                    {
                        RemapPidValue(moduleNode, "receiverId", pidMap, ref count);
                        RemapPidValue(moduleNode, "sourceRootFlightId", uidMap, ref count);
                        RemapPidValue(moduleNode, "receiverRootFlightId", uidMap, ref count);
                    }
                    else if (name == NetControllerModuleName)
                    {
                        RemapPidList(moduleNode, "hookRopePairs", pidMap, ref count);
                        RemapPidList(moduleNode, "animatedExtraHookIds", pidMap, ref count);
                    }
                }
            return count;
        }

        // "id,id" or "id:rest,id:rest".
        private static void RemapPidList(ConfigNode node, string key, Dictionary<uint, uint> pidMap, ref int count)
        {
            string text = node.GetValue(key);
            if (string.IsNullOrEmpty(text)) return;
            string[] entries = text.Split(',');
            int before = count;
            for (int i = 0; i < entries.Length; i++)
            {
                int end = entries[i].IndexOf(':');
                string id = end < 0 ? entries[i] : entries[i].Substring(0, end);
                if (!uint.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint oldPid)
                    || !pidMap.TryGetValue(oldPid, out uint newPid)) continue;
                entries[i] = newPid.ToString(CultureInfo.InvariantCulture) + (end < 0 ? "" : entries[i].Substring(end));
                count++;
            }
            if (count > before) node.SetValue(key, string.Join(",", entries), true);
        }

        private static void RemapPidValue(ConfigNode node, string key,
            Dictionary<uint, uint> pidMap, ref int count)
        {
            string val = node.GetValue(key);
            if (val != null
                && uint.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint oldPid)
                && pidMap.TryGetValue(oldPid, out uint newPid))
            {
                node.SetValue(key, newPid.ToString(CultureInfo.InvariantCulture), true);
                count++;
            }
        }

        /// <summary>
        /// Pure summary line for <see cref="VesselSpawner.RemoveDuplicateCrewFromSnapshot"/>: states how
        /// many of the snapshot's seats were vacated and, when ALL of them were, says so
        /// explicitly. The all-empty case is the one worth a named line - the materialized
        /// craft arrives crewless, which looks like a Parsek bug from the outside and is
        /// actually the correct answer (every recorded kerbal is aboard something else that
        /// is still flying). Extracted so the wording is unit-testable without a live scene.
        /// </summary>
        internal static string DescribeCrewDedupOutcome(int snapshotCrewCount, int removedCount)
        {
            int remaining = snapshotCrewCount - removedCount;
            if (remaining < 0) remaining = 0;
            string tail = removedCount > 0 && remaining == 0
                ? " — vessel materializes with EVERY seat empty (all recorded crew are aboard other live vessels)"
                : "";
            return $"Crew dedup: removed {removedCount} of {snapshotCrewCount} snapshot crew, " +
                $"{remaining} seat(s) still filled{tail}";
        }

        /// <summary>
        /// Pure decision: given a set of crew in a snapshot and a set of crew already
        /// on loaded vessels, returns the names that would be duplicated.
        /// Extracted for testability.
        /// </summary>
        internal static HashSet<string> FindDuplicateCrew(
            List<string> snapshotCrew, HashSet<string> existingCrew)
        {
            var duplicates = new HashSet<string>();
            if (snapshotCrew == null || existingCrew == null) return duplicates;

            foreach (string name in snapshotCrew)
            {
                if (!string.IsNullOrEmpty(name) && existingCrew.Contains(name))
                    duplicates.Add(name);
            }
            return duplicates;
        }

        public static void RemoveSpecificCrewFromSnapshot(ConfigNode snapshot, HashSet<string> crewNames)
        {
            if (snapshot == null || crewNames == null || crewNames.Count == 0)
            {
                ParsekLog.VerboseRateLimited("Spawner", "remove-specific-crew-skipped",
                    "RemoveSpecificCrewFromSnapshot skipped due to missing snapshot or crew set", 5.0);
                return;
            }

            foreach (ConfigNode partNode in snapshot.GetNodes("PART"))
            {
                var names = partNode.GetValues("crew");
                if (names.Length == 0) continue;

                var keep = new List<string>();
                bool removedAny = false;
                foreach (string name in names)
                {
                    if (crewNames.Contains(name))
                    {
                        removedAny = true;
                        ParsekLog.Info("Spawner", $"Removed EVA'd crew '{name}' from vessel snapshot");
                    }
                    else
                    {
                        keep.Add(name);
                    }
                }

                if (removedAny)
                {
                    partNode.RemoveValues("crew");
                    foreach (string name in keep)
                        partNode.AddValue("crew", name);
                }
            }
        }

        /// <summary>
        /// Pure decision: determines the corrected situation string when the snapshot's
        /// situation is unsafe (FLYING/SUB_ORBITAL) but the terminal state indicates the
        /// vessel safely reached a stable state. Returns the corrected situation string, or
        /// null if no correction is needed.
        ///
        /// Bug #169: EVA vessels captured with sit=FLYING but terminal state Landed are
        /// destroyed by KSP's on-rails atmospheric pressure check when spawned outside
        /// physics range. The snapshot's sit field must be corrected to match the terminal
        /// state before spawning. Also handles Orbiting: vessels captured during ascent
        /// (FLYING) that achieved orbit.
        /// </summary>
        internal static string ComputeCorrectedSituation(string snapshotSit, TerminalState? terminalState)
        {
            if (string.IsNullOrEmpty(snapshotSit))
                return null;

            bool isUnsafe = snapshotSit.Equals("FLYING", StringComparison.OrdinalIgnoreCase)
                         || snapshotSit.Equals("SUB_ORBITAL", StringComparison.OrdinalIgnoreCase);
            if (!isUnsafe)
                return null;

            if (!terminalState.HasValue)
                return null;

            switch (terminalState.Value)
            {
                case TerminalState.Landed:
                    return "LANDED";
                case TerminalState.Splashed:
                    return "SPLASHED";
                case TerminalState.Orbiting:
                    return "ORBITING";
                default:
                    return null;
            }
        }

        /// <summary>
        /// Corrects the snapshot's situation field if it is FLYING/SUB_ORBITAL but the
        /// terminal state indicates the vessel safely reached a stable state (Landed/Splashed/Orbiting).
        /// Modifies the snapshot in-place. Returns true if a correction was applied.
        /// Bug #169: prevents KSP's on-rails pressure check from destroying spawned vessels.
        /// </summary>
        internal static bool CorrectUnsafeSnapshotSituation(ConfigNode snapshot, TerminalState? terminalState)
        {
            if (snapshot == null)
                return false;

            string currentSit = snapshot.GetValue("sit");
            string corrected = ComputeCorrectedSituation(currentSit, terminalState);
            if (corrected == null)
                return false;

            ApplySituationToNode(snapshot, corrected);
            NormalizeCorrectedSituationLocationFields(snapshot);
            ParsekLog.Info("Spawner",
                $"Corrected unsafe snapshot situation: {currentSit} -> {corrected} " +
                $"(terminal={terminalState}) — prevents on-rails pressure destruction (#169)");
            return true;
        }

        private static void NormalizeCorrectedSituationLocationFields(ConfigNode snapshot)
        {
            if (snapshot == null)
                return;

            snapshot.SetValue("landedAt", string.Empty, true);
            snapshot.SetValue("displaylandedAt", string.Empty, true);
        }

        /// <summary>
        /// Strips ALL crew from a vessel snapshot. Removes crew values from PART
        /// nodes and resets the crewAssignment field. Returns the number of crew removed.
        /// Modifies the snapshot in-place. (#114)
        /// </summary>
        internal static int StripAllCrewFromSnapshot(ConfigNode snapshot)
        {
            if (snapshot == null) return 0;

            int removedCount = 0;
            foreach (ConfigNode partNode in snapshot.GetNodes("PART"))
            {
                var crewNames = partNode.GetValues("crew");
                if (crewNames.Length > 0)
                {
                    for (int c = 0; c < crewNames.Length; c++)
                    {
                        ParsekLog.Verbose("Spawner",
                            $"StripAllCrewFromSnapshot: removing '{crewNames[c]}'");
                    }
                    removedCount += crewNames.Length;
                    partNode.RemoveValues("crew");
                }
            }
            return removedCount;
        }

        /// <summary>
        /// Pure decision: should a spawn be blocked because all crew in the snapshot are dead?
        /// Returns true when every crew member listed in the snapshot is in the dead names set.
        /// A vessel with no crew at all returns false (crewless vessels can spawn).
        /// Extracted for testability. (#170)
        /// </summary>
        /// <param name="crewNamesInSnapshot">Crew names from the vessel snapshot PART nodes.</param>
        /// <param name="deadCrewNames">Set of crew names known to be dead/missing.</param>
        internal static bool ShouldBlockSpawnForDeadCrew(
            List<string> crewNamesInSnapshot, HashSet<string> deadCrewNames)
        {
            if (crewNamesInSnapshot == null || crewNamesInSnapshot.Count == 0)
            {
                ParsekLog.Verbose("Spawner", "ShouldBlockSpawnForDeadCrew: no crew in snapshot — not blocking");
                return false;
            }

            if (deadCrewNames == null || deadCrewNames.Count == 0)
            {
                ParsekLog.Verbose("Spawner",
                    $"ShouldBlockSpawnForDeadCrew: no dead crew — not blocking ({crewNamesInSnapshot.Count} crew alive)");
                return false;
            }

            int deadCount = 0;
            for (int i = 0; i < crewNamesInSnapshot.Count; i++)
            {
                if (deadCrewNames.Contains(crewNamesInSnapshot[i]))
                    deadCount++;
            }

            bool allDead = deadCount == crewNamesInSnapshot.Count;

            ParsekLog.Verbose("Spawner",
                $"ShouldBlockSpawnForDeadCrew: {deadCount}/{crewNamesInSnapshot.Count} crew dead — " +
                (allDead ? "blocking spawn (all crew dead)" : "allowing spawn (some crew alive)"));

            return allDead;
        }

        /// <summary>
        /// Extracts all crew names from a vessel snapshot's PART nodes.
        /// Returns an empty list if the snapshot is null or has no crew.
        /// </summary>
        internal static List<string> ExtractCrewNamesFromSnapshot(ConfigNode snapshot)
        {
            var names = new List<string>();
            if (snapshot == null) return names;

            foreach (ConfigNode partNode in snapshot.GetNodes("PART"))
            {
                var crewNames = partNode.GetValues("crew");
                for (int i = 0; i < crewNames.Length; i++)
                {
                    if (!string.IsNullOrEmpty(crewNames[i]))
                        names.Add(crewNames[i]);
                }
            }
            return names;
        }

        /// <summary>
        /// True when the vessel a snapshot describes cannot be controlled directly by the
        /// player: it is not an EVA kerbal, no part carries a command module
        /// (<c>ModuleCommand</c>, crewed pod or probe core; <c>KerbalEVA</c>), and no
        /// kerbal sits anywhere aboard (a kerbal in an external seat, or in a modded pod
        /// whose command module is a subclass). Deployed ground science (the Experiment
        /// Control Station, the experiments and their solar panels), other placed ground
        /// parts, dropped parts and flags all answer true. A missing snapshot or one with
        /// no PART node answers false: nothing proves the vessel uncontrollable.
        /// <paramref name="why"/> names the matched rule or the miss (<c>no-snapshot</c>,
        /// <c>eva</c>, <c>no-parts</c>, <c>command-part</c>, <c>crewed</c>,
        /// <c>no-command-part type=X</c>).
        /// </summary>
        internal static bool IsUncontrollableSnapshot(ConfigNode vesselSnapshot, out string why)
        {
            if (vesselSnapshot == null)
            {
                why = "no-snapshot";
                return false;
            }
            string type = vesselSnapshot.GetValue("type");
            string trimmedType = string.IsNullOrEmpty(type) ? "" : type.Trim();
            if (string.Equals(trimmedType, "EVA", StringComparison.OrdinalIgnoreCase))
            {
                why = "eva";
                return false;
            }
            ConfigNode[] parts = vesselSnapshot.GetNodes("PART");
            if (parts == null || parts.Length == 0)
            {
                why = "no-parts";
                return false;
            }
            bool crewed = false;
            for (int i = 0; i < parts.Length; i++)
            {
                ConfigNode[] modules = parts[i].GetNodes("MODULE");
                for (int m = 0; m < modules.Length; m++)
                {
                    string name = modules[m].GetValue("name");
                    if (string.Equals(name, "ModuleCommand", StringComparison.Ordinal)
                        || string.Equals(name, "KerbalEVA", StringComparison.Ordinal))
                    {
                        why = "command-part";
                        return false;
                    }
                }
                if (!crewed)
                {
                    string[] crew = parts[i].GetValues("crew");
                    for (int c = 0; c < crew.Length; c++)
                    {
                        if (!string.IsNullOrEmpty(crew[c])) { crewed = true; break; }
                    }
                }
            }
            if (crewed)
            {
                why = "crewed";
                return false;
            }
            why = "no-command-part type=" + (trimmedType.Length > 0 ? trimmedType : "(none)");
            return true;
        }

        /// <summary>One crew name a spawn snapshot needs that the roster lacks.</summary>
        internal struct MissingCrewEntry
        {
            public string Name;
            /// <summary>The timeline says he rode as a tourist: re-create him as one.</summary>
            public bool AsTourist;
        }

        /// <summary>
        /// The crew names of <paramref name="snapshot"/> that <paramref name="isInRoster"/>
        /// does not know, each once, in snapshot order, with whether
        /// <paramref name="hasTouristEvidence"/> says he rode as a tourist. Pure.
        /// </summary>
        internal static List<MissingCrewEntry> PlanMissingCrew(
            ConfigNode snapshot, Func<string, bool> isInRoster, Func<string, bool> hasTouristEvidence)
        {
            var result = new List<MissingCrewEntry>();
            if (snapshot == null || isInRoster == null) return result;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigNode partNode in snapshot.GetNodes("PART"))
            {
                foreach (string name in partNode.GetValues("crew"))
                {
                    if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                    if (isInRoster(name)) continue;
                    result.Add(new MissingCrewEntry
                    {
                        Name = name,
                        AsTourist = hasTouristEvidence != null && hasTouristEvidence(name)
                    });
                }
            }
            return result;
        }

        internal static bool IsLandedLikeSnapshot(ConfigNode snapshot)
        {
            if (snapshot == null) return false;

            string sit = snapshot.GetValue("sit") ?? string.Empty;
            if (sit.Equals("LANDED", StringComparison.OrdinalIgnoreCase) ||
                sit.Equals("PRELAUNCH", StringComparison.OrdinalIgnoreCase) ||
                sit.Equals("SPLASHED", StringComparison.OrdinalIgnoreCase))
                return true;

            if (TryGetSnapshotBool(snapshot, "landed", out bool landed) && landed)
                return true;
            if (TryGetSnapshotBool(snapshot, "splashed", out bool splashed) && splashed)
                return true;

            return false;
        }

        private static bool TryGetSnapshotBool(ConfigNode node, string key, out bool value)
        {
            value = false;
            if (node == null) return false;
            string raw = node.GetValue(key);
            return bool.TryParse(raw, out value);
        }

        internal static bool TryGetSnapshotDouble(ConfigNode node, string key, out double value)
        {
            value = 0.0;
            if (node == null) return false;
            string raw = node.GetValue(key);
            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>
        /// Pure decision: determine vessel situation string from altitude, water presence,
        /// speed, and orbital speed. Used by SpawnAtPosition.
        /// 4-way classifier: returns SPLASHED | LANDED | ORBITING | FLYING (never SUB_ORBITAL —
        /// that's handled upstream by `ComputeCorrectedSituation` reading the stored snapshot sit).
        ///
        /// NOTE: there are currently three layers of situation correction applied before a
        /// spawn: (1) <see cref="ComputeCorrectedSituation"/> in `PrepareSnapshotForSpawn`
        /// rewrites the snapshot's `sit` field based on the stored situation, (2) this
        /// method ignores the corrected `snapshot.sit` and classifies fresh from
        /// altitude+velocity, (3) <see cref="OverrideSituationFromTerminalState"/> then
        /// overrides FLYING based on the recording's terminal state. The triple layering
        /// is historical — a cleanup PR could replace this method with "read corrected
        /// snapshot.sit first, fall through to altitude/velocity classifier only if still
        /// FLYING/SUB_ORBITAL" for a cleaner invariant. Tracked under the #264 follow-ups
        /// in docs/dev/todo-and-known-bugs.md.
        /// </summary>
        internal static string DetermineSituation(double alt, bool overWater, double speed, double orbitalSpeed)
        {
            if (alt <= 0 && overWater)
                return "SPLASHED";
            if (alt <= 0)
                return "LANDED";
            if (speed > orbitalSpeed * 0.9)
                return "ORBITING";
            return "FLYING";
        }

        /// <summary>
        /// Pure decision: override a FLYING situation to match the recording's terminal state.
        /// Returns the overridden situation string, or the input unchanged if no override applies.
        ///
        /// When DetermineSituation returns FLYING (alt &gt; 0, speed &lt; 0.9*orbitalSpeed), the
        /// classifier can't tell whether the vessel was flying, walking (EVA), or stationary.
        /// The recording's TerminalStateValue holds the authoritative answer. This override
        /// was originally added for Orbiting/Docked terminals (#176) to prevent on-rails
        /// pressure destruction; #264 extended it to Landed/Splashed for EVA kerbals walking
        /// at alt &gt; 0, which would otherwise hit the OrbitDriver updateMode=UPDATE stale-orbit
        /// bug on the first physics frame after load.
        ///
        /// Only fires when input is FLYING — if the classifier returned ORBITING due to high
        /// speed, we trust that signal over a potentially stale terminal state (a fast-moving
        /// vessel should not be forced into LANDED just because the recording ended with
        /// Landed; that indicates data inconsistency and the safer path is orbital spawn).
        /// </summary>
        internal static string OverrideSituationFromTerminalState(string sit, TerminalState? terminalState)
        {
            if (sit != "FLYING" || !terminalState.HasValue)
                return sit;

            switch (terminalState.Value)
            {
                case TerminalState.Orbiting:
                case TerminalState.Docked:
                    return "ORBITING";
                case TerminalState.Landed:
                    return "LANDED";
                case TerminalState.Splashed:
                    return "SPLASHED";
                default:
                    return sit;
            }
        }

        /// <summary>
        /// Pure: stock's in-space situation for a vessel spawned on an orbit, the rule
        /// <c>Vessel.updateSituation</c> applies once the vessel is out of the atmosphere
        /// (decompiled KSP 1.12.5): a closed orbit inside the sphere of influence whose
        /// periapsis is below the atmosphere top (the surface on an airless body) is
        /// SUB_ORBITAL, not ORBITING. A packed vessel is not re-classified before the next
        /// save, so a spawn that writes ORBITING for such an orbit would save a situation the
        /// live game never shows (todo REPLAY-ORBITING-DEBRIS-NOT-RESTORED, lane RFF-1: save 5's
        /// stage on a 55 x 363 km Kerbin orbit is SUB_ORBITAL in stock). Only ORBITING is
        /// demoted; every other situation is returned unchanged.
        /// </summary>
        internal static string ClassifyStockOrbitalSituation(
            string sit,
            double eccentricity,
            double periapsisAltitude,
            double apoapsisRadius,
            double sphereOfInfluence,
            bool bodyHasAtmosphere,
            double atmosphereDepth)
        {
            if (sit != "ORBITING")
                return sit;
            if (double.IsNaN(eccentricity) || double.IsNaN(periapsisAltitude) || double.IsNaN(apoapsisRadius))
                return sit;
            if (eccentricity >= 1.0 || !(apoapsisRadius < sphereOfInfluence))
                return sit;
            double floor = bodyHasAtmosphere ? atmosphereDepth : 0.0;
            return periapsisAltitude < floor ? "SUB_ORBITAL" : sit;
        }

        /// <summary>
        /// Apply a situation string and its corresponding landed/splashed flags to a spawn node.
        /// </summary>
        internal static void ApplySituationToNode(ConfigNode spawnNode, string sit)
        {
            bool landed = sit == "LANDED";
            bool splashed = sit == "SPLASHED";
            spawnNode.SetValue("landed", landed ? "True" : "False", true);
            spawnNode.SetValue("splashed", splashed ? "True" : "False", true);
            spawnNode.SetValue("sit", sit, true);
        }

        /// <summary>
        /// Pure decision: is this spawn situation string a landed-like surface state
        /// (LANDED / SPLASHED)? Used by SpawnAtPosition to decide whether a non-finite
        /// reseeded orbit may be substituted with the canonical surface orbit tuple.
        /// </summary>
        internal static bool IsLandedLikeSituation(string situation)
        {
            if (string.IsNullOrEmpty(situation)) return false;
            return situation.Equals("LANDED", StringComparison.OrdinalIgnoreCase)
                || situation.Equals("SPLASHED", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Snapshot marker written by <see cref="OverrideSnapshotPosition(ConfigNode,double,double,double,int,string,string,Quaternion?,Quaternion?,string)"/>:
        /// the snapshot's lat/lon/alt were deliberately rewritten by Parsek's spawn
        /// position resolution (endpoint override, collision walkback, terminal orbit
        /// propagation). The degraded-fallback repair
        /// (<see cref="VesselSpawner.TryRepairSnapshotBodyProvenance"/>) honors this stamp and keeps
        /// the deliberate coordinates instead of clobbering them back to the recorded
        /// endpoint. Lifecycle: within-spawn-attempt marker only. It never reaches
        /// persistent.sfs (stripped from every spawn copy before ProtoVessel load via
        /// <see cref="StripDeliberatePositionOverrideStamp"/>), and it is stripped from
        /// the durable rec.VesselSnapshot at spawn resolution
        /// (<see cref="VesselSpawner.StripDeliberatePositionOverrideStampFromRecording"/>) so it
        /// cannot ride a dirty &lt;id&gt;_vessel.craft sidecar save across sessions.
        /// </summary>
        internal const string DeliberatePositionOverrideKey = "parsekDeliberatePosOverride";

        /// <summary>
        /// Real-vessel spawn consumes format-v0 surface-relative recording data. `VESSEL.rot`
        /// is ProtoVessel.rotation and KSP loads it into vesselRef.srfRelRotation, so keep
        /// it in the recorded surface-relative frame. Do not compose bodyTransform here;
        /// that conversion is only for assigning live Transform.rotation.
        /// </summary>
        internal static Quaternion ComputeProtoVesselSpawnRotationFromSurfaceRelative(
            Quaternion surfaceRelativeRotation)
        {
            return TrajectoryMath.SanitizeQuaternion(surfaceRelativeRotation);
        }

        internal static Quaternion ApplyProtoVesselSpawnRotationToNode(
            ConfigNode vesselNode,
            string bodyName,
            Quaternion? bodyRotation,
            Quaternion surfaceRelativeRotation,
            string context)
        {
            Quaternion protoVesselRotation =
                ComputeProtoVesselSpawnRotationFromSurfaceRelative(surfaceRelativeRotation);
            vesselNode?.SetValue("rot", KSPUtil.WriteQuaternion(protoVesselRotation), true);

            ParsekLog.Verbose("Spawner",
                $"Spawn rotation prep ({context}): body={bodyName ?? "?"} " +
                "frame=surface-relative(format-v0) -> ProtoVessel.rot " +
                "(KSP loads as vessel.srfRelRotation; no body multiply) " +
                $"srfRel={KSPUtil.WriteQuaternion(surfaceRelativeRotation)} " +
                $"bodyRot={(bodyRotation.HasValue ? KSPUtil.WriteQuaternion(bodyRotation.Value) : "(unavailable)")} " +
                $"rot={KSPUtil.WriteQuaternion(protoVesselRotation)}");

            return protoVesselRotation;
        }

        internal static bool TryApplySpawnRotationFromSurfaceRelative(
            ConfigNode vesselNode,
            string bodyName,
            Quaternion? bodyRotation,
            Quaternion? surfaceRelativeRotation,
            string context)
        {
            if (vesselNode == null || !surfaceRelativeRotation.HasValue)
                return false;

            ApplyProtoVesselSpawnRotationToNode(
                vesselNode,
                bodyName,
                bodyRotation,
                surfaceRelativeRotation.Value,
                context);
            return true;
        }

        internal static bool TryApplySpawnRotationFromSurfaceRelative(
            ConfigNode vesselNode,
            CelestialBody body,
            Quaternion? surfaceRelativeRotation,
            string context)
        {
            Quaternion? bodyRotation = body != null && body.bodyTransform != null
                ? (Quaternion?)body.bodyTransform.rotation
                : null;
            return TryApplySpawnRotationFromSurfaceRelative(
                vesselNode,
                body?.name,
                bodyRotation,
                surfaceRelativeRotation,
                context);
        }

        /// <summary>
        /// Overrides the snapshot's lat/lon/alt with the given endpoint coordinates.
        /// Optionally overrides rotation from the last trajectory point so the vessel
        /// spawns in its near-landing orientation rather than the mid-flight snapshot orientation.
        /// Modifies the snapshot in-place.
        /// </summary>
        internal static void OverrideSnapshotPosition(ConfigNode snapshot,
            double lat, double lon, double alt, int index, string vesselName,
            CelestialBody rotationBody = null,
            Quaternion? surfaceRelativeRotation = null,
            string rotationSource = null)
        {
            Quaternion? bodyRotation = rotationBody != null && rotationBody.bodyTransform != null
                ? (Quaternion?)rotationBody.bodyTransform.rotation
                : null;
            OverrideSnapshotPosition(
                snapshot,
                lat, lon, alt, index, vesselName,
                rotationBody?.name,
                bodyRotation,
                surfaceRelativeRotation,
                rotationSource);
        }

        internal static void OverrideSnapshotPosition(ConfigNode snapshot,
            double lat, double lon, double alt, int index, string vesselName,
            string rotationBodyName,
            Quaternion? rotationBodyRotation,
            Quaternion? surfaceRelativeRotation,
            string rotationSource = null)
        {
            if (snapshot == null) return;

            string oldAlt = snapshot.GetValue("alt") ?? "?";

            snapshot.SetValue("lat", lat.ToString("R", CultureInfo.InvariantCulture), true);
            snapshot.SetValue("lon", lon.ToString("R", CultureInfo.InvariantCulture), true);
            snapshot.SetValue("alt", alt.ToString("R", CultureInfo.InvariantCulture), true);
            // Stamp the deliberate override so the degraded-fallback repair
            // (TryRepairSnapshotBodyProvenance) does not clobber a walkback/endpoint
            // correction back to the raw recorded endpoint. Within-spawn-attempt
            // marker: stripped from spawn copies before every ProtoVessel load (never
            // reaches persistent.sfs) and from the durable rec.VesselSnapshot at spawn
            // resolution (never rides the _vessel.craft sidecar across sessions).
            snapshot.SetValue(DeliberatePositionOverrideKey, "True", true);

            bool rotationRequested = surfaceRelativeRotation.HasValue;
            string rotationContext = $"Snapshot override #{index} ({vesselName})";
            if (!string.IsNullOrEmpty(rotationSource))
                rotationContext += $", source={rotationSource}";
            bool rotationUpdated = TryApplySpawnRotationFromSurfaceRelative(
                snapshot,
                rotationBodyName,
                rotationBodyRotation,
                surfaceRelativeRotation,
                rotationContext);

            ParsekLog.Info("Spawner",
                $"Snapshot position override for #{index} ({vesselName}): " +
                $"alt {oldAlt} → {alt.ToString("R", CultureInfo.InvariantCulture)}" +
                (rotationUpdated
                    ? $" (rot updated from surface-relative frame{(!string.IsNullOrEmpty(rotationSource) ? $", source={rotationSource}" : "")})"
                    : rotationRequested ? " (rot unchanged)" : "") +
                " [deliberate-override stamped]");
        }

        /// <summary>
        /// True when the snapshot carries the deliberate position-override stamp
        /// written by <see cref="OverrideSnapshotPosition(ConfigNode,double,double,double,int,string,string,Quaternion?,Quaternion?,string)"/>.
        /// </summary>
        internal static bool HasDeliberatePositionOverrideStamp(ConfigNode snapshot)
        {
            return snapshot != null
                && string.Equals(
                    snapshot.GetValue(DeliberatePositionOverrideKey),
                    "True",
                    StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Removes the deliberate position-override stamp from a spawn copy so the
        /// Parsek-internal marker never rides a ProtoVessel load into KSP save files.
        /// Tolerant of the key being absent. Returns true when a stamp was removed.
        /// </summary>
        internal static bool StripDeliberatePositionOverrideStamp(ConfigNode snapshot, string logContext)
        {
            if (snapshot == null || !snapshot.HasValue(DeliberatePositionOverrideKey))
                return false;

            snapshot.RemoveValue(DeliberatePositionOverrideKey);
            ParsekLog.Verbose("Spawner",
                $"Stripped deliberate position-override stamp for {logContext ?? "(unknown)"} " +
                "(pre-ProtoVessel-load hygiene)");
            return true;
        }

        /// <summary>
        /// Strips ladder-grab animation state from EVA kerbal snapshots.
        /// KSP's KerbalEVA FSM stores the current state in MODULE data. If the snapshot
        /// was captured while the kerbal was on a ladder (e.g., at EVA start), the spawned
        /// kerbal initializes in ladder mode even when far from any ladder. KSP then
        /// blocks all saves with "There are Kerbals on a ladder. Cannot save."
        /// This clears the ladder state so the kerbal spawns idle on the ground.
        /// Modifies the snapshot in-place. (#175 follow-up)
        /// </summary>
        internal static void StripEvaLadderState(ConfigNode snapshot, int index, string vesselName)
        {
            if (snapshot == null) return;

            foreach (ConfigNode partNode in snapshot.GetNodes("PART"))
            {
                foreach (ConfigNode moduleNode in partNode.GetNodes("MODULE"))
                {
                    string moduleName = moduleNode.GetValue("name");
                    if (moduleName != "KerbalEVA" && moduleName != "KerbalEVAFlight")
                        continue;

                    // Check and clear ladder-related FSM state. Real KerbalEVA states
                    // are st_idle_gr / st_idle_fl / st_swim_idle — picked at runtime
                    // by KerbalEVA.StartEVA based on situation. Writing a literal
                    // "idle" produces an unknown-state exception (caught by KSP, falls
                    // back to SurfaceContact-driven default). Removing the value lets
                    // the FSM initialize fresh with the correct state name (#264 follow-up).
                    string currentState = moduleNode.GetValue("state");
                    if (currentState != null && currentState.IndexOf("ladder", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        moduleNode.RemoveValue("state");
                        ParsekLog.Info("Spawner",
                            $"EVA ladder state stripped for #{index} ({vesselName}): '{currentState}' → (removed; KSP will reinitialize)");
                    }

                    // Also clear any ladder-related boolean flags
                    string onLadder = moduleNode.GetValue("OnALadder");
                    if (onLadder != null && onLadder.ToLowerInvariant() == "true")
                    {
                        moduleNode.SetValue("OnALadder", "False", true);
                        ParsekLog.Verbose("Spawner",
                            $"EVA OnALadder flag cleared for #{index} ({vesselName})");
                    }
                }
            }
        }

        internal static int CountSnapshotParts(ConfigNode snapshot)
        {
            return snapshot?.GetNodes("PART")?.Length ?? 0;
        }

        /// <summary>
        /// Pure: true for the snapshot of a kerbal on EVA (every part is a kerbal). Read from the
        /// snapshot, not from the recording's <c>EvaCrewName</c>, which is empty when the
        /// recording started with the kerbal already outside. A ship with a kerbal in an external
        /// seat has other parts and is not one.
        /// </summary>
        internal static bool IsEvaVesselSnapshot(ConfigNode snapshot)
        {
            ConfigNode[] parts = snapshot?.GetNodes("PART");
            if (parts == null || parts.Length == 0)
                return false;
            for (int i = 0; i < parts.Length; i++)
            {
                string name = parts[i].GetValue("name");
                if (name == null || !name.StartsWith("kerbalEVA", StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Pure: true for the snapshot of an EVA kerbal vessel
        /// (<see cref="IsEvaVesselSnapshot"/>) with no kerbal left in it. Such a vessel must
        /// never be loaded: stock <c>ProtoPartSnapshot.Load</c> and <c>KerbalEVA.OnStart</c> read
        /// the first crew member without a check.
        /// </summary>
        internal static bool IsCrewlessEvaSnapshot(ConfigNode snapshot)
        {
            if (!IsEvaVesselSnapshot(snapshot))
                return false;
            foreach (ConfigNode part in snapshot.GetNodes("PART"))
                foreach (string crew in part.GetValues("crew"))
                    if (!string.IsNullOrEmpty(crew))
                        return false;
            return true;
        }

        internal static bool TryValidateSnapshotHasParts(ConfigNode snapshot, out string reason)
        {
            reason = null;
            ConfigNode[] partNodes = snapshot?.GetNodes("PART");
            if (partNodes == null || partNodes.Length == 0)
            {
                reason = "snapshot contains no PART subnodes";
                return false;
            }

            return true;
        }

        internal static bool TryValidateFiniteMaterializationMetadata(ConfigNode snapshot, out string reason)
        {
            reason = null;
            if (!TryGetFiniteRequiredSnapshotDouble(snapshot, "lat", "surface", out reason)
                || !TryGetFiniteRequiredSnapshotDouble(snapshot, "lon", "surface", out reason)
                || !TryGetFiniteRequiredSnapshotDouble(snapshot, "alt", "surface", out reason))
            {
                return false;
            }

            if (snapshot != null && snapshot.HasValue("hgt")
                && !TryGetFiniteRequiredSnapshotDouble(snapshot, "hgt", "surface", out reason))
            {
                return false;
            }

            if (!TryValidateFiniteTextVector(snapshot, "nrm", "surface", out reason)
                || !TryValidateFiniteTextVector(snapshot, "rot", "surface", out reason)
                || !TryValidateFiniteTextVector(snapshot, "CoM", "surface", out reason))
            {
                return false;
            }

            return TryValidateFiniteOrbitMetadata(snapshot, out reason);
        }

        internal static bool TryValidateFiniteOrbitMetadata(ConfigNode snapshot, out string reason)
        {
            reason = null;
            ConfigNode orbitNode = snapshot?.GetNode("ORBIT");
            if (orbitNode == null)
            {
                reason = "snapshot is missing ORBIT metadata";
                return false;
            }

            string[] orbitKeys = { "SMA", "ECC", "INC", "LPE", "LAN", "MNA", "EPH" };
            for (int i = 0; i < orbitKeys.Length; i++)
            {
                if (!TryGetFiniteRequiredSnapshotDouble(orbitNode, orbitKeys[i], "orbit", out reason))
                    return false;
            }

            string rawRef = orbitNode.GetValue("REF");
            if (!int.TryParse(rawRef, NumberStyles.Integer, CultureInfo.InvariantCulture, out int refIndex)
                || refIndex < 0)
            {
                reason = $"orbit metadata 'REF' is missing, invalid, or negative (value='{rawRef ?? "(null)"}')";
                return false;
            }

            return true;
        }

        internal static bool TryGetFiniteRequiredSnapshotDouble(
            ConfigNode node,
            string key,
            string metadataKind,
            out string reason)
        {
            reason = null;
            if (!VesselSnapshotOps.TryGetSnapshotDouble(node, key, out double value) || !IsFinite(value))
            {
                reason = $"{metadataKind} metadata '{key}' is missing or non-finite";
                return false;
            }

            return true;
        }

        private static bool TryValidateFiniteTextVector(
            ConfigNode node,
            string key,
            string metadataKind,
            out string reason)
        {
            reason = null;
            if (node == null || !node.HasValue(key))
                return true;

            string raw = node.GetValue(key);
            if (ContainsNonFiniteToken(raw))
            {
                reason = $"{metadataKind} metadata '{key}' contains non-finite values";
                return false;
            }

            return true;
        }

        private static bool ContainsNonFiniteToken(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return false;

            return raw.IndexOf("NaN", StringComparison.OrdinalIgnoreCase) >= 0
                || raw.IndexOf("Infinity", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private const double CanonicalSurfaceOrbitTolerance = 1e-9;

        internal static bool HasCanonicalSurfaceOrbitSignature(ConfigNode snapshot)
        {
            ConfigNode orbitNode = snapshot?.GetNode("ORBIT");
            return OrbitNodeValueMatches(orbitNode, "SMA", 0.0)
                && OrbitNodeValueMatches(orbitNode, "ECC", 1.0)
                && OrbitNodeValueMatches(orbitNode, "INC", 0.0)
                && OrbitNodeValueMatches(orbitNode, "LPE", 0.0)
                && OrbitNodeValueMatches(orbitNode, "LAN", 0.0)
                && OrbitNodeValueMatches(orbitNode, "MNA", 0.0)
                && OrbitNodeValueMatches(orbitNode, "EPH", 0.0);
        }

        internal static bool HasCanonicalSurfaceOrbitForBody(ConfigNode snapshot, int bodyIndex)
        {
            ConfigNode orbitNode = snapshot?.GetNode("ORBIT");
            return HasCanonicalSurfaceOrbitSignature(snapshot)
                && OrbitNodeIntValueMatches(orbitNode, "REF", bodyIndex);
        }

        private static bool OrbitNodeValueMatches(ConfigNode node, string key, double expected)
        {
            if (node == null)
                return false;

            string raw = node.GetValue(key);
            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double actual)
                && Math.Abs(actual - expected) <= CanonicalSurfaceOrbitTolerance;
        }

        private static bool OrbitNodeIntValueMatches(ConfigNode node, string key, int expected)
        {
            if (node == null)
                return false;

            string raw = node.GetValue(key);
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int actual)
                && actual == expected;
        }

        internal static string DescribeBodyForLog(CelestialBody body)
        {
            if (object.ReferenceEquals(body, null))
                return "(unknown)";

            if (!string.IsNullOrEmpty(body.bodyName))
                return body.bodyName;

            if (!string.IsNullOrEmpty(body.name))
                return body.name;

            return "(unknown)";
        }

        /// <summary>
        /// Writes the canonical KSP surface orbit tuple (SMA=0, ECC=1, INC/LPE/LAN/MNA/EPH=0)
        /// for a landed/splashed vessel into an ORBIT node. Single implementation shared by
        /// <see cref="LiveVesselSnapshot.ApplySurfaceOrbitToSnapshot"/> and the SpawnAtPosition landed-reseed
        /// substitution; keep the shape in sync with <see cref="HasCanonicalSurfaceOrbitSignature"/>.
        /// </summary>
        internal static void WriteCanonicalSurfaceOrbitValues(ConfigNode orbitNode, int bodyIndex)
        {
            if (orbitNode == null)
                return;

            orbitNode.AddValue("SMA", "0");
            orbitNode.AddValue("ECC", "1");
            orbitNode.AddValue("INC", "0");
            orbitNode.AddValue("LPE", "0");
            orbitNode.AddValue("LAN", "0");
            orbitNode.AddValue("MNA", "0");
            orbitNode.AddValue("EPH", "0");
            orbitNode.AddValue("REF", bodyIndex.ToString(CultureInfo.InvariantCulture));
        }

        internal static void EnsureSpawnReadiness(ConfigNode spawnNode)
        {
            int fixCount = 0;

            // Discovery info — use DiscoveryLevels.Owned enum to avoid hardcoded magic numbers
            string ownedState = ((int)DiscoveryLevels.Owned).ToString();
            ConfigNode disc = spawnNode.GetNode("DISCOVERY");
            if (disc == null)
            {
                disc = spawnNode.AddNode("DISCOVERY");
                disc.AddValue("state", ownedState);
                disc.AddValue("lastObservedTime", "0");
                disc.AddValue("lifetime", "Infinity");
                disc.AddValue("refTime", "0");
                disc.AddValue("size", "2");
                fixCount++;
            }
            else
            {
                disc.SetValue("state", ownedState, true);
            }

            // Defensive: ensure required sub-nodes exist (snapshots from BackupVessel
            // should have these, but synthetic recordings or edge cases might not)
            if (spawnNode.GetNode("ACTIONGROUPS") == null)
            { spawnNode.AddNode("ACTIONGROUPS"); fixCount++; }
            if (spawnNode.GetNode("FLIGHTPLAN") == null)
            { spawnNode.AddNode("FLIGHTPLAN"); fixCount++; }
            if (spawnNode.GetNode("CTRLSTATE") == null)
            { spawnNode.AddNode("CTRLSTATE"); fixCount++; }
            if (spawnNode.GetNode("VESSELMODULES") == null)
            { spawnNode.AddNode("VESSELMODULES"); fixCount++; }

            if (fixCount > 0)
                ParsekLog.Info("Spawner", $"Spawn prep: added {fixCount} missing node(s) to snapshot");
        }

        /// <summary>
        /// Orbital spawns can stay on rails for a while during high warp. Normalize both the
        /// top-level packed vessel flags and the per-part atmospheric fields to stock orbital
        /// ProtoVessel conventions before Load(), so deferred spawns do not inherit ascent-era
        /// packed metadata. (#353)
        /// </summary>
        internal static void NormalizeOrbitalSpawnMetadata(ConfigNode spawnNode, double ut)
        {
            if (spawnNode == null)
                return;

            var ic = CultureInfo.InvariantCulture;
            int topLevelFixCount = 0;
            int partFixCount = 0;

            void SetNodeValue(ConfigNode node, string key, string value, ref int fixCount)
            {
                if (node == null)
                    return;

                string current = node.GetValue(key);
                if (current == value)
                    return;

                node.SetValue(key, value, true);
                fixCount++;
            }

            SetNodeValue(spawnNode, "hgt", "-1", ref topLevelFixCount);
            SetNodeValue(spawnNode, "distanceTraveled", "0", ref topLevelFixCount);
            SetNodeValue(spawnNode, "PQSMin", "0", ref topLevelFixCount);
            SetNodeValue(spawnNode, "PQSMax", "0", ref topLevelFixCount);
            SetNodeValue(spawnNode, "altDispState", "DEFAULT", ref topLevelFixCount);
            SetNodeValue(spawnNode, "skipGroundPositioning", "False", ref topLevelFixCount);
            SetNodeValue(spawnNode, "skipGroundPositioningForDroppedPart", "False", ref topLevelFixCount);
            SetNodeValue(spawnNode, "vesselSpawning", "False", ref topLevelFixCount);
            SetNodeValue(spawnNode, "lastUT", ut.ToString("R", ic), ref topLevelFixCount);

            ConfigNode[] partNodes = spawnNode.GetNodes("PART");
            for (int i = 0; i < partNodes.Length; i++)
            {
                SetNodeValue(partNodes[i], "tempExt", "0", ref partFixCount);
                SetNodeValue(partNodes[i], "tempExtUnexp", "0", ref partFixCount);
                SetNodeValue(partNodes[i], "staticPressureAtm", "0", ref partFixCount);
            }

            if (topLevelFixCount > 0 || partFixCount > 0)
            {
                ParsekLog.Verbose("Spawner",
                    $"NormalizeOrbitalSpawnMetadata: rewrote {topLevelFixCount} top-level field(s) " +
                    $"and {partFixCount} part field(s) for orbital on-rails spawn");
            }
        }

        internal static bool IsFinite(double value)
        {
            return !(double.IsNaN(value) || double.IsInfinity(value));
        }

        internal static bool IsFinite(Vector3d value)
        {
            return !(double.IsNaN(value.x) || double.IsNaN(value.y) || double.IsNaN(value.z)
                || double.IsInfinity(value.x) || double.IsInfinity(value.y) || double.IsInfinity(value.z));
        }

        // ---- Asteroids and comets ("rocks": stock part names PotatoRoid / PotatoComet,
        // modules ModuleAsteroid / ModuleComet). Owner rulings 2026-11-15: a rock is
        // recorded only from the Klaw grab on; a released rock records as its own branch
        // and becomes real at its tip, but it is never a Re-Fly slot. Callers: the Re-Fly
        // controllability predicate, the Unfinished Flights classifier's legacy guard and
        // the spawn bounds (SpawnCollisionDetector, the size class helpers).

        /// <summary>Stock asteroid part name (cfg and runtime name coincide).</summary>
        internal const string RockAsteroidPartName = "PotatoRoid";

        /// <summary>Stock comet part name (cfg and runtime name coincide).</summary>
        internal const string RockCometPartName = "PotatoComet";

        internal const string RockAsteroidModuleName = "ModuleAsteroid";
        internal const string RockCometModuleName = "ModuleComet";

        /// <summary>
        /// True when <paramref name="partName"/> names an asteroid or comet part. Part
        /// cfg / runtime names can carry expansion or variant suffixes, so this is a
        /// case-insensitive substring match.
        /// </summary>
        internal static bool IsRockPartName(string partName)
        {
            if (string.IsNullOrEmpty(partName))
                return false;
            return partName.IndexOf(RockAsteroidPartName, StringComparison.OrdinalIgnoreCase) >= 0
                || partName.IndexOf(RockCometPartName, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// True when <paramref name="moduleName"/> is the asteroid or comet module (stable
        /// C# class identifiers, exact match).
        /// </summary>
        internal static bool IsRockModuleName(string moduleName)
        {
            if (string.IsNullOrEmpty(moduleName))
                return false;
            return string.Equals(moduleName, RockAsteroidModuleName, StringComparison.Ordinal)
                || string.Equals(moduleName, RockCometModuleName, StringComparison.Ordinal);
        }

        /// <summary>
        /// True when a snapshot PART node is an asteroid or comet: its name is a rock part
        /// name, or one of its MODULE nodes is ModuleAsteroid / ModuleComet.
        /// </summary>
        internal static bool IsRockPartNode(ConfigNode partNode)
        {
            if (partNode == null)
                return false;
            if (IsRockPartName(partNode.GetValue("name")))
                return true;
            return FindRockModuleNode(partNode) != null;
        }

        /// <summary>The PART node's ModuleAsteroid / ModuleComet MODULE node, or null.</summary>
        internal static ConfigNode FindRockModuleNode(ConfigNode partNode)
        {
            if (partNode == null)
                return null;
            ConfigNode[] modules = partNode.GetNodes("MODULE");
            if (modules == null)
                return null;
            for (int i = 0; i < modules.Length; i++)
            {
                if (modules[i] != null && IsRockModuleName(modules[i].GetValue("name")))
                    return modules[i];
            }
            return null;
        }

        /// <summary>
        /// True when the vessel snapshot is a bare asteroid or comet: its VESSEL
        /// <c>type</c> is SpaceObject, or it has at least one PART and every PART is a
        /// rock. A ship carrying a grabbed rock is neither (its type is the ship's, and it
        /// has other parts). <paramref name="why"/> names the matched rule
        /// (<c>type-space-object</c> / <c>rock-parts-only</c>) or the miss.
        /// </summary>
        internal static bool IsSpaceObjectOnlySnapshot(ConfigNode vesselSnapshot, out string why)
        {
            if (vesselSnapshot == null)
            {
                why = "no-snapshot";
                return false;
            }
            string type = vesselSnapshot.GetValue("type");
            if (!string.IsNullOrEmpty(type)
                && string.Equals(type.Trim(), "SpaceObject", StringComparison.OrdinalIgnoreCase))
            {
                why = "type-space-object";
                return true;
            }
            ConfigNode[] parts = vesselSnapshot.GetNodes("PART");
            if (parts == null || parts.Length == 0)
            {
                why = "no-parts";
                return false;
            }
            for (int i = 0; i < parts.Length; i++)
            {
                if (!IsRockPartNode(parts[i]))
                {
                    why = "has-non-rock-part";
                    return false;
                }
            }
            why = "rock-parts-only";
            return true;
        }

        /// <summary>Number of stock size classes (UntrackedObjectClass A..I).</summary>
        internal const int RockSizeClassCount = 9;

        /// <summary>The largest stock size class index (UntrackedObjectClass.I).</summary>
        internal const int RockLargestSizeClass = RockSizeClassCount - 1;

        /// <summary>
        /// Reads the size class (UntrackedObjectClass index, A = 0 .. I = 8) of a rock PART
        /// node from its rock MODULE's persisted <c>prefabBaseURL</c>. Decompiled KSP 1.12.5:
        /// ModuleAsteroid / ModuleComet persist <c>prefabBaseURL</c>, set on the first start
        /// to <c>"Procedural/PA_" + objectSize</c> (comet <c>"Procedural/PC_"</c>), and build
        /// the rock at that prefab's radius. False when the part has no rock module or the
        /// URL does not end in a class letter (a comet built from a custom prefab).
        /// </summary>
        internal static bool TryReadPartSizeClass(ConfigNode partNode, out int sizeClass, out string url)
        {
            sizeClass = -1;
            url = null;
            ConfigNode module = FindRockModuleNode(partNode);
            if (module == null)
                return false;
            url = module.GetValue("prefabBaseURL");
            return TryParseSizeClassFromPrefabUrl(url, out sizeClass);
        }

        /// <summary>
        /// Parses the class letter of a stock procedural rock prefab URL
        /// (<c>Procedural/PA_E</c>, <c>Procedural/PC_C</c>). Pure.
        /// </summary>
        internal static bool TryParseSizeClassFromPrefabUrl(string url, out int sizeClass)
        {
            sizeClass = -1;
            if (string.IsNullOrEmpty(url))
                return false;
            string trimmed = url.Trim();
            int underscore = trimmed.LastIndexOf('_');
            if (underscore < 0 || underscore != trimmed.Length - 2)
                return false;
            return TryParseSizeClassLetter(trimmed.Substring(underscore + 1), out sizeClass);
        }

        /// <summary>A..I (case-insensitive) to 0..8. Pure.</summary>
        internal static bool TryParseSizeClassLetter(string letter, out int sizeClass)
        {
            sizeClass = -1;
            if (string.IsNullOrEmpty(letter) || letter.Length != 1)
                return false;
            char c = char.ToUpperInvariant(letter[0]);
            if (c < 'A' || c > 'I')
                return false;
            sizeClass = c - 'A';
            return true;
        }

        /// <summary>
        /// Reads the VESSEL's <c>DISCOVERY</c> <c>size</c> (the int cast of
        /// UntrackedObjectClass, decompiled <c>DiscoveryInfo.Save</c>). Only meaningful for
        /// the rock's own vessel: a ship carrying a rock keeps its own discovery info.
        /// </summary>
        internal static bool TryReadDiscoverySizeClass(ConfigNode vesselSnapshot, out int sizeClass)
        {
            sizeClass = -1;
            ConfigNode discovery = vesselSnapshot?.GetNode("DISCOVERY");
            string raw = discovery?.GetValue("size");
            int parsed;
            if (string.IsNullOrEmpty(raw)
                || !int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)
                || parsed < 0 || parsed > RockLargestSizeClass)
                return false;
            sizeClass = parsed;
            return true;
        }

        /// <summary>
        /// Stock nominal radius (metres) of a size class, decompiled from
        /// <c>DiscoveryInfo.GetClassRadius</c> (before its random 0.75..1.25 factor):
        /// A 3.24, B 5.4, C 9, D 15, E 25, F 41.7, G 69.5, H 115.8, I 193. An index out of
        /// range reads as the largest class. Pure.
        /// </summary>
        internal static float NominalRadiusForClass(int sizeClass)
        {
            switch (sizeClass)
            {
                case 0: return 3.24f;
                case 1: return 5.4f;
                case 2: return 9f;
                case 3: return 15f;
                case 4: return 25f;
                case 5: return 41.7f;
                case 6: return 69.5f;
                case 7: return 115.8f;
                default: return 193f;
            }
        }

        /// <summary>Class letter for logs ("A".."I", "?" when out of range). Pure.</summary>
        internal static string SizeClassLetter(int sizeClass)
        {
            if (sizeClass < 0 || sizeClass > RockLargestSizeClass)
                return "?";
            return ((char)('A' + sizeClass)).ToString();
        }
    }
}
