using System.Collections.Generic;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin applier for the automation-only <c>RaceCommand</c> verb; the contract is on
    /// <see cref="TestCommandRaceCommand"/>. SINGLE-PHASE and read-only: <c>status</c> reads the
    /// race's shared folder once, inside the call, and writes nothing.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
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
            RaceRuntime race = RaceRuntime.Current;
            List<KeyValuePair<string, string>> payload = TestCommandRaceCommand.BuildStatusPayload(
                RaceGate.HasRaceMark, RaceGate.IsRaceActive, RaceGate.CurrentReason, RaceGate.CurrentLink,
                race?.Session, race?.ReadStatus(OwnPlayerHasLaunched()));
            ParsekLog.Info(Tag, TestCommandRaceCommand.FormatStatusLine(payload));
            SetExecResult("OK", payload, null);
        }

        /// <summary>
        /// The player's first launch is behind him: a flight on the timeline, one being recorded or
        /// waiting for its merge, or a vessel in the world. An asteroid or comet is nobody's.
        /// </summary>
        private static bool OwnPlayerHasLaunched()
        {
            return EffectiveState.ComputeERS().Count > 0
                || PendingTreeSlot.HasPendingTree
                || ParsekFlight.HasLiveRecorderForTagging()
                || (FlightGlobals.fetch != null && FlightGlobals.Vessels.Exists(v => v != null
                    && v.vesselType != VesselType.SpaceObject && v.vesselType != VesselType.Unknown
                    && !GhostMapPresence.IsGhostMapVessel(v.persistentId)));
        }
    }
}
