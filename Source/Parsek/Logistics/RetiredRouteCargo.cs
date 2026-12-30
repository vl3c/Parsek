using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Names ONE end-of-recording snapshot (a chain tip's, or an ordinary leaf's whose own
    /// vessel is the route endpoint): the recording that held it when it was tagged, that
    /// recording's optimizer chain, its tree, when it was captured (the recording's end before
    /// any tail trim, <see cref="RetiredRouteCargoStore.CaptureUTOf"/>) and a fingerprint of
    /// its resource content. A later recording of the same tree (a switch continuation, a
    /// Re-Fly fork) carries a different snapshot and is a different tip; a snapshot replaced
    /// in place changes the fingerprint.
    /// </summary>
    internal sealed class RetiredRouteCargoTipTag
    {
        internal string TreeId;
        internal string RecordingId;
        /// <summary>The recording's optimizer chain id when tagged; null when it had none.</summary>
        internal string ChainId;
        internal double CaptureUT;
        internal string Fingerprint;

        internal RetiredRouteCargoTipTag Clone()
        {
            return new RetiredRouteCargoTipTag
            {
                TreeId = TreeId,
                RecordingId = RecordingId,
                ChainId = ChainId,
                CaptureUT = CaptureUT,
                Fingerprint = Fingerprint
            };
        }

        internal bool SameAs(RetiredRouteCargoTipTag other)
        {
            return other != null
                && string.Equals(TreeId, other.TreeId, StringComparison.Ordinal)
                && string.Equals(RecordingId, other.RecordingId, StringComparison.Ordinal)
                && string.Equals(Fingerprint, other.Fingerprint, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The lowest rewind or load-back cutoff seen since a tip snapshot was first seen by a
    /// retire. Every row created after such a cutoff belongs to a timeline that branched after
    /// the snapshot was captured, so a later retire never tags it to that snapshot.
    /// </summary>
    internal sealed class RetiredRouteCargoWatermark
    {
        internal RetiredRouteCargoTipTag Snapshot;
        internal double LowestCutoffUT = double.PositiveInfinity;
    }

    /// <summary>
    /// When one snapshot was really captured, noted when the optimizer trimmed its
    /// recording's tail (TAIL-TRIM-KEEPS-COMMIT-SNAPSHOT): the trim restamps the recording's
    /// end earlier and leaves the snapshot as it was at commit. Keyed by tree and the
    /// snapshot's resource fingerprint, which an optimizer split or merge carries along
    /// unchanged and a replaced snapshot does not keep.
    /// </summary>
    internal sealed class RetiredRouteCargoSnapshotCapture
    {
        internal string TreeId;
        /// <summary>Diagnostic only: the recording that held the snapshot when it was trimmed.</summary>
        internal string RecordingId;
        internal string Fingerprint;
        internal double CaptureUT;
    }

    /// <summary>
    /// One physical route crossing (a delivery into, a pickup from, or an origin debit of a
    /// vessel) that a rewind retired from the route event log and refunded, kept because an
    /// end-of-recording snapshot captured after it still carries its cargo
    /// (CHAIN-TIP-SNAPSHOT-CARRIES-UNPAID-ROUTE-CARGO, extended to ordinary leaves by
    /// END-SPAWN-SNAPSHOT-CARRIES-UNPAID-ROUTE-CARGO). Built from the retired
    /// <see cref="RouteEvent"/> plus the route endpoint it touched, resolved while the route
    /// was still in the store: the delivery row itself names no vessel.
    /// </summary>
    internal sealed class RetiredRouteCargoRow
    {
        /// <summary><see cref="RouteEventType.RouteCargoDelivered"/>, <see cref="RouteEventType.RouteCargoPickedUp"/> or <see cref="RouteEventType.RouteCargoDebited"/>.</summary>
        internal RouteEventType Type;
        internal double UT;
        /// <summary>The rewind cutoff that retired the row (the row's UT is strictly after it).</summary>
        internal double CutoffUT;
        internal string RouteId;
        /// <summary>Diagnostic only: cycle ids are rebuilt from the kept rows at every rewind and do not name a crossing across timelines.</summary>
        internal string CycleId;
        internal int StopIndex = -1;
        /// <summary>The route endpoint's pid (the stop for a delivery or pickup, the origin for a debit); 0 when the route was not found.</summary>
        internal uint EndpointPid;
        /// <summary>The route endpoint's launch guid; null when unknown.</summary>
        internal string EndpointGuid;
        /// <summary>The route endpoint's root part flightID (launch-unique); 0 when unknown.</summary>
        internal uint EndpointRootPartUId;
        /// <summary>The live vessel the writer resolved (pickup and debit rows carry it); 0 when unknown.</summary>
        internal uint ActualVesselPid;
        /// <summary>Positive per-resource amounts the crossing moved.</summary>
        internal Dictionary<string, double> Resources;
        /// <summary>
        /// The stored parts the crossing moved, by kind; null when it moved none or when the
        /// build that wrote the route event named none (1.0.6 deliveries). A pickup and an
        /// origin debit carry each part's own snapshot, which putting it back needs.
        /// </summary>
        internal List<InventoryPayloadItem> Parts;
        /// <summary>The end-of-recording snapshots (chain tips and ordinary leaves) that carry this crossing.</summary>
        internal List<RetiredRouteCargoTipTag> Tips = new List<RetiredRouteCargoTipTag>();

        /// <summary>A pickup or an origin debit took the cargo FROM the vessel; a delivery put it in.</summary>
        internal bool TookFromVessel => Type != RouteEventType.RouteCargoDelivered;

        internal string RowKey => RetiredRouteCargoStore.RowKey(RouteId, CycleId, StopIndex, Type, UT);

        internal string ReplayGroupKey => RetiredRouteCargoStore.ReplayGroupKey(RouteId, StopIndex, Type);
    }

    /// <summary>
    /// The retired route crossings that some committed end-of-recording snapshot still carries.
    ///
    /// <para>A go-back rewind, a Re-Fly restore and an in-session load back in time remove the
    /// route events after the cutoff from the route event log (<see cref="RouteEventRetire"/>): the
    /// refund is right, because the reverted save restores the origin. But a snapshot a
    /// committed recording spawns its vessel from at its end (a chain tip: the claimed station
    /// as a committed mission left it; or an ordinary leaf: the route-fed vessel's own
    /// recording) was captured after those crossings and holds their cargo, while the replayed
    /// crossings into the vessel are blocked until it spawns (and, when the optimizer trimmed
    /// the recording's tail, the ones after its early spawn are delivered again live). So the
    /// rows are kept here, each tagged with the snapshots that carry it, and a spawn from one
    /// of those snapshots takes them back out of its spawn copy (<see cref="ChainTipRouteCargo"/>).</para>
    ///
    /// <para>Also kept: one watermark per snapshot, the lowest retire cutoff seen since a
    /// retire first saw it; and the real capture UT of every snapshot whose recording's tail
    /// the optimizer trimmed (<see cref="NoteSnapshotCapture"/>): the trim moves the
    /// recording's end earlier and keeps the snapshot, so its end no longer says when the
    /// snapshot was captured. Persisted with the routes as the sparse
    /// <c>RETIRED_ROUTE_CARGO</c> child of the PARSEK scenario node, absent while empty, and
    /// read back with them on a cold load; survives in-session loads in memory like the route
    /// store and the route event log.</para>
    /// </summary>
    internal static class RetiredRouteCargoStore
    {
        private const string Tag = "ChainTipCargo";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        internal const string NodeName = "RETIRED_ROUTE_CARGO";
        private const string RowNodeName = "ROW";
        private const string TipNodeName = "TIP";
        private const string WatermarkNodeName = "WATERMARK";
        private const string CaptureNodeName = "CAPTURE";
        private const string ResourceNodeName = "RESOURCE";
        private const string PartsNodeName = "PARTS";

        private static readonly List<RetiredRouteCargoRow> rows = new List<RetiredRouteCargoRow>();
        private static readonly List<RetiredRouteCargoWatermark> watermarks = new List<RetiredRouteCargoWatermark>();
        private static readonly List<RetiredRouteCargoSnapshotCapture> captures = new List<RetiredRouteCargoSnapshotCapture>();

        internal static IReadOnlyList<RetiredRouteCargoRow> Rows => rows;

        internal static IReadOnlyList<RetiredRouteCargoWatermark> Watermarks => watermarks;

        internal static IReadOnlyList<RetiredRouteCargoSnapshotCapture> Captures => captures;

        /// <summary>One retired row exactly (a row is retired once; a re-retire of the same row is a duplicate).</summary>
        internal static string RowKey(string routeId, string cycleId, int stopIndex, RouteEventType type, double ut)
        {
            return ReplayGroupKey(routeId, stopIndex, type) + "|" + (cycleId ?? "") + "|" + ut.ToString("R", IC);
        }

        /// <summary>
        /// The crossings one replay can stand for: same route, stop and row type. Which crossing
        /// a replay stands for is decided by UT, never by cycle id (the counters behind cycle ids
        /// are rebuilt from the kept rows at every rewind, so a replay can carry another id).
        /// </summary>
        internal static string ReplayGroupKey(string routeId, int stopIndex, RouteEventType type)
        {
            return (routeId ?? "") + "|" + stopIndex.ToString(IC) + "|" + ((int)type).ToString(IC);
        }

        /// <summary>The route row types that change a vessel's tanks or stored parts.</summary>
        internal static bool IsCargoRowType(RouteEventType t)
        {
            return t == RouteEventType.RouteCargoDelivered
                || t == RouteEventType.RouteCargoPickedUp
                || t == RouteEventType.RouteCargoDebited
                || t == RouteEventType.RouteFuelDebited;
        }

        /// <summary>
        /// Pure: the stash entry for one retired row, or null when it moved neither a resource
        /// nor a stored part (marker rows). The endpoint comes from
        /// <paramref name="route"/> (null when the route is gone: the entry then matches by the
        /// row's own vessel pid only).
        /// </summary>
        internal static RetiredRouteCargoRow BuildRow(RouteEvent retired, double cutoffUT, Route route)
        {
            if (retired == null || !IsCargoRowType(retired.Type)
                || !RouteEventRetire.IsPhysicalRouteMutation(retired))
                return null;
            Dictionary<string, double> resources = CopyPositive(retired.RouteResourceManifest);
            List<InventoryPayloadItem> parts = CopyParts(retired.RouteInventoryManifest);
            if (resources == null && parts == null)
                return null;

            var row = new RetiredRouteCargoRow
            {
                Type = retired.Type,
                UT = retired.UT,
                CutoffUT = cutoffUT,
                RouteId = retired.RouteId,
                CycleId = retired.RouteCycleId,
                StopIndex = retired.RouteStopIndex,
                ActualVesselPid = retired.Type == RouteEventType.RouteCargoDelivered
                    ? 0u
                    : retired.RouteOriginVesselPid,
                Resources = resources,
                Parts = parts
            };

            if (route != null)
            {
                if (retired.Type == RouteEventType.RouteCargoDebited || retired.Type == RouteEventType.RouteFuelDebited)
                {
                    if (!route.IsKscOrigin)
                    {
                        row.EndpointPid = route.Origin.VesselPersistentId;
                        row.EndpointGuid = route.Origin.LaunchGuid;
                        row.EndpointRootPartUId = route.Origin.RootPartUId;
                    }
                }
                else
                {
                    int stop = retired.RouteStopIndex >= 0 ? retired.RouteStopIndex : 0;
                    if (route.Stops != null && stop < route.Stops.Count && route.Stops[stop] != null)
                    {
                        row.EndpointPid = route.Stops[stop].Endpoint.VesselPersistentId;
                        row.EndpointGuid = route.Stops[stop].Endpoint.LaunchGuid;
                        row.EndpointRootPartUId = route.Stops[stop].Endpoint.RootPartUId;
                    }
                }
            }
            return row;
        }

        private static Dictionary<string, double> CopyPositive(Dictionary<string, double> manifest)
        {
            if (manifest == null || manifest.Count == 0)
                return null;
            Dictionary<string, double> copy = null;
            foreach (KeyValuePair<string, double> kv in manifest)
            {
                if (string.IsNullOrEmpty(kv.Key) || double.IsNaN(kv.Value)
                    || double.IsInfinity(kv.Value) || kv.Value <= 0.0)
                    continue;
                if (copy == null)
                    copy = new Dictionary<string, double>(StringComparer.Ordinal);
                copy[kv.Key] = kv.Value;
            }
            return copy;
        }

        private static List<InventoryPayloadItem> CopyParts(List<InventoryPayloadItem> manifest)
        {
            List<InventoryPayloadItem> copy = null;
            for (int i = 0; manifest != null && i < manifest.Count; i++)
            {
                if (manifest[i] == null || manifest[i].Quantity <= 0 || string.IsNullOrEmpty(manifest[i].IdentityHash))
                    continue;
                (copy ?? (copy = new List<InventoryPayloadItem>())).Add(manifest[i].DeepClone());
            }
            return copy;
        }

        /// <summary>
        /// Adds entries; an entry for a row already stashed (same <see cref="RetiredRouteCargoRow.RowKey"/>)
        /// only adds its snapshot tags to the existing one. Returns how many were new;
        /// <paramref name="merged"/> counts the duplicates folded in.
        /// </summary>
        internal static int Merge(IList<RetiredRouteCargoRow> incoming, out int merged)
        {
            merged = 0;
            int added = 0;
            if (incoming == null)
                return 0;
            for (int i = 0; i < incoming.Count; i++)
            {
                RetiredRouteCargoRow row = incoming[i];
                if (row == null)
                    continue;
                RetiredRouteCargoRow existing = null;
                string key = row.RowKey;
                for (int j = 0; j < rows.Count; j++)
                {
                    if (string.Equals(rows[j].RowKey, key, StringComparison.Ordinal))
                    {
                        existing = rows[j];
                        break;
                    }
                }
                if (existing == null)
                {
                    rows.Add(row);
                    added++;
                    continue;
                }
                merged++;
                if (row.Tips == null)
                    continue;
                for (int t = 0; t < row.Tips.Count; t++)
                {
                    bool known = false;
                    for (int k = 0; k < existing.Tips.Count; k++)
                    {
                        if (existing.Tips[k].SameAs(row.Tips[t]))
                        {
                            known = true;
                            break;
                        }
                    }
                    if (!known)
                        existing.Tips.Add(row.Tips[t]);
                }
            }
            return added;
        }

        /// <summary>
        /// Lowers (or creates) the watermark of the snapshot <paramref name="snapshot"/> names,
        /// found through <paramref name="isSameSnapshot"/>. The stored identity is refreshed to
        /// the tag given (an optimizer split moves a snapshot to a new recording id).
        /// </summary>
        internal static void LowerWatermark(
            RetiredRouteCargoTipTag snapshot, double cutoffUT, Func<RetiredRouteCargoTipTag, bool> isSameSnapshot)
        {
            if (snapshot == null)
                return;
            for (int i = 0; i < watermarks.Count; i++)
            {
                if (isSameSnapshot != null && isSameSnapshot(watermarks[i].Snapshot))
                {
                    watermarks[i].Snapshot = snapshot;
                    if (cutoffUT < watermarks[i].LowestCutoffUT)
                        watermarks[i].LowestCutoffUT = cutoffUT;
                    return;
                }
            }
            watermarks.Add(new RetiredRouteCargoWatermark { Snapshot = snapshot, LowestCutoffUT = cutoffUT });
        }

        /// <summary>The watermark of the snapshot <paramref name="isSameSnapshot"/> picks; +infinity when none.</summary>
        internal static double WatermarkOf(Func<RetiredRouteCargoTipTag, bool> isSameSnapshot)
        {
            for (int i = 0; i < watermarks.Count; i++)
            {
                if (isSameSnapshot != null && isSameSnapshot(watermarks[i].Snapshot))
                    return watermarks[i].LowestCutoffUT;
            }
            return double.PositiveInfinity;
        }

        /// <summary>
        /// Notes when a snapshot was really captured (its recording's end before the optimizer
        /// trimmed the tail). A later note for the same tree and fingerprint keeps the later
        /// UT. Entries are never pruned: committed trees are not deleted, and an entry whose
        /// snapshot is gone matches nothing. Returns false when nothing was noted (no tree, no
        /// fingerprint, or no finite UT).
        /// </summary>
        internal static bool NoteSnapshotCapture(
            string treeId, string recordingId, string fingerprint, double captureUT)
        {
            if (string.IsNullOrEmpty(treeId) || string.IsNullOrEmpty(fingerprint)
                || double.IsNaN(captureUT) || double.IsInfinity(captureUT))
                return false;
            for (int i = 0; i < captures.Count; i++)
            {
                RetiredRouteCargoSnapshotCapture c = captures[i];
                if (!string.Equals(c.TreeId, treeId, StringComparison.Ordinal)
                    || !string.Equals(c.Fingerprint, fingerprint, StringComparison.Ordinal))
                    continue;
                if (captureUT > c.CaptureUT)
                {
                    c.CaptureUT = captureUT;
                    c.RecordingId = recordingId;
                }
                return true;
            }
            captures.Add(new RetiredRouteCargoSnapshotCapture
            {
                TreeId = treeId,
                RecordingId = recordingId,
                Fingerprint = fingerprint,
                CaptureUT = captureUT
            });
            return true;
        }

        /// <summary>The noted capture UT of the snapshot (tree + fingerprint); NaN when none was noted.</summary>
        internal static double CaptureUTOf(string treeId, string fingerprint)
        {
            if (string.IsNullOrEmpty(treeId) || string.IsNullOrEmpty(fingerprint))
                return double.NaN;
            for (int i = 0; i < captures.Count; i++)
            {
                if (string.Equals(captures[i].TreeId, treeId, StringComparison.Ordinal)
                    && string.Equals(captures[i].Fingerprint, fingerprint, StringComparison.Ordinal))
                    return captures[i].CaptureUT;
            }
            return double.NaN;
        }

        /// <summary>True when some snapshot of the tree has a noted capture after <paramref name="ut"/>.</summary>
        internal static bool HasCaptureAfter(string treeId, double ut)
        {
            if (string.IsNullOrEmpty(treeId))
                return false;
            for (int i = 0; i < captures.Count; i++)
            {
                if (string.Equals(captures[i].TreeId, treeId, StringComparison.Ordinal)
                    && captures[i].CaptureUT > ut)
                    return true;
            }
            return false;
        }

        internal static void Clear()
        {
            rows.Clear();
            watermarks.Clear();
            captures.Clear();
        }

        internal static void ResetForTesting()
        {
            Clear();
        }

        /// <summary>
        /// Writes the stash as the <c>RETIRED_ROUTE_CARGO</c> child of the PARSEK scenario
        /// node, beside the routes (<c>RouteStore.SaveRoutesTo</c>); strips a stale child first
        /// and writes nothing while empty.
        /// </summary>
        internal static void SerializeInto(ConfigNode parsekNode)
        {
            if (parsekNode == null)
                return;
            parsekNode.RemoveNodes(NodeName);
            if (rows.Count == 0 && watermarks.Count == 0 && captures.Count == 0)
                return;

            ConfigNode node = parsekNode.AddNode(NodeName);
            for (int i = 0; i < rows.Count; i++)
            {
                RetiredRouteCargoRow row = rows[i];
                ConfigNode r = node.AddNode(RowNodeName);
                r.AddValue("type", row.Type.ToString());
                r.AddValue("ut", row.UT.ToString("R", IC));
                r.AddValue("cutoffUT", row.CutoffUT.ToString("R", IC));
                r.AddValue("routeId", row.RouteId ?? "");
                if (!string.IsNullOrEmpty(row.CycleId))
                    r.AddValue("cycleId", row.CycleId);
                r.AddValue("stopIndex", row.StopIndex.ToString(IC));
                r.AddValue("endpointPid", row.EndpointPid.ToString(IC));
                if (!string.IsNullOrEmpty(row.EndpointGuid))
                    r.AddValue("endpointGuid", row.EndpointGuid);
                if (row.EndpointRootPartUId != 0u)
                    r.AddValue("endpointRootUid", row.EndpointRootPartUId.ToString(IC));
                if (row.ActualVesselPid != 0u)
                    r.AddValue("actualPid", row.ActualVesselPid.ToString(IC));
                if (row.Tips != null)
                {
                    for (int t = 0; t < row.Tips.Count; t++)
                        WriteTag(r.AddNode(TipNodeName), row.Tips[t]);
                }
                if (row.Resources != null)
                {
                    var names = new List<string>(row.Resources.Keys);
                    names.Sort(StringComparer.Ordinal);
                    for (int k = 0; k < names.Count; k++)
                    {
                        ConfigNode res = r.AddNode(ResourceNodeName);
                        res.AddValue("name", names[k]);
                        res.AddValue("amount", row.Resources[names[k]].ToString("R", IC));
                    }
                }
                RouteEvent.WriteInventoryManifest(r, PartsNodeName, row.Parts);
            }
            for (int i = 0; i < watermarks.Count; i++)
            {
                ConfigNode w = node.AddNode(WatermarkNodeName);
                WriteTag(w, watermarks[i].Snapshot);
                w.AddValue("lowestCutoffUT", watermarks[i].LowestCutoffUT.ToString("R", IC));
            }
            for (int i = 0; i < captures.Count; i++)
            {
                ConfigNode c = node.AddNode(CaptureNodeName);
                c.AddValue("tree", captures[i].TreeId ?? "");
                if (!string.IsNullOrEmpty(captures[i].RecordingId))
                    c.AddValue("rec", captures[i].RecordingId);
                c.AddValue("fingerprint", captures[i].Fingerprint ?? "");
                c.AddValue("captureUT", captures[i].CaptureUT.ToString("R", IC));
            }
        }

        private static void WriteTag(ConfigNode n, RetiredRouteCargoTipTag tag)
        {
            if (tag == null)
                return;
            n.AddValue("tree", tag.TreeId ?? "");
            n.AddValue("rec", tag.RecordingId ?? "");
            if (!string.IsNullOrEmpty(tag.ChainId))
                n.AddValue("chain", tag.ChainId);
            n.AddValue("captureUT", tag.CaptureUT.ToString("R", IC));
            n.AddValue("fingerprint", tag.Fingerprint ?? "");
        }

        private static RetiredRouteCargoTipTag ReadTag(ConfigNode n)
        {
            if (n == null)
                return null;
            string tree = n.GetValue("tree");
            string rec = n.GetValue("rec");
            string fingerprint = n.GetValue("fingerprint");
            if (string.IsNullOrEmpty(tree) || string.IsNullOrEmpty(rec) || string.IsNullOrEmpty(fingerprint)
                || !TryParseDouble(n.GetValue("captureUT"), out double capture))
                return null;
            return new RetiredRouteCargoTipTag
            {
                TreeId = tree,
                RecordingId = rec,
                ChainId = n.GetValue("chain"),
                CaptureUT = capture,
                Fingerprint = fingerprint
            };
        }

        /// <summary>
        /// Replaces the stash with the PARSEK scenario node's child (none: empty), on a cold
        /// load (<c>RouteStore.LoadRoutesFrom</c>). Returns the number of unreadable entries
        /// dropped.
        /// </summary>
        internal static int LoadFrom(ConfigNode parsekNode)
        {
            Clear();
            ConfigNode node = parsekNode?.GetNode(NodeName);
            if (node == null)
                return 0;

            int malformed = 0;
            ConfigNode[] rowNodes = node.GetNodes(RowNodeName);
            for (int i = 0; i < rowNodes.Length; i++)
            {
                RetiredRouteCargoRow row = ReadRow(rowNodes[i]);
                if (row == null)
                {
                    malformed++;
                    continue;
                }
                rows.Add(row);
            }
            ConfigNode[] markNodes = node.GetNodes(WatermarkNodeName);
            for (int i = 0; i < markNodes.Length; i++)
            {
                RetiredRouteCargoTipTag tag = ReadTag(markNodes[i]);
                string lowest = markNodes[i].GetValue("lowestCutoffUT");
                double cutoff;
                if (tag == null || !double.TryParse(lowest, NumberStyles.Float, IC, out cutoff) || double.IsNaN(cutoff))
                {
                    malformed++;
                    continue;
                }
                watermarks.Add(new RetiredRouteCargoWatermark { Snapshot = tag, LowestCutoffUT = cutoff });
            }
            ConfigNode[] captureNodes = node.GetNodes(CaptureNodeName);
            for (int i = 0; i < captureNodes.Length; i++)
            {
                string tree = captureNodes[i].GetValue("tree");
                string fingerprint = captureNodes[i].GetValue("fingerprint");
                if (string.IsNullOrEmpty(tree) || string.IsNullOrEmpty(fingerprint)
                    || !TryParseDouble(captureNodes[i].GetValue("captureUT"), out double capture))
                {
                    malformed++;
                    continue;
                }
                captures.Add(new RetiredRouteCargoSnapshotCapture
                {
                    TreeId = tree,
                    RecordingId = captureNodes[i].GetValue("rec"),
                    Fingerprint = fingerprint,
                    CaptureUT = capture
                });
            }
            if (malformed > 0)
                ParsekLog.Warn(Tag,
                    "Retired route cargo: dropped " + malformed.ToString(IC)
                    + " unreadable entries on load, kept rows=" + rows.Count.ToString(IC)
                    + " watermarks=" + watermarks.Count.ToString(IC)
                    + " captures=" + captures.Count.ToString(IC));
            else
                ParsekLog.Verbose(Tag,
                    "Retired route cargo loaded: rows=" + rows.Count.ToString(IC)
                    + " watermarks=" + watermarks.Count.ToString(IC)
                    + " captures=" + captures.Count.ToString(IC));
            return malformed;
        }

        private static RetiredRouteCargoRow ReadRow(ConfigNode r)
        {
            RouteEventType type;
            if (!TryParseType(r.GetValue("type"), out type) || !IsCargoRowType(type))
                return null;
            if (!TryParseDouble(r.GetValue("ut"), out double ut)
                || !TryParseDouble(r.GetValue("cutoffUT"), out double cutoff))
                return null;
            string routeId = r.GetValue("routeId");
            if (string.IsNullOrEmpty(routeId))
                return null;

            var row = new RetiredRouteCargoRow
            {
                Type = type,
                UT = ut,
                CutoffUT = cutoff,
                RouteId = routeId,
                CycleId = r.GetValue("cycleId"),
                EndpointGuid = r.GetValue("endpointGuid")
            };
            if (int.TryParse(r.GetValue("stopIndex"), NumberStyles.Integer, IC, out int stop))
                row.StopIndex = stop;
            if (uint.TryParse(r.GetValue("endpointPid"), NumberStyles.Integer, IC, out uint endpointPid))
                row.EndpointPid = endpointPid;
            if (uint.TryParse(r.GetValue("endpointRootUid"), NumberStyles.Integer, IC, out uint endpointRootUid))
                row.EndpointRootPartUId = endpointRootUid;
            if (uint.TryParse(r.GetValue("actualPid"), NumberStyles.Integer, IC, out uint actualPid))
                row.ActualVesselPid = actualPid;
            ConfigNode[] tipNodes = r.GetNodes(TipNodeName);
            for (int t = 0; t < tipNodes.Length; t++)
            {
                RetiredRouteCargoTipTag tag = ReadTag(tipNodes[t]);
                if (tag != null)
                    row.Tips.Add(tag);
            }

            ConfigNode[] resNodes = r.GetNodes(ResourceNodeName);
            for (int k = 0; k < resNodes.Length; k++)
            {
                string name = resNodes[k].GetValue("name");
                if (string.IsNullOrEmpty(name)
                    || !TryParseDouble(resNodes[k].GetValue("amount"), out double amount)
                    || amount <= 0.0)
                    continue;
                if (row.Resources == null)
                    row.Resources = new Dictionary<string, double>(StringComparer.Ordinal);
                row.Resources[name] = amount;
            }
            row.Parts = RouteEvent.ReadInventoryManifest(r, PartsNodeName);
            if ((row.Resources == null && row.Parts == null) || row.Tips.Count == 0)
                return null;
            return row;
        }

        private static bool TryParseType(string s, out RouteEventType type)
        {
            type = default(RouteEventType);
            if (string.IsNullOrEmpty(s))
                return false;
            try
            {
                type = (RouteEventType)Enum.Parse(typeof(RouteEventType), s, false);
                return Enum.IsDefined(typeof(RouteEventType), type);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static bool TryParseDouble(string s, out double value)
        {
            return double.TryParse(s, NumberStyles.Float, IC, out value)
                && !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
