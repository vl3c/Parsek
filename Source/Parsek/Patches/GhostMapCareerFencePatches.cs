using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Ghost-only fences on the stock contract parameters that complete on a vessel event with
    /// no check of which vessel it was (todo GHOST-MAP-VESSEL-NEVER-LOADED). Decompiled KSP
    /// 1.12.5: <c>EnterOrbit.OnEnterOrbit</c> (<c>GameEvents.VesselSituation.onOrbit</c>),
    /// <c>EnterSOI.OnEnterSOI</c> and <c>LandOnBody.OnVesselLand</c> compare only the body
    /// and call <c>SetComplete</c>, so a ghost map vessel that raised one of those events would
    /// complete the player's contract. Step 1 (<c>GhostMapSituationPatch</c>) keeps a ghost's
    /// situation from changing, so these are belts. The camera drone is not fenced here: these
    /// classes are not on the far-watch fence list (design-far-watch.md 10.1), and the drone
    /// keeps that behaviour.
    /// </summary>
    internal static class GhostMapCareerFenceTargets
    {
        internal const string Tag = "GhostMap";

        /// <summary>How many of the three targets resolved at load (in-game GhostMapLoad).</summary>
        internal static int ResolvedCount { get; private set; }

        internal const int ExpectedCount = 3;

        internal static MethodBase Resolve(Type t, string method, Type[] args)
        {
            MethodBase m = t != null ? AccessTools.DeclaredMethod(t, method, args) : null;
            string site = (t != null ? t.Name : "?") + "." + method;
            if (m == null)
            {
                ParsekLog.Warn(Tag,
                    "ghost career fence target missing " + site + " - a ghost map vessel's event is not fenced there");
            }
            else
            {
                ResolvedCount++;
                ParsekLog.Info(Tag, "ghost career fence target resolved " + site);
            }
            return m;
        }

        /// <summary>True means skip the stock handler: the event's vessel is a ghost map vessel.</summary>
        internal static bool FenceGhostEvent(Vessel v, string site)
        {
            uint pid;
            if (!FarWatchFencePolicy.ShouldFenceGhostEvent(
                    FarWatchFenceTargets.EventVesselIsGhostMapVessel(v, out pid)))
                return false;
            FarWatchFencePolicy.LogGhostFenced(site, pid);
            return true;
        }
    }

    [HarmonyPatch]
    internal static class GhostMapEnterOrbitFencePatch
    {
        static MethodBase TargetMethod()
        {
            return GhostMapCareerFenceTargets.Resolve(typeof(Contracts.Parameters.EnterOrbit), "OnEnterOrbit",
                new[] { typeof(Vessel), typeof(CelestialBody) });
        }

        static bool Prefix(Vessel __0)
        {
            return !GhostMapCareerFenceTargets.FenceGhostEvent(__0, "EnterOrbit.OnEnterOrbit");
        }
    }

    [HarmonyPatch]
    internal static class GhostMapEnterSoiFencePatch
    {
        static MethodBase TargetMethod()
        {
            return GhostMapCareerFenceTargets.Resolve(typeof(Contracts.Parameters.EnterSOI), "OnEnterSOI",
                new[] { typeof(Vessel), typeof(CelestialBody) });
        }

        static bool Prefix(Vessel __0)
        {
            return !GhostMapCareerFenceTargets.FenceGhostEvent(__0, "EnterSOI.OnEnterSOI");
        }
    }

    [HarmonyPatch]
    internal static class GhostMapLandOnBodyFencePatch
    {
        static MethodBase TargetMethod()
        {
            return GhostMapCareerFenceTargets.Resolve(typeof(Contracts.Parameters.LandOnBody), "OnVesselLand",
                new[] { typeof(Vessel), typeof(CelestialBody) });
        }

        static bool Prefix(Vessel __0)
        {
            return !GhostMapCareerFenceTargets.FenceGhostEvent(__0, "LandOnBody.OnVesselLand");
        }
    }
}
