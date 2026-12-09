using System;
using System.Collections.Generic;
using System.IO;
using Parsek.InGameTests;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Alt+F12 Database reload re-creates every startup addon (todo
    /// CHEAT-DATABASE-RELOAD-KSC-GHOSTS, lane CHEATDB-1): the duplicate-init guards log Info
    /// during a reload and drop the duplicate, and the reload cell counts only real Parsek
    /// problems (a Parsek WRN / ERR line, or an exception thrown from Parsek production code).
    /// </summary>
    [Collection("Sequential")]
    public class DatabaseReloadStartupAddonTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public DatabaseReloadStartupAddonTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---- the guard's log line ----

        [Fact]
        public void DuplicateDuringReload_LogsInfoNamingTheReload()
        {
            StartupAddonDuplicate.Log("Harmony", "Awake called after initialization; skipping duplicate PatchAll", true);
            Assert.Contains(logLines, l => l.Contains("[Parsek][INFO][Harmony]")
                && l.Contains("skipping duplicate PatchAll (Database reload re-created the startup addon)"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
        }

        [Fact]
        public void DuplicateOutsideReload_StaysAWarning()
        {
            StartupAddonDuplicate.Log("Toolbar", "Toolbar registration skipped: already registered", false);
            Assert.Contains(logLines, l => l.Contains("[Parsek][WARN][Toolbar]")
                && l.Contains("already registered (second instance outside a Database reload)"));
        }

        [Fact]
        public void ExpectedOnlyDuringReload()
        {
            Assert.True(StartupAddonDuplicate.IsExpected(true));
            Assert.False(StartupAddonDuplicate.IsExpected(false));
        }

        // ---- the guards route through it and drop the duplicate ----

        private static string Root()
        {
            return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
        }

        private static string Source(params string[] parts)
        {
            var all = new List<string> { Root(), "Source", "Parsek" };
            all.AddRange(parts);
            return PartParityStateRulesTests.StripComments(File.ReadAllText(Path.Combine(all.ToArray())));
        }

        private static string GuardBlock(string src, string guard)
        {
            int start = src.IndexOf(guard, StringComparison.Ordinal);
            Assert.True(start >= 0, "guard not found: " + guard);
            int end = src.IndexOf("return;", start, StringComparison.Ordinal);
            Assert.True(end > start);
            return src.Substring(start, end - start);
        }

        [Fact]
        public void HarmonyAndToolbarGuards_LogThroughTheReloadAwareHelper_AndDropTheDuplicate()
        {
            string harmony = GuardBlock(Source("Controllers", "ParsekHarmony.cs"), "if (initialized)");
            Assert.Contains("StartupAddonDuplicate.Log(\"Harmony\",", harmony);
            Assert.Contains("Destroy(gameObject);", harmony);
            Assert.DoesNotContain("ParsekLog.Warn", harmony);

            string toolbar = GuardBlock(Source("UI", "ParsekToolbarRegistration.cs"), "if (registered)");
            Assert.Contains("StartupAddonDuplicate.Log(\"Toolbar\",", toolbar);
            Assert.Contains("Destroy(gameObject);", toolbar);
            Assert.DoesNotContain("ParsekLog.Warn", toolbar);
        }

        [Fact]
        public void SubscriptionHosts_DropTheDuplicateBeforeKeepingItAlive()
        {
            foreach (string[] file in new[]
            {
                new[] { "Controllers", "NoSaveSceneExit.cs" },
                new[] { "Controllers", "SaveFileLoadIntent.cs" },
            })
            {
                string src = Source(file);
                int guard = src.IndexOf("if (subscribed)", StringComparison.Ordinal);
                Assert.True(guard >= 0, file[1]);
                string block = GuardBlock(src, "if (subscribed)");
                Assert.Contains("Destroy(gameObject);", block);
                int keep = src.IndexOf("DontDestroyOnLoad(gameObject);", StringComparison.Ordinal);
                Assert.True(keep > guard, file[1] + ": DontDestroyOnLoad must follow the duplicate check");
            }
        }

        // ---- the reload cell's problem filter ----

        [Fact]
        public void ProblemLine_IsAParsekWarningOrError()
        {
            Assert.True(DatabaseReloadProblemFilter.IsParsekProblemLine("[Parsek][WARN][GhostVisual] x"));
            Assert.True(DatabaseReloadProblemFilter.IsParsekProblemLine("[Parsek][ERROR][Toolbar] x"));
            Assert.False(DatabaseReloadProblemFilter.IsParsekProblemLine(
                "[Parsek][INFO][Harmony] Awake called after initialization; skipping duplicate PatchAll (Database reload re-created the startup addon)"));
            Assert.False(DatabaseReloadProblemFilter.IsParsekProblemLine(null));
        }

        // The stack of KSPCF's intended exception as the flight logged it: the cell's own
        // coroutine is on it, and the old filter (stack.Contains("Parsek")) counted it.
        private const string KspcfStack =
            "KSPCommunityFixes.Performance.KSPCFFastLoader.GameDatabase_StartLoad_Prefix (GameDatabase __instance) (at <00000000000000000000000000000000>:0)\n"
            + "(wrapper dynamic-method) GameDatabase.DMD<GameDatabase::StartLoad>(GameDatabase)\n"
            + "Parsek.InGameTests.CheatMenuFollowUpsInGameTests+<DatabaseReload_KeepsKscGhostsAndRebuildsThem>d__6.MoveNext () (at <00000000000000000000000000000000>:0)\n"
            + "UnityEngine.SetupCoroutine.InvokeMoveNext (System.Collections.IEnumerator enumerator, System.IntPtr returnValueAddress) (at <00000000000000000000000000000000>:0)\n";

        [Fact]
        public void KspcfIntendedTerminate_IsNeverCounted()
        {
            Assert.False(DatabaseReloadProblemFilter.IsParsekException(
                "Exception: " + DatabaseReloadProblemFilter.KspcfIntendedTerminate, KspcfStack));
        }

        [Fact]
        public void ExceptionThrownOutsideParsek_IsNotCounted_EvenWithTheCellOnTheStack()
        {
            Assert.False(DatabaseReloadProblemFilter.IsParsekException("NullReferenceException", KspcfStack));
            Assert.Equal("KSPCommunityFixes.Performance.KSPCFFastLoader.GameDatabase_StartLoad_Prefix (GameDatabase __instance) (at <00000000000000000000000000000000>:0)",
                DatabaseReloadProblemFilter.ThrowingFrame(KspcfStack));
        }

        [Fact]
        public void ExceptionThrownFromParsekProductionCode_IsCounted()
        {
            string stack =
                "UnityEngine.Component.GetComponent[T] () (at <0>:0)\n"
                + "Parsek.ParsekKSC.Update () (at <0>:0)\n";
            Assert.True(DatabaseReloadProblemFilter.IsParsekException("NullReferenceException", stack));

            string patched =
                "(wrapper dynamic-method) PartLoader.DMD<PartLoader::CompileAll>(PartLoader)\n"
                + "Parsek.Patches.SomePatch.Prefix () (at <0>:0)\n";
            Assert.True(DatabaseReloadProblemFilter.IsParsekException("InvalidOperationException", patched));
        }

        [Fact]
        public void ExceptionThrownFromTheTestFramework_IsNotParsekProduction()
        {
            Assert.False(DatabaseReloadProblemFilter.IsParsekProductionFrame(
                "Parsek.InGameTests.CheatMenuFollowUpsInGameTests+<X>d__6.MoveNext ()"));
            Assert.False(DatabaseReloadProblemFilter.IsParsekException("x", ""));
            Assert.False(DatabaseReloadProblemFilter.IsParsekException("x", null));
        }
    }
}
