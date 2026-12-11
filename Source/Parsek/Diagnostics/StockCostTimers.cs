using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens.Mapview;
using UnityEngine.UI;

namespace Parsek
{
    /// <summary>
    /// The live half of <see cref="StockCostProbe"/>: Harmony timing patches on whole stock
    /// methods, put on at the start of a FrameProbe window and taken off at its end (todo
    /// MAP-ICON-FRAME-COST, third round). Outside a window none of these patches exists, so
    /// stock runs its original methods at zero cost.
    ///
    /// <para><b>Not a <c>[HarmonyPatch]</c> class</b> (the <c>EvaJumpKeyPressInjection</c>
    /// rule): <c>ParsekHarmony</c> applies every attributed class at startup, and these must
    /// exist only inside a window. They are applied with Parsek's own Harmony id
    /// (<see cref="ParsekHarmony.HarmonyId"/>) and removed with
    /// <c>Harmony.Unpatch(original, patchMethod)</c>, which drops exactly the patch whose
    /// method is the given one (Harmony 2.2 <c>PatchInfo.RemovePatch</c> filters on the patch
    /// method) and rebuilds the original with every other patch still on it. These prefix and
    /// postfix methods are declared here only, so Parsek's static patches on the same methods
    /// (<c>GhostOrbitLinePatch</c> on <c>OrbitRendererBase.LateUpdate</c>,
    /// <c>GhostOrbitArcPatch</c> on <c>UpdateSpline</c>, <c>GhostOrbitIconDrivePatch</c> on
    /// <c>updateFromParameters</c>) are never touched. Never <c>UnpatchAll</c> here: with the
    /// shared id it would remove every Parsek patch.</para>
    ///
    /// <para><b>Order.</b> The prefix runs first (<c>Priority.First</c>) and the postfix last
    /// (<c>Priority.Last</c>), so a timed call includes every other patch on the method;
    /// Harmony gives each patch class its own <c>__state</c> local, so this class's prefix and
    /// postfixes share one that no other patch sees. A call that throws records nothing.</para>
    /// </summary>
    internal static class StockCostTimers
    {
        private static Harmony harmony;

        // The patches this class put on, in order: each one's original and postfix (the shared
        // prefix is removed with each).
        private static readonly List<KeyValuePair<MethodBase, MethodInfo>> applied =
            new List<KeyValuePair<MethodBase, MethodInfo>>();

        /// <summary>True while any timing patch is on.</summary>
        internal static bool Installed => applied.Count > 0;

        /// <summary>One timed stock method: its timer, a description for the log, how to
        /// resolve it and the name of its postfix here.</summary>
        internal sealed class Target
        {
            internal StockCostTimer Timer;
            internal string Describe;
            internal Func<MethodBase> Resolve;
            internal string Postfix;
        }

