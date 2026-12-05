using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Parsek.Patches;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live checks of todo GHOST-MAP-VESSEL-NEVER-LOADED: a ghost map vessel inside stock's
    /// default load range of the active vessel stays unloaded (zeroed load ranges), a direct
    /// <c>Vessel.Load</c> is refused by the belt without hardening a vessel that never loaded,
    /// and the ghost-only career fences are patched. Flown by lane GC-4, whose host parks the
    /// 'Ghost: CTD Target' marker about 140 m ahead of the active ship.
    /// </summary>
    public class GhostMapLoadInGameTests
    {
        private const string Category = "GhostMapLoad";
        private const int WatchFrames = 60;
        private const int BeltCalls = 3;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A ghost map vessel inside stock's default load range stays unloaded for 60 frames, raises no onVesselLoaded, and a direct Vessel.Load is refused with a bounded log")]
        public IEnumerator GhostMapVesselNearActive_NeverLoads()
        {
            Vessel active = FlightGlobals.fetch != null ? FlightGlobals.ActiveVessel : null;
            if (active == null)
            {
                InGameAssert.Skip("FlightGlobals or the active vessel is unavailable");
                yield break;
            }
            float stockLoad;
            float distance;
            Vessel ghost = FindGhostInStockLoadRange(active, out distance, out stockLoad);
            if (ghost == null)
            {
                InGameAssert.Skip("no ghost map vessel within stock's default load range of the active vessel " +
                    "(the GC-4 host parks 'Ghost: CTD Target' about 140 m ahead of the ship)");
                yield break;
            }

            uint pid = ghost.persistentId;
            string pidText = "pid=" + pid.ToString(IC);
            int loadedEvents = 0;
            int refusalLines = 0;
            int inertLines = 0;
            EventData<Vessel>.OnEvent onLoaded = v =>
            {
                if ((object)v != null && v.persistentId == pid)
                    loadedEvents++;
            };
            Action<string> prior = ParsekLog.TestObserverForTesting;
            ParsekLog.TestObserverForTesting = line =>
            {
                prior?.Invoke(line);
                if (line == null || !line.Contains(pidText))
                    return;
                if (line.Contains("Refused Vessel.Load for ghost map vessel"))
                    refusalLines++;
                else if (line.Contains("Ghost vessel made physics-inert on load"))
                    inertLines++;
            };
            GameEvents.onVesselLoaded.Add(onLoaded);
            int frames = 0;
            try
            {
                InGameAssert.IsTrue(GhostMapLoadPolicy.IsNeverInLoadRange(ghost.vesselRanges),
                    "the ghost's own load ranges are not zero in every situation");
                for (; frames < WatchFrames; frames++)
                {
                    yield return null;
                    if (ghost == null || !GhostMapPresence.IsGhostMapVessel(pid))
                    {
                        InGameAssert.Skip("the ghost map vessel was removed after " + frames.ToString(IC) +
                            " frames (its recording ended); fly the lane before the chain tip spawns");
                        yield break;
                    }
                    InGameAssert.IsFalse(ghost.loaded, "ghost map vessel " + pidText + " loaded at frame " + frames.ToString(IC));
                    InGameAssert.IsFalse(FlightGlobals.VesselsLoaded.Contains(ghost),
                        "ghost map vessel " + pidText + " is in FlightGlobals.VesselsLoaded at frame " + frames.ToString(IC));
                }

                // The belt: a caller that ignores the ranges.
                for (int i = 0; i < BeltCalls; i++)
                {
                    ghost.Load();
                    InGameAssert.IsFalse(ghost.loaded, "a direct Vessel.Load loaded ghost map vessel " + pidText);
                }
                yield return null;

                InGameAssert.AreEqual(0, loadedEvents, "onVesselLoaded fired for ghost map vessel " + pidText);
                InGameAssert.AreEqual(0, inertLines, "a refused load was hardened and logged as a load");
                InGameAssert.IsTrue(refusalLines <= 1,
                    "the refusal line must log at most once per ghost, saw " + refusalLines.ToString(IC));

                ParsekLog.Info("TestRunner", string.Format(IC,
                    "GhostMapVesselNearActive_NeverLoads: ghostPid={0} distance={1:F1} stockLoadRange={2:F0} frames={3} " +
                    "loadedEvents={4} beltCalls={5} beltRefusalLines={6} inertLines={7}",
                    pid, distance, stockLoad, frames, loadedEvents, BeltCalls, refusalLines, inertLines));
            }
            finally
            {
                GameEvents.onVesselLoaded.Remove(onLoaded);
                ParsekLog.TestObserverForTesting = prior;
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The Vessel.Load belt, the gated inert postfix and the three ghost-only contract fences are patched")]
        public void GhostMapLoadPatchesResolve()
        {
            var missing = new List<string>();
            int patched = 0;
            MethodBase load = AccessTools.DeclaredMethod(typeof(Vessel), "Load", Type.EmptyTypes);
            Check(load, "Vessel.Load", "GhostVesselNeverLoadPatch", prefix: true, missing, ref patched);
            Check(load, "Vessel.Load", "GhostVesselLoadedInertPatch", prefix: false, missing, ref patched);
            Type[] args = { typeof(Vessel), typeof(CelestialBody) };
            Check(AccessTools.DeclaredMethod(typeof(Contracts.Parameters.EnterOrbit), "OnEnterOrbit", args),
                "EnterOrbit.OnEnterOrbit", "GhostMapEnterOrbitFencePatch", prefix: true, missing, ref patched);
            Check(AccessTools.DeclaredMethod(typeof(Contracts.Parameters.EnterSOI), "OnEnterSOI", args),
                "EnterSOI.OnEnterSOI", "GhostMapEnterSoiFencePatch", prefix: true, missing, ref patched);
            Check(AccessTools.DeclaredMethod(typeof(Contracts.Parameters.LandOnBody), "OnVesselLand", args),
                "LandOnBody.OnVesselLand", "GhostMapLandOnBodyFencePatch", prefix: true, missing, ref patched);

            ParsekLog.Info("TestRunner", string.Format(IC,
                "GhostMapLoadPatchesResolve patched={0}/5 ghostFenceTargets={1}/{2} missing=[{3}]",
                patched, GhostMapCareerFenceTargets.ResolvedCount, GhostMapCareerFenceTargets.ExpectedCount,
                string.Join(",", missing.ToArray())));
            InGameAssert.AreEqual(0, missing.Count, "not patched: " + string.Join(", ", missing.ToArray()));
            InGameAssert.AreEqual(GhostMapCareerFenceTargets.ExpectedCount, GhostMapCareerFenceTargets.ResolvedCount,
                "the ghost-only fence resolved fewer targets at load than it lists");
        }

        private static Vessel FindGhostInStockLoadRange(Vessel active, out float distance, out float stockLoad)
        {
            distance = float.MaxValue;
            stockLoad = 0f;
            Vessel best = null;
            VesselRanges defaults = PhysicsGlobals.Instance != null ? PhysicsGlobals.Instance.VesselRangesDefault : null;
            if (defaults == null)
                return null;
            List<Vessel> vessels = FlightGlobals.Vessels;
            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null || v == active || !GhostMapPresence.IsGhostMapVessel(v.persistentId))
                    continue;
                float d = UnityEngine.Vector3.Distance(v.vesselTransform.position, active.vesselTransform.position);
                float load = defaults.GetSituationRanges(v.situation).load;
                if (!GhostMapLoadPolicy.StockWouldLoad(d, load) || d >= distance)
                    continue;
                best = v;
                distance = d;
                stockLoad = load;
            }
            return best;
        }

        private static void Check(MethodBase m, string site, string patchClass, bool prefix,
            List<string> missing, ref int patched)
        {
            if (m == null)
            {
                missing.Add(site + "(unresolved)");
                return;
            }
            HarmonyLib.Patches info = Harmony.GetPatchInfo(m);
            bool found = false;
            if (info != null)
                foreach (HarmonyLib.Patch p in prefix ? info.Prefixes : info.Postfixes)
                    if (p.owner == "com.parsek.mod" && p.PatchMethod != null && p.PatchMethod.DeclaringType != null
                        && p.PatchMethod.DeclaringType.Name == patchClass)
                        found = true;
            if (found)
                patched++;
            else
                missing.Add(site + "(no " + patchClass + (prefix ? " prefix)" : " postfix)"));
        }
    }
}
