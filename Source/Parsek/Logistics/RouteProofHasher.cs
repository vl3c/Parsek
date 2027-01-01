using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Parsek.Logistics
{
    /// <summary>
    /// Pure / static fingerprint hasher for the route-relevant metadata on a
    /// <see cref="Recording"/>. Used by <see cref="RouteStore.RevalidateSources"/>
    /// to detect source-recording rewrites (optimizer / re-fly).
    ///
    /// Extracted from <see cref="RouteStore"/> so the ~200-line canonical-input
    /// encoder lives next to its tests in <c>RouteProofHashTests.cs</c> rather
    /// than diluting the CRUD-and-validate surface in RouteStore.
    /// </summary>
    /// <remarks>
    /// Canonical input is built as <c>key=value\n</c> lines with sorted
    /// dictionary keys and InvariantCulture numeric formatting (design §4.2),
    /// then SHA-256 hashed and truncated to 16 hex chars. The exact byte
    /// ordering matters for determinism across runs — never change the field
    /// order or formatting without bumping a fingerprint version.
    /// </remarks>
    internal static class RouteProofHasher
    {
        /// <summary>
        /// Stable sentinel returned by <see cref="ComputeRouteProofHashFromRecording"/>
        /// when the recording has no <see cref="Recording.RouteConnectionWindows"/>
        /// AND no <see cref="Recording.RouteOriginProof"/>. Routes built from such a
        /// recording will fingerprint-compare equal as long as both sides agree the
        /// source has no proof.
        /// </summary>
        internal const string NoRouteProofSentinel = "no-route-proof";

        /// <summary>
        /// Pure / static. Computes a deterministic fingerprint of the
        /// route-relevant metadata on a <see cref="Recording"/>. When the
        /// recording has neither <see cref="Recording.RouteConnectionWindows"/>
        /// nor <see cref="Recording.RouteOriginProof"/>, returns
        /// <see cref="NoRouteProofSentinel"/> so the hash remains stable across
        /// the empty-proof shape.
        /// </summary>
        internal static string ComputeRouteProofHashFromRecording(Recording rec)
        {
            if (rec == null) return NoRouteProofSentinel;

            bool hasWindows = rec.RouteConnectionWindows != null
                && rec.RouteConnectionWindows.Count > 0;
            // IMPORTANT: rec.RouteOriginProof == null and `new RouteOriginProof()` with
            // all-null member lists hash DIFFERENTLY here — the null branch emits
            // `origin=null\n` while a non-null empty proof walks AppendResourceManifest /
            // AppendInventoryItems on the member lists. This relies on the Phase-2 codec
            // preserving null across save/load (see Recording.cs:~713/810 where the deep
            // clone uses `source.RouteOriginProof != null ? ... : null`). A future codec
            // that lazily allocates an empty RouteOriginProof on load would silently
            // flip every existing route to SourceChanged on the first revalidate pass —
            // keep the null-preservation contract.
            bool hasOrigin = rec.RouteOriginProof != null;
            // M2 (plan D10 / review BLOCKER 3): the sentinel gate is widened so a
            // recording carrying ONLY a run manifest (most lineage legs of a
            // mining run) is hashable - without this, a rewrite dropping that
            // data could never flip SourceChanged. Pre-M2 recordings lack all
            // new-data forms, so their hashes stay byte-identical (pinned by
            // Hash_PreM2Recording_ByteStable). Same null-vs-empty contract as
            // the origin proof: the codec preserves null across save/load.
            bool hasRunManifest = rec.RouteRunManifest != null;
            bool hasHarvestWindows = rec.RouteHarvestWindows != null
                && rec.RouteHarvestWindows.Count > 0;
            // INTENTIONAL EXCLUSION (M2 review follow-up): the sticky
            // Recording.RunManifestVoided tombstone is deliberately NOT hashed
            // and NOT part of this gate - it is capture-lifecycle bookkeeping
            // (prevents a BG-voided leg from re-capturing a START baseline),
            // not part of the witnessed transfer. Including it would flip a
            // route to SourceChanged the moment its source leg backgrounds,
            // even though the witnessed proof data is unchanged. Pinned by
            // Hash_UnchangedByRunManifestVoidedFlag.
            if (!hasWindows && !hasOrigin && !hasRunManifest && !hasHarvestWindows)
                return NoRouteProofSentinel;

            var sb = new StringBuilder();
            if (hasWindows)
            {
                sb.Append("windows.count=").Append(rec.RouteConnectionWindows.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
                for (int wi = 0; wi < rec.RouteConnectionWindows.Count; wi++)
                {
                    var w = rec.RouteConnectionWindows[wi];
                    string prefix = "windows[" + wi.ToString(CultureInfo.InvariantCulture) + "].";
                    if (w == null)
                    {
                        sb.Append(prefix).Append("null=1\n");
                        continue;
                    }
                    sb.Append(prefix).Append("windowId=").Append(w.WindowId ?? "").Append('\n');
                    sb.Append(prefix).Append("dockUT=").Append(w.DockUT.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                    sb.Append(prefix).Append("undockUT=").Append(w.UndockUT.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                    sb.Append(prefix).Append("transferTargetVesselPid=").Append(w.TransferTargetVesselPid.ToString(CultureInfo.InvariantCulture)).Append('\n');
                    sb.Append(prefix).Append("transferKind=").Append(((int)w.TransferKind).ToString(CultureInfo.InvariantCulture)).Append('\n');
                    AppendUintList(sb, prefix + "transportPartPids", w.TransportPartPersistentIds);
                    AppendUintList(sb, prefix + "endpointPartPids", w.EndpointPartPersistentIds);
                    // `EndpointRootPartUId` IS DELIBERATELY NOT HASHED, and the omission is
                    // not an oversight to be tidied up. It was added (2026-09-06) as the
                    // launch-unique partner key the PREDECESSOR-window pickup evidence reads;
                    // it names the same physical endpoint the pid and the part sets above
                    // already name, and hashing it would re-key every route built before it
                    // existed the first time its recording is saved with the field populated.
                    // The hash answers "did the witnessed proof data change", and learning a
                    // second name for the same vessel is not a change.
                    AppendResourceManifest(sb, prefix + "dockTransportRes", w.DockTransportResources);
                    AppendResourceManifest(sb, prefix + "undockTransportRes", w.UndockTransportResources);
                    AppendResourceManifest(sb, prefix + "dockEndpointRes", w.DockEndpointResources);
                    AppendResourceManifest(sb, prefix + "undockEndpointRes", w.UndockEndpointResources);
                    AppendInventoryItems(sb, prefix + "dockTransportInv", w.DockTransportInventory);
                    AppendInventoryItems(sb, prefix + "undockTransportInv", w.UndockTransportInventory);
                    AppendInventoryItems(sb, prefix + "dockEndpointInv", w.DockEndpointInventory);
                    AppendInventoryItems(sb, prefix + "undockEndpointInv", w.UndockEndpointInventory);
                    sb.Append(prefix).Append("transferEndpointSituation=").Append(w.TransferEndpointSituation.ToString(CultureInfo.InvariantCulture)).Append('\n');
                    if (w.EndpointAtDock.HasValue)
                    {
                        var ep = w.EndpointAtDock.Value;
                        // `RootPartUId` AND `LaunchGuid` ARE DELIBERATELY NOT HASHED here, for
                        // the same reason `EndpointRootPartUId` above is not: both are
                        // launch-unique names for the SAME endpoint the pid already names, and
                        // both are stamped by sites that learned them later than the window
                        // was written. Hashing either would re-key every route built before
                        // that site existed the first time its recording is saved with the
                        // field populated, flipping it to SourceChanged in
                        // RouteStore.RevalidateSources. The hash answers "did the witnessed
                        // proof data change", and learning a second name for one vessel is not
                        // a change. Pinned by RouteEndpointLaunchGuidTests.
                        sb.Append(prefix).Append("endpointAtDock.vesselPid=").Append(ep.VesselPersistentId.ToString(CultureInfo.InvariantCulture)).Append('\n');
                        sb.Append(prefix).Append("endpointAtDock.body=").Append(ep.BodyName ?? "").Append('\n');
                        sb.Append(prefix).Append("endpointAtDock.lat=").Append(ep.Latitude.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                        sb.Append(prefix).Append("endpointAtDock.lon=").Append(ep.Longitude.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                        sb.Append(prefix).Append("endpointAtDock.alt=").Append(ep.Altitude.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                        sb.Append(prefix).Append("endpointAtDock.isSurface=").Append(ep.IsSurface ? "1" : "0").Append('\n');
                    }
                    else
                    {
                        sb.Append(prefix).Append("endpointAtDock=null\n");
                    }
                }
            }
            else
            {
                sb.Append("windows.count=0\n");
            }

            if (hasOrigin)
            {
                var op = rec.RouteOriginProof;
                // INTENTIONAL EXCLUSION (M1 / D5): the origin endpoint descriptor fields
                // (StartDockedOriginBodyName/Latitude/Longitude/Altitude/IsSurface/Situation)
                // are deliberately NOT hashed. The hash pins the witnessed transfer;
                // coordinates are resolution metadata. Including them would flip every
                // pre-descriptor docked-origin route to SourceChanged on load via
                // RouteStore.RevalidateSources. Pinned by
                // RouteProofHashTests.Hash_UnchangedByOriginDescriptorFields.
                sb.Append("origin.startDockedOriginVesselPid=").Append(op.StartDockedOriginVesselPid.ToString(CultureInfo.InvariantCulture)).Append('\n');
                // `StartDockedOriginVesselGuid` IS DELIBERATELY NOT HASHED. It is the launch
                // guid the bind already READ when it decided that pid - a corroboration of the
                // line above, not a second fact - and it is written by a site younger than the
                // proofs it appears on. Hashing it would flip every route bound before the key
                // existed to SourceChanged the first time its recording is re-saved with the
                // guid populated. Pinned by RouteEndpointLaunchGuidTests.
                // The depot's ROOT PART UID is IDENTITY, not resolution metadata, so unlike
                // the descriptor fields above it IS hashed: a run whose start-docked origin
                // is a different physical vessel is a different route. It is also the ONLY
                // identity a captured proof carries (the pid slot is 0 until an undock binds
                // it), so leaving it out would hash every docked origin identically.
                // SPARSE-APPEND, same discipline as the M2 blocks below: a proof recorded
                // before the partner rule has root id 0 and emits NOTHING, so its bytes stay
                // identical and RouteStore.RevalidateSources cannot flip it to SourceChanged.
                if (op.StartDockedOriginRootPartUId != 0)
                {
                    sb.Append("origin.startDockedOriginRootPartUId=").Append(op.StartDockedOriginRootPartUId.ToString(CultureInfo.InvariantCulture)).Append('\n');
                }
                // P12 lifecycle: the bind state and the pickup validation ARE part of the
                // witnessed transfer - together they decide whether this proof names an origin
                // at all - so unlike the M1 descriptor fields they are hashed. SAME
                // SPARSE-APPEND DISCIPLINE: a proof still at the PairPendingBinding default
                // (which includes every pre-P12 recording, whose bind state deserializes to
                // that default) emits NOTHING, so its bytes stay identical and
                // RouteStore.RevalidateSources cannot flip it to SourceChanged.
                if (op.StartDockedOriginBindState != StartDockedOriginBindState.PairPendingBinding)
                {
                    sb.Append("origin.bindState=").Append(((int)op.StartDockedOriginBindState).ToString(CultureInfo.InvariantCulture)).Append('\n');
                    sb.Append("origin.pickupValidated=").Append(op.StartDockedOriginPickupValidated ? "1" : "0").Append('\n');
                    sb.Append("origin.pickupKind=").Append(((int)op.StartDockedOriginPickupKind).ToString(CultureInfo.InvariantCulture)).Append('\n');
                }
                // The captured PAIR's identities, sparse-appended for the same reason. They
                // are identity, not resolution metadata: a run that started docked to a
                // different pair of craft is a different route. The halves' part sets
                // and per-half manifests are NOT hashed - they are saved only while the pair
                // waits for its undock, and the bind copies what counts into the proof.
                if (op.StartDockedPair != null)
                {
                    AppendSeamHalf(sb, "origin.pair.halfA", op.StartDockedPair.HalfA);
                    AppendSeamHalf(sb, "origin.pair.halfB", op.StartDockedPair.HalfB);
                }
                AppendResourceManifest(sb, "origin.startTransportRes", op.StartTransportResources);
                AppendResourceManifest(sb, "origin.endTransportRes", op.EndTransportResources);
                AppendInventoryItems(sb, "origin.startTransportInv", op.StartTransportInventory);
                AppendInventoryItems(sb, "origin.endTransportInv", op.EndTransportInventory);
            }
            else
            {
                sb.Append("origin=null\n");
            }

            // M2 run manifest (plan D10): SPARSE-append - absent data emits
            // NOTHING (no "=null" line), or every pre-M2 recording's hash would
            // flip and RouteStore.RevalidateSources would mark all routes
            // SourceChanged on the first revalidate pass.
            if (hasRunManifest)
            {
                var rm = rec.RouteRunManifest;
                AppendUintList(sb, "runManifest.transportPartPids", rm.TransportPartPersistentIds);
                AppendResourceManifest(sb, "runManifest.startTransportRes", rm.StartTransportResources);
                AppendResourceManifest(sb, "runManifest.endTransportRes", rm.EndTransportResources);
                sb.Append("runManifest.endCaptured=").Append(rm.EndCaptured ? "1" : "0").Append('\n');
            }

            // M2 harvest windows (plan D10): SPARSE-append the witnessed
            // quantities and span markers only.
            // INTENTIONAL EXCLUSION (the M1 / D5 precedent above): the
            // open-time location fields (BodyName/Latitude/Longitude/Altitude/
            // SituationAtOpen), the ActiveConverters strings, the
            // PlausibleRates bound and the UncappedRates (fixed at capture, read only
            // for the per-run credit), the FreeInputsCheat mark (fixed at capture,
            // read only by the gain check) and the ConverterInputs names (fixed at
            // capture, read only by the converted-input charge) are diagnostic / endpoint-resolution / credit
            // metadata, deliberately NOT
            // hashed - the hash pins the witnessed transfer. Including them
            // would make harmless resolution-metadata edits flip routes to
            // SourceChanged. Pinned by Hash_IgnoresHarvestLocationAndConverterIds.
            if (hasHarvestWindows)
            {
                sb.Append("harvestWindows.count=").Append(rec.RouteHarvestWindows.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
                for (int hi = 0; hi < rec.RouteHarvestWindows.Count; hi++)
                {
                    var hw = rec.RouteHarvestWindows[hi];
                    string prefix = "harvestWindows[" + hi.ToString(CultureInfo.InvariantCulture) + "].";
                    if (hw == null)
                    {
                        sb.Append(prefix).Append("null=1\n");
                        continue;
                    }
                    sb.Append(prefix).Append("startUT=").Append(hw.StartUT.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                    sb.Append(prefix).Append("endUT=").Append(hw.EndUT.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                    sb.Append(prefix).Append("openedAtStart=").Append(hw.OpenedAtRecordingStart ? "1" : "0").Append('\n');
                    sb.Append(prefix).Append("closedAtStop=").Append(hw.ClosedAtRecordingStop ? "1" : "0").Append('\n');
                    AppendResourceManifest(sb, prefix + "startRes", hw.StartTransportResources);
                    AppendResourceManifest(sb, prefix + "endRes", hw.EndTransportResources);
                }
            }

            // SHA-256, hex-truncated to 16 chars. SHA-256 is overkill for
            // collision resistance here; we use it because it is locale-stable
            // and available on .NET Framework 4.x without extra deps.
            byte[] bytes = Encoding.UTF8.GetBytes(sb.ToString());
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var hex = new StringBuilder(16);
                int hexLen = 8; // 8 bytes -> 16 hex chars
                for (int i = 0; i < hexLen; i++)
                    hex.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return hex.ToString();
            }
        }

        // ---- Canonical-input helpers for ComputeRouteProofHashFromRecording ----

        /// <summary>
        /// Sparse-appends ONE captured seam half's persisted identity. A null half, or one
        /// with no root id, emits nothing (the pre-P12 shape).
        /// </summary>
        private static void AppendSeamHalf(StringBuilder sb, string prefix, StartDockedSeamHalf half)
        {
            if (half == null || half.RootPartUId == 0) return;
            sb.Append(prefix).Append(".rootPartUId=")
              .Append(half.RootPartUId.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append(prefix).Append(".vesselName=").Append(half.VesselName ?? "").Append('\n');
            sb.Append(prefix).Append(".vesselType=")
              .Append(half.VesselType.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        private static void AppendUintList(StringBuilder sb, string prefix, List<uint> list)
        {
            // Empty hashes as null: RouteProofCodec writes nothing for an empty list and
            // reads an absent one back as null, so an in-memory empty list (the undock bind
            // copies a measured-empty half) must hash as its saved copy will, or a route built
            // in the session that committed the flight flips to SourceChanged on the next load
            // (todo ROUTE-PROOF-HASH-EMPTY-VS-NULL).
            if (list == null || list.Count == 0)
            {
                sb.Append(prefix).Append("=null\n");
                return;
            }
            // Order-stable: callers pass authored part-pid order; we keep it
            // because rearranging pid order changes the dock/undock physical
            // contract. (Inventories are order-insensitive — see AppendInventoryItems.)
            sb.Append(prefix).Append(".count=").Append(list.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
            for (int i = 0; i < list.Count; i++)
            {
                sb.Append(prefix).Append('[').Append(i.ToString(CultureInfo.InvariantCulture)).Append("]=")
                  .Append(list[i].ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
        }

        private static void AppendResourceManifest(
            StringBuilder sb, string prefix, Dictionary<string, ResourceAmount> manifest)
        {
            // Empty hashes as null: RouteProofCodec writes nothing for an empty list and
            // reads an absent one back as null, so an in-memory empty list (the undock bind
            // copies a measured-empty half) must hash as its saved copy will, or a route built
            // in the session that committed the flight flips to SourceChanged on the next load
            // (todo ROUTE-PROOF-HASH-EMPTY-VS-NULL).
            if (manifest == null || manifest.Count == 0)
            {
                sb.Append(prefix).Append("=null\n");
                return;
            }
            sb.Append(prefix).Append(".count=").Append(manifest.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
            // Sort by ordinal key so authored order does not perturb the hash.
            var keys = new List<string>(manifest.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                var ra = manifest[key];
                sb.Append(prefix).Append('[').Append(key).Append("].amt=")
                  .Append(ra.amount.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                sb.Append(prefix).Append('[').Append(key).Append("].max=")
                  .Append(ra.maxAmount.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            }
        }

        private static void AppendInventoryItems(
            StringBuilder sb, string prefix, List<InventoryPayloadItem> items)
        {
            // Empty hashes as null: RouteProofCodec writes nothing for an empty list and
            // reads an absent one back as null, so an in-memory empty list (the undock bind
            // copies a measured-empty half) must hash as its saved copy will, or a route built
            // in the session that committed the flight flips to SourceChanged on the next load
            // (todo ROUTE-PROOF-HASH-EMPTY-VS-NULL).
            if (items == null || items.Count == 0)
            {
                sb.Append(prefix).Append("=null\n");
                return;
            }
            sb.Append(prefix).Append(".count=").Append(items.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
            // Inventory order is not authored by the player — items get
            // re-listed in storage order on every dock. Sort by identity
            // hash + part name to keep the fingerprint stable across
            // harmless reorders. A real payload change (different identity,
            // quantity, or stored resource) still produces a different hash.
            var sorted = new List<InventoryPayloadItem>(items.Count);
            for (int i = 0; i < items.Count; i++) sorted.Add(items[i]);
            sorted.Sort((x, y) =>
            {
                int cmp = string.CompareOrdinal(x?.IdentityHash ?? "", y?.IdentityHash ?? "");
                if (cmp != 0) return cmp;
                cmp = string.CompareOrdinal(x?.PartName ?? "", y?.PartName ?? "");
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(x?.VariantName ?? "", y?.VariantName ?? "");
            });
            for (int i = 0; i < sorted.Count; i++)
            {
                var it = sorted[i];
                string slot = prefix + "[" + i.ToString(CultureInfo.InvariantCulture) + "]";
                if (it == null)
                {
                    sb.Append(slot).Append("=null\n");
                    continue;
                }
                sb.Append(slot).Append(".identity=").Append(it.IdentityHash ?? "").Append('\n');
                sb.Append(slot).Append(".part=").Append(it.PartName ?? "").Append('\n');
                sb.Append(slot).Append(".variant=").Append(it.VariantName ?? "").Append('\n');
                sb.Append(slot).Append(".qty=").Append(it.Quantity.ToString(CultureInfo.InvariantCulture)).Append('\n');
                sb.Append(slot).Append(".slots=").Append(it.SlotsTaken.ToString(CultureInfo.InvariantCulture)).Append('\n');
                AppendResourceManifest(sb, slot + ".stored", it.StoredResources);
            }
        }
    }
}
