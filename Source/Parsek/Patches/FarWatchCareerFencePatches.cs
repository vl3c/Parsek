using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Contracts;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>The completion belt's answer for one <c>ContractParameter.SetComplete</c> call.</summary>
    internal enum FarWatchCompletionVerdict
    {
        AllowNoDrone,
        AllowAlreadyComplete,
        AllowStockWithoutActiveVessel,
        RefuseStockPolled,
        RefuseUnknownClass,
    }

    /// <summary>
    /// Pure decisions of the far-watch career fences (docs/dev/design-far-watch.md 10.1 /
    /// 10.2): every stock condition that reads the flown ship is fenced both ways while the
    /// camera drone stands in for it, so a skipped poll or handler can neither complete nor
    /// undo a parameter. Contracts are never paused as a whole.
    /// </summary>
    internal static class FarWatchFencePolicy
    {
        internal const string Tag = "FarWatchFence";

        /// <summary>The 18 polled parameter classes of audit D (OnUpdate reads the active vessel).</summary>
        internal static readonly string[] PolledParameterTypeNames =
        {
            "Contracts.Parameters.PartTest",
            "Contracts.Parameters.ReachAltitudeEnvelope",
            "Contracts.Parameters.ReachBiome",
            "Contracts.Parameters.ReachSpeedEnvelope",
            "FinePrint.Contracts.Parameters.AsteroidParameter",
            "FinePrint.Contracts.Parameters.CometParameter",
            "FinePrint.Contracts.Parameters.CrewCapacityParameter",
            "FinePrint.Contracts.Parameters.CrewTraitParameter",
            "FinePrint.Contracts.Parameters.LocationAndSituationParameter",
            "FinePrint.Contracts.Parameters.MobileBaseParameter",
            "FinePrint.Contracts.Parameters.PartRequestParameter",
            "FinePrint.Contracts.Parameters.ResourcePossessionParameter",
            "FinePrint.Contracts.Parameters.SpecificOrbitParameter",
            "FinePrint.Contracts.Parameters.SpecificVesselParameter",
            "FinePrint.Contracts.Parameters.StabilityParameter",
            "FinePrint.Contracts.Parameters.StationaryPointParameter",
            "FinePrint.Contracts.Parameters.SurveyWaypointParameter",
            "FinePrint.Contracts.Parameters.VesselSystemsParameter",
        };

        /// <summary>
        /// The completion belt's allowlist (design-far-watch.md 10.1, todo
        /// FAR-WATCH-MOD-CONTRACT-GOALS-ON-THE-DRONE): the 31 stock parameter classes that are not
        /// polled and whose completion never reads the active vessel (decompiled KSP 1.12.5). With
        /// <see cref="PolledParameterTypeNames"/> they classify all 49 stock subclasses of
        /// <c>Contracts.ContractParameter</c>. Matched by exact full name, so a mod subclass of one of
        /// them is an unknown class.
        /// </summary>
        internal static readonly string[] CompletionWithoutActiveVesselTypeNames =
        {
            // Judged on an event's own vessel; the drone's events are fenced (10.1).
            "Contracts.Parameters.ReachDestination",
            "Contracts.Parameters.ReachSituation",
            "Contracts.Parameters.ReachFlightEnvelope",
            "FinePrint.Contracts.Parameters.VesselDestinationParameter",
            // Fired by Owned-gated progress nodes; the drone is unowned (discovery None).
            "Contracts.Parameters.EnterOrbit",
            "Contracts.Parameters.EnterSOI",
            "Contracts.Parameters.LandOnBody",
            // A kerbal's own act (flag, board, EVA build or repair, g-force, flight log); the drone has no crew.
            "Contracts.Parameters.PlantFlag",
            "Contracts.Parameters.AcquireCrew",
            "FinePrint.Contracts.Parameters.ConstructionParameter",
            "FinePrint.Contracts.Parameters.RepairPartParameter",
            "FinePrint.Contracts.Parameters.KerbalGeeAdventureParameter",
            "FinePrint.Contracts.Parameters.KerbalDestinationParameter",
            // A docking, recovery or science event of its own vessel; the drone docks, recovers and
            // carries nothing (its reset scan is fenced with ResetContracts).
            "Contracts.Parameters.AcquirePart",
            "Contracts.Parameters.RecoverKerbal",
            "Contracts.Parameters.RecoverPart",
            "Contracts.Parameters.CollectScience",
            "Expansions.Serenity.Contracts.CollectDeployedScience",
            "Expansions.Serenity.Contracts.CollectROCScienceArm",
            "Expansions.Serenity.Contracts.CollectROCScienceRetrieval",
            "FinePrint.Contracts.Parameters.CometScienceParameter",
            "FinePrint.Contracts.Parameters.KerbalTourParameter",
            "FinePrint.Contracts.Parameters.ResourceExtractionParameter",
            // Its own stored rover vessel; the abstract waypoint base completes nothing itself.
            "FinePrint.Contracts.Parameters.RoverWayPointParameter",
            "FinePrint.Utilities.WaypointParameter",
            // No vessel: composites of already judged children, a death (fails only), detections,
            // a progress node (fenced in 10.2).
            "Contracts.Parameters.OR",
            "Contracts.Parameters.XOR",
            "Contracts.Parameters.KerbalDeaths",
            "FinePrint.Contracts.Parameters.CometDetectionParameter",
            "FinePrint.Contracts.Parameters.ProgressTrackingParameter",
            "SentinelMission.SentinelParameter",
        };

        /// <summary>Stock subclasses of <c>Contracts.ContractParameter</c> in KSP 1.12.5 (decompiled).</summary>
        internal const int StockParameterClassCount = 49;

        /// <summary>Patch points: 18 polls, 4 event handlers, the experiment judge, the reset.</summary>
        internal const int ContractPatchPointCount = 24;

        /// <summary>The two ungated milestone nodes (10.2).</summary>
        internal const int MilestonePatchPointCount = 2;

        internal static bool IsPolledParameterTypeName(string fullName)
        {
            if (string.IsNullOrEmpty(fullName))
                return false;
            return Array.IndexOf(PolledParameterTypeNames, fullName) >= 0;
        }

        internal static bool IsCompletionWithoutActiveVesselTypeName(string fullName)
        {
            if (string.IsNullOrEmpty(fullName))
                return false;
            return Array.IndexOf(CompletionWithoutActiveVesselTypeNames, fullName) >= 0;
        }

        /// <summary>
        /// The completion belt (todo FAR-WATCH-MOD-CONTRACT-GOALS-ON-THE-DRONE): while the drone is
        /// the active vessel, a parameter may complete only when its class is on the stock
        /// allowlist. A polled stock class completing then means its fence did not hold; any other
        /// class (a mod's, or a mod subclass of a stock one) may be judging the drone. A parameter
        /// already Complete is left to stock, whose SetComplete returns at once.
        /// </summary>
        internal static FarWatchCompletionVerdict DecideParameterCompletion(
            string parameterTypeFullName, bool droneActive, bool alreadyComplete)
        {
            if (!droneActive)
                return FarWatchCompletionVerdict.AllowNoDrone;
            if (alreadyComplete)
                return FarWatchCompletionVerdict.AllowAlreadyComplete;
            if (IsCompletionWithoutActiveVesselTypeName(parameterTypeFullName))
                return FarWatchCompletionVerdict.AllowStockWithoutActiveVessel;
            if (IsPolledParameterTypeName(parameterTypeFullName))
                return FarWatchCompletionVerdict.RefuseStockPolled;
            return FarWatchCompletionVerdict.RefuseUnknownClass;
        }

        internal static bool IsRefused(FarWatchCompletionVerdict verdict)
        {
            return verdict == FarWatchCompletionVerdict.RefuseStockPolled
                || verdict == FarWatchCompletionVerdict.RefuseUnknownClass;
        }

        internal static string FormatCompletionRefused(string parameterTypeFullName, FarWatchCompletionVerdict verdict,
            uint dronePid)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "contract parameter completion refused class={0} verdict={1} dronePid={2}: the far-watch camera drone is the active vessel; left incomplete, not failed, and unpaid, so it can complete once the ship has focus again",
                string.IsNullOrEmpty(parameterTypeFullName) ? "?" : parameterTypeFullName, verdict, dronePid);
        }

        internal static string FormatCompletionAllowed(string parameterTypeFullName)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "contract parameter completion allowed during the far watch class={0} (a stock class judged without the active vessel)",
                string.IsNullOrEmpty(parameterTypeFullName) ? "?" : parameterTypeFullName);
        }

        /// <summary>
        /// A refused stock polled class is a fence that did not hold (Warn); an unknown class is
        /// the belt's designed catch (Info). Rate-limited per class: a mod polling every frame
        /// would otherwise repeat the line each frame.
        /// </summary>
        internal static void LogCompletionRefused(string parameterTypeFullName, FarWatchCompletionVerdict verdict,
            uint dronePid)
        {
            string line = FormatCompletionRefused(parameterTypeFullName, verdict, dronePid);
            string key = "completion-refused-" + (parameterTypeFullName ?? "?");
            if (verdict == FarWatchCompletionVerdict.RefuseStockPolled)
                ParsekLog.WarnRateLimited(Tag, key, line, 5.0);
            else
                ParsekLog.InfoRateLimited(Tag, key, line, 5.0);
        }

        /// <summary>Whether the completion belt's target resolved, for the in-game FarWatch category.</summary>
        internal static bool CompletionBeltResolved { get; private set; }

        internal static void NoteCompletionBeltResolved(bool resolved) => CompletionBeltResolved = resolved;

        /// <summary>A polled class reads only the active vessel: fence while the drone is it.</summary>
        internal static bool ShouldFencePoll(bool droneActive)
        {
            return droneActive;
        }

        /// <summary>An event-driven class is judged on the event's own vessel.</summary>
        internal static bool ShouldFenceEvent(bool eventVesselIsDrone)
        {
            return eventVesselIsDrone;
        }

        /// <summary>
        /// The same event fences for a ghost map vessel, at any time (todo
        /// GHOST-MAP-VESSEL-NEVER-LOADED): a ghost is an Owned vessel replaying a flight that
        /// already happened, so a stock condition judged on it is never the player's progress.
        /// Checked after the drone, so the drone's fence is unchanged.
        /// </summary>
        internal static bool ShouldFenceGhostEvent(bool eventVesselIsGhostMapVessel)
        {
            return eventVesselIsGhostMapVessel;
        }

        internal static string FormatGhostFenced(string site, uint vesselPid)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "fenced {0} vessel={1} for a ghost map vessel (a replay is not career progress)",
                site ?? "?", vesselPid);
        }

        internal static void LogGhostFenced(string site, uint vesselPid)
        {
            ParsekLog.VerboseRateLimited(Tag, "ghost-fenced-" + (site ?? "?"),
                FormatGhostFenced(site, vesselPid), 5.0);
        }

        /// <summary>
        /// ResetContracts re-evaluates every contract against the active vessel: fence the calls
        /// that would see the drone, let the ones that see the ship run (stock's switch-back).
        /// </summary>
        internal static bool ShouldFenceReset(bool activeIsDrone)
        {
            return activeIsDrone;
        }

        /// <summary>
        /// Rendezvous tracks a pair of loaded vessels: the drone loading beside the active ship
        /// (start) and the ship reloading beside the active drone (end) are both refused.
        /// </summary>
        internal static bool ShouldFenceRendezvous(bool loadedIsDrone, bool activeIsDrone)
        {
            return loadedIsDrone || activeIsDrone;
        }

        /// <summary>
        /// Rendezvous with a ghost (todo GHOST-MAP-RENDEZVOUS-PAYS): a ghost's map vessel is
        /// Owned and loads within physics range like any vessel, so stock would track it against
        /// the active ship and pay the ship's Rendezvous world-first, at any time, no far watch
        /// needed. Ghosts never change real game state, so either side being a ghost map vessel
        /// refuses the tracker. The active side is checked too (the mirror: the reference stock
        /// pairs it with), although stock's own switch guards keep a ghost from being active.
        /// </summary>
        internal static bool ShouldRefuseGhostRendezvous(bool loadedIsGhostMapVessel, bool activeIsGhostMapVessel)
        {
            return loadedIsGhostMapVessel || activeIsGhostMapVessel;
        }

        internal static string FormatFenced(string site, uint vesselPid, bool droneActive)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "fenced {0} vessel={1} droneActive={2}", site ?? "?", vesselPid, droneActive);
        }

        internal static string FormatResolved(string group, int resolved, int expected, IList<string> missing)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "career fences {0} resolved={1}/{2} missing=[{3}]",
                group ?? "?", resolved, expected,
                missing != null && missing.Count > 0 ? string.Join(",", missing) : "");
        }

        internal static void LogFenced(string site, Vessel v, bool droneActive)
        {
            uint pid = 0;
            try { pid = v != null ? v.persistentId : 0u; } catch (Exception) { }
            ParsekLog.VerboseRateLimited(Tag, "fenced-" + (site ?? "?"),
                FormatFenced(site, pid, droneActive), 5.0);
        }


        /// <summary>How many patch points resolved at load, for the in-game FarWatch category.</summary>
        internal static int ResolvedPollCount { get; private set; }
        internal static int ResolvedOtherCount { get; private set; }

        internal static void NotePollTargetsResolved(int count) => ResolvedPollCount = count;
        internal static void NoteOtherTargetResolved() => ResolvedOtherCount++;
    }

    /// <summary>OnUpdate prefixes on the 18 polled classes, resolved per declaring type.</summary>
    [HarmonyPatch]
    internal static class FarWatchPolledParameterFencePatch
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            var targets = new List<MethodBase>();
            var missing = new List<string>();
            foreach (string name in FarWatchFencePolicy.PolledParameterTypeNames)
            {
                Type t = AccessTools.TypeByName(name);
                MethodInfo m = t != null ? AccessTools.DeclaredMethod(t, "OnUpdate", Type.EmptyTypes) : null;
                if (m == null)
                    missing.Add(name);
                else
                    targets.Add(m);
            }
            FarWatchFencePolicy.NotePollTargetsResolved(targets.Count);
            string line = FarWatchFencePolicy.FormatResolved("poll", targets.Count,
                FarWatchFencePolicy.PolledParameterTypeNames.Length, missing);
            if (missing.Count > 0)
                ParsekLog.Warn(FarWatchFencePolicy.Tag, line);
            else
                ParsekLog.Info(FarWatchFencePolicy.Tag, line);
            return targets;
        }

        static bool Prefix(object __instance, MethodBase __originalMethod)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchPolledParameterFencePatch.Prefix")) return true; // S9 game-mode gate
            if (!CameraDroneIdentity.Exists)
                return true;
            bool droneActive = CameraDrone.IsActive();
            if (!FarWatchFencePolicy.ShouldFencePoll(droneActive))
                return true;
            string site = (__originalMethod != null && __originalMethod.DeclaringType != null
                ? __originalMethod.DeclaringType.Name : "?") + ".OnUpdate";
            FarWatchFencePolicy.LogFenced(site, null, droneActive);
            return false;
        }
    }

    /// <summary>
    /// The completion belt (design-far-watch.md 10.1, todo
    /// FAR-WATCH-MOD-CONTRACT-GOALS-ON-THE-DRONE): a prefix on the protected
    /// <c>ContractParameter.SetComplete()</c>, the one method every parameter (stock or mod)
    /// completes through. While the camera drone is the active vessel it refuses the call unless
    /// the class is on the stock allowlist <see cref="FarWatchFencePolicy.CompletionWithoutActiveVesselTypeNames"/>.
    /// A refused call runs none of stock's body: the state stays as it was (never Failed), the
    /// reward is not paid and its fields keep their full value, and the parent is not told, so a
    /// condition that still holds completes once the ship has focus again. SetComplete holds a
    /// try / catch, so the Mono JIT does not inline it into its callers and the patch sees every call.
    /// </summary>
    [HarmonyPatch]
    internal static class FarWatchParameterCompletionBeltPatch
    {
        static MethodBase TargetMethod()
        {
            MethodBase m = AccessTools.DeclaredMethod(typeof(ContractParameter), "SetComplete", Type.EmptyTypes);
            FarWatchFencePolicy.NoteCompletionBeltResolved(m != null);
            if (m == null)
                ParsekLog.Warn(FarWatchFencePolicy.Tag,
                    "completion belt target missing ContractParameter.SetComplete - a mod contract goal can complete on the far-watch drone");
            else
                ParsekLog.Info(FarWatchFencePolicy.Tag, "completion belt target resolved ContractParameter.SetComplete");
            return m;
        }

        static bool Prefix(ContractParameter __instance)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchParameterCompletionBeltPatch.Prefix")) return true; // S9 game-mode gate
            if (__instance == null || !CameraDroneIdentity.Exists)
                return true;
            string typeName = __instance.GetType().FullName;
            FarWatchCompletionVerdict verdict = FarWatchFencePolicy.DecideParameterCompletion(
                typeName, CameraDrone.IsActive(), __instance.State == ParameterState.Complete);
            if (verdict == FarWatchCompletionVerdict.AllowStockWithoutActiveVessel)
                ParsekLog.VerboseRateLimited(FarWatchFencePolicy.Tag, "completion-allowed-" + typeName,
                    FarWatchFencePolicy.FormatCompletionAllowed(typeName), 5.0);
            if (!FarWatchFencePolicy.IsRefused(verdict))
                return true;
            FarWatchFencePolicy.LogCompletionRefused(typeName, verdict, CameraDroneIdentity.DronePid);
            return false;
        }
    }

    internal static class FarWatchFenceTargets
    {
        /// <summary>The event's own vessel is the drone (kept off the pure policy type).</summary>
        internal static bool EventVesselIsDrone(Vessel v)
        {
            return v != null && CameraDroneIdentity.Exists && CameraDrone.Is(v);
        }

        /// <summary>
        /// The event's own vessel is a ghost map vessel. Kept out of the prefixes: Harmony
        /// compiles a patched method's prefix, which must not name a Unity internalcall.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool EventVesselIsGhostMapVessel(Vessel v, out uint pid)
        {
            pid = 0;
            if ((object)v == null)
                return false;
            try { pid = v.persistentId; } catch (Exception) { return false; }
            return GhostMapPresence.IsGhostMapVessel(pid);
        }

        /// <summary>
        /// The shared event fence: the drone first (its fence and log unchanged), then a ghost
        /// map vessel. True means skip the stock handler; the fence that held is logged.
        /// </summary>
        internal static bool FenceEventVessel(Vessel v, string site)
        {
            if (FarWatchFencePolicy.ShouldFenceEvent(EventVesselIsDrone(v)))
            {
                FarWatchFencePolicy.LogFenced(site, v, true);
                return true;
            }
            uint pid;
            if (!FarWatchFencePolicy.ShouldFenceGhostEvent(EventVesselIsGhostMapVessel(v, out pid)))
                return false;
            FarWatchFencePolicy.LogGhostFenced(site, pid);
            return true;
        }

        internal static MethodBase Resolve(Type t, string method, Type[] args)
        {
            MethodBase m = t != null ? AccessTools.DeclaredMethod(t, method, args) : null;
            string site = (t != null ? t.Name : "?") + "." + method;
            if (m == null)
                ParsekLog.Warn(FarWatchFencePolicy.Tag,
                    "career fence target missing " + site + " - that condition is not fenced during a far watch");
            else
            {
                FarWatchFencePolicy.NoteOtherTargetResolved();
                ParsekLog.Info(FarWatchFencePolicy.Tag, "career fence target resolved " + site);
            }
            return m;
        }
    }

    [HarmonyPatch]
    internal static class FarWatchReachDestinationFencePatch
    {
        static MethodBase TargetMethod()
        {
            return FarWatchFenceTargets.Resolve(typeof(Contracts.Parameters.ReachDestination), "OnVesselSOIChange",
                new[] { typeof(GameEvents.HostedFromToAction<Vessel, CelestialBody>) });
        }

        static bool Prefix(GameEvents.HostedFromToAction<Vessel, CelestialBody> __0)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchReachDestinationFencePatch.Prefix")) return true; // S9 game-mode gate
            Vessel v = __0.host;
            return !FarWatchFenceTargets.FenceEventVessel(v, "ReachDestination.OnVesselSOIChange");
        }
    }

    [HarmonyPatch]
    internal static class FarWatchReachSituationFencePatch
    {
        static MethodBase TargetMethod()
        {
            return FarWatchFenceTargets.Resolve(typeof(Contracts.Parameters.ReachSituation), "OnVesselSituationChange",
                new[] { typeof(GameEvents.HostedFromToAction<Vessel, Vessel.Situations>) });
        }

        static bool Prefix(GameEvents.HostedFromToAction<Vessel, Vessel.Situations> __0)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchReachSituationFencePatch.Prefix")) return true; // S9 game-mode gate
            Vessel v = __0.host;
            return !FarWatchFenceTargets.FenceEventVessel(v, "ReachSituation.OnVesselSituationChange");
        }
    }

    [HarmonyPatch]
    internal static class FarWatchReachFlightEnvelopeFencePatch
    {
        static MethodBase TargetMethod()
        {
            return FarWatchFenceTargets.Resolve(typeof(Contracts.Parameters.ReachFlightEnvelope), "OnVesselChange",
                new[] { typeof(Vessel) });
        }

        static bool Prefix(Vessel __0)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchReachFlightEnvelopeFencePatch.Prefix")) return true; // S9 game-mode gate
            return !FarWatchFenceTargets.FenceEventVessel(__0, "ReachFlightEnvelope.OnVesselChange");
        }
    }

    [HarmonyPatch]
    internal static class FarWatchVesselDestinationFencePatch
    {
        static MethodBase TargetMethod()
        {
            return FarWatchFenceTargets.Resolve(
                typeof(FinePrint.Contracts.Parameters.VesselDestinationParameter), "CheckFlightLog",
                new[] { typeof(Vessel) });
        }

        static bool Prefix(Vessel __0)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchVesselDestinationFencePatch.Prefix")) return true; // S9 game-mode gate
            return !FarWatchFenceTargets.FenceEventVessel(__0, "VesselDestinationParameter.CheckFlightLog");
        }
    }

    /// <summary>The survey experiment judge reads the active vessel.</summary>
    [HarmonyPatch]
    internal static class FarWatchSurveyExperimentFencePatch
    {
        static MethodBase TargetMethod()
        {
            return FarWatchFenceTargets.Resolve(
                typeof(FinePrint.Contracts.Parameters.SurveyWaypointParameter), "CheckExperimentResults",
                new[] { typeof(ScienceData) });
        }

        static bool Prefix()
        {
            if (ParsekGameModeGate.CheckInert("FarWatchSurveyExperimentFencePatch.Prefix")) return true; // S9 game-mode gate
            if (!CameraDroneIdentity.Exists)
                return true;
            bool droneActive = CameraDrone.IsActive();
            if (!FarWatchFencePolicy.ShouldFencePoll(droneActive))
                return true;
            FarWatchFencePolicy.LogFenced("SurveyWaypointParameter.CheckExperimentResults", null, droneActive);
            return false;
        }
    }

    /// <summary>
    /// ResetContracts (private) runs on onVesselChange and OnFlightGlobalsReady: the calls
    /// that see the drone as the active vessel are fenced, the ones that see the ship run.
    /// </summary>
    [HarmonyPatch]
    internal static class FarWatchResetContractsFencePatch
    {
        static MethodBase TargetMethod()
        {
            return FarWatchFenceTargets.Resolve(typeof(ContractSystem), "ResetContracts", Type.EmptyTypes);
        }

        static bool Prefix()
        {
            if (ParsekGameModeGate.CheckInert("FarWatchResetContractsFencePatch.Prefix")) return true; // S9 game-mode gate
            if (!CameraDroneIdentity.Exists)
                return true;
            bool droneActive = CameraDrone.IsActive();
            if (!FarWatchFencePolicy.ShouldFenceReset(droneActive))
                return true;
            ParsekLog.Info(FarWatchFencePolicy.Tag,
                "fenced ContractSystem.ResetContracts droneActive=True (the switch's calls that see the ship run)");
            return false;
        }
    }

    /// <summary>
    /// The mandatory Rendezvous fence (10.2): keyed on the drone existing, because the drone
    /// loads beside the active ship at the start and the ship reloads beside the active drone
    /// at the end.
    /// </summary>
    [HarmonyPatch]
    internal static class FarWatchRendezvousFencePatch
    {
        static MethodBase TargetMethod()
        {
            return FarWatchFenceTargets.Resolve(typeof(KSPAchievements.Rendezvous), "OnVesselLoaded",
                new[] { typeof(Vessel) });
        }

        static bool Prefix(Vessel __0)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchRendezvousFencePatch.Prefix")) return true; // S9 game-mode gate
            bool loadedIsGhost = IsGhostMapVesselCore(__0);
            bool activeIsGhost = ActiveIsGhostMapVesselCore();
            if (FarWatchFencePolicy.ShouldRefuseGhostRendezvous(loadedIsGhost, activeIsGhost))
            {
                uint gpid = 0;
                try { gpid = __0 != null ? __0.persistentId : 0u; } catch (Exception) { }
                ParsekLog.Info(FarWatchFencePolicy.Tag, string.Format(CultureInfo.InvariantCulture,
                    "refused Rendezvous.OnVesselLoaded for a ghost map vessel vessel={0} loadedIsGhost={1} activeIsGhost={2}",
                    gpid, loadedIsGhost, activeIsGhost));
                return false;
            }
            if (!CameraDroneIdentity.Exists)
                return true;
            bool loadedIsDrone = __0 != null && CameraDrone.Is(__0);
            bool activeIsDrone = CameraDrone.IsActive();
            if (!FarWatchFencePolicy.ShouldFenceRendezvous(loadedIsDrone, activeIsDrone))
                return true;
            uint pid = 0;
            try { pid = __0 != null ? __0.persistentId : 0u; } catch (Exception) { }
            ParsekLog.Info(FarWatchFencePolicy.Tag, string.Format(CultureInfo.InvariantCulture,
                "fenced Rendezvous.OnVesselLoaded vessel={0} loadedIsDrone={1} droneActive={2}",
                pid, loadedIsDrone, activeIsDrone));
            return false;
        }

        // Kept out of Prefix: Harmony compiles the patched method's prefix, which must not name
        // a Unity internalcall directly; NoInlining keeps the Release JIT from folding it back.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool IsGhostMapVesselCore(Vessel v)
        {
            if (v == null)
                return false;
            uint pid;
            try { pid = v.persistentId; } catch (Exception) { return false; }
            return GhostMapPresence.IsGhostMapVessel(pid);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool ActiveIsGhostMapVesselCore()
        {
            Vessel active;
            try { active = FlightGlobals.ActiveVessel; } catch (Exception) { return false; }
            return IsGhostMapVesselCore(active);
        }
    }

    [HarmonyPatch]
    internal static class FarWatchCelestialBodyReturnFencePatch
    {
        static MethodBase TargetMethod()
        {
            return FarWatchFenceTargets.Resolve(typeof(KSPAchievements.CelestialBodyReturn), "OnVesselSituationChange",
                new[] { typeof(GameEvents.HostedFromToAction<Vessel, Vessel.Situations>) });
        }

        static bool Prefix(GameEvents.HostedFromToAction<Vessel, Vessel.Situations> __0)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchCelestialBodyReturnFencePatch.Prefix")) return true; // S9 game-mode gate
            Vessel v = __0.host;
            return !FarWatchFenceTargets.FenceEventVessel(v, "CelestialBodyReturn.OnVesselSituationChange");
        }
    }
}
