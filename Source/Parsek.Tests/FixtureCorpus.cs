using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Parsek.Tests
{
    /// <summary>
    /// The committed fixture saves (harness/fixtures/saves and Source/Parsek.Tests/Fixtures),
    /// read once per test process and shared by the sweep classes that walk them.
    ///
    /// Rules every member keeps:
    /// - A caller always gets a FRESH object it may mutate (rebuilt from the packed parse the
    ///   way ConfigNode.CreateCopy builds a copy; the first caller gets the parse itself, which
    ///   the cache does not keep). The optimizer, the forced split rule
    ///   versions and the sidecar loaders mutate what they are handed, so a cached object is
    ///   never given out.
    /// - The cache holds parsed files only, packed (see <see cref="Packed"/>), and the outputs of
    ///   the snapshot sidecar loader, never a Recording, a RecordingTree or a test result.
    /// - Trajectory texts and snapshots are kept by file CONTENT: many fixtures are later states or
    ///   career copies of another one, so about 40% of those files are byte-identical copies, and
    ///   one parse serves them all. Neither reader puts the path into what it returns.
    /// - A file that is missing or fails to read is not cached: the caller sees exactly what the
    ///   uncached read gives it, every time.
    /// - One lock guards the maps: a class outside the Sequential collection may run in
    ///   parallel with one inside it on a host that parallelizes collections.
    /// </summary>
    internal static class FixtureCorpus
    {
        private static readonly object Gate = new object();

        private static List<string> saveDirs;
        private static List<string> fixturesWithTrees;
        private static readonly Dictionary<string, Packed[]> scenarioNodes =
            new Dictionary<string, Packed[]>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Packed> textNodes =
            new Dictionary<string, Packed>(StringComparer.Ordinal);
        private static readonly Dictionary<string, SnapshotResult> snapshots =
            new Dictionary<string, SnapshotResult>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> contentKeys =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> strings =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// A cached ConfigNode in the smallest form that still rebuilds it exactly: its three
        /// fields, its values as name / value pairs (comments only where one exists) and its
        /// children, every string shared through one pool. A parsed ConfigNode spends an object
        /// and a list slot per value on top of the strings, and the snapshot and sidecar texts
        /// repeat most names and many values, so this form is several times smaller.
        /// </summary>
        private sealed class Packed
        {
            internal string Name, Id, Comment;
            internal string[] Pairs;
            internal string[] ValueComments;
            internal Packed[] Children;
        }

        private static string Pooled(string s)
        {
            if (s == null) return null;
            if (strings.TryGetValue(s, out string p)) return p;
            strings[s] = s;
            return s;
        }

        /// <summary>What ConfigNode.AddValue stores for <paramref name="value"/> (stock's private
        /// CleanupInput: line breaks dropped, a tab made a space). Done once here, so a rebuild adds
        /// the value as it is; cleaning a cleaned value again changes nothing.</summary>
        private static string Cleaned(string value)
            => value?.Replace("\n", "").Replace("\r", "").Replace("\t", " ");

        /// <summary>The key of a file's content, read once per path and process.</summary>
        private static string ContentKey(string fullPath)
        {
            if (contentKeys.TryGetValue(fullPath, out string key)) return key;
            byte[] bytes = File.ReadAllBytes(fullPath);
            key = Hash(bytes);
            contentKeys[fullPath] = key;
            return key;
        }

        /// <summary>The length and two independent 64-bit hashes over the content's 8-byte words
        /// (mono's managed SHA-256 took a seventh of a sweep).</summary>
        internal static string Hash(byte[] bytes)
        {
            ulong a = 14695981039346656037UL, b = 0x9E3779B97F4A7C15UL;
            unchecked
            {
                void Mix(ulong word)
                {
                    a = (a ^ word) * 1099511628211UL;
                    a ^= a >> 32;
                    b = (b + word) * 0xFF51AFD7ED558CCDUL;
                    b ^= b >> 29;
                }
                int i = 0;
                for (; i + 8 <= bytes.Length; i += 8) Mix(BitConverter.ToUInt64(bytes, i));
                ulong tail = 0;
                for (; i < bytes.Length; i++) tail = (tail << 8) | bytes[i];
                Mix(tail);
            }
            return bytes.Length.ToString("X") + "-" + a.ToString("X16") + b.ToString("X16");
        }

        /// <summary>The first path of each distinct file content, in the given order: a byte
        /// identical copy in another fixture proves nothing the first one did not.</summary>
        internal static IEnumerable<string> DistinctByContent(IEnumerable<string> paths)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in paths)
            {
                bool first;
                lock (Gate) first = seen.Add(ContentKey(Path.GetFullPath(path)));
                if (first) yield return path;
            }
        }

        private static Packed Pack(ConfigNode node)
        {
            if (node == null) return null;
            int count = node.values.Count;
            var packed = new Packed
            {
                Name = Pooled(node.name),
                Id = Pooled(node.id),
                Comment = node.comment,
                Pairs = new string[count * 2],
            };
            for (int i = 0; i < count; i++)
            {
                ConfigNode.Value v = node.values[i];
                packed.Pairs[2 * i] = Pooled(v.name);
                packed.Pairs[2 * i + 1] = Pooled(Cleaned(v.value));
                if (v.comment != null)
                {
                    if (packed.ValueComments == null) packed.ValueComments = new string[count];
                    packed.ValueComments[i] = v.comment;
                }
            }
            packed.Children = new Packed[node.nodes.Count];
            for (int i = 0; i < packed.Children.Length; i++)
                packed.Children[i] = Pack(node.nodes[i]);
            return packed;
        }

        /// <summary>What ConfigNode.CreateCopy() of the packed node returns: stock's
        /// CopyToRecursive into a new ConfigNode (name and id taken while the copy's are "",
        /// the comment when it is not empty, each value through AddValue(name, value, comment),
        /// each child through AddNode(child.name) and a recursive copy).</summary>
        private static ConfigNode Unpack(Packed packed, bool withoutParts = false)
        {
            if (packed == null) return null;
            var node = new ConfigNode();
            UnpackInto(packed, node, withoutParts);
            return node;
        }

        private static void UnpackInto(Packed packed, ConfigNode node, bool withoutParts)
        {
            if (node.name == "") node.name = packed.Name;
            if (node.id == "") node.id = packed.Id;
            if (!string.IsNullOrEmpty(packed.Comment)) node.comment = packed.Comment;
            string[] pairs = packed.Pairs;
            for (int i = 0; i < pairs.Length; i += 2)
            {
                string comment = packed.ValueComments?[i / 2];
                // AddValue on a value that is already cleaned is this Add; it refuses a null one.
                if (pairs[i + 1] == null) node.AddValue(pairs[i], null, comment);
                else node.values.Add(new ConfigNode.Value(pairs[i], pairs[i + 1], comment));
            }
            foreach (Packed child in packed.Children)
                if (!withoutParts || child.Name != "PART")
                    UnpackInto(child, node.AddNode(child.Name), withoutParts);
        }

        /// <summary>
        /// What ConfigNode.Load(path) returns, read several times faster. Stock's reader
        /// (decompiled ConfigNode.PreFormatConfig) searches every line for "//" and the braces by
        /// culture rules and rebuilds it in a list, which was two thirds of the first sweep's time.
        /// This one reads the lines the way a save or sidecar is written (a value, a node name, or a
        /// brace alone on its line) with the same trimming, comment and split rules, and hands the
        /// whole file to stock at the first line of any other form. Nodes and values go through
        /// stock's own constructors and lists. <c>FixtureCorpusReaderTests</c> compares the two.
        /// With <paramref name="parent"/>, a child of a top-level node of that name is read only
        /// when it is called <paramref name="childOnly"/>.
        /// </summary>
        internal static ConfigNode LoadNode(string path, string parent = null, string childOnly = null)
        {
            return TryReadPlain(File.ReadAllText(path), parent, childOnly, out ConfigNode root) ? root : ConfigNode.Load(path);
        }

        internal static bool TryReadPlain(string text, string parent, string childOnly, out ConfigNode root)
        {
            root = null;
            var open = new List<ConfigNode> { new ConfigNode("root") };
            string pending = null;      // a node name whose "{" is still to come
            int skipDepth = 0;          // open braces inside a child that is not read
            bool any = false;
            int next = 0;
            while (next < text.Length)
            {
                // One line, [start, end), as File.ReadAllLines cuts it (the empty line a "\r\n"
                // leaves is skipped like any other); then the comment, and the trim.
                int start = next, equal = -1, slash = -1;
                bool brace = false, foreign = false;
                int end = start;
                for (; end < text.Length; end++)
                {
                    char c = text[end];
                    if (c == '\n' || c == '\r') break;
                    if (c == '=') { if (equal < 0) equal = end; }
                    else if (c == '/') { if (slash < 0) slash = end; }
                    else if (c == '{' || c == '}') brace = true;
                    else if (c > 0x7E || (c < 0x20 && c != '\t')) foreign = true;
                }
                next = end + 1;
                if (slash >= 0)
                {
                    // Stock looks for "//" by culture rules, which see through some characters.
                    if (foreign) return false;
                    for (; slash + 1 < end; slash++)
                        if (text[slash] == '/' && text[slash + 1] == '/') { end = slash; break; }
                    if (equal >= end) equal = -1;
                }
                while (start < end && char.IsWhiteSpace(text[start])) start++;
                while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
                if (start == end) continue;
                any = true;
                if (brace && end - start > 1) return false;
                if (text[start] == '{')
                {
                    if (pending == null) return false;
                    if (skipDepth > 0) { skipDepth++; pending = null; continue; }
                    if (parent != null && open.Count == 2 && open[1].name == parent && pending != childOnly)
                    {
                        skipDepth = 1;
                        pending = null;
                        continue;
                    }
                    var child = new ConfigNode(pending);
                    open[open.Count - 1].nodes.Add(child);
                    open.Add(child);
                    pending = null;
                    continue;
                }
                if (pending != null) return false;
                if (text[start] == '}')
                {
                    if (skipDepth > 0) { skipDepth--; continue; }
                    if (open.Count == 1) return false;
                    open.RemoveAt(open.Count - 1);
                    continue;
                }
                if (equal < 0) { pending = text.Substring(start, end - start); continue; }
                if (skipDepth > 0) continue;
                open[open.Count - 1].values.Add(new ConfigNode.Value(
                    Trimmed(text, start, equal), Trimmed(text, equal + 1, end)));
            }
            // An unclosed node, a name with no body and an empty file are stock's to judge.
            if (!any || pending != null || skipDepth > 0 || open.Count != 1) return false;
            root = open[0];
            return true;
        }

        private static string Trimmed(string text, int start, int end)
        {
            while (start < end && char.IsWhiteSpace(text[start])) start++;
            while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
            return text.Substring(start, end - start);
        }

        internal static string RepoRoot()
        {
            return Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
        }

        internal static string HarnessSavesRoot()
            => Path.Combine(RepoRoot(), "harness", "fixtures", "saves");

        /// <summary>Every fixture save folder (one per persistent.sfs) under both roots, sorted
        /// on the '/' form of the path so the order is the same on every host.</summary>
        internal static IReadOnlyList<string> SaveDirs()
        {
            lock (Gate)
            {
                if (saveDirs != null) return saveDirs;
                var list = new List<string>();
                var roots = new[]
                {
                    HarnessSavesRoot(),
                    Path.Combine(RepoRoot(), "Source", "Parsek.Tests", "Fixtures"),
                };
                foreach (string root in roots)
                {
                    if (!Directory.Exists(root)) continue;
                    // '\' (0x5C) sorts after the letters and '/' (0x2F) before them, so the raw
                    // Windows path would put C2CareerPostFix\ before C2Career\.
                    foreach (string sfs in Directory.GetFiles(root, "persistent.sfs", SearchOption.AllDirectories)
                        .OrderBy(p => p.Replace('\\', '/'), StringComparer.Ordinal))
                        list.Add(Path.GetDirectoryName(sfs));
                }
                saveDirs = list;
                return saveDirs;
            }
        }

        /// <summary>The harness fixture names (folder names under harness/fixtures/saves) whose
        /// persistent.sfs holds a RECORDING_TREE, sorted ordinally.</summary>
        internal static IReadOnlyList<string> FixturesWithTrees()
        {
            lock (Gate)
            {
                if (fixturesWithTrees != null) return fixturesWithTrees;
                var list = new List<string>();
                foreach (string dir in Directory.GetDirectories(HarnessSavesRoot()))
                {
                    string sfs = Path.Combine(dir, "persistent.sfs");
                    if (File.Exists(sfs) && File.ReadAllText(sfs).Contains("RECORDING_TREE"))
                        list.Add(Path.GetFileName(dir));
                }
                list.Sort(StringComparer.Ordinal);
                fixturesWithTrees = list;
                return fixturesWithTrees;
            }
        }

        /// <summary>Fresh copies of every ParsekScenario node of the save's persistent.sfs, in
        /// file order (GAME's SCENARIO children, or the root's when there is no GAME node).
        /// Null when the file does not load.</summary>
        internal static ConfigNode[] ScenarioNodes(string saveDir)
        {
            string key = Path.GetFullPath(saveDir);
            lock (Gate)
            {
                if (!scenarioNodes.TryGetValue(key, out Packed[] cached))
                {
                    string sfs = Path.Combine(key, "persistent.sfs");
                    if (!File.Exists(sfs))
                        return null;
                    // Only the SCENARIO children are asked for; the vessels are most of the file.
                    ConfigNode root = LoadNode(sfs, "GAME", "SCENARIO");
                    if (root == null)
                        return null;
                    ConfigNode game = root.GetNode("GAME") ?? root;
                    cached = game.GetNodes("SCENARIO")
                        .Where(n => n.GetValue("name") == "ParsekScenario")
                        .Select(Pack)
                        .ToArray();
                    scenarioNodes[key] = cached;
                }
                return cached.Select(n => Unpack(n)).ToArray();
            }
        }

        /// <summary>A fresh copy of the save's first ParsekScenario node, or null.</summary>
        internal static ConfigNode ScenarioNode(string saveDir)
        {
            ConfigNode[] all = ScenarioNodes(saveDir);
            return all != null && all.Length > 0 ? all[0] : null;
        }

        /// <summary>The scenario node of a harness fixture by its folder name.</summary>
        internal static ConfigNode HarnessScenarioNode(string fixture)
            => ScenarioNode(Path.Combine(HarnessSavesRoot(), fixture));

        /// <summary>A fresh copy of a ConfigNode text file (a .prec.txt sidecar) as
        /// ConfigNode.Load reads it. A missing file goes straight to ConfigNode.Load, uncached.</summary>
        internal static ConfigNode LoadTextNode(string path)
        {
            string full = Path.GetFullPath(path);
            lock (Gate)
            {
                if (!contentKeys.ContainsKey(full) && !File.Exists(full))
                    return ConfigNode.Load(path);
                string key = ContentKey(full);
                if (!textNodes.TryGetValue(key, out Packed cached))
                {
                    ConfigNode loaded = LoadNode(full);
                    if (loaded == null)
                        return null;
                    cached = Pack(loaded);
                    textNodes[key] = cached;
                    return loaded;
                }
                return Unpack(cached);
            }
        }

        /// <summary>The content key of a snapshot file, "" when there is none (which is all the
        /// loader reads of a path besides its log line).</summary>
        private static string SnapshotKey(string path)
            => string.IsNullOrEmpty(path) || !File.Exists(path) ? "" : ContentKey(Path.GetFullPath(path));

        private sealed class SnapshotResult
        {
            internal Packed Vessel;
            internal Packed Ghost;
            internal GhostSnapshotMode Mode;
            internal string Guid;
        }

        /// <summary>A fresh copy of what SnapshotSidecarCodec.TryLoad reads from a craft file; null when there is none or it
        /// cannot be read, which is not kept.</summary>
        internal static ConfigNode LoadSnapshotNode(string path)
        {
            if (!File.Exists(path))
                return null;
            lock (Gate)
            {
                string key = "node|" + ContentKey(Path.GetFullPath(path));
                if (snapshots.TryGetValue(key, out SnapshotResult known))
                    return Unpack(known.Vessel);
                if (!SnapshotSidecarCodec.TryLoad(path, out ConfigNode node, out _))
                    return null;
                snapshots[key] = new SnapshotResult { Vessel = Pack(node) };
                return node;
            }
        }

        /// <summary>
        /// RecordingSidecarStore.LoadSnapshotSidecarsFromPaths with its decoded result kept per
        /// input: the two files' contents, the recording's ghost snapshot mode and, when the recording
        /// carries no launch guid yet, the guid the load backfills. Those are every input the
        /// production loader reads besides its log context, so a hit writes the
        /// same four fields the loader would (as fresh copies). A load that throws is not
        /// cached and throws again on the next call.
        ///
        /// <paramref name="withoutParts"/> leaves the PART nodes out of the copies, for a test that
        /// reads only the vessel's own values and its ORBIT: they are nearly all of a snapshot, and a
        /// sweep that loads every fixture several times spends most of its time copying them.
        /// </summary>
        internal static void LoadSnapshotSidecars(Recording rec, string vesselPath, string ghostPath, bool withoutParts = false)
        {
            if (rec == null)
            {
                RecordingSidecarStore.LoadSnapshotSidecarsFromPaths(rec, vesselPath, ghostPath);
                return;
            }
            bool guidUnknown = string.IsNullOrEmpty(rec.RecordedVesselGuid);
            lock (Gate)
            {
                string key = SnapshotKey(vesselPath) + "|" + SnapshotKey(ghostPath) + "|" + (int)rec.GhostSnapshotMode + "|" + (guidUnknown ? "?" : "known");
                if (!snapshots.TryGetValue(key, out SnapshotResult r))
                {
                    RecordingSidecarStore.LoadSnapshotSidecarsFromPaths(rec, vesselPath, ghostPath);
                    snapshots[key] = new SnapshotResult
                    {
                        Vessel = Pack(rec.VesselSnapshot),
                        Ghost = Pack(rec.GhostVisualSnapshot),
                        Mode = rec.GhostSnapshotMode,
                        Guid = rec.RecordedVesselGuid,
                    };
                    if (withoutParts)
                    {
                        rec.VesselSnapshot = Unpack(snapshots[key].Vessel, true);
                        rec.GhostVisualSnapshot = Unpack(snapshots[key].Ghost, true);
                    }
                    return;
                }
                rec.VesselSnapshot = Unpack(r.Vessel, withoutParts);
                rec.GhostVisualSnapshot = Unpack(r.Ghost, withoutParts);
                rec.GhostSnapshotMode = r.Mode;
                if (guidUnknown && !string.IsNullOrEmpty(r.Guid))
                    rec.RecordedVesselGuid = r.Guid;
            }
        }
    }
}