        /// <summary>Every timed method, one per <see cref="StockCostTimer"/>, in timer order.
        /// Building the list touches no game type (the resolvers run only at install).</summary>
        internal static Target[] BuildTargets()
        {
            return new[]
            {
                T(StockCostTimer.OrbitRenderer, "OrbitRendererBase.LateUpdate()",
                    () => AccessTools.DeclaredMethod(typeof(OrbitRendererBase), "LateUpdate", Type.EmptyTypes),
                    nameof(PostOrbitRenderer)),
                T(StockCostTimer.VesselUpdate, "Vessel.Update()",
                    () => AccessTools.DeclaredMethod(typeof(Vessel), "Update", Type.EmptyTypes),
                    nameof(PostVesselUpdate)),
                T(StockCostTimer.VesselLateUpdate, "Vessel.LateUpdate()",
                    () => AccessTools.DeclaredMethod(typeof(Vessel), "LateUpdate", Type.EmptyTypes),
                    nameof(PostVesselLateUpdate)),
                T(StockCostTimer.VesselFixedUpdate, "Vessel.FixedUpdate()",
                    () => AccessTools.DeclaredMethod(typeof(Vessel), "FixedUpdate", Type.EmptyTypes),
                    nameof(PostVesselFixedUpdate)),
                T(StockCostTimer.PrecalcFixed, "VesselPrecalculate.FixedUpdate()",
                    () => AccessTools.DeclaredMethod(typeof(VesselPrecalculate), "FixedUpdate", Type.EmptyTypes),
                    nameof(PostPrecalcFixed)),
                T(StockCostTimer.PrecalcUpdate, "VesselPrecalculate.Update()",
                    () => AccessTools.DeclaredMethod(typeof(VesselPrecalculate), "Update", Type.EmptyTypes),
                    nameof(PostPrecalcUpdate)),
                T(StockCostTimer.OrbitDriverFixed, "OrbitDriver.FixedUpdate()",
                    () => AccessTools.DeclaredMethod(typeof(OrbitDriver), "FixedUpdate", Type.EmptyTypes),
                    nameof(PostOrbitDriverFixed)),
                T(StockCostTimer.DrawOrbit, "OrbitRenderer.DrawOrbit(DrawMode)",
                    () => AccessTools.DeclaredMethod(typeof(OrbitRenderer), "DrawOrbit",
                        new[] { typeof(OrbitRendererBase.DrawMode) }),
                    nameof(PostDrawOrbit)),
                T(StockCostTimer.UpdateSpline, "OrbitRendererBase.UpdateSpline()",
                    () => AccessTools.DeclaredMethod(typeof(OrbitRendererBase), "UpdateSpline", Type.EmptyTypes),
                    nameof(PostUpdateSpline)),
                T(StockCostTimer.NodeUpdate, "MapNode.NodeUpdate()",
                    () => AccessTools.DeclaredMethod(typeof(MapNode), "NodeUpdate", Type.EmptyTypes),
                    nameof(PostNodeUpdate)),
                T(StockCostTimer.UpdateFromParams, "OrbitDriver.updateFromParameters(bool)",
                    () => AccessTools.DeclaredMethod(typeof(OrbitDriver), "updateFromParameters",
                        new[] { typeof(bool) }),
                    nameof(PostUpdateFromParams)),
                T(StockCostTimer.MapUpdate, "MapView.UpdateMap(bool)",
                    () => AccessTools.DeclaredMethod(typeof(MapView), "UpdateMap", new[] { typeof(bool) }),
                    nameof(PostMapUpdate)),
                T(StockCostTimer.MapNodeSpread, "MapNode.MoveAwayFromEachOthers()",
                    () => AccessTools.DeclaredMethod(typeof(MapNode), "MoveAwayFromEachOthers", Type.EmptyTypes),
                    nameof(PostMapNodeSpread)),
                T(StockCostTimer.FloatingOrigin, "FloatingOrigin.FixedUpdate()",
                    () => AccessTools.DeclaredMethod(typeof(FloatingOrigin), "FixedUpdate", Type.EmptyTypes),
                    nameof(PostFloatingOrigin)),
                T(StockCostTimer.CanvasUpdate, "CanvasUpdateRegistry.PerformUpdate()",
                    () => AccessTools.DeclaredMethod(typeof(CanvasUpdateRegistry), "PerformUpdate", Type.EmptyTypes),
                    nameof(PostCanvasUpdate)),
            };
        }

        private static Target T(StockCostTimer timer, string describe, Func<MethodBase> resolve, string postfix)
            => new Target { Timer = timer, Describe = describe, Resolve = resolve, Postfix = postfix };

        /// <summary>
        /// Puts every timing patch on and arms <see cref="StockCostProbe"/>. Returns how many
        /// went on; <paramref name="failed"/> names each method that did not resolve or would
        /// not patch (its timer prints <c>n/a</c>). Idempotent: a second call while installed
        /// re-arms and patches nothing.
        /// </summary>
        internal static int Install(List<string> failed)
        {
            if (Installed)
            {
                StockCostProbe.Arm();
                return applied.Count;
            }
            if (harmony == null) harmony = new Harmony(ParsekHarmony.HarmonyId);
            const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo prefix = typeof(StockCostTimers).GetMethod(nameof(TimingPrefix), Flags);
            Target[] targets = BuildTargets();
            for (int i = 0; i < targets.Length; i++)
            {
                Target t = targets[i];
                MethodBase original = null;
                try
                {
                    original = t.Resolve();
                    MethodInfo postfix = typeof(StockCostTimers).GetMethod(t.Postfix, Flags);
                    if (original == null || postfix == null || prefix == null)
                    {
                        failed?.Add(t.Describe + ":unresolved");
                        continue;
                    }
                    harmony.Patch(original,
                        prefix: new HarmonyMethod(prefix) { priority = Priority.First },
                        postfix: new HarmonyMethod(postfix) { priority = Priority.Last });
                    applied.Add(new KeyValuePair<MethodBase, MethodInfo>(original, postfix));
                    StockCostProbe.SetTimerOn(t.Timer, true);
                }
                catch (Exception ex)
                {
                    failed?.Add(t.Describe + ":" + ex.GetType().Name);
                }
            }
            StockCostProbe.Arm();
            return applied.Count;
        }

