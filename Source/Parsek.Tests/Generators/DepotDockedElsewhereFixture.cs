using System.Collections.Generic;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The <c>depot-docked-elsewhere</c> injection preset, behind lane CI-16: a depot recorded for 40 s and left in
    /// orbit, and a mission of its own in which a tug docks with it. Nothing on the depot's recording names that mission,
    /// as in a career flown before 1.0.6; only the ghost chain over the docking does (todo
    /// MAP-VESSEL-STAYS-WHEN-ONLY-A-GHOST-CHAIN-HOLDS-THE-END). Both missions begin after the host's clock, on the orbit
    /// of its Kerbal X, 14 km ahead of it, so they are replayed as after a rewind.
    /// </summary>
    internal static class DepotDockedElsewhereFixture
    {
        internal const double HostSaveUT = SyntheticRecordingTests.SinglePointHoldSaveUT;
        internal const string DepotId = "dde-depot", TugId = "dde-tug", JoinedId = "dde-joined";
        internal const string DepotName = "DDE Depot", TugName = "DDE Tug";
        internal const double DepotStartUT = 440, DepotEndUT = 480, TugStartUT = 540, DockUT = 600, EndUT = 900;
        private const double DepotLead = 0.02, TugBehind = 0.0005;

        internal static uint DepotPid => ScenarioWriter.DeriveVesselPersistentId(DepotId);
        internal static string DepotGuid => ScenarioWriter.DeriveVesselLaunchGuid(DepotId);
        private static uint TugPid => ScenarioWriter.DeriveVesselPersistentId(TugId);
        private static string TugGuid => ScenarioWriter.DeriveVesselLaunchGuid(TugId);

        internal static void PopulateWriter(ScenarioWriter writer)
        {
            writer.AddRecordingAsTree(Depot());
            writer.AddRecordingsAsTree(DockingMission(), branchPoints: new[] { Docking() });
        }

        internal static RecordingBuilder Depot() =>
            Leg(DepotId, DepotName, DepotPid, DepotGuid, DepotStartUT, DepotEndUT, DepotLead, TerminalState.Orbiting);

        internal static RecordingBuilder[] DockingMission() => new[]
        {
            Leg(TugId, TugName, TugPid, TugGuid, TugStartUT, DockUT, DepotLead - TugBehind, TerminalState.Docked),
            Leg(JoinedId, TugName, TugPid, TugGuid, DockUT, EndUT, DepotLead, TerminalState.Orbiting),
        };

        internal static BranchPoint Docking() => ScenarioWriter.DockBranch(
            "bp-dde-dock", new[] { TugId }, JoinedId, DockUT, targetVesselPid: DepotPid, targetVesselGuid: DepotGuid);

        private static RecordingBuilder Leg(string id, string name, uint pid, string guid, double from, double to,
            double lead, TerminalState ending)
        {
            const double sma = SyntheticRecordingTests.ChainTipDockKerbalXSma, ecc = SyntheticRecordingTests.ChainTipDockKerbalXEcc,
                inc = SyntheticRecordingTests.ChainTipDockKerbalXInc, lan = SyntheticRecordingTests.ChainTipDockKerbalXLan,
                argPe = SyntheticRecordingTests.ChainTipDockKerbalXLpe;
            double mna = SyntheticRecordingTests.ChainTipDockKerbalXMna + lead;
            // Ground track near this orbit: 360 deg in 1957.6 s less Kerbin's own turn.
            double lon = SyntheticRecordingTests.ChainTipDockKerbalXLon + 0.1672 * (from - HostSaveUT) + lead * 57.29578;
            VesselSnapshotBuilder Ship() => VesselSnapshotBuilder.FlatProbeLander(name, pid).WithType("Probe").WithLaunchGuid(guid)
                .AsOrbiting(sma, ecc, inc, lan: lan, argPe: argPe, mna: mna, epoch: HostSaveUT);
            var b = new RecordingBuilder(name).WithRecordingId(id).WithVesselPersistentId(pid).WithRecordedVesselGuid(guid);
            b.AddPoint(from, SyntheticRecordingTests.ChainTipDockKerbalXLat, lon, SyntheticRecordingTests.ChainTipDockKerbalXAlt);
            b.AddOrbitSegment(from, to, inc: inc, ecc: ecc, sma: sma, lan: lan, argPe: argPe, mna: mna, epoch: HostSaveUT);
            b.WithTerminalState((int)ending);
            b.WithTerminalOrbit("Kerbin", sma, ecc, inc, lan, argPe, mna, HostSaveUT);
            b.WithGhostVisualSnapshot(Ship());
            b.WithVesselSnapshot(Ship());
            return b;
        }
    }
}
