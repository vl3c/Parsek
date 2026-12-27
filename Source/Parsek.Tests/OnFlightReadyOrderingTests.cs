using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Regression guards for the 2026-04-09 playtest bug where the player lost
    /// their entire launch recording (46 recordings, full Kerbal X tree) after an
    /// F5 + F9 during a tree-mode flight. Root cause: OnFlightReady called
    /// StartCoroutine(RestoreActiveTreeFromPending) BEFORE ResetFlightReadyState.
    /// The restore coroutine runs synchronously (no yield is hit when
    /// FlightGlobals.ActiveVessel already matches on the first iteration), sets
    /// activeTree, then ResetFlightReadyState nulls it one line later.
    ///
    /// These tests enforce the required ordering in two ways:
    ///   1. A file-scrape regression guard that reads ParsekFlight.cs and
    ///      asserts ResetFlightReadyState() appears before
    ///      StartCoroutine(RestoreActiveTreeFromPending) in the OnFlightReady
    ///      method body.
    ///   2. A phase-sequence test using ParsekLog.TestSinkForTesting that walks
    ///      the expected RecState emissions and asserts ResetFlightReady:entry
    ///      fires before Restore:start / matched / after-start.
    /// </summary>
    [Collection("Sequential")]
    public class OnFlightReadyOrderingTests : IDisposable
    {
        public OnFlightReadyOrderingTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        /// <summary>
        /// Source-level regression guard. Reads ParsekFlight.cs, finds the
        /// OnFlightReady method body, and asserts that ResetFlightReadyState()
        /// is called BEFORE StartCoroutine(RestoreActiveTreeFromPending(...)).
        /// If this test fails, the ordering invariant from the 2026-04-09 bug
        /// has been reintroduced — the restore coroutine will run synchronously
        /// and the reset will null out the activeTree it just set.
        /// </summary>
        [Fact]
        public void OnFlightReady_ResetCalledBeforeRestoreCoroutine()
        {
            string parsekFlightPath = LocateParsekFlightSource();
            Assert.True(File.Exists(parsekFlightPath),
                $"ParsekFlight.cs not found at {parsekFlightPath}");

            string src = SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadText(parsekFlightPath));

            // Isolate the OnFlightReady method body by walking brace depth
            // from the opening brace to its matching close. This is more
            // robust than a fixed-size window — the method can grow without
            // breaking the guard, and the landmarks are guaranteed to be
            // searched inside the real method body, not spillover code.
            int methodStart = src.IndexOf("void OnFlightReady()", StringComparison.Ordinal);
            Assert.True(methodStart >= 0,
                "OnFlightReady() method not found in ParsekFlight.cs — " +
                "did the method get renamed? Update this regression test.");

            int openBrace = src.IndexOf('{', methodStart);
            Assert.True(openBrace >= 0,
                "OnFlightReady() has no opening brace after its signature — " +
                "ParsekFlight.cs is malformed.");

            int depth = 0;
            int closeBrace = -1;
            for (int i = openBrace; i < src.Length; i++)
            {
                char c = src[i];
                if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) { closeBrace = i; break; }
                }
            }
            Assert.True(closeBrace >= 0,
                "OnFlightReady() has unbalanced braces — ParsekFlight.cs is malformed.");

            // methodBody spans from the method signature through its closing
            // brace, inclusive. The indices returned by IndexOf are relative
            // to this substring, so `resetIdx < restoreIdx` correctly compares
            // positions within the real method body.
            string methodBody = src.Substring(methodStart, closeBrace - methodStart + 1);

            int resetIdx = methodBody.IndexOf("ResetFlightReadyState();", StringComparison.Ordinal);
            int restoreIdx = methodBody.IndexOf(
                "StartCoroutine(RestoreActiveTreeFromPending()",
                StringComparison.Ordinal);

            Assert.True(resetIdx >= 0,
                "OnFlightReady() does not call ResetFlightReadyState() — " +
                "the flight-ready reset must remain in OnFlightReady.");
            Assert.True(restoreIdx >= 0,
                "OnFlightReady() does not call StartCoroutine(RestoreActiveTreeFromPending()) — " +
                "the quickload-resume restore path is missing.");

            Assert.True(
                resetIdx < restoreIdx,
                "REGRESSION: OnFlightReady calls StartCoroutine(RestoreActiveTreeFromPending) " +
                "BEFORE ResetFlightReadyState(). This reintroduces the 2026-04-09 playtest bug: " +
                "the restore coroutine runs synchronously when ActiveVessel already matches, " +
                "sets activeTree, and then ResetFlightReadyState nulls it on the next line — " +
                "losing the entire launch tree on F5/F9. Move ResetFlightReadyState() back " +
                "above the StartCoroutine(RestoreActiveTreeFromPending()) call.");
        }

        /// <summary>
        /// Documentation-in-code for the expected post-fix phase sequence.
        /// Uses the <see cref="ParsekLog.TestSinkForTesting"/> pattern to emit
        /// five phases in the post-fix order and asserts they come back out
        /// in that order. This test does NOT drive the real OnFlightReady
        /// (which would require Unity) — so it cannot catch a regression
        /// inside OnFlightReady itself. That job belongs to the file-scrape
        /// test above. What this test does provide:
        ///
        ///   * A canonical phase-sequence example that future playtest-log
        ///     readers can compare against.
        ///   * A regression marker if a phase tag is renamed — the string
        ///     literal assertions below will fail loudly.
        ///   * A smoke test that the five distinct phases land in the log
        ///     in insertion order (which is <see cref="RecorderStateLog.RecState"/>'s
        ///     contract).
        /// </summary>
        [Fact]
        public void PhaseSequence_DocumentsExpectedOrder()
        {
            var lines = new System.Collections.Generic.List<string>();
            ParsekLog.TestSinkForTesting = line => lines.Add(line);

            // Pre-OnFlightReady state: tree was saved as isActive and has been
            // stashed back as pending-Limbo by OnLoad's TryRestoreActiveTreeNode.
            var stashedTree = new RecordingTree
            {
                Id = "treeREGRESSION",
                TreeName = "RegressionVessel",
                ActiveRecordingId = "recACTIVE00001",
            };
            stashedTree.Recordings["recACTIVE00001"] = new Recording
            {
                RecordingId = "recACTIVE00001",
                VesselName = "RegressionVessel",
                TreeId = stashedTree.Id,
            };

            var preOnFlightReady = RecorderStateSnapshot.CaptureFromParts(
                activeTree: null,   // Scene just loaded — no live tree yet
                recorder: null,
                pendingTree: stashedTree,
                pendingTreeState: PendingTreeState.Limbo,
                pendingStandalone: null,
                pendingSplitRecorder: null,
                pendingSplitInProgress: false,
                currentUT: 17000.0,
                loadedScene: GameScenes.FLIGHT);

            // Phase 1: OnFlightReady fires first thing
            RecorderStateLog.RecState("OnFlightReady", preOnFlightReady);

            // Phase 2: ResetFlightReadyState runs BEFORE the coroutine. In the
            // buggy pre-fix ordering, this fired AFTER Restore:after-start and
            // nulled the freshly-restored activeTree.
            RecorderStateLog.RecState("ResetFlightReady:entry", preOnFlightReady);

            // Phase 3-5: RestoreActiveTreeFromPending runs (synchronously when
            // ActiveVessel matches on first iteration) and rebuilds activeTree.
            RecorderStateLog.RecState("Restore:start", preOnFlightReady);
            RecorderStateLog.RecState("Restore:matched", preOnFlightReady);

            // Restore:after-start sees the live tree back up.
            var postRestore = RecorderStateSnapshot.CaptureFromParts(
                activeTree: stashedTree,
                recorder: new FlightRecorder { ActiveTree = stashedTree },
                pendingTree: null,
                pendingTreeState: PendingTreeState.Finalized,
                pendingStandalone: null,
                pendingSplitRecorder: null,
                pendingSplitInProgress: false,
                currentUT: 17000.0,
                loadedScene: GameScenes.FLIGHT);
            RecorderStateLog.RecState("Restore:after-start", postRestore);

            var recStateLines = lines.FindAll(l => l.Contains("[RecState]"));
            Assert.Equal(5, recStateLines.Count);

            // Extract phase tags in order and assert the expected sequence.
            string[] expectedOrder = {
                "OnFlightReady",
                "ResetFlightReady:entry",
                "Restore:start",
                "Restore:matched",
                "Restore:after-start",
            };
            for (int i = 0; i < expectedOrder.Length; i++)
            {
                Assert.Contains($"[{expectedOrder[i]}]", recStateLines[i]);
            }

            // Ordering assertion: ResetFlightReady:entry must precede Restore:start.
            int resetIdx = recStateLines.FindIndex(l => l.Contains("[ResetFlightReady:entry]"));
            int restoreStartIdx = recStateLines.FindIndex(l => l.Contains("[Restore:start]"));
            Assert.True(resetIdx >= 0 && restoreStartIdx >= 0);
            Assert.True(resetIdx < restoreStartIdx,
                "ResetFlightReady:entry must fire BEFORE Restore:start to guarantee " +
                "the restore coroutine's activeTree assignment survives. If this fails, " +
                "the OnFlightReady ordering has regressed — see the 2026-04-09 playtest bug.");

            // Final state check: after the post-fix sequence, activeTree is restored
            // and alive. Pre-fix would leave activeTree=null with a standalone recording.
            Assert.Contains("mode=tree", recStateLines[4]);
            // Partial match on "treeREGR" because RecorderStateSnapshot truncates
            // tree ids to 8 characters in the rendered [RecState] line.
            Assert.Contains("treeREGR", recStateLines[4]);
        }

        /// <summary>
        /// todo TS-FLY-SKIPS-SCENE-SETUP: a Fly from the Tracking Station or the Space Center
        /// starts its segment before the flight-ready reset, so OnFlightReady leaves early. Every
        /// way out that keeps a flight running must still evaluate the ghost chains and restore
        /// the vessel holds, else a ship a later mission needs turns real too early. The one exit
        /// without them is the running restore coroutine: the pass that started it ran them.
        /// </summary>
        [Fact]
        public void OnFlightReady_EveryExitRunsTheTimelineSteps()
        {
            string src = SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadText(LocateParsekFlightSource()));
            string body = MethodBody(src, "void OnFlightReady()");

            string[] exits = body.Split(new[] { "return;" }, StringSplitOptions.None);
            Assert.Equal(4, exits.Length); // three early returns and the full path
            Assert.Contains("if (restoringActiveTree)", exits[0]);
            Assert.Contains("RunSceneEntryTimelineStepsIfNotYetRun(\"live-recorder\");", exits[1]);
            Assert.Contains("RunSceneEntryTimelineStepsIfNotYetRun(\"stopped-tree\");", exits[2]);

            // The full path resets the chains first, so it always runs the steps, after the reset
            // and before the pending-tree merge dialog and the crew swap.
            int reset = exits[3].IndexOf("ResetFlightReadyState();", StringComparison.Ordinal);
            int steps = exits[3].IndexOf("RunSceneEntryTimelineSteps(\"flight-ready\");", StringComparison.Ordinal);
            int dialog = exits[3].IndexOf("MaybeShowPendingTreeMergeDialogOnFlightReady();", StringComparison.Ordinal);
            int swap = exits[3].IndexOf("SwapReservedCrewInFlight()", StringComparison.Ordinal);
            Assert.True(reset >= 0 && reset < steps && steps < dialog && dialog < swap);
        }

        [Fact]
        public void SceneEntryTimelineSteps_KeepTheirOrder()
        {
            string src = SourceScanText.StripCSharpComments(File.ReadAllText(Path.Combine(
                Path.GetDirectoryName(LocateParsekFlightSource()), "ParsekFlight.SceneEntry.cs")));
            string body = MethodBody(src, "void RunSceneEntryTimelineSteps(string exit)");
            string[] steps =
            {
                "lastLandedUT = ",
                "SpawnHost.EvaluateAndApplyGhostChains();",
                "PlaybackHost.RestoreReFlyInvokeHoldsFromMarker(",
                "PlaybackHost.RestoreRewindVesselHolds(",
                "OnFlightReadyClaimedPlayerVesselLeave(",
                "SceneEntryVesselScope.SceneEntryActiveVesselPid =",
            };
            int last = -1;
            foreach (string step in steps)
            {
                int at = body.IndexOf(step, StringComparison.Ordinal);
                Assert.True(at > last, "missing or out of order: " + step);
                last = at;
            }
        }

        private static string MethodBody(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, signature + " not found");
            int depth = 0;
            for (int i = src.IndexOf('{', start); i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0)
                    return src.Substring(start, i - start + 1);
            }
            throw new InvalidOperationException(signature + " has unbalanced braces");
        }

        /// <summary>
        /// Walks up from the current test binary directory looking for
        /// Source/Parsek/Controllers/ParsekFlight.cs so the file-scrape guard works
        /// regardless of where dotnet test is invoked from.
        /// </summary>
        private static string LocateParsekFlightSource()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = Path.Combine(dir, "Source", "Parsek", "Controllers", "ParsekFlight.cs");
                if (File.Exists(candidate)) return candidate;
                dir = Path.GetDirectoryName(dir);
            }
            // Fallback: relative to the test project
            return Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "Parsek", "Controllers", "ParsekFlight.cs"));
        }
    }
}