        /// <summary>
        /// Disarms <see cref="StockCostProbe"/> and takes every timing patch off, this class's
        /// prefix and postfix only. Returns how many came off; <paramref name="failed"/> names
        /// each that would not. A no-op (returns 0) when nothing is on.
        /// </summary>
        internal static int Remove(List<string> failed)
        {
            StockCostProbe.Disarm();
            if (applied.Count == 0) return 0;
            const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo prefix = typeof(StockCostTimers).GetMethod(nameof(TimingPrefix), Flags);
            int removed = 0;
            for (int i = 0; i < applied.Count; i++)
            {
                MethodBase original = applied[i].Key;
                try
                {
                    harmony.Unpatch(original, applied[i].Value);
                    harmony.Unpatch(original, prefix);
                    removed++;
                }
                catch (Exception ex)
                {
                    failed?.Add(original.DeclaringType?.Name + "." + original.Name + ":" + ex.GetType().Name);
                }
            }
            applied.Clear();
            return removed;
        }

        // The one ghost-map-vessel read of the timers (far-watch site, TEST-SEAM).
        private static bool IsGhost(Vessel v)
            => (object)v != null && GhostMapPresence.IsGhostMapVessel(v.persistentId);

        private static void TimingPrefix(out long __state)
        {
            __state = StockCostProbe.Stamp();
        }

        private static void PostOrbitRenderer(OrbitRendererBase __instance, long __state)
        {
            if (!StockCostProbe.Armed) return;
            StockCostProbe.Record(StockCostTimer.OrbitRenderer, __state, IsGhost(__instance.vessel));
        }

        private static void PostVesselUpdate(Vessel __instance, long __state)
        {
            if (!StockCostProbe.Armed) return;
            StockCostProbe.Record(StockCostTimer.VesselUpdate, __state, IsGhost(__instance));
        }

        private static void PostVesselLateUpdate(Vessel __instance, long __state)
        {
            if (!StockCostProbe.Armed) return;
            StockCostProbe.Record(StockCostTimer.VesselLateUpdate, __state, IsGhost(__instance));
        }

        private static void PostVesselFixedUpdate(Vessel __instance, long __state)
        {
            if (!StockCostProbe.Armed) return;
            StockCostProbe.Record(StockCostTimer.VesselFixedUpdate, __state, IsGhost(__instance));
        }

        private static void PostPrecalcFixed(VesselPrecalculate __instance, long __state)
        {
            if (!StockCostProbe.Armed) return;
            StockCostProbe.Record(StockCostTimer.PrecalcFixed, __state, IsGhost(__instance.Vessel));
        }

        private static void PostPrecalcUpdate(VesselPrecalculate __instance, long __state)
        {
            if (!StockCostProbe.Armed) return;
            StockCostProbe.Record(StockCostTimer.PrecalcUpdate, __state, IsGhost(__instance.Vessel));
        }

        private static void PostOrbitDriverFixed(OrbitDriver __instance, long __state)
        {
            if (!StockCostProbe.Armed) return;
            StockCostProbe.Record(StockCostTimer.OrbitDriverFixed, __state, IsGhost(__instance.vessel));
        }

        private static void PostDrawOrbit(OrbitRenderer __instance, long __state)
        {
            if (!StockCostProbe.Armed) return;
            StockCostProbe.Record(StockCostTimer.DrawOrbit, __state, IsGhost(__instance.vessel));
        }

        private static void PostUpdateSpline(OrbitRendererBase __instance, long __state)
        {
            if (!StockCostProbe.Armed) return;
            StockCostProbe.Record(StockCostTimer.UpdateSpline, __state, IsGhost(__instance.vessel));
        }

        private static void PostNodeUpdate(MapNode __instance, long __state)
        {
            if (!StockCostProbe.Armed) return;
            MapObject mapObject = __instance.mapObject;
            StockCostProbe.Record(StockCostTimer.NodeUpdate, __state,
                (object)mapObject != null && IsGhost(mapObject.vessel));
        }

        private static void PostUpdateFromParams(OrbitDriver __instance, long __state)
        {
            if (!StockCostProbe.Armed) return;
            StockCostProbe.Record(StockCostTimer.UpdateFromParams, __state, IsGhost(__instance.vessel));
        }

        private static void PostMapUpdate(long __state)
        {
            StockCostProbe.Record(StockCostTimer.MapUpdate, __state, false);
        }

        private static void PostMapNodeSpread(long __state)
        {
            StockCostProbe.Record(StockCostTimer.MapNodeSpread, __state, false);
        }

        private static void PostFloatingOrigin(long __state)
        {
            StockCostProbe.Record(StockCostTimer.FloatingOrigin, __state, false);
        }

        private static void PostCanvasUpdate(long __state)
        {
            StockCostProbe.Record(StockCostTimer.CanvasUpdate, __state, false);
        }
    }
}
