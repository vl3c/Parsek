using System;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>What a stock teleport call does when the hooks below see it.</summary>
    internal enum CheatTeleportHookDecision
    {
        /// <summary>Stock runs the call (a direct caller, the replay, or Parsek inert).</summary>
        PassThrough = 0,
        /// <summary>A player teleport in a Parsek game: skipped, captured, and the confirm dialog opens.</summary>
        Intercept,
    }

    /// <summary>
    /// The player scope of the teleport test mode (design-teleport-test-mode.md section 4): the
    /// stock player entry points (the Alt+F12 Set Orbit, Rendezvous and Set Position buttons and
    /// the console's <c>/rendezvous</c>) open it around their own body, so the teleport they call
    /// is known to be the player's. Every other caller of <c>FlightGlobals.SetShipOrbit</c> /
    /// <c>SetShipOrbitRendezvous</c> / <c>SetVesselPosition</c> (Parsek's PlaceBeside verb, the
    /// time jump placement, the in-game tests, other mods) is outside it and keeps the recorded
    /// seam (<see cref="CheatTeleportDecision"/>). The replay of a captured teleport runs under
    /// the bypass flag.
    /// </summary>
    internal static class CheatTeleportPlayerScope
    {
        internal const string Tag = "CheatTeleport";

        private static int depth;
        private static string openSource;
        private static bool replayBypass;

        internal static bool IsOpen => depth > 0;
        internal static string Source => openSource;

        internal static void Open(string source)
        {
            depth++;
            openSource = source;
        }

        internal static void Close()
        {
            if (depth > 0)
                depth--;
            if (depth == 0)
                openSource = null;
        }

        /// <summary>Sets the replay bypass; pair with <see cref="EndReplay"/> in a finally.</summary>
        internal static void BeginReplay()
        {
            replayBypass = true;
        }

        internal static void EndReplay()
        {
            replayBypass = false;
        }

        /// <summary>
        /// Pure: whether a stock teleport call is a player teleport Parsek takes over.
        /// <paramref name="runOriginal"/> false means an earlier prefix (the ghost-target
        /// Rendezvous refusal) already skipped stock, so there is nothing to take over.
        /// </summary>
        internal static CheatTeleportHookDecision Decide(
            bool runOriginal, bool parsekInert, bool replayBypassSet, bool inPlayerScope)
        {
            if (!runOriginal || parsekInert || replayBypassSet || !inPlayerScope)
                return CheatTeleportHookDecision.PassThrough;
            return CheatTeleportHookDecision.Intercept;
        }

        /// <summary>The live decision for one hooked call, logging a player call that stays stock's.</summary>
        internal static bool ShouldIntercept(bool runOriginal, string call)
        {
            // In a race save whose Parsek is off after a failed load the teleport is refused, not left to stock.
            bool inert = ParsekGameModeGate.IsInertForCurrentGame
                && !(RaceGate.HasRaceMark && !ParsekGameModeGate.IsOffTimelineForCurrentSave(out _));
            CheatTeleportHookDecision decision = Decide(runOriginal, inert, replayBypass, IsOpen);
            if (decision == CheatTeleportHookDecision.PassThrough && IsOpen && runOriginal)
            {
                ParsekLog.Verbose(Tag, "Player teleport " + call + " from " + (openSource ?? "?")
                    + " runs as stock: " + (replayBypass ? "the replay" : "Parsek is inert in this game"));
            }
            return decision == CheatTeleportHookDecision.Intercept;
        }

        internal static void ResetForTesting()
        {
            depth = 0;
            openSource = null;
            replayBypass = false;
        }
    }

    /// <summary>
    /// Hands an intercepted player teleport to the test mode with the live refusal facts. Kept
    /// apart from <see cref="CheatTeleportPlayerScope"/>, which the test mode's replay reads, so
    /// the scenario module's facts reader is named only by the intercept patches.
    /// </summary>
    internal static class CheatTeleportIntercept
    {
        internal static void Take(CapturedTeleport teleport)
        {
            TeleportEntryFacts facts;
            try
            {
                facts = ParsekScenario.ReadTeleportEntryFacts();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(CheatTeleportPlayerScope.Tag, "Teleport refusal facts unreadable ("
                    + ex.GetType().Name + ": " + ex.Message + "); treating the teleport as outside a flight");
                facts = default(TeleportEntryFacts);
            }
            CheatTeleportTestMode.OnPlayerTeleportIntercepted(teleport, facts);
        }
    }

    // ---- the player entry points: each opens the scope around its own body ----

    [HarmonyPatch(typeof(SetOrbit), "OnSetOrbitClick")]
    internal static class CheatTeleportSetOrbitClickScopePatch
    {
        internal const string Label = "Set Orbit button";
        static void Prefix() { CheatTeleportPlayerScope.Open(Label); }
        static Exception Finalizer(Exception __exception) { CheatTeleportPlayerScope.Close(); return __exception; }
    }

    [HarmonyPatch(typeof(SetOrbit), "OnRendezvousClick")]
    internal static class CheatTeleportRendezvousClickScopePatch
    {
        internal const string Label = "Rendezvous button";
        static void Prefix() { CheatTeleportPlayerScope.Open(Label); }
        static Exception Finalizer(Exception __exception) { CheatTeleportPlayerScope.Close(); return __exception; }
    }

    /// <summary>
    /// The Set Position button. The middle-click cheat (<c>CheatOptions.MiddleMouseClickSetPosition</c>,
    /// decompiled <c>SetPosition.Update</c>) only fills this screen's latitude / longitude fields,
    /// so every Set Position teleport comes through here.
    /// </summary>
    [HarmonyPatch(typeof(SetPosition), "OnSetPositionClick")]
    internal static class CheatTeleportSetPositionClickScopePatch
    {
        internal const string Label = "Set Position button";
        static void Prefix() { CheatTeleportPlayerScope.Open(Label); }
        static Exception Finalizer(Exception __exception) { CheatTeleportPlayerScope.Close(); return __exception; }
    }

    [HarmonyPatch(typeof(ConsoleCommands), "OnRendezvousCommand")]
    internal static class CheatTeleportConsoleRendezvousScopePatch
    {
        internal const string Label = "console /rendezvous";
        static void Prefix() { CheatTeleportPlayerScope.Open(Label); }
        static Exception Finalizer(Exception __exception) { CheatTeleportPlayerScope.Close(); return __exception; }
    }

    // ---- the teleport calls: skipped and captured inside the player scope ----

    [HarmonyPatch(typeof(FlightGlobals), nameof(FlightGlobals.SetShipOrbit))]
    internal static class CheatTeleportSetShipOrbitInterceptPatch
    {
        [HarmonyPriority(Priority.Low)]
        static bool Prefix(bool __runOriginal, int selBodyIndex, double ecc, double sma, double inc,
            double LAN, double mna, double argPe, double ObT)
        {
            if (!CheatTeleportPlayerScope.ShouldIntercept(__runOriginal, "SetShipOrbit"))
                return __runOriginal;
            CheatTeleportIntercept.Take(CapturedTeleport.ForSetOrbit(
                CheatTeleportPlayerScope.Source, selBodyIndex, ecc, sma, inc, LAN, mna, argPe, ObT));
            return false;
        }
    }

    /// <summary>
    /// Runs after <see cref="CheatRendezvousTargetPatch"/> (priority Low): a ghost or drone target
    /// that patch refused arrives with <c>__runOriginal</c> false and opens no dialog.
    /// </summary>
    [HarmonyPatch(typeof(FlightGlobals), nameof(FlightGlobals.SetShipOrbitRendezvous))]
    internal static class CheatTeleportRendezvousInterceptPatch
    {
        [HarmonyPriority(Priority.Low)]
        static bool Prefix(bool __runOriginal, Vessel target, Vector3d relPosition, Vector3d relVelocity)
        {
            if (!CheatTeleportPlayerScope.ShouldIntercept(__runOriginal, "SetShipOrbitRendezvous"))
                return __runOriginal;
            CheatTeleportIntercept.Take(CapturedTeleport.ForRendezvous(
                CheatTeleportPlayerScope.Source,
                target != null ? target.id : Guid.Empty,
                target != null ? target.vesselName : null,
                relPosition, relVelocity));
            return false;
        }
    }

    /// <summary>
    /// The <c>Vector3</c> overload every Set Position goes through (the button calls the
    /// <c>double inclination, double heading</c> overload, which forwards here; decompiled
    /// <c>FlightGlobals.SetVesselPosition</c>, KSP 1.12.5).
    /// </summary>
    [HarmonyPatch(typeof(FlightGlobals), nameof(FlightGlobals.SetVesselPosition),
        new[] { typeof(int), typeof(double), typeof(double), typeof(double), typeof(Vector3),
            typeof(bool), typeof(bool), typeof(double) })]
    internal static class CheatTeleportSetVesselPositionInterceptPatch
    {
        [HarmonyPriority(Priority.Low)]
        static bool Prefix(bool __runOriginal, int selBodyIndex, double latitude, double longitude,
            double altitude, Vector3 rotation, bool asl, bool easeToSurface, double easeInMultiplier)
        {
            if (!CheatTeleportPlayerScope.ShouldIntercept(__runOriginal, "SetVesselPosition"))
                return __runOriginal;
            CheatTeleportIntercept.Take(CapturedTeleport.ForSetPosition(
                CheatTeleportPlayerScope.Source, selBodyIndex, latitude, longitude, altitude,
                rotation, asl, easeToSurface, easeInMultiplier));
            return false;
        }
    }
}
