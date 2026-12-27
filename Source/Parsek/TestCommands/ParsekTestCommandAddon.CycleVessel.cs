using System.Reflection;
using HarmonyLib;
using Parsek.Patches;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin Unity applier for the automation-only <c>CycleVessel</c> verb; the contract is
    /// on <see cref="TestCommandCycleVessel"/>. SINGLE-PHASE: the press runs the cycle Prefix's
    /// own body (<see cref="VesselCycleReFlySwitchPatch.RunCycle"/>) inside the call, and a
    /// switch between loaded vessels sets the active vessel synchronously. With
    /// <c>key=true</c> stock's own <c>VesselSwitching.Update</c> runs instead, with the cycle
    /// key down (<see cref="CycleKeyInputPatch"/>) and Parsek's Prefix in front of it.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private static readonly MethodInfo VesselSwitchingUpdateMethod =
            AccessTools.Method(typeof(VesselSwitching), "Update");

        private void CycleVesselImpl(ParsedCommand cmd)
        {
            string rawDirection = ArgOrNull(cmd, TestCommandCycleVessel.DirectionKey);
            string rawForceGhost = ArgOrNull(cmd, TestCommandCycleVessel.ForceGhostKey);
            string rawKey = ArgOrNull(cmd, TestCommandCycleVessel.KeyKey);
            string reason = TestCommandCycleVessel.ParseArgs(rawDirection, rawForceGhost, rawKey,
                out bool previous, out bool forceGhost, out bool key);
            if (reason != null)
            {
                RejectCycleVessel(reason,
                    $"direction={rawDirection ?? string.Empty} forceGhost={rawForceGhost ?? string.Empty} " +
                    $"key={rawKey ?? string.Empty}");
                return;
            }

            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null)
            {
                RejectCycleVessel(TestCommandCycleVessel.NoActiveVesselReason, "no active vessel");
                return;
            }

            if (key)
            {
                PressCycleKey(previous, active);
                return;
            }

            uint before = active.persistentId;
            ParsekLog.Info(Tag, $"cyclevessel press direction={(previous ? "prev" : "next")} " +
                $"active={before} vessel={active.vesselName} forceGhost={Bool(forceGhost)}");

            // The Prefix's own sequence after its key read: the game-mode gate, then the body.
            var report = new VesselCycleReFlySwitchPatch.CycleReport();
            string outcome;
            if (ParsekGameModeGate.CheckInert("CycleVessel seam"))
                outcome = TestCommandCycleVessel.InertOutcome;
            else
            {
                VesselCycleReFlySwitchPatch.RunCycle(previous, report);
                outcome = TestCommandCycleVessel.OutcomeToken(report.Outcome);
            }

            uint afterPress = FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.persistentId : 0u;

            string forceGhostResult = TestCommandCycleVessel.ForceGhostSkipped;
            uint ghostPid = 0u;
            if (forceGhost)
            {
                ghostPid = TestCommandCycleVessel.FirstGhostCandidate(report.CandidatePids, report.CandidateIsGhost);
                Vessel ghost = ghostPid != 0u ? FindLiveVesselByPid(ghostPid) : null;
                if (ghost == null)
                {
                    forceGhostResult = TestCommandCycleVessel.ForceGhostNoGhost;
                    ParsekLog.Info(Tag, $"cyclevessel forceGhost: no ghost map marker among the press's " +
                        $"candidates (candidates={Int(report.CandidatePids.Count)}) - backstop not probed");
                }
                else
                {
                    bool returned = FlightGlobals.ForceSetActiveVessel(ghost);
                    uint afterForce = FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.persistentId : 0u;
                    forceGhostResult = TestCommandCycleVessel.DecideForceGhostResult(
                        returned, afterPress, afterForce, ghostPid);
                    ParsekLog.Info(Tag, $"cyclevessel forceGhost: ForceSetActiveVessel(ghost pid={ghostPid} " +
                        $"vessel={ghost.vesselName}) returned={Bool(returned)} activeBefore={afterPress} " +
                        $"activeAfter={afterForce} result={forceGhostResult}");
                }
            }

            uint after = FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.persistentId : 0u;
            var payload = TestCommandCycleVessel.BuildOkPayload(previous, outcome, report.Detail,
                before, after, report, forceGhostResult, ghostPid);
            ParsekLog.Info(Tag, TestCommandCycleVessel.FormatResultLine(payload));
            SetExecResult("OK", payload, null);
        }

        /// <summary>One real press: stock's own <c>Update</c> reads the key as down, so the
        /// Prefix and then stock's switch run as for the player's key.</summary>
        private void PressCycleKey(bool previous, Vessel active)
        {
            VesselSwitching switcher = FindObjectOfType<VesselSwitching>();
            if (switcher == null || VesselSwitchingUpdateMethod == null)
            {
                RejectCycleVessel(TestCommandCycleVessel.NoStockSwitcherReason,
                    $"component={Bool(switcher != null)} method={Bool(VesselSwitchingUpdateMethod != null)}");
                return;
            }

            uint before = active.persistentId;
            ParsekLog.Info(Tag, $"cyclevessel key press direction={(previous ? "prev" : "next")} " +
                $"active={before} vessel={active.vesselName}");
            CycleKeyInputPatch.Arm(previous ? GameSettings.FOCUS_PREV_VESSEL : GameSettings.FOCUS_NEXT_VESSEL);
            try
            {
                VesselSwitchingUpdateMethod.Invoke(switcher, null);
            }
            finally
            {
                CycleKeyInputPatch.Disarm();
            }
            uint after = FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.persistentId : 0u;
            var payload = TestCommandCycleVessel.BuildOkPayload(previous,
                TestCommandCycleVessel.KeyPressOutcome,
                CycleKeyInputPatch.ReadsAnswered > 0
                    ? TestCommandCycleVessel.KeyReadDetail : TestCommandCycleVessel.KeyNotReadDetail,
                before, after, null, TestCommandCycleVessel.ForceGhostSkipped, 0u);
            ParsekLog.Info(Tag, TestCommandCycleVessel.FormatResultLine(payload));
            SetExecResult("OK", payload, null);
        }

        private void RejectCycleVessel(string reason, string detail)
        {
            ParsekLog.Warn(Tag, $"cyclevessel rejected reason={reason} {detail}");
            SetExecResult("REJECTED", null, reason);
        }
    }
}
