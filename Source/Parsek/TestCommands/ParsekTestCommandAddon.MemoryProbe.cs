// [ERS-exempt] The MemoryProbe seam verb counts RecordingStore.CommittedRecordings and
// Ledger.Actions RAW: a leak soak measures what the stores HOLD, superseded and tombstoned
// rows included, which the ERS / ELS views would hide; see scripts/ers-els-audit-allowlist.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// MemoryProbe partial: the thin applier for the automation-only <c>MemoryProbe</c> verb.
    /// Every decision is delegated to the pure sibling <see cref="TestCommandMemoryProbe"/>;
    /// this file runs the collection, polls the asset unload, reads the live numbers and the
    /// save folder's footprint, and logs the one <c>memprobe</c> line.
    ///
    /// <para>NON-MUTATING: it reads process memory, Unity's object lists, Parsek's stores and
    /// the save folder's file sizes; it writes nothing a save captures.</para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        // Two-phase state for the in-flight probe, read only by TryCompleteMemoryProbe while
        // completionVerb == TestCommandMemoryProbe.Verb.
        private string memoryProbeLabel;
        private AsyncOperation memoryProbeUnload;
        private int memoryProbeUnloadDoneFrame = -1;

        // The material names of the probe before, for the growth line. The seam's addon lives as
        // long as the process, and so does this.
        private Dictionary<string, int> memoryProbeMaterialsBefore;
        private string memoryProbeMaterialsLabel;

        private void MemoryProbeImpl(ParsedCommand cmd)
        {
            string rawLabel = ArgOrNull(cmd, TestCommandMemoryProbe.LabelArgKey);
            string rawCollect = ArgOrNull(cmd, TestCommandMemoryProbe.CollectArgKey);
            if (!TestCommandMemoryProbe.TryParseArgs(rawLabel, rawCollect,
                    out string label, out bool collect, out string reject))
            {
                ParsekLog.Warn(Tag, $"memoryprobe rejected reason={reject} label={rawLabel ?? string.Empty} "
                    + $"collect={rawCollect ?? string.Empty}");
                SetExecResult("REJECTED", null, $"{reject} label={rawLabel ?? string.Empty}");
                return;
            }

            if (!collect)
            {
                // Single-phase: measure what is live now, garbage included.
                SetExecResult("OK", MeasureAndLogMemoryProbe(label, false, "0.0"), null);
                return;
            }

            memoryProbeLabel = label;
            memoryProbeUnloadDoneFrame = -1;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            memoryProbeUnload = Resources.UnloadUnusedAssets();
            ParsekLog.Info(Tag, $"memoryprobe armed label={label} collect=true frame={Time.frameCount}");
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteMemoryProbe(double now)
        {
            bool unloadDone = memoryProbeUnload == null || memoryProbeUnload.isDone;
            if (unloadDone && memoryProbeUnloadDoneFrame < 0)
                memoryProbeUnloadDoneFrame = Time.frameCount;
            int framesSince = memoryProbeUnloadDoneFrame < 0 ? 0 : Time.frameCount - memoryProbeUnloadDoneFrame;
            double budget = DeferralBudget.BudgetSeconds(TestCommandMemoryProbe.Verb);
            bool expired = DeferralBudget.ShouldTimeout(completionStartedAt, now, budget);
            MemoryProbePollOutcome outcome = TestCommandMemoryProbe.DecidePoll(unloadDone, framesSince, expired);
            if (outcome == MemoryProbePollOutcome.NotYet)
                return;

            string id = completionId;
            long seq = completionSeq;
            string verb = completionVerb;
            string label = memoryProbeLabel;
            memoryProbeUnload = null;
            memoryProbeUnloadDoneFrame = -1;
            ClearTwoPhase();

            CultureInfo ic = CultureInfo.InvariantCulture;
            string elapsedText = (now - completionStartedAt).ToString("F1", ic);
            if (outcome == MemoryProbePollOutcome.TimedOut)
            {
                ParsekLog.Error(Tag, $"memoryprobe timed out label={label} elapsed={elapsedText}s "
                    + $"budget={budget.ToString("F0", ic)}s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null,
                    TestCommandMemoryProbe.TimeoutReason, dequeueHead: true);
                return;
            }

            List<KeyValuePair<string, string>> payload;
            try
            {
                // The unload can free managed wrappers; collect once more so gcBytes reads the
                // live set.
                GC.Collect();
                payload = MeasureAndLogMemoryProbe(label, true, elapsedText);
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, $"memoryprobe measure threw label={label}: {ex.GetType().Name}: {ex.Message}");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null,
                    $"{TestCommandMemoryProbe.MeasureFailedReason} reason=threw-{ex.GetType().Name}",
                    dequeueHead: true);
                return;
            }
            EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
        }

        private List<KeyValuePair<string, string>> MeasureAndLogMemoryProbe(
            string label, bool collect, string elapsedText)
        {
            var metrics = new List<KeyValuePair<string, long>>(64);
            AppendMemoryProbeRuntimeMetrics(metrics);
            AppendMemoryProbeObjectMetrics(metrics);
            AppendMemoryProbeStoreMetrics(metrics);
            TestCommandMemoryProbe.AppendFootprint(metrics, ReadSaveFootprint());
            ParsekLog.Info(Tag, TestCommandMemoryProbe.FormatLine(label, collect, metrics, elapsedText));
            LogMemoryProbeMaterialGrowth(label);
            return TestCommandMemoryProbe.BuildPayload(label, metrics);
        }

        private void LogMemoryProbeMaterialGrowth(string label)
        {
            Dictionary<string, int> now;
            try
            {
                Material[] all = Resources.FindObjectsOfTypeAll<Material>();
                var names = new List<string>(all.Length);
                for (int i = 0; i < all.Length; i++)
                    names.Add(all[i] != null ? all[i].name : null);
                now = TestCommandMemoryProbe.CountByName(names);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"memoryprobe material names failed label={label}: {ex.GetType().Name}: {ex.Message}");
                return;
            }
            string line = TestCommandMemoryProbe.FormatMaterialGrowthLine(
                label, memoryProbeMaterialsLabel, memoryProbeMaterialsBefore, now);
            if (line != null)
                ParsekLog.Info(Tag, line);
            memoryProbeMaterialsBefore = now;
            memoryProbeMaterialsLabel = label;
        }

        private static void AppendMemoryProbeRuntimeMetrics(List<KeyValuePair<string, long>> m)
        {
            m.Add(Metric("gcBytes", () => GC.GetTotalMemory(false)));
            m.Add(Metric("unityAllocated", () => UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()));
            m.Add(Metric("unityReserved", () => UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong()));
            m.Add(Metric("monoUsed", () => UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong()));
            m.Add(Metric("monoHeap", () => UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong()));
            m.Add(Metric("textureMemory",
                () => TestCommandMemoryProbe.ClampUnsigned(Texture.currentTextureMemory)));
        }

        private static void AppendMemoryProbeObjectMetrics(List<KeyValuePair<string, long>> m)
        {
            // gameObjects = the active scene objects; gameObjectsAll also counts inactive ones
            // and loaded prefabs, where a hidden ghost left behind would sit.
            m.Add(Metric("gameObjects", () => UnityEngine.Object.FindObjectsOfType<GameObject>().Length));
            m.Add(Metric("gameObjectsAll", () => Resources.FindObjectsOfTypeAll<GameObject>().Length));
            m.Add(Metric("meshes", () => Resources.FindObjectsOfTypeAll<Mesh>().Length));
            m.Add(Metric("materials", () => Resources.FindObjectsOfTypeAll<Material>().Length));
            m.Add(Metric("textures", () => Resources.FindObjectsOfTypeAll<Texture>().Length));
            m.Add(Metric("vessels", () => FlightGlobals.Vessels != null
                ? FlightGlobals.Vessels.Count : TestCommandMemoryProbe.Unavailable));
            m.Add(Metric("ghostMapVessels", () => GhostMapPresence.RegisteredGhostMapVesselCount));
            m.Add(Metric("mapStateEntries", () => GhostMapPresence.CountRetainedMapStateEntries()));
            m.Add(Metric("ghostStates", ReadGhostStateCount));
        }

        private static void AppendMemoryProbeStoreMetrics(List<KeyValuePair<string, long>> m)
        {
            m.Add(Metric("recordings", () => RecordingStore.CommittedRecordings.Count));
            m.Add(Metric("trees", () => RecordingStore.CommittedTrees.Count));
            m.Add(Metric("ledgerActions", () => Ledger.Actions.Count));
            m.Add(Metric("gameStateEvents", () => GameStateStore.EventCount));
            m.Add(Metric("contractSnapshots", () => GameStateStore.ContractSnapshots.Count));
            m.Add(Metric("baselines", () => GameStateStore.BaselineCount));
            m.Add(Metric("milestones", () => MilestoneStore.Milestones.Count));
            ParsekScenario scenario = ParsekScenario.Instance;
            m.Add(Metric("rewindPoints", () => scenario != null && scenario.RewindPoints != null
                ? scenario.RewindPoints.Count : TestCommandMemoryProbe.Unavailable));
            m.Add(Metric("supersedes", () => scenario != null && scenario.RecordingSupersedes != null
                ? scenario.RecordingSupersedes.Count : TestCommandMemoryProbe.Unavailable));
            m.Add(Metric("retirements", () => scenario != null && scenario.RecordingRewindRetirements != null
                ? scenario.RecordingRewindRetirements.Count : TestCommandMemoryProbe.Unavailable));
            m.Add(Metric("tombstones", () => scenario != null && scenario.LedgerTombstones != null
                ? scenario.LedgerTombstones.Count : TestCommandMemoryProbe.Unavailable));
            m.Add(Metric("logRateKeys", () => ParsekLog.RateLimitKeyCount));
            m.Add(Metric("logOnChangeKeys", () => ParsekLog.OnChangeKeyCount));
        }

        // The flight engine's ghost states in FLIGHT, the KSC playback's at the Space Center,
        // else unavailable (the Tracking Station draws ghosts through GhostMapPresence alone).
        private static long ReadGhostStateCount()
        {
            if (HighLogic.LoadedScene == GameScenes.FLIGHT && ParsekFlight.Instance != null)
                return ParsekFlight.Instance.ghostStates.Count;
            if (HighLogic.LoadedScene == GameScenes.SPACECENTER)
            {
                ParsekKSC ksc = UnityEngine.Object.FindObjectOfType<ParsekKSC>();
                if (ksc != null) return ksc.GhostStateCountForProbe;
            }
            return TestCommandMemoryProbe.Unavailable;
        }

        // One metric read; a read that throws reports Unavailable and is logged, so one
        // missing reading never loses the whole line.
        private static KeyValuePair<string, long> Metric(string key, Func<long> read)
        {
            long value;
            try
            {
                value = read();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"memoryprobe read failed key={key}: {ex.GetType().Name}: {ex.Message}");
                value = TestCommandMemoryProbe.Unavailable;
            }
            return new KeyValuePair<string, long>(key, value);
        }

        // The loaded save folder's files, relative path and size. Null when no save is loaded
        // or the folder cannot be listed (the footprint keys then read Unavailable).
        private static SaveFootprint ReadSaveFootprint()
        {
            string folder = HighLogic.SaveFolder;
            if (string.IsNullOrEmpty(folder)) return null;
            string dir = Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, "saves"), folder);
            try
            {
                if (!Directory.Exists(dir)) return null;
                string root = Path.GetFullPath(dir);
                var files = new List<KeyValuePair<string, long>>();
                foreach (string path in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                {
                    string full = Path.GetFullPath(path);
                    string rel = full.Length > root.Length ? full.Substring(root.Length) : Path.GetFileName(full);
                    long size;
                    try { size = new FileInfo(full).Length; }
                    catch (Exception) { size = 0; }
                    files.Add(new KeyValuePair<string, long>(rel, size));
                }
                return TestCommandMemoryProbe.SummarizeFootprint(files);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"memoryprobe footprint failed dir={dir}: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }
    }
}
