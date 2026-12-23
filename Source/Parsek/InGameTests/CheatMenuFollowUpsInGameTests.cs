using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live halves of two cheat-menu follow-ups (2026-12-08) that xUnit cannot reach, flown by
    /// lane <c>CHEATDB-1-database-reload-ksc-ghosts</c> at the Space Center with a KSC ghost
    /// alive:
    /// <list type="bullet">
    /// <item>todo CHEAT-PHYSICS-GRAVITY-UNDETECTED: a body's <c>GeeASL</c> changed outside the
    /// Hack Gravity cheat is reported by <see cref="GravityHackDetector.CheckBodyGravity"/>
    /// against the real planetary system prefab, and stock gravity reads clean.</item>
    /// <item>todo CHEAT-DATABASE-RELOAD-KSC-GHOSTS: the Alt+F12 Database reload (stock
    /// <c>ScreenDatabaseOverview.RecompileAssets</c>: <c>GameDatabase</c> recompile, then
    /// <c>PartLoader.StartLoad</c>, whose <c>CompileAll</c> destroys every part prefab) leaves
    /// the KSC ghosts alive with their meshes and materials, raises no Parsek exception, error
    /// or warning, and a ghost built afterwards from the new prefabs draws.</item>
    /// </list>
    /// <para>SAFETY: the gravity cell restores the body's <c>GeeASL</c> in the same frame (no
    /// <c>CBUpdate</c> runs between, so <c>gravParameter</c> never moves). The reload changes
    /// no save state; it rebuilds the loaded part and asset database exactly as the stock
    /// button does, which is why the lane runs it last.</para>
    /// </summary>
    public class CheatMenuFollowUpsInGameTests
    {
        private const string Category = "CheatMenuFollowUps";
        private const string Tag = "CheatMenuFollowUpsTest";
        private const float ReloadTimeoutSeconds = 420f;
        private const float RebuildTimeoutSeconds = 20f;
        private const int SettleFrames = 30;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A body's surface gravity changed outside the Hack Gravity cheat (as a mod or the legacy debug toolbar would) is reported by the recording-start gravity check against the real planetary system prefab, stock gravity reads clean, and the body is restored in the same frame.")]
        public void GravityChangedByAnotherPath_IsReportedAtTheCheck()
        {
            CelestialBody home = FlightGlobals.GetHomeBody();
            if (home == null || FlightGlobals.Bodies == null || FlightGlobals.Bodies.Count == 0)
            {
                InGameAssert.Skip("requires the planetary system (FlightGlobals.Bodies)");
                return;
            }

            int baseline = GravityHackDetector.CheckBodyGravity("ingame-baseline", out _);
            InGameAssert.AreEqual(0, baseline,
                "Stock gravity must read clean against the planetary system prefab (a mod changed it?)");

            var lines = new List<string>();
            Action<string> prior = ParsekLog.TestObserverForTesting;
            double original = home.GeeASL;
            // A factor unique to this run, so the rate-limited warning prints even on a re-run.
            double factor = 0.5 + (Time.frameCount % 997) * 1e-4;
            int found;
            try
            {
                ParsekLog.TestObserverForTesting = line => { lines.Add(line); prior?.Invoke(line); };
                home.GeeASL = original * factor;
                found = GravityHackDetector.CheckBodyGravity("ingame-changed", out _);
            }
            finally
            {
                home.GeeASL = original;
                ParsekLog.TestObserverForTesting = prior;
            }

            bool warned = lines.Exists(l => l.Contains("[WARN][GravityHack]")
                && l.Contains("Gravity differs from the stock planetary system at ingame-changed")
                && l.Contains(home.bodyName + " x0."));
            int after = GravityHackDetector.CheckBodyGravity("ingame-restored", out _);
            ParsekLog.Info(Tag, "Gravity check: body=" + home.bodyName
                + " factor=" + factor.ToString("R", IC)
                + " baseline=" + baseline.ToString(IC)
                + " changed=" + found.ToString(IC)
                + " warned=" + (warned ? "1" : "0")
                + " restored=" + after.ToString(IC));
            InGameAssert.AreEqual(1, found, "The changed home body must be the one change found");
            InGameAssert.IsTrue(warned, "The check must warn naming the body and its factor");
            InGameAssert.AreEqual(0, after, "Restored gravity must read clean again");
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "The Alt+F12 Database reload, run as stock's own button runs it (GameDatabase recompile, then PartLoader reload, which destroys every part prefab), with a KSC ghost alive: the ghosts survive with their meshes and materials, no Parsek exception, error or warning is raised during it (a Parsek WRN / ERR line, or an exception thrown from Parsek production code), the part list comes back, and every KSC ghost torn down afterwards is rebuilt from the new prefabs and draws.")]
        public IEnumerator DatabaseReload_KeepsKscGhostsAndRebuildsThem()
        {
            ParsekKSC ksc = UnityEngine.Object.FindObjectOfType<ParsekKSC>();
            if (ksc == null)
            {
                InGameAssert.Skip("requires the Space Center ghost host (ParsekKSC)");
                yield break;
            }
            List<GameObject> before = ksc.LiveGhostObjectsForTesting();
            if (before.Count == 0)
            {
                InGameAssert.Skip("requires a KSC ghost alive (lane CHEATDB-1 loops a Kerbin flight into its replay window)");
                yield break;
            }
            if (GameDatabase.Instance == null || PartLoader.Instance == null)
            {
                InGameAssert.Skip("requires GameDatabase and PartLoader");
                yield break;
            }

            int partsBefore = PartLoader.LoadedPartsList != null ? PartLoader.LoadedPartsList.Count : 0;
            RendererCounts countsBefore = CountRenderers(before);
            ParsekLog.Info(Tag, "Database reload starting: ghosts=" + before.Count.ToString(IC)
                + " parts=" + partsBefore.ToString(IC) + " " + countsBefore);

            var parsekProblems = new List<string>();
            Action<string> prior = ParsekLog.TestObserverForTesting;
            int ignoredExceptions = 0;
            Application.LogCallback onUnityLog = (message, stack, type) =>
            {
                if (type != LogType.Exception)
                    return;
                if (DatabaseReloadProblemFilter.IsParsekException(message, stack))
                    parsekProblems.Add("exception: " + message + " at " + DatabaseReloadProblemFilter.ThrowingFrame(stack));
                else
                    ignoredExceptions++;
            };
            ParsekLog.TestObserverForTesting = line =>
            {
                if (DatabaseReloadProblemFilter.IsParsekProblemLine(line))
                    parsekProblems.Add(line);
                prior?.Invoke(line);
            };
            Application.logMessageReceived += onUnityLog;
            float started = Time.realtimeSinceStartup;
            bool timedOut = false;
            try
            {
                // Stock ScreenDatabaseOverview.RecompileAssets, step for step (decompiled KSP 1.12.5).
                GameDatabase.Instance.Recompile = true;
                GameDatabase.Instance.StartLoad();
                while (!GameDatabase.Instance.IsReady())
                {
                    if (Time.realtimeSinceStartup - started > ReloadTimeoutSeconds) { timedOut = true; break; }
                    yield return null;
                }
                if (!timedOut)
                {
                    PartLoader.Instance.StartLoad();
                    while (!PartLoader.Instance.IsReady())
                    {
                        if (Time.realtimeSinceStartup - started > ReloadTimeoutSeconds) { timedOut = true; break; }
                        yield return null;
                    }
                }
                if (!timedOut)
                    for (int i = 0; i < SettleFrames; i++)
                        yield return null;
            }
            finally
            {
                if (GameDatabase.Instance != null)
                    GameDatabase.Instance.Recompile = false;
                Application.logMessageReceived -= onUnityLog;
                ParsekLog.TestObserverForTesting = prior;
            }
            float reloadSeconds = Time.realtimeSinceStartup - started;
            InGameAssert.IsTrue(!timedOut, "The Database reload did not finish within "
                + ReloadTimeoutSeconds.ToString("F0", IC) + " s");

            int partsAfter = PartLoader.LoadedPartsList != null ? PartLoader.LoadedPartsList.Count : 0;
            List<GameObject> survivors = before.FindAll(g => g != null);
            RendererCounts countsSurvivors = CountRenderers(survivors);
            ParsekLog.Info(Tag, "Database reload done: seconds=" + reloadSeconds.ToString("F1", IC)
                + " parts=" + partsAfter.ToString(IC)
                + " survivors=" + survivors.Count.ToString(IC) + "/" + before.Count.ToString(IC)
                + " live=" + ksc.LiveGhostObjectsForTesting().Count.ToString(IC)
                + " " + countsSurvivors
                + " parsekProblems=" + parsekProblems.Count.ToString(IC)
                + " otherExceptions=" + ignoredExceptions.ToString(IC)
                + (parsekProblems.Count > 0 ? " first=[" + parsekProblems[0] + "]" : ""));

            InGameAssert.AreEqual(0, parsekProblems.Count,
                "No Parsek exception, error or warning during the reload; first: "
                + (parsekProblems.Count > 0 ? parsekProblems[0] : "-"));
            // The part count is stock's (and its loader mods'): the first flight's reload on
            // stock-minimal with KSPCommunityFixes returned 488 of 490 parts, which no Parsek
            // code decides, so the cell asserts only that the list came back and logs both.
            InGameAssert.IsTrue(partsAfter > 0,
                "The part list must come back (before=" + partsBefore.ToString(IC)
                + " after=" + partsAfter.ToString(IC) + ")");
            InGameAssert.IsTrue(countsSurvivors.Broken <= countsBefore.Broken,
                "A ghost that survived the reload must keep its meshes and materials (broken before="
                + countsBefore.Broken.ToString(IC) + " after=" + countsSurvivors.Broken.ToString(IC) + ")");

            // A ghost built after the reload reads the new prefabs: tear them all down and wait
            // for the host to rebuild them while the replay window is still open.
            int destroyed = ksc.DestroyAllGhostsForRebuildForTesting();
            float rebuildStart = Time.realtimeSinceStartup;
            List<GameObject> rebuilt = ksc.LiveGhostObjectsForTesting();
            while (rebuilt.Count == 0 && Time.realtimeSinceStartup - rebuildStart < RebuildTimeoutSeconds)
            {
                yield return null;
                rebuilt = ksc.LiveGhostObjectsForTesting();
            }
            for (int i = 0; i < SettleFrames; i++)
                yield return null;
            rebuilt = ksc.LiveGhostObjectsForTesting();
            RendererCounts countsRebuilt = CountRenderers(rebuilt);
            ParsekLog.Info(Tag, "KSC ghosts rebuilt after reload: destroyed=" + destroyed.ToString(IC)
                + " rebuilt=" + rebuilt.Count.ToString(IC) + " " + countsRebuilt);
            InGameAssert.IsTrue(rebuilt.Count > 0, "The KSC host must rebuild its ghosts after the reload");
            InGameAssert.IsTrue(countsRebuilt.Renderers > 0 && countsRebuilt.Broken <= countsBefore.Broken,
                "A rebuilt ghost must draw from the new prefabs (renderers=" + countsRebuilt.Renderers.ToString(IC)
                + " broken=" + countsRebuilt.Broken.ToString(IC) + ")");
        }

        private struct RendererCounts
        {
            public int Renderers;
            public int Broken;

            public override string ToString()
            {
                return "renderers=" + Renderers.ToString(IC) + " broken=" + Broken.ToString(IC);
            }
        }

        /// <summary>Renderers under the ghosts, and how many lost their mesh or material.</summary>
        private static RendererCounts CountRenderers(List<GameObject> ghosts)
        {
            var counts = new RendererCounts();
            for (int g = 0; g < ghosts.Count; g++)
            {
                GameObject ghost = ghosts[g];
                if (ghost == null)
                    continue;
                Renderer[] renderers = ghost.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null || r is ParticleSystemRenderer)
                        continue;
                    counts.Renderers++;
                    bool broken = r.sharedMaterial == null;
                    var skinned = r as SkinnedMeshRenderer;
                    if (skinned != null)
                        broken |= skinned.sharedMesh == null;
                    else if (r is MeshRenderer)
                    {
                        MeshFilter filter = r.GetComponent<MeshFilter>();
                        broken |= filter == null || filter.sharedMesh == null;
                    }
                    if (broken)
                        counts.Broken++;
                }
            }
            return counts;
        }
    }

    /// <summary>
    /// Pure: what the Database reload cell counts as a Parsek problem. A log line counts only
    /// when it is itself a Parsek warning or error. An exception counts only when its throwing
    /// frame (the first frame outside the engine and the runtime) is Parsek production code:
    /// the cell's own coroutine is on the stack of everything the reload throws (it calls
    /// <c>GameDatabase.StartLoad</c>), so a stack that merely mentions Parsek proves nothing.
    /// KSPCommunityFixes' loader ends stock's loader coroutine by throwing on purpose; that
    /// exception is named and never counted.
    /// </summary>
    internal static class DatabaseReloadProblemFilter
    {
        internal const string KspcfIntendedTerminate =
            "Terminating stock loader coroutine, this is intended and not an error";

        private static readonly string[] EngineFramePrefixes =
        {
            "UnityEngine.", "System.", "Mono.", "(wrapper", "HarmonyLib.", "MonoMod.",
        };

        internal static bool IsParsekProblemLine(string line)
        {
            return line != null
                && (line.Contains("[Parsek][WARN]") || line.Contains("[Parsek][ERROR]"));
        }

        /// <summary>The first stack frame outside the engine and the runtime, or "" if none.</summary>
        internal static string ThrowingFrame(string stack)
        {
            if (string.IsNullOrEmpty(stack))
                return "";
            string[] lines = stack.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string frame = lines[i].Trim();
                if (frame.Length == 0)
                    continue;
                bool engine = false;
                for (int p = 0; p < EngineFramePrefixes.Length; p++)
                {
                    if (frame.StartsWith(EngineFramePrefixes[p], StringComparison.Ordinal))
                    {
                        engine = true;
                        break;
                    }
                }
                if (!engine)
                    return frame;
            }
            return "";
        }

        internal static bool IsParsekProductionFrame(string frame)
        {
            return frame != null
                && frame.StartsWith("Parsek.", StringComparison.Ordinal)
                && !frame.StartsWith("Parsek.InGameTests.", StringComparison.Ordinal);
        }

        internal static bool IsParsekException(string message, string stack)
        {
            if (message != null && message.Contains(KspcfIntendedTerminate))
                return false;
            return IsParsekProductionFrame(ThrowingFrame(stack));
        }
    }
}
