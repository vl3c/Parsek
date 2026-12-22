using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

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
            using (var sha = SHA256.Create())
                key = Convert.ToBase64String(sha.ComputeHash(bytes));
            contentKeys[fullPath] = key;
            return key;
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
                    ConfigNode root = ConfigNode.Load(sfs);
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
                    ConfigNode loaded = ConfigNode.Load(full);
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
