using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek.TestCommands
{
    /// <summary>What one poll of an armed memory probe concludes.</summary>
    internal enum MemoryProbePollOutcome
    {
        /// <summary>The asset unload has not finished, or the settle frames have not passed:
        /// poll again next frame.</summary>
        NotYet,

        /// <summary>Settled: measure now and answer OK.</summary>
        Measure,

        /// <summary>The verb's deferral budget expired first: terminal ERROR.</summary>
        TimedOut,
    }

    /// <summary>The save folder's size on disk, split the way a leak soak reads it.</summary>
    internal sealed class SaveFootprint
    {
        internal long SaveBytes;
        internal long SaveFiles;

        /// <summary>Files a lane writes ON PURPOSE: every save-root file other than
        /// <c>persistent.sfs</c> / <c>persistent.loadmeta</c> (named saves, quicksaves and their
        /// loadmeta) plus stock's own <c>Backup/</c> folder. A lane that saves once per cycle
        /// grows these by design.</summary>
        internal long NamedSaveBytes;
        internal long NamedSaveFiles;

        internal long PersistentBytes;
        internal long ParsekBytes;
        internal long ParsekFiles;
        internal long RecordingsBytes;
        internal long RecordingsFiles;
        internal long ParsekSavesBytes;
        internal long ParsekSavesFiles;
        internal long GameStateBytes;
        internal long GameStateFiles;
        internal long RewindPointsBytes;
        internal long RewindPointsFiles;

        /// <summary>Everything but the named saves: the growth a soak judges.</summary>
        internal long NetBytes => SaveBytes - NamedSaveBytes;
        internal long NetFiles => SaveFiles - NamedSaveFiles;
    }

    /// <summary>
    /// Pure half of the ADDITIVE, automation-only <c>MemoryProbe label=&lt;l&gt;
    /// [collect=true|false]</c> seam verb: one measurement of the process's memory, its live
    /// object counts, Parsek's store sizes and the save folder's footprint, logged as ONE
    /// greppable line so a soak lane (RFF-8) can judge growth across repeated cycles
    /// (<c>harness/lib/soakcheck.py</c>, the <c>soak</c> verifier row).
    ///
    /// <para><b>NON-MUTATING.</b> The probe reads; it writes nothing a save captures. With
    /// <c>collect=true</c> (the default) it first runs a full garbage collection, waits for
    /// pending finalizers, collects again and asks Unity to unload unused assets, then waits
    /// for that unload and <see cref="SettleFrames"/> more frames before it measures, so a
    /// reading is the live set, not the garbage the last scene change left behind.</para>
    ///
    /// <para><b>Line.</b> <c>memprobe label=&lt;l&gt; collect=&lt;b&gt; k=v ...</c> on the
    /// TestCommands tag, Info, invariant culture, keys in a fixed order (<see cref="FormatLine"/>).
    /// A value the scene cannot supply (no ghost host, no vessel list) is <c>-1</c>.</para>
    /// </summary>
    internal static class TestCommandMemoryProbe
    {
        internal const string Verb = "MemoryProbe";
        internal const string LabelArgKey = "label";
        internal const string CollectArgKey = "collect";

        /// <summary>The label rule is CaptureScreenshot's (filename-safe, one log token).</summary>
        internal const string LabelArgMissingReason = TestCommandCaptureScreenshot.LabelArgMissingReason;
        internal const string LabelArgInvalidReason = TestCommandCaptureScreenshot.LabelArgInvalidReason;

        /// <summary>REJECTED: <c>collect=</c> is present and not exactly <c>true</c> / <c>false</c>.</summary>
        internal const string CollectArgInvalidReason = "memoryprobe-collect-invalid";

        /// <summary>ERROR: the budget ran out before the unload settled.</summary>
        internal const string TimeoutReason = "memoryprobe-timeout";

        /// <summary>ERROR: the measurement threw (the exception type rides on the message).</summary>
        internal const string MeasureFailedReason = "memoryprobe-measure-failed";

        /// <summary>The REJECTED vocabulary, in parse order. hlib.MEMORYPROBE_REASONS mirrors
        /// it (MemoryProbeSourceSyncTests).</summary>
        internal static readonly string[] Reasons =
        {
            "label-arg-missing",
            "label-arg-invalid",
            "memoryprobe-collect-invalid",
        };

        /// <summary>The ERROR vocabulary. hlib.MEMORYPROBE_ERROR_REASONS mirrors it.</summary>
        internal static readonly string[] ErrorReasons =
        {
            "memoryprobe-timeout",
            "memoryprobe-measure-failed",
        };

        /// <summary>Frames waited after the asset unload finished, so objects destroyed by it
        /// are gone from Unity's lists before they are counted.</summary>
        internal const int SettleFrames = 5;

        /// <summary>The first token of the log line; hlib.MEMORYPROBE_LINE_PREFIX mirrors it.</summary>
        internal const string LinePrefix = "memprobe";

        /// <summary>The value written for a metric the scene cannot supply.</summary>
        internal const long Unavailable = -1L;

        /// <summary>The metric keys the OK payload repeats (the rest are in the log line).</summary>
        internal static readonly string[] PayloadKeys =
        {
            "gcBytes", "unityAllocated", "textureMemory", "gameObjectsAll", "vessels",
            "recordings", "ledgerActions", "saveBytes", "saveBytesNet", "saveFilesNet",
        };

        /// <summary>
        /// Parses the REQUIRED <c>label=</c> and the OPTIONAL <c>collect=</c> (default true;
        /// case-sensitive <c>true</c> / <c>false</c>, the seam's bool rule).
        /// </summary>
        internal static bool TryParseArgs(string rawLabel, string rawCollect,
            out string label, out bool collect, out string rejectReason)
        {
            label = null;
            collect = true;
            if (rawLabel == null)
            {
                rejectReason = LabelArgMissingReason;
                return false;
            }
            if (!TestCommandCaptureScreenshot.IsValidLabel(rawLabel))
            {
                rejectReason = LabelArgInvalidReason;
                return false;
            }
            if (rawCollect != null)
            {
                if (rawCollect == "true") collect = true;
                else if (rawCollect == "false") collect = false;
                else
                {
                    rejectReason = CollectArgInvalidReason;
                    return false;
                }
            }
            label = rawLabel;
            rejectReason = null;
            return true;
        }

        /// <summary>
        /// One poll of an armed probe. A settled probe is decided BEFORE the budget, so a
        /// measurement ready on the frame the budget expired is still OK (the DumpMapGeometry
        /// rule). <paramref name="framesSinceUnloadDone"/> counts frames since the unload
        /// reported done (0 on the frame it did).
        /// </summary>
        internal static MemoryProbePollOutcome DecidePoll(
            bool unloadDone, int framesSinceUnloadDone, bool budgetExpired)
        {
            if (unloadDone && framesSinceUnloadDone >= SettleFrames)
                return MemoryProbePollOutcome.Measure;
            if (budgetExpired)
                return MemoryProbePollOutcome.TimedOut;
            return MemoryProbePollOutcome.NotYet;
        }

        /// <summary>
        /// Folds the save folder's files into a <see cref="SaveFootprint"/>. Each entry is a
        /// path RELATIVE to the save folder (either separator) and its size in bytes. Pure:
        /// the applier lists the folder.
        /// </summary>
        internal static SaveFootprint SummarizeFootprint(IEnumerable<KeyValuePair<string, long>> files)
        {
            var fp = new SaveFootprint();
            if (files == null) return fp;
            foreach (var f in files)
            {
                string rel = (f.Key ?? string.Empty).Replace('\\', '/').TrimStart('/');
                if (rel.Length == 0) continue;
                long bytes = f.Value < 0 ? 0 : f.Value;
                fp.SaveBytes += bytes;
                fp.SaveFiles++;

                int slash = rel.IndexOf('/');
                if (slash < 0)
                {
                    if (string.Equals(rel, "persistent.sfs", StringComparison.OrdinalIgnoreCase))
                    {
                        fp.PersistentBytes += bytes;
                    }
                    else if (!string.Equals(rel, "persistent.loadmeta", StringComparison.OrdinalIgnoreCase))
                    {
                        fp.NamedSaveBytes += bytes;
                        fp.NamedSaveFiles++;
                    }
                    continue;
                }

                string top = rel.Substring(0, slash);
                if (string.Equals(top, "Backup", StringComparison.OrdinalIgnoreCase))
                {
                    fp.NamedSaveBytes += bytes;
                    fp.NamedSaveFiles++;
                    continue;
                }
                if (!string.Equals(top, "Parsek", StringComparison.OrdinalIgnoreCase))
                    continue;

                fp.ParsekBytes += bytes;
                fp.ParsekFiles++;
                string rest = rel.Substring(slash + 1);
                int slash2 = rest.IndexOf('/');
                string sub = slash2 < 0 ? string.Empty : rest.Substring(0, slash2);
                if (string.Equals(sub, "Recordings", StringComparison.OrdinalIgnoreCase))
                {
                    fp.RecordingsBytes += bytes;
                    fp.RecordingsFiles++;
                }
                else if (string.Equals(sub, "Saves", StringComparison.OrdinalIgnoreCase))
                {
                    fp.ParsekSavesBytes += bytes;
                    fp.ParsekSavesFiles++;
                }
                else if (string.Equals(sub, "GameState", StringComparison.OrdinalIgnoreCase))
                {
                    fp.GameStateBytes += bytes;
                    fp.GameStateFiles++;
                }
                else if (string.Equals(sub, "RewindPoints", StringComparison.OrdinalIgnoreCase))
                {
                    fp.RewindPointsBytes += bytes;
                    fp.RewindPointsFiles++;
                }
            }
            return fp;
        }

        /// <summary>Appends the footprint's metrics, in the line's fixed order.</summary>
        internal static void AppendFootprint(List<KeyValuePair<string, long>> sink, SaveFootprint fp)
        {
            if (sink == null) return;
            if (fp == null)
            {
                foreach (string key in FootprintKeys)
                    sink.Add(new KeyValuePair<string, long>(key, Unavailable));
                return;
            }
            long[] values =
            {
                fp.SaveBytes, fp.SaveFiles, fp.NetBytes, fp.NetFiles, fp.NamedSaveBytes,
                fp.NamedSaveFiles, fp.PersistentBytes, fp.ParsekBytes, fp.ParsekFiles,
                fp.RecordingsBytes, fp.RecordingsFiles, fp.ParsekSavesBytes, fp.ParsekSavesFiles,
                fp.GameStateBytes, fp.GameStateFiles, fp.RewindPointsBytes, fp.RewindPointsFiles,
            };
            for (int i = 0; i < FootprintKeys.Length; i++)
                sink.Add(new KeyValuePair<string, long>(FootprintKeys[i], values[i]));
        }

        /// <summary>The footprint keys, in line order.</summary>
        internal static readonly string[] FootprintKeys =
        {
            "saveBytes", "saveFiles", "saveBytesNet", "saveFilesNet", "namedSaveBytes",
            "namedSaveFiles", "persistentBytes", "parsekBytes", "parsekFiles",
            "recordingsBytes", "recordingsFiles", "parsekSavesBytes", "parsekSavesFiles",
            "gameStateBytes", "gameStateFiles", "rewindPointsBytes", "rewindPointsFiles",
        };

        /// <summary>
        /// The one log line: <c>memprobe label=&lt;l&gt; collect=&lt;true|false&gt;</c>
        /// then every metric as <c>key=value</c> in the order given, then
        /// <c>elapsed=&lt;s&gt;s</c>. Invariant culture; a null or empty key is skipped.
        /// </summary>
        internal static string FormatLine(string label, bool collect,
            IList<KeyValuePair<string, long>> metrics, string elapsedText)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append(LinePrefix).Append(" label=").Append(label ?? string.Empty)
              .Append(" collect=").Append(collect ? "true" : "false");
            if (metrics != null)
            {
                for (int i = 0; i < metrics.Count; i++)
                {
                    if (string.IsNullOrEmpty(metrics[i].Key)) continue;
                    sb.Append(' ').Append(metrics[i].Key).Append('=')
                      .Append(metrics[i].Value.ToString(ic));
                }
            }
            sb.Append(" elapsed=").Append(elapsedText ?? "?").Append('s');
            return sb.ToString();
        }

        /// <summary>The first token of the material line. It must not read as
        /// <see cref="LinePrefix"/> followed by a label, or the soak row would take it for a probe.</summary>
        internal const string MaterialLinePrefix = "memprobe-materials";

        /// <summary>How many grown names the material line lists.</summary>
        internal const int MaterialNamesListed = 40;

        /// <summary>Counts objects per name; a null or blank name counts as <c>(unnamed)</c>.</summary>
        internal static Dictionary<string, int> CountByName(IEnumerable<string> names)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            if (names == null) return counts;
            foreach (string raw in names)
            {
                string name = string.IsNullOrEmpty(raw) || raw.Trim().Length == 0 ? "(unnamed)" : raw.Trim();
                counts.TryGetValue(name, out int n);
                counts[name] = n + 1;
            }
            return counts;
        }

        /// <summary>
        /// The material line: which names have more materials than at the probe before, largest
        /// growth first, so a soak that grows says WHOSE materials stay. Null when there is no
        /// probe before (<paramref name="before"/> null).
        /// </summary>
        internal static string FormatMaterialGrowthLine(string label, string sinceLabel,
            IDictionary<string, int> before, IDictionary<string, int> now)
        {
            if (before == null || now == null) return null;
            CultureInfo ic = CultureInfo.InvariantCulture;
            var grown = new List<KeyValuePair<string, int>>();
            int added = 0, removed = 0;
            foreach (var kv in now)
            {
                before.TryGetValue(kv.Key, out int was);
                int delta = kv.Value - was;
                if (delta > 0) { grown.Add(new KeyValuePair<string, int>(kv.Key, delta)); added += delta; }
                else removed -= delta;
            }
            foreach (var kv in before)
                if (!now.ContainsKey(kv.Key)) removed += kv.Value;
            grown.Sort((a, b) => a.Value != b.Value
                ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));
            var sb = new StringBuilder();
            sb.Append(MaterialLinePrefix).Append(" label=").Append(label ?? string.Empty)
              .Append(" since=").Append(sinceLabel ?? string.Empty)
              .Append(" added=").Append(added.ToString(ic))
              .Append(" removed=").Append(removed.ToString(ic))
              .Append(" names=").Append(grown.Count.ToString(ic)).Append(" grown:");
            for (int i = 0; i < grown.Count && i < MaterialNamesListed; i++)
                sb.Append(i == 0 ? " '" : ", '").Append(grown[i].Key).Append("'+").Append(grown[i].Value.ToString(ic));
            return sb.ToString();
        }

        /// <summary>The OK payload: the label, then each <see cref="PayloadKeys"/> metric the
        /// measurement carries, in that order.</summary>
        internal static List<KeyValuePair<string, string>> BuildPayload(
            string label, IList<KeyValuePair<string, long>> metrics)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var payload = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("label", label ?? string.Empty),
            };
            if (metrics == null) return payload;
            foreach (string key in PayloadKeys)
            {
                for (int i = 0; i < metrics.Count; i++)
                {
                    if (metrics[i].Key != key) continue;
                    payload.Add(new KeyValuePair<string, string>(key, metrics[i].Value.ToString(ic)));
                    break;
                }
            }
            return payload;
        }

        /// <summary>Clamps an unsigned Unity reading into the line's signed range.</summary>
        internal static long ClampUnsigned(ulong value)
            => value > long.MaxValue ? long.MaxValue : (long)value;
    }
}
