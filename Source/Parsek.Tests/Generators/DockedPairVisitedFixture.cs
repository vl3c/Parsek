using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The <c>docked-pair-visited</c> injection preset, behind lane RDK-9: a third mission, APPENDED to
    /// `bdock-second-dock-recorded`, whose active vessel is the Station with the third Kerbal X docked to it. After that
    /// dock was saved (UT 11803.74) and before the save's clock (11807.32) a small crew ship docks to the two, moves
    /// nothing, undocks and is recovered; its mission saw the docked pair last and took the real vessel for the one it
    /// left. So the next switch to the pair finds two missions that recorded it (todo ROUTE-SAVED-WHILE-DOCKED). Nothing
    /// of it is replayed in the lane: it is over when the save loads.
    /// </summary>
    internal static class DockedPairVisitedFixture
    {
        internal const string Host = "bdock-second-dock-recorded";
        internal const double HostSaveUT = 11807.320992191764;
        internal const string HostTreeId = "ac9641d6642c4853aaed10f8054995a5", DockedId = "30b49a24c3214903aa9e1f61a1f3b258";
        internal const uint PairPid = 3620499050u;
        internal const string PairGuid = "97813bb6fd9b462288d98258fcff0bbd", PairName = "Kerbal X";
        internal const string CrewUpId = "rdk9-crew-up", VisitId = "rdk9-visit", CrewHomeId = "rdk9-crew-home", PairId = "rdk9-pair";
        internal const string CrewName = "RDK9 Crew Ship";
        internal const double CrewStartUT = 11780, DockUT = 11804.2, UndockUT = 11805.2, EndUT = 11806.2;

        private static uint CrewPid => ScenarioWriter.DeriveVesselPersistentId(CrewUpId);
        private static string CrewGuid => ScenarioWriter.DeriveVesselLaunchGuid(CrewUpId);

        internal static void PopulateWriter(ScenarioWriter writer)
            => writer.AddRecordingsAsTree(Mission(), branchPoints: Branches());

        internal static BranchPoint[] Branches() => new[]
        {
            ScenarioWriter.DockBranch("bp-rdk9-dock", new[] { CrewUpId }, VisitId, DockUT, PairPid, PairGuid),
            ScenarioWriter.SeparationBranch("bp-rdk9-undock", VisitId, new[] { CrewHomeId, PairId }, UndockUT, BranchPointType.Undock),
        };

        internal static RecordingBuilder[] Mission()
        {
            ConfigNode pair = FixtureCorpus.LoadSnapshotNode(Path.Combine(
                FixtureCorpus.HarnessSavesRoot(), Host, "Parsek", "Recordings", DockedId + "_vessel.craft"));
            ConfigNode crew = VesselSnapshotBuilder.FlatProbeLander(CrewName, CrewPid).WithType("Ship").WithLaunchGuid(CrewGuid)
                .AsOrbiting(Sma, Ecc, Inc, lan: Lan, argPe: ArgPe, mna: Mna, epoch: HostSaveUT).Build();
            ConfigNode joined = pair.CreateCopy();
            foreach (ConfigNode part in crew.GetNodes("PART"))
                joined.AddNode(part.CreateCopy());
            return new[]
            {
                Leg(CrewUpId, CrewName, CrewPid, CrewGuid, CrewStartUT, DockUT, TerminalState.Docked, crew),
                Leg(VisitId, PairName, PairPid, PairGuid, DockUT, UndockUT, null, joined)
                    .WithRouteConnectionWindow(Visit(crew, pair)),
                Leg(CrewHomeId, CrewName, CrewPid, CrewGuid, UndockUT, EndUT, TerminalState.Recovered, crew),
                Leg(PairId, PairName, PairPid, PairGuid, UndockUT, EndUT, TerminalState.Orbiting, pair).WithSpawnedPid(PairPid),
            };
        }

        // The pair holds at the undock what it held at the dock.
        private static RouteConnectionWindow Visit(ConfigNode crew, ConfigNode pair)
        {
            Dictionary<string, ResourceAmount> Read(ConfigNode vessel) => VesselSnapshotOps.ExtractResourceManifest(vessel);
            return new RouteConnectionWindow
            {
                WindowId = "dock-rdk9-target-" + PairPid, DockUT = DockUT, UndockUT = UndockUT,
                TransferTargetVesselPid = PairPid, TransferKind = RouteConnectionKind.DockingPort, TransferEndpointSituation = 32,
                TransportPartPersistentIds = VesselSnapshotOps.CollectPartPersistentIds(crew).ToList(),
                EndpointPartPersistentIds = VesselSnapshotOps.CollectPartPersistentIds(pair).ToList(),
                DockTransportResources = Read(crew), UndockTransportResources = Read(crew),
                DockEndpointResources = Read(pair), UndockEndpointResources = Read(pair),
                EndpointAtDock = new RouteEndpoint
                    { VesselPersistentId = PairPid, LaunchGuid = PairGuid, BodyName = "Kerbin", Latitude = Lat, Longitude = Lon, Altitude = Alt },
            };
        }

        // The pair's place and orbit at the save's clock.
        private const double Lat = 0.014512729779366228, Lon = 29.246505288725956, Alt = 102057.91834138148;
        private const double Sma = 709556.70102831756, Ecc = 0.010676209089773476, Inc = 0.081612792860801239,
            ArgPe = 178.05798734297395, Lan = 146.73993624842342, Mna = 6.1413657564304858;

        private static RecordingBuilder Leg(string id, string name, uint pid, string guid, double from, double to,
            TerminalState? ending, ConfigNode ship)
        {
            // Ground track of this orbit: 360 deg in 1998 s less Kerbin's own turn.
            double At(double ut) => Lon + 0.1635 * (ut - HostSaveUT);
            var b = new RecordingBuilder(name).WithRecordingId(id).WithVesselPersistentId(pid).WithRecordedVesselGuid(guid);
            b.AddPoint(from, Lat, At(from), Alt);
            b.AddPoint(to, Lat, At(to), Alt);
            if (ending != null)
                b.WithTerminalState((int)ending.Value);
            b.WithTerminalOrbit("Kerbin", Sma, Ecc, Inc, Lan, ArgPe, Mna, HostSaveUT);
            b.WithGhostVisualSnapshot(ship);
            b.WithVesselSnapshot(ship);
            return b;
        }
    }
}
