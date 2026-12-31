using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    // The headers: what the shared tree file says about each flight of one mission.
    internal static partial class RivalFlightLoader
    {
        internal const string StoreLogTag = "RivalStore";

        internal const string ReasonOlderFormat = "older-format";
        /// <summary>The file holds another mission than the standing's row says.</summary>
        internal const string ReasonWrongTree = "wrong-tree";
        /// <summary>The standing has the flight and its tree file has not.</summary>
        internal const string ReasonNotInTree = "not-in-tree";
        internal const string ReasonDuplicate = "duplicate";
        internal const string ReasonBadTime = "bad-time";
        /// <summary><see cref="StockOrbitLimits"/>.</summary>
        internal const string ReasonBadOrbit = "bad-orbit";
        /// <summary>The flight's id may not name a file on this PC. The standing's reader refuses such an
        /// id too; the flight's files are asked for by the id a header gives, so it is asked again.</summary>
        internal const string ReasonUnsafeId = "unsafe-id";

        /// <summary>Most flights of one mission: the time the reader takes grows with their square. The
        /// largest mission of the committed fixture saves has 17.</summary>
        internal const int MaxTreeFlights = RacePayloadLimits.MaxTreeFlights;
        /// <summary>Longest text of any other key, an id or a body's name: the save's reader logs some
        /// of them whole.</summary>
        internal const int MaxValueLength = 256;

        private static readonly string[] OrbitNumbers =
            { "tOrbInc", "tOrbEcc", "tOrbSma", "tOrbLan", "tOrbArgPe", "tOrbMna", "tOrbEpoch" };
        private static readonly string[] PositionNumbers = { "lat", "lon", "alt", "rotX", "rotY", "rotZ", "rotW" };

        /// <summary>A flight of the standing on its way to a header.</summary>
        private sealed class HeaderRow
        {
            internal StandingRecording Row;
            /// <summary>Its node of the tree file, cut to <see cref="RaceTreeFile.Shared"/>; null when the file has none.</summary>
            internal ConfigNode Node;
            internal string RecordedName;
            /// <summary><see cref="RivalFlightHeader.EndSplitIds"/>; null for none.</summary>
            internal List<string> EndSplits;
            /// <summary>Why the flight cannot be played here; null while it can.</summary>
            internal string Reason;
            internal string Detail;

            internal void Refuse(string reason, string detail)
            {
                if (Reason != null)
                    return;
                Reason = reason;
                Detail = detail;
            }
        }

        /// <summary>
        /// Reads the headers of one mission of a rival out of its tree file, and nothing else: no
        /// trajectory and no ghost file is opened, and nothing of it reaches a store of this save.
        /// <paramref name="headers"/> gets one header for EVERY recording the standing lists under the
        /// tree, in the standing's order. One this install cannot play has <c>Playable</c> false, the
        /// reason, and only what the standing itself says of it. False, with the reason, when the file
        /// as a whole is of no use; every header then carries that reason. Never throws.
        /// </summary>
        /// <param name="treeFile">The file's bytes. The caller has them from the rival cache, which takes
        /// a file in only when it matches the row's proof.</param>
        /// <param name="bodies">The install's bodies (<see cref="CoastBridgePlayback.LiveBodies"/>).</param>
        internal static bool TryReadHeaders(
            byte[] treeFile, Standing standing, StandingTree treeRow,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies,
            out List<RivalFlightHeader> headers, out string reason)
        {
            Stopwatch clock = Stopwatch.StartNew();
            headers = new List<RivalFlightHeader>();
            var rows = new List<HeaderRow>();
            foreach (StandingRecording row in standing.Recordings)
                if (string.Equals(row.TreeId, treeRow.Id, StringComparison.Ordinal))
                    rows.Add(new HeaderRow { Row = row });

            RecordingTree tree = null;
            string detail = null;
            int withoutRow = 0;
            try
            {
                reason = LoadTree(treeFile, treeRow, rows, bodies, out tree, ref withoutRow, ref detail);
            }
            catch (Exception ex)
            {
                reason = ReasonUnreadable;
                detail = ex.GetType().Name + ": " + ex.Message;
            }

            var loaded = new List<Recording>();
            if (reason == null)
                loaded.AddRange(tree.Recordings.Values);
            int unplayable = 0, linkedOldTips = 0;
            var refused = new List<string>();
            foreach (HeaderRow row in rows)
            {
                Recording rec = null;
                if (reason != null)
                    row.Refuse(reason, null);
                else if (row.Reason == null && !tree.Recordings.TryGetValue(row.Row.Id, out rec))
                    row.Refuse(ReasonUnreadable, "the save's reader refused it");
                RivalFlightHeader header = HeaderOf(standing, row, rec, loaded);
                headers.Add(header);
                if (header.EndIsLinkedOldTip)
                    linkedOldTips++;
                if (header.Playable)
                    continue;
                unplayable++;
                if (reason == null && refused.Count < 10)
                    refused.Add(row.Row.Id + ":" + row.Reason + (row.Detail != null ? "(" + row.Detail + ")" : ""));
            }

            string line = string.Format(CultureInfo.InvariantCulture,
                "Tree headers: player={0} tree={1} flights={2} unplayable={3} linkedOldTips={4} withoutRow={5} "
                + "bytes={6} ms={7:F1}",
                standing.PlayerId, treeRow.Id, rows.Count, unplayable, linkedOldTips, withoutRow,
                treeFile?.Length ?? 0, clock.Elapsed.TotalMilliseconds);
            if (reason != null)
                ParsekLog.Info(StoreLogTag, line + " reason=" + reason + " detail=" + ForLog(detail ?? "none"));
            else if (unplayable > 0)
                ParsekLog.Info(StoreLogTag, line + " refused=" + ForLog(string.Join(" ", refused.ToArray())));
            else
                ParsekLog.Verbose(StoreLogTag, line);
            return reason == null;
        }

        /// <summary>
        /// The mission through the save's own reader, or why not. That reader is handed a tree made
        /// here: the nodes of the listed flights, cut to what is shared, without the names (they are
        /// text for the screen, and the reader logs them) and without the root, which no header asks for, and the
        /// branch points, of which <see cref="FindEndSplits"/> reads the little a header needs; a tree whose root is refused would be dropped whole.
        /// </summary>
        private static string LoadTree(
            byte[] treeFile, StandingTree treeRow, List<HeaderRow> rows,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies,
            out RecordingTree tree, ref int withoutRow, ref string detail)
        {
            tree = null;
            if (treeFile != null && treeFile.Length > StandingCodec.MaxBytes)
                return ReasonTooLarge;
            if (rows.Count > MaxTreeFlights)
            {
                detail = "flights=" + rows.Count.ToString(CultureInfo.InvariantCulture);
                return ReasonTooLarge;
            }
            if (!RaceCfgText.TryParse(treeFile, StandingCodec.MaxLines, out ConfigNode file, out detail))
                return ReasonUnreadable;
            ConfigNode node = file.GetNode(RaceTreeFile.NodeTree);
            if (node == null)
            {
                detail = "no " + RaceTreeFile.NodeTree;
                return ReasonUnreadable;
            }
            if (!string.Equals(node.GetValue("id"), treeRow.Id, StringComparison.Ordinal))
                return ReasonWrongTree;
            string format = FormatReason(SaveFormat.TreeFormat, SaveFormat.ParseStored(node.GetValue("treeFormatVersion")))
                ?? FormatReason(SaveFormat.RecordingSchemaGeneration,
                    SaveFormat.ParseStored(node.GetValue("recordingSchemaGeneration")));
            if (format != null)
            {
                detail = "the tree";
                return format;
            }

            var load = new ConfigNode(RaceTreeFile.NodeTree);
            foreach (string key in new[] { "id", "treeFormatVersion", "recordingSchemaGeneration" })
                load.AddValue(key, node.GetValue(key));
            withoutRow = TakeNodes(node, rows, load);
            var known = new Dictionary<string, double?>(StringComparer.Ordinal);
            foreach (HeaderRow row in rows)
                Judge(row, name => GravParameterOf(name, bodies, known));
            tree = RecordingTree.Load(load);
            FindEndSplits(node, rows, tree);
            return null;
        }

        /// <summary>Gives each flight that ended Destroyed the splits of the file it ended at, by the rule of the player's
        /// own ghosts (<see cref="BreakupCarriedParts"/>). A split that does not read is passed over: the ship then
        /// explodes whole.</summary>
        private static void FindEndSplits(ConfigNode file, List<HeaderRow> rows, RecordingTree tree)
        {
            var ended = new Dictionary<string, HeaderRow>(StringComparer.Ordinal);
            var endedAt = new Dictionary<string, List<HeaderRow>>(StringComparer.Ordinal);
            foreach (HeaderRow row in rows)
            {
                if (row.Reason != null || !tree.Recordings.TryGetValue(row.Row.Id, out Recording rec)
                    || rec.TerminalStateValue != TerminalState.Destroyed)
                    continue;
                ended[row.Row.Id] = row;
                if (string.IsNullOrEmpty(rec.ChildBranchPointId))
                    continue;
                if (!endedAt.TryGetValue(rec.ChildBranchPointId, out List<HeaderRow> at))
                    endedAt[rec.ChildBranchPointId] = at = new List<HeaderRow>();
                at.Add(row);
            }
            if (ended.Count == 0)
                return;
            foreach (ConfigNode split in file.GetNodes(RaceTreeFile.NodeBranchPoint))
            {
                string id = split.GetValue("id");
                if (string.IsNullOrEmpty(id) || id.Length > MaxValueLength || !TryNumber(split, "ut", out double ut)
                    || !int.TryParse(split.GetValue("type"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int type))
                    continue;
                if (endedAt.TryGetValue(id, out List<HeaderRow> linked))
                    foreach (HeaderRow row in linked)
                        Add(row);
                foreach (ConfigNode.Value value in split.values)
                    if (value.name == "parentId" && ended.TryGetValue(value.value, out HeaderRow parent))
                        Add(parent);

                void Add(HeaderRow row)
                {
                    // The file does not say how long the breakup took; it is never longer than the least window.
                    if (!BreakupCarriedParts.IsSplitAtEnd((BranchPointType)type, ut, tree.Recordings[row.Row.Id].ExplicitEndUT, 0.0))
                        return;
                    row.EndSplits = row.EndSplits ?? new List<string>();
                    if (row.EndSplits.Count < MaxEndSplits && !row.EndSplits.Contains(id))
                        row.EndSplits.Add(id);
                }
            }
        }

        /// <summary>Most splits kept for one ending: they all lie within the last half second.</summary>
        private const int MaxEndSplits = 16;

        /// <summary>Gives each row its node, cut, as a child of <paramref name="load"/>. Returns how
        /// many recordings of the file the standing does not list; they are not looked at.</summary>
        private static int TakeNodes(ConfigNode file, List<HeaderRow> rows, ConfigNode load)
        {
            var byId = new Dictionary<string, HeaderRow>(StringComparer.Ordinal);
            foreach (HeaderRow row in rows)
                byId[row.Row.Id] = row;
            int withoutRow = 0;
            foreach (ConfigNode node in file.GetNodes(RaceTreeFile.NodeRecording))
            {
                if (!byId.TryGetValue(node.GetValue("recordingId") ?? "", out HeaderRow row))
                {
                    withoutRow++;
                    continue;
                }
                if (row.Node != null || row.Reason != null)
                {
                    row.Refuse(ReasonDuplicate, null);
                    continue;
                }
                // Asked before the cut: the save's reader would take the first and pass over the rest, no
                // writer repeats a key, and stock's list copies itself for every ten values it is given.
                string unusable = Unusable(node);
                if (unusable != null)
                {
                    row.Refuse(ReasonUnreadable, unusable);
                    continue;
                }
                var cut = new ConfigNode(RaceTreeFile.NodeRecording);
                RaceTreeFile.Cut(node, cut);
                row.Node = load.AddNode(cut);
                row.RecordedName = row.Node.GetValue("vesselName");
                row.Node.RemoveValues("vesselName");
            }
            return withoutRow;
        }

        /// <summary>Why what is shared of the node may not go to the save's reader, or null.</summary>
        private static string Unusable(ConfigNode node)
        {
            HashSet<string> shared = RaceTreeFile.Shared[node.name];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigNode.Value value in node.values)
            {
                if (!shared.Contains(value.name))
                    continue;
                if (!seen.Add(value.name))
                    return "a key twice";
                if (value.value.Length > MaxValueLength && value.name != "vesselName")
                    return "a long " + value.name;
            }
            foreach (ConfigNode child in node.nodes)
            {
                if (!shared.Contains(child.name))
                    continue;
                string inside = !RaceTreeFile.Shared.ContainsKey(child.name) ? "a node named " + child.name
                    : !seen.Add(child.name) ? "a node twice"
                    : Unusable(child);
                if (inside != null)
                    return inside;
            }
            return null;
        }

        // Everything a header takes is judged as text, before it is read: the save's reader takes a
        // number it cannot read for 0, and what "1e999" is differs between runtimes.
        private static void Judge(HeaderRow row, Func<string, double?> gravParameterOf)
        {
            ConfigNode node = row.Node;
            if (!RaceFileNames.IsSafeSharedId(row.Row.Id))
                row.Refuse(ReasonUnsafeId, null);
            if (node == null)
            {
                row.Refuse(ReasonNotInTree, null);
                return;
            }
            string format = FormatReason(SaveFormat.RecordingFormat, row.Row.FormatVersion)
                ?? FormatReason(SaveFormat.RecordingSchemaGeneration, row.Row.SchemaGeneration)
                ?? FormatReason(SaveFormat.RecordingFormat, SaveFormat.ParseStored(node.GetValue("recordingFormatVersion")))
                ?? FormatReason(SaveFormat.RecordingSchemaGeneration,
                    SaveFormat.ParseStored(node.GetValue("recordingSchemaGeneration")));
            if (format != null)
            {
                row.Refuse(format, null);
                // Read as if it were of this build for one answer alone: that the flight before it did
                // not end. No header takes anything else from it.
                node.SetValue("recordingFormatVersion", SaveFormat.RecordingFormat.Current, true);
                node.SetValue("recordingSchemaGeneration", SaveFormat.RecordingSchemaGeneration.Current, true);
                return;
            }

            double startUT, endUT;
            if (!TryNumber(node, "explicitStartUT", out startUT) || !TryNumber(node, "explicitEndUT", out endUT))
            {
                row.Refuse(ReasonBadNumber, "time");
                return;
            }
            if (endUT < startUT)
                row.Refuse(ReasonBadTime, null);
            if (node.HasValue("terrainHeightAtEnd") && !TryNumber(node, "terrainHeightAtEnd", out _))
                row.Refuse(ReasonBadNumber, "terrainHeightAtEnd");
            string endBody = node.GetValue("endpointBodyName");
            if (!string.IsNullOrEmpty(endBody) && gravParameterOf(endBody) == null)
                row.Refuse(ReasonMissingBody, endBody);
            JudgePosition(row, node.GetNode(RaceTreeFile.NodeTerminalPosition), gravParameterOf);
            JudgePosition(row, node.GetNode(RaceTreeFile.NodeSurfacePosition), gravParameterOf);
            string orbitBody = node.GetValue("tOrbBody");
            if (string.IsNullOrEmpty(orbitBody))
                return;
            if (!TryNumbers(node, OrbitNumbers, out double[] orbit))
                row.Refuse(ReasonBadNumber, "orbit");
            else if (gravParameterOf(orbitBody) == null)
                row.Refuse(ReasonMissingBody, orbitBody);
            else if (!CanSolveTerminalOrbit(
                new RivalFlightHeader
                {
                    EndUT = endUT,
                    TerminalOrbitInclination = orbit[0],
                    TerminalOrbitEccentricity = orbit[1],
                    TerminalOrbitSemiMajorAxis = orbit[2],
                    TerminalOrbitLAN = orbit[3],
                    TerminalOrbitArgumentOfPeriapsis = orbit[4],
                    TerminalOrbitMeanAnomalyAtEpoch = orbit[5],
                    TerminalOrbitEpoch = orbit[6]
                },
                gravParameterOf(orbitBody).Value))
                row.Refuse(ReasonBadOrbit, null);
        }

        private static void JudgePosition(HeaderRow row, ConfigNode position, Func<string, double?> gravParameterOf)
        {
            if (position == null)
                return;
            string body = position.GetValue("body") ?? "";
            if (!TryNumbers(position, PositionNumbers, out _))
                row.Refuse(ReasonBadNumber, position.name);
            else if (gravParameterOf(body) == null)
                row.Refuse(ReasonMissingBody, body);
        }

        private static double? GravParameterOf(
            string body, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, Dictionary<string, double?> known)
        {
            if (!known.TryGetValue(body, out double? gravParameter))
                known[body] = gravParameter = bodies(body)?.Rotation.GravParameter;
            return gravParameter;
        }

        /// <summary>Null when this build reads a node stamped <paramref name="stored"/>, else the reason.</summary>
        private static string FormatReason(SaveFormatInfo format, int? stored)
        {
            switch (format.Classify(stored))
            {
                case SaveFormatClass.Current:
                    return null;
                case SaveFormatClass.Newer:
                    return ReasonNewerFormat;
                case SaveFormatClass.Upgradable:
                    return SaveFormat.HasUpgradePath(format, stored.Value) ? null : ReasonOlderFormat;
                default:
                    return ReasonOlderFormat;
            }
        }

        private static bool TryNumbers(ConfigNode node, string[] keys, out double[] values)
        {
            values = new double[keys.Length];
            for (int i = 0; i < keys.Length; i++)
                if (!TryNumber(node, keys[i], out values[i]))
                    return false;
            return true;
        }

        private static bool TryNumber(ConfigNode node, string key, out double value)
        {
            return double.TryParse(node.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !Bad(value);
        }

        /// <summary>The header of a flight; from its row alone when it is refused.</summary>
        private static RivalFlightHeader HeaderOf(
            Standing standing, HeaderRow row, Recording rec, List<Recording> tree)
        {
            StandingRecording listed = row.Row;
            var header = new RivalFlightHeader
            {
                PlayerId = standing.PlayerId,
                RecordingId = listed.Id,
                TreeId = listed.TreeId,
                VesselName = ShownName(standing, row),
                RecordingFormatVersion = listed.FormatVersion,
                StartUT = listed.StartUT,
                EndUT = listed.EndUT,
                Playable = row.Reason == null,
                UnplayableReason = row.Reason,
                TerrainHeightAtEnd = double.NaN,
            };
            if (row.Reason != null)
                return header;
            header.StartUT = rec.ExplicitStartUT;
            header.EndUT = rec.ExplicitEndUT;
            header.IsDebris = rec.IsDebris;
            header.ParentAnchored = !string.IsNullOrEmpty(rec.ParentAnchorRecordingId);
            header.TerminalStateValue = rec.TerminalStateValue;
            header.QuietDestroyedEnd = rec.QuietDestroyedEnd;
            header.CaughtUT = PredictedTouchdownStockFate.IsMergedAwayCrash(rec) ? rec.MergedAwayUT : (double?)null;
            header.EndIsLinkedOldTip = LinkedOldTip.Is(rec, tree);
            header.TerminalPosition = rec.TerminalPosition;
            header.SurfacePos = rec.SurfacePos;
            header.TerrainHeightAtEnd = rec.TerrainHeightAtEnd;
            header.EndpointPhase = rec.EndpointPhase;
            header.EndpointBodyName = rec.EndpointBodyName;
            header.TerminalOrbitBody = rec.TerminalOrbitBody;
            header.TerminalOrbitSemiMajorAxis = rec.TerminalOrbitSemiMajorAxis;
            header.TerminalOrbitEccentricity = rec.TerminalOrbitEccentricity;
            header.TerminalOrbitInclination = rec.TerminalOrbitInclination;
            header.TerminalOrbitLAN = rec.TerminalOrbitLAN;
            header.TerminalOrbitArgumentOfPeriapsis = rec.TerminalOrbitArgumentOfPeriapsis;
            header.TerminalOrbitMeanAnomalyAtEpoch = rec.TerminalOrbitMeanAnomalyAtEpoch;
            header.TerminalOrbitEpoch = rec.TerminalOrbitEpoch;
            header.ChainId = rec.ChainId;
            header.ChainIndex = rec.ChainIndex;
            header.ChainBranch = rec.ChainBranch;
            header.ParentBranchPointId = rec.ParentBranchPointId;
            header.ChildBranchPointId = rec.ChildBranchPointId;
            header.EndSplitIds = row.EndSplits?.ToArray();
            return header;
        }

        /// <summary>The name its owner sees; the tree holds the one it was recorded with.</summary>
        private static string ShownName(Standing standing, HeaderRow row)
        {
            if (!standing.VesselNames.TryGetValue(row.Row.Id, out string name) || string.IsNullOrEmpty(name))
                name = row.RecordedName ?? "";
            return RaceText.Clean(name, RaceText.MaxVesselNameLength, 1);
        }
    }
}
