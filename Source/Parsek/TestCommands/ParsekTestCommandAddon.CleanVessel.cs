using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin Unity applier for the two-phase <c>CleanVessel</c> verb; the contract and
    /// every decision are on <see cref="TestCommandCleanVessel"/>.
    ///
    /// <para><b>STOCK CALL.</b> <c>Vessel.Clean(string)</c>, the call stock's own auto-clean
    /// makes from <c>Vessel.Update</c>; the seam fires no event of its own. It LISTENS to
    /// <c>onVesselRecovered</c> to read back that stock recovered that launch (guid, never
    /// the pid alone), and reads <c>FlightGlobals.Vessels</c> to see the vessel gone.</para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private uint cleanVesselPid;
        private Guid cleanVesselGuid;
        private string cleanVesselName;
        private string cleanVesselSituation;
        private int cleanVesselCleanFrame;
        private bool cleanVesselRecoveredObserved;
        private int cleanVesselRecoveredFrame;
        private double cleanVesselRecoveredUT;
        private bool cleanVesselQuick;
        private bool cleanVesselListenersAdded;

        private void CleanVesselImpl(ParsedCommand cmd)
        {
            string pidArg = ArgOrNull(cmd, TestCommandCleanVessel.PidKey);
            string guidArg = ArgOrNull(cmd, TestCommandCleanVessel.GuidKey);
            string argReason = TestCommandCleanVessel.ParsePid(pidArg, out uint pid)
                ?? TestCommandCleanVessel.ParseGuid(guidArg, out _);
            if (argReason != null)
            {
                RejectCleanVessel(argReason,
                    $"pid={pidArg ?? string.Empty} guid={guidArg ?? string.Empty}");
                return;
            }
            TestCommandCleanVessel.ParseGuid(guidArg, out Guid guid);

            bool isGhost = GhostMapPresence.IsGhostMapVessel(pid);
            Vessel target = FindRealVesselByPid(pid);
            bool guidMatches = target != null && target.id == guid;
            bool isDrone = target != null && CameraDroneIdentity.IsDrone(target.persistentId, target.id);
            bool isActive = target != null && IsActiveVesselForCleanVessel(target);
            bool loaded = target != null && target.loaded;
            bool onHome = target != null && target.mainBody != null && target.mainBody.isHomeWorld;

            string gate = TestCommandCleanVessel.DecideGate(
                isGhost, target != null, guidMatches, isDrone, isActive, loaded, onHome);
            if (gate != null)
            {
                string detail = $"guid={TestCommandCleanVessel.FormatGuid(guid)} "
                    + $"ghost={Bool(isGhost)} found={Bool(target != null)}";
                if (target != null)
                    detail += $" vessel={target.vesselName} liveGuid={TestCommandCleanVessel.FormatGuid(target.id)} "
                        + $"drone={Bool(isDrone)} active={Bool(isActive)} loaded={Bool(loaded)} "
                        + $"body={(target.mainBody != null ? target.mainBody.bodyName : "(none)")} "
                        + $"situation={target.situation}";
                RejectCleanVessel(gate, $"pid={pid.ToString(CultureInfo.InvariantCulture)} {detail}");
                return;
            }

            cleanVesselPid = pid;
            cleanVesselGuid = guid;
            cleanVesselName = target.vesselName;
            cleanVesselSituation = target.situation.ToString();
            cleanVesselRecoveredObserved = false;
            cleanVesselRecoveredFrame = -1;
            cleanVesselRecoveredUT = double.NaN;
            cleanVesselQuick = false;
            AddCleanVesselListeners();

            double ut = Planetarium.GetUniversalTime();
            ParsekLog.Info(Tag, TestCommandCleanVessel.FormatCleaningLine(
                pid, guid, target.vesselName, cleanVesselSituation, target.mainBody.bodyName,
                target.altitude, ut));
            cleanVesselCleanFrame = Time.frameCount;
            // Stock's own auto-clean call: fires onVesselRecovered(pv, true) on the home world,
            // removes the proto vessel and destroys the vessel, all inside the call.
            try
            {
                target.Clean(TestCommandCleanVessel.CleanReason);
            }
            catch
            {
                // The executor's containment answers ERROR; the listener must not outlive it.
                RemoveCleanVesselListeners();
                throw;
            }
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteCleanVessel(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds(TestCommandCleanVessel.Verb);
            bool expired = DeferralBudget.ShouldTimeout(completionStartedAt, now, budget);
            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            bool gameLoaded = HighLogic.CurrentGame != null;
            int framesSinceClean = Time.frameCount - cleanVesselCleanFrame;
            int framesSinceRecovered = cleanVesselRecoveredFrame < 0 ? 0 : Time.frameCount - cleanVesselRecoveredFrame;
            bool stillPresent = IsCleanVesselStillPresent(cleanVesselGuid);

            CleanVesselPollAction action = TestCommandCleanVessel.DecidePoll(
                scene, gameLoaded, framesSinceClean, cleanVesselRecoveredObserved,
                framesSinceRecovered, stillPresent, expired);

            switch (action)
            {
                case CleanVesselPollAction.NotYet:
                    return;

                case CleanVesselPollAction.NotRecovered:
                    FinishCleanVessel("ERROR", null, TestCommandCleanVessel.NotRecoveredReason,
                        $"the clean fired no onVesselRecovered for the launch within {Int(framesSinceClean)} frames "
                        + $"present={Bool(stillPresent)}", elapsed);
                    return;

                case CleanVesselPollAction.NotRemoved:
                    FinishCleanVessel("ERROR", null, TestCommandCleanVessel.NotRemovedReason,
                        $"recovered but still in FlightGlobals.Vessels {Int(framesSinceRecovered)} frames later",
                        elapsed);
                    return;

                case CleanVesselPollAction.Ok:
                    FinishCleanVessel("OK", TestCommandCleanVessel.BuildOkPayload(
                        cleanVesselPid, cleanVesselGuid, cleanVesselName, cleanVesselSituation,
                        cleanVesselQuick, cleanVesselRecoveredUT), null, null, elapsed);
                    return;

                case CleanVesselPollAction.ReturnedToMenu:
                    FinishCleanVessel("ERROR", null, TestCommandCleanVessel.ReturnedToMenuReason,
                        $"recovered={Bool(cleanVesselRecoveredObserved)}", elapsed);
                    return;

                case CleanVesselPollAction.Timeout:
                    TestCommandDiagnostics.Timeout(completionId, completionVerb, elapsed,
                        TestCommandCleanVessel.TimeoutReason);
                    FinishCleanVessel("ERROR", null, TestCommandCleanVessel.TimeoutReason,
                        $"scene={HighLogic.LoadedScene} recovered={Bool(cleanVesselRecoveredObserved)} "
                        + $"present={Bool(stillPresent)}", elapsed);
                    return;
            }
        }

        private void FinishCleanVessel(string verdict, List<KeyValuePair<string, string>> payload,
            string reason, string detail, double elapsed)
        {
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            uint pid = cleanVesselPid;
            Guid guid = cleanVesselGuid;
            string vesselName = cleanVesselName;
            bool quick = cleanVesselQuick;
            ClearTwoPhase();
            if (verdict == "OK")
            {
                ParsekLog.Info(Tag, TestCommandCleanVessel.FormatCompleteLine(pid, guid, vesselName, quick, elapsed));
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                return;
            }
            string line = TestCommandCleanVessel.FormatTerminalLine(false, reason, pid, detail, elapsed);
            ParsekLog.Error(Tag, line);
            EmitExecutedTerminal(id, seq, verb, verdict, null, reason, dequeueHead: true);
        }

        private static bool IsActiveVesselForCleanVessel(Vessel v)
        {
            Vessel active = FlightGlobals.ActiveVessel;
            return active != null && active == v;
        }

        private static bool IsCleanVesselStillPresent(Guid guid)
        {
            if (FlightGlobals.fetch == null || FlightGlobals.Vessels == null) return false;
            List<Vessel> vessels = FlightGlobals.Vessels;
            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v != null && v.id == guid) return true;
            }
            return false;
        }

        private void AddCleanVesselListeners()
        {
            if (cleanVesselListenersAdded) return;
            GameEvents.onVesselRecovered.Add(OnCleanVesselRecoveredObserved);
            cleanVesselListenersAdded = true;
        }

        // Idempotent; also called from ClearTwoPhase so a timeout or a completion throw
        // never leaves the listener attached.
        private void RemoveCleanVesselListeners()
        {
            if (!cleanVesselListenersAdded) return;
            GameEvents.onVesselRecovered.Remove(OnCleanVesselRecoveredObserved);
            cleanVesselListenersAdded = false;
        }

        // The launch guid alone identifies the vessel; a pid match of another launch is not it.
        private void OnCleanVesselRecoveredObserved(ProtoVessel pv, bool quick)
        {
            if (pv == null || pv.vesselID != cleanVesselGuid) return;
            if (!cleanVesselRecoveredObserved)
            {
                cleanVesselRecoveredFrame = Time.frameCount;
                cleanVesselRecoveredUT = Planetarium.GetUniversalTime();
            }
            cleanVesselRecoveredObserved = true;
            cleanVesselQuick = quick;
            ParsekLog.Info(Tag, TestCommandCleanVessel.FormatObservedLine(
                pv.persistentId, pv.vesselID, pv.vesselName, quick));
        }

        private void RejectCleanVessel(string reason, string detail)
        {
            ParsekLog.Warn(Tag, $"cleanvessel rejected reason={reason} {detail}");
            SetExecResult("REJECTED", null, reason);
        }
    }
}
