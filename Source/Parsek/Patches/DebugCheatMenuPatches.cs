using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>
    /// Shared bits of the stock Alt+F12 debug menu patches below: the log tag and the
    /// debug-console line a refusal prints in stock's own <c>[DebugConsole]</c> format.
    /// </summary>
    internal static class DebugCheatMenu
    {
        internal const string Tag = "CheatMenu";

        /// <summary>Writes one line to the Unity log the debug console shows, the way stock's
        /// console commands report. Never throws.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void WriteConsoleLine(string message)
        {
            try
            {
                Debug.Log("[DebugConsole]: " + message);
            }
            catch (Exception)
            {
                // A headless host has no Unity log; ParsekLog already carries the line.
            }
        }
    }

    /// <summary>
    /// The debug console's <c>/switch &lt;name&gt;</c>. Decompiled
    /// <c>ConsoleCommands.OnSwitchCommand</c> (KSP 1.12.5, private) takes the first entry of
    /// <c>FlightGlobals.Vessels</c> whose display name equals the argument (a loaded vessel's
    /// <c>GetDisplayName</c>, else its <c>protoVessel</c>'s); in FLIGHT, with
    /// <c>FlightGlobals.fetch</c> set and <c>FlightGlobals.ready</c>, it calls
    /// <c>FlightGlobals.ForceSetActiveVessel(vessel)</c>; otherwise it calls
    /// <c>GamePersistence.SaveGame("persistent", ...)</c> and then
    /// <c>FlightDriver.StartAndFocusVessel("persistent", FlightGlobals.Vessels.IndexOf(vessel))</c>.
    /// That is the shape of the stock alarm dialog's Jump, so the Prefix takes the Jump's
    /// rules (<see cref="AlarmJumpSwitchPatch"/>): a ghost map vessel or the far-watch camera
    /// drone is never flown; during a Re-Fly session only the session's vessels are reachable
    /// (<see cref="ReFlySwitchGate"/>, path <c>consoleSwitch</c>); outside FLIGHT a vessel a
    /// committed future flight holds is not flown (<see cref="ClaimedVesselDisposalGate"/>);
    /// in FLIGHT the switch takes the map Switch-To gates
    /// (<see cref="MapFocusObjectOnSelectPatch.PrepareOwnedVesselSwitch"/>: the far-watch
    /// hand-back, the pre-switch Merge / Discard decision and the intent arm); outside FLIGHT
    /// the ghosts leave the live list before stock's save and <c>IndexOf</c>, and the scene's
    /// Fly intent is armed (<see cref="AlarmJumpSwitchPatch.PrepareNonFlightSwitch"/>); in
    /// FLIGHT before <c>FlightGlobals.ready</c> stock would take the save-and-reload branch,
    /// which skips the recording decision, so the switch is refused until the flight is ready.
    /// A refusal prints one line to the console, in stock's format, and to the Parsek log; a
    /// name stock does not find is left to stock's own message.
    /// </summary>
    [HarmonyPatch(typeof(ConsoleCommands), "OnSwitchCommand")]
    internal static class ConsoleSwitchCommandPatch
    {
        internal const string Label = "Console /switch";

        /// <summary>Where one <c>/switch</c> goes.</summary>
        internal enum ConsoleSwitchRoute
        {
            /// <summary>Stock found no vessel by that name: its own message, nothing to gate.</summary>
            LeaveToStock,
            /// <summary>The Jump's rules refuse the target: stock does not run.</summary>
            Refuse,
            /// <summary>Stock's FLIGHT branch (<c>ForceSetActiveVessel</c>): the map Switch-To gates first.</summary>
            FlightGates,
            /// <summary>Stock's save-and-index branch: the ghost strip and the Fly intent first.</summary>
            NonFlightPrepare,
            /// <summary>
            /// In FLIGHT before <c>FlightGlobals.ready</c> (or with no <c>FlightGlobals</c>):
            /// stock would save and reload FLIGHT focused on the target
            /// (<c>StartAndFocusVessel</c>), a reload that skips the Merge / Discard question a
            /// live recording gets, so the switch is refused until the flight is ready
            /// (todo CHEAT-CONSOLE-SWITCH-EDGES).
            /// </summary>
            RefuseFlightNotReady,
        }

        /// <summary>
        /// Pure: the route of one <c>/switch</c>. <paramref name="stockFlightBranch"/> is the
        /// condition stock's own branch reads (FLIGHT, <c>FlightGlobals.fetch</c> set and
        /// <c>FlightGlobals.ready</c>); <paramref name="flightScene"/> is the loaded scene being
        /// FLIGHT, so FLIGHT without stock's branch is the not-ready refusal.
        /// </summary>
        internal static ConsoleSwitchRoute Route(
            bool targetFound, AlarmJumpSwitchPatch.JumpDecision decision, bool stockFlightBranch,
            bool flightScene = false)
        {
            if (!targetFound) return ConsoleSwitchRoute.LeaveToStock;
            if (decision != AlarmJumpSwitchPatch.JumpDecision.LeaveToStock) return ConsoleSwitchRoute.Refuse;
            if (stockFlightBranch) return ConsoleSwitchRoute.FlightGates;
            return flightScene ? ConsoleSwitchRoute.RefuseFlightNotReady : ConsoleSwitchRoute.NonFlightPrepare;
        }

        /// <summary>
        /// Pure: the index of the first display name that equals <paramref name="arg"/> with
        /// stock's ordinal <c>==</c>, or -1 (stock's own search, in stock's order).
        /// </summary>
        internal static int FindFirstNameMatch(IList<string> displayNames, string arg)
        {
            if (displayNames == null) return -1;
            for (int i = 0; i < displayNames.Count; i++)
            {
                if (displayNames[i] == arg)
                    return i;
            }
            return -1;
        }

        /// <summary>Pure: the console line for a refused <c>/switch</c>.</summary>
        internal static string FormatConsoleRefusal(string arg, AlarmJumpSwitchPatch.JumpDecision decision)
        {
            string why;
            switch (decision)
            {
                case AlarmJumpSwitchPatch.JumpDecision.RefuseGhost:
                    why = "it is a Parsek ghost or the far-watch camera, which is never flown";
                    break;
                case AlarmJumpSwitchPatch.JumpDecision.RefuseReFly:
                    why = "a Re-Fly session flies only its own vessel and crew";
                    break;
                case AlarmJumpSwitchPatch.JumpDecision.RefuseClaimed:
                    why = "a committed future flight holds this vessel until its recorded flight spawns it";
                    break;
                default:
                    why = "Parsek refused it";
                    break;
            }
            return "Parsek: cannot switch to \"" + (arg ?? string.Empty) + "\": " + why + ".";
        }

        /// <summary>Pure: the console line for a switch refused before the flight is ready.</summary>
        internal static string FormatConsoleNotReady(string arg)
        {
            return "Parsek: cannot switch to \"" + (arg ?? string.Empty)
                + "\" yet: the flight is still loading or switching. Try again in a moment.";
        }

        /// <summary>Pure: the console line when the FLIGHT gates took the switch over.</summary>
        internal static string FormatConsoleHandoff(string arg)
        {
            return "Parsek: switch to \"" + (arg ?? string.Empty)
                + "\" waits for the recording decision or the far watch to end, and runs after it.";
        }

        static bool Prefix(string arg, out Guid __state)
        {
            __state = default(Guid);
            if (ParsekGameModeGate.CheckInert("ConsoleSwitchCommandPatch.Prefix")) return true; // S9 game-mode gate

            Vessel target;
            try
            {
                target = FindStockTargetCore(arg);
            }
            catch (Exception ex)
            {
                // Stock's own search throws the same way (an unloaded vessel with no
                // protoVessel); leave it to stock.
                ParsekLog.Warn(DebugCheatMenu.Tag,
                    $"{Label} target search threw {ex.GetType().Name}: {ex.Message} - left to stock");
                return true;
            }
            bool stockFlightBranch = IsStockFlightBranchCore();
            bool flightScene = HighLogic.LoadedSceneIsFlight;
            if (target == null)
            {
                ParsekLog.Verbose(DebugCheatMenu.Tag,
                    $"{Label} '{arg}': no vessel by that name, stock reports it");
                return true;
            }

            uint pid = target.persistentId;
            AlarmJumpSwitchPatch.JumpDecision decision = AlarmJumpSwitchPatch.DecideLive(
                pid, true, ClaimedVesselDisposalGate.LiveGuidOf(target), stockFlightBranch, true,
                ReFlySwitchGate.PathConsoleSwitch, Label, out GhostChain claiming);
            ConsoleSwitchRoute route = Route(true, decision, stockFlightBranch, flightScene);
            switch (route)
            {
                case ConsoleSwitchRoute.Refuse:
                    if (decision == AlarmJumpSwitchPatch.JumpDecision.RefuseClaimed)
                        ClaimedVesselDisposalGate.LogBlocked(Label + " (" + HighLogic.LoadedScene + ")",
                            pid, target.vesselName, claiming);
                    else
                        ParsekLog.Info(DebugCheatMenu.Tag,
                            $"{Label} refused: decision={decision} targetPid={pid} name='{target.vesselName}' " +
                            $"scene={HighLogic.LoadedScene}");
                    DebugCheatMenu.WriteConsoleLine(FormatConsoleRefusal(arg, decision));
                    return false;
                case ConsoleSwitchRoute.RefuseFlightNotReady:
                    ParsekLog.Info(DebugCheatMenu.Tag,
                        $"{Label} refused: FLIGHT not ready (stock would save and reload FLIGHT without " +
                        $"the recording decision) targetPid={pid} name='{target.vesselName}'");
                    DebugCheatMenu.WriteConsoleLine(FormatConsoleNotReady(arg));
                    return false;
                case ConsoleSwitchRoute.FlightGates:
                {
                    bool runStock = MapFocusObjectOnSelectPatch.PrepareOwnedVesselSwitch(
                        target, ReFlySwitchGate.PathConsoleSwitch, Label, out __state);
                    ParsekLog.Info(DebugCheatMenu.Tag,
                        $"{Label} in FLIGHT targetPid={pid} runStock={runStock} " +
                        $"intentArmed={__state != Guid.Empty}");
                    if (!runStock)
                        DebugCheatMenu.WriteConsoleLine(FormatConsoleHandoff(arg));
                    return runStock;
                }
                default:
                    AlarmJumpSwitchPatch.PrepareNonFlightSwitch(pid, Label);
                    return true;
            }
        }

        static void Postfix(Guid __state)
        {
            // Only the FLIGHT branch hands back an intent id; the save-and-index branch leaves
            // the scene, and its marker lives as long as that FLIGHT load, like a TS Fly marker.
            if (__state == Guid.Empty) return;
            MapFocusObjectOnSelectPatch.ClearUnconsumedIntent(__state, Label);
        }

        /// <summary>Stock's search over <c>FlightGlobals.Vessels</c>, in stock's order and
        /// with stock's name read; null when no vessel has that name.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vessel FindStockTargetCore(string arg)
        {
            List<Vessel> vessels = FlightGlobals.Vessels;
            if (vessels == null) return null;
            var names = new List<string>(vessels.Count);
            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                names.Add(v.loaded ? v.GetDisplayName() : v.protoVessel.GetDisplayName());
            }
            int index = FindFirstNameMatch(names, arg);
            return index >= 0 ? vessels[index] : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsStockFlightBranchCore()
        {
            return FlightGlobals.fetch != null && FlightGlobals.ready && HighLogic.LoadedSceneIsFlight;
        }
    }

    /// <summary>
    /// The stock Rendezvous cheat (the Set Orbit screen's Rendezvous button and the console's
    /// <c>/rendezvous</c>) calls <c>FlightGlobals.SetShipOrbitRendezvous(target, relPos,
    /// relVel)</c> with any <c>FlightGlobals.Vessels</c> entry. A Parsek ghost map vessel is a
    /// rendering of a recorded flight and the far-watch camera drone is a camera, so neither
    /// is a place to put a ship; the Prefix refuses those targets and leaves every real target
    /// to stock (Parsek's own <c>PlaceBeside</c> test verb calls the same method with a real
    /// target).
    /// </summary>
    [HarmonyPatch(typeof(FlightGlobals), nameof(FlightGlobals.SetShipOrbitRendezvous))]
    internal static class CheatRendezvousTargetPatch
    {
        internal enum RendezvousDecision
        {
            LeaveToStock,
            RefuseGhostMapVessel,
            RefuseCameraDrone,
        }

        /// <summary>Pure: whether a rendezvous with the target may run.</summary>
        internal static RendezvousDecision Decide(bool targetIsGhostOrDrone, bool targetIsDrone)
        {
            if (targetIsDrone) return RendezvousDecision.RefuseCameraDrone;
            if (targetIsGhostOrDrone) return RendezvousDecision.RefuseGhostMapVessel;
            return RendezvousDecision.LeaveToStock;
        }

        /// <summary>Pure: the log line of a refused rendezvous.</summary>
        internal static string FormatRefusal(RendezvousDecision decision, uint pid, string name)
        {
            string why = decision == RendezvousDecision.RefuseCameraDrone
                ? "the target is the far-watch camera drone"
                : "the target is a Parsek ghost map vessel (a recorded flight, not a vessel)";
            return "Rendezvous cheat refused: " + why + " targetPid="
                + pid.ToString(CultureInfo.InvariantCulture) + " name='" + (name ?? "?") + "'";
        }

        static bool Prefix(Vessel target)
        {
            if (ParsekGameModeGate.CheckInert("CheatRendezvousTargetPatch.Prefix")) return true; // S9 game-mode gate
            if (target == null) return true;
            uint pid = target.persistentId;
            RendezvousDecision decision = Decide(
                GhostMapPresence.IsGhostOrDroneVessel(pid), CameraDroneIdentity.IsDrone(pid));
            if (decision == RendezvousDecision.LeaveToStock)
                return true;
            ParsekLog.Info(DebugCheatMenu.Tag, FormatRefusal(decision, pid, target.vesselName));
            return false;
        }
    }

    /// <summary>
    /// The stock Cheats &gt; Comets "Kill" button. Decompiled <c>CheatsComets.OnKillClick</c>
    /// (KSP 1.12.5, private) walks <c>FlightGlobals.Vessels</c> from the end and calls
    /// <c>Vessel.Die()</c> on every vessel with a <c>Comet</c> module. A comet a committed
    /// future flight grabs or holds (the GC-2 claim, <see cref="ClaimedVesselDisposalGate"/>,
    /// the same predicate as the Tracking Station's Recover / Delete) is kept, so the recorded
    /// flight still finds it, and a Parsek ghost map vessel is never killed; every other comet
    /// dies as before. The Prefix runs stock's walk itself and logs one summary.
    /// </summary>
    [HarmonyPatch(typeof(CheatsComets), "OnKillClick")]
    internal static class CheatCometKillPatch
    {
        internal const string Site = "Comet Kill cheat";

        internal enum CometKillVerdict
        {
            NotAComet,
            KeepGhost,
            KeepClaimed,
            Kill,
        }

        /// <summary>Pure: what the Kill button does to one vessel.</summary>
        internal static CometKillVerdict Decide(bool isComet, bool isGhostOrDrone, bool claimed)
        {
            if (!isComet) return CometKillVerdict.NotAComet;
            if (isGhostOrDrone) return CometKillVerdict.KeepGhost;
            if (claimed) return CometKillVerdict.KeepClaimed;
            return CometKillVerdict.Kill;
        }

        /// <summary>Pure: the one summary line of a Kill press.</summary>
        internal static string FormatSummary(int killed, int keptClaimed, int keptGhost)
        {
            var ic = CultureInfo.InvariantCulture;
            return "Comet Kill cheat: killed=" + killed.ToString(ic)
                + " keptClaimed=" + keptClaimed.ToString(ic)
                + " keptGhost=" + keptGhost.ToString(ic)
                + (keptClaimed > 0 ? " - a committed future flight grabs or holds the kept comets" : string.Empty);
        }

        static bool Prefix()
        {
            if (ParsekGameModeGate.CheckInert("CheatCometKillPatch.Prefix")) return true; // S9 game-mode gate
            List<Vessel> vessels = ReadVesselsCore();
            if (vessels == null) return true; // stock returns without FlightGlobals

            int killed = 0, keptClaimed = 0, keptGhost = 0;
            int count = vessels.Count;
            while (count-- > 0)
            {
                if (count >= vessels.Count) continue;
                Vessel v = vessels[count];
                if (!IsCometCore(v)) continue;
                uint pid = v.persistentId;
                bool ghost = GhostMapPresence.IsGhostOrDroneVessel(pid);
                GhostChain claiming = null;
                bool claimed = !ghost && ClaimedVesselDisposalGate.IsHeldLive(v, Site, out claiming);
                switch (Decide(true, ghost, claimed))
                {
                    case CometKillVerdict.KeepGhost:
                        keptGhost++;
                        break;
                    case CometKillVerdict.KeepClaimed:
                        keptClaimed++;
                        ClaimedVesselDisposalGate.LogBlocked(Site, pid, v.vesselName, claiming);
                        break;
                    case CometKillVerdict.Kill:
                        killed++;
                        v.Die();
                        break;
                }
            }
            ParsekLog.Info(DebugCheatMenu.Tag, FormatSummary(killed, keptClaimed, keptGhost));
            return false;
        }

        /// <summary>Stock's own guard: no vessel list without <c>FlightGlobals.fetch</c>.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<Vessel> ReadVesselsCore()
        {
            if (FlightGlobals.fetch == null) return null;
            return FlightGlobals.Vessels;
        }

        /// <summary>Stock's comet test (<c>Vessel.Comet != null</c>, a Unity null check).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsCometCore(Vessel v)
        {
            return v != null && v.Comet != null;
        }
    }
}
