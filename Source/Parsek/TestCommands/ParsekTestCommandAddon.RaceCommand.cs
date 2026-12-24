using System.Collections.Generic;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin applier for the automation-only <c>RaceCommand</c> verb; the contract is on
    /// <see cref="TestCommandRaceCommand"/>. <c>status</c> reads the race's shared
    /// folder once, inside the call, and writes nothing; <c>set-folder</c> writes this PC's
    /// <c>local.cfg</c>; <c>sync</c> is polled until the exchange is done, gives it its frames while
    /// it waits, as the race's host does, and reads the save's own race directory. <c>offline</c> and
    /// <c>online</c> set one switch of the transport and touch no file.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        /// <summary>The <c>sync</c> that is waited for asked for a poll of its own.</summary>
        private bool raceSyncNow;

        private void RaceCommandImpl(ParsedCommand cmd)
        {
            string action = ArgOrNull(cmd, TestCommandRaceCommand.ActionKey);
            string reason = TestCommandRaceCommand.ParseAction(action);
            if (reason != null)
            {
                ParsekLog.Warn(Tag, $"racecommand rejected reason={reason} action={action ?? string.Empty}");
                SetExecResult("REJECTED", null, reason);
                return;
            }
            if (action == TestCommandRaceCommand.ActionSetFolder)
            {
                SetRaceFolder(ArgOrNull(cmd, TestCommandRaceCommand.PathKey));
                return;
            }
            if (action == TestCommandRaceCommand.ActionSync)
            {
                BeginRaceSync(ArgOrNull(cmd, TestCommandRaceCommand.NowKey));
                return;
            }
            if (action == TestCommandRaceCommand.ActionOffline || action == TestCommandRaceCommand.ActionOnline)
            {
                CutRaceFolderOff(action);
                return;
            }
            RaceRuntime race = RaceRuntime.Current;
            List<KeyValuePair<string, string>> payload = TestCommandRaceCommand.BuildStatusPayload(
                RaceGate.HasRaceMark, RaceGate.IsRaceActive, RaceGate.CurrentReason, RaceGate.CurrentLink,
                race?.Session, race?.ReadStatus(OwnPlayerHasLaunched()));
            ParsekLog.Info(Tag, TestCommandRaceCommand.FormatLine(payload));
            SetExecResult("OK", payload, null);
        }

        private void SetRaceFolder(string path)
        {
            RaceSession session = RaceSession.Current;
            string reason = path == null ? TestCommandRaceCommand.MissingArgReason + " " + TestCommandRaceCommand.PathKey
                : session == null ? TestCommandRaceCommand.NoRaceReason : null;
            string before = session?.Local?.SharedFolderPath;
            if (reason != null || !RacePlayerSettings.TrySetFolder(session, path, false, RaceFolder.ForCurrentSave(),
                    RaceSharedFolder.Open, out reason))
            {
                string verdict = TestCommandRaceCommand.SetFolderVerdict(reason);
                ParsekLog.Warn(Tag, $"racecommand set-folder {verdict.ToLowerInvariant()} reason={reason}");
                SetExecResult(verdict, null, reason);
                return;
            }
            List<KeyValuePair<string, string>> payload = TestCommandRaceCommand.BuildSetFolderPayload(
                session, before != session.Local.SharedFolderPath);
            ParsekLog.Info(Tag, TestCommandRaceCommand.FormatLine(payload));
            SetExecResult("OK", payload, null);
        }

        private void CutRaceFolderOff(string action)
        {
            RaceSession session = RaceSession.Current;
            var transport = session?.Sync.Transport as RaceMainThreadTransport;
            if (transport == null)
            {
                string reason = session == null ? TestCommandRaceCommand.NoRaceReason : RaceSetupReasons.FolderMissing;
                ParsekLog.Warn(Tag, $"racecommand {action} rejected reason={reason}");
                SetExecResult("REJECTED", null, reason);
                return;
            }
            bool cut = action == TestCommandRaceCommand.ActionOffline;
            List<KeyValuePair<string, string>> payload = TestCommandRaceCommand.BuildCutOffPayload(action, transport.IsCutOff != cut);
            transport.IsCutOff = cut;
            ParsekLog.Info(Tag, TestCommandRaceCommand.FormatLine(payload));
            SetExecResult("OK", payload, null);
        }

        private void BeginRaceSync(string nowArg)
        {
            RaceSession session = RaceSession.Current;
            string frozen;
            if (RaceFreeze.WritesAllowed(out frozen))
                frozen = null;
            string reason = nowArg != null && nowArg != TestCommandRaceCommand.NowTrue ? TestCommandRaceCommand.NowInvalidReason
                : TestCommandRaceCommand.DecideSyncStart(session != null, session != null && session.HasFolder,
                    HighLogic.LoadedScene == GameScenes.FLIGHT, frozen);
            if (reason != null)
            {
                ParsekLog.Warn(Tag, "racecommand sync rejected reason=" + reason);
                SetExecResult("REJECTED", null, reason);
                return;
            }
            raceSyncNow = nowArg != null;
            if (raceSyncNow)
                session.Sync.RequestSyncNow();
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteRaceSync(double now)
        {
            string id = completionId, verb = completionVerb;
            long seq = completionSeq;
            RaceSession session = RaceSession.Current;
            double seconds = now - completionStartedAt;
            bool works = session != null && session.Sync.Step();
            string lastSync = session?.Runtime.ReadLastSync();
            if (session != null && (raceSyncNow ? TestCommandRaceCommand.IsRequestedSyncDone(session.Sync.IsSyncRequested, seconds, works)
                    : TestCommandRaceCommand.IsSyncDone(session.Local?.LastSyncRealTime, lastSync, seconds, works)))
            {
                List<KeyValuePair<string, string>> payload = TestCommandRaceCommand.BuildSyncPayload(lastSync,
                    session.Runtime.ReadOwnStanding(), session.Runtime.ReadRivals());
                ClearTwoPhase();
                ParsekLog.Info(Tag, TestCommandRaceCommand.FormatLine(payload));
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                return;
            }
            string reason = session == null ? TestCommandRaceCommand.NoRaceReason
                : DeferralBudget.ShouldTimeout(completionStartedAt, now, DeferralBudget.BudgetSeconds(verb))
                    ? TestCommandRaceCommand.SyncTimeoutReason : null;
            if (reason == null)
                return;
            ClearTwoPhase();
            ParsekLog.Warn(Tag, "racecommand sync error reason=" + reason);
            EmitExecutedTerminal(id, seq, verb, "ERROR", null, reason, dequeueHead: true);
        }

        /// <summary>
        /// The player's first launch is behind him: a flight on the timeline, one being recorded or
        /// waiting for its merge, or a vessel in the world.
        /// </summary>
        private static bool OwnPlayerHasLaunched()
        {
            return EffectiveState.ComputeERS().Count > 0
                || PendingTreeSlot.HasPendingTree
                || ParsekFlight.HasLiveRecorderForTagging()
                || ParsekRaceBoot.HasOwnVessel();
        }
    }
}
