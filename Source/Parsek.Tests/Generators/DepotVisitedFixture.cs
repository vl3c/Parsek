
namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The <c>depot-visited</c> injection preset, behind lane SR-3: a mission APPENDED to `miner-rover-pad` that is over
    /// before the save's clock (30). A small crew ship docks to the Ore Depot at 12, undocks at 18 and is recovered. The
    /// lane then drives the rover into the depot and reverts to its launch, so the depot is used twice and the revert
    /// lands between the two (todo REWIND-BETWEEN-TWO-DOCKINGS-SHOWS-NO-STATION).
    /// </summary>
    internal static class DepotVisitedFixture
    {
        internal const string Host = "miner-rover-pad";
        internal const double HostSaveUT = 30;
        internal const uint DepotPid = 3950359723u;
        internal const string DepotGuid = "eaf4cbeeaf606456e32b86ec1796c50d", DepotName = "Ore Depot";
        internal const string CrewUpId = "sr3-crew-up", VisitId = "sr3-visit", CrewHomeId = "sr3-crew-home", DepotId = "sr3-depot";
        internal const string CrewName = "SR3 Crew Ship";
        internal const double CrewStartUT = 5, DockUT = 12, UndockUT = 18, EndUT = 24;

        private const double Lat = 0.029842483513667382, Lon = -74.72475809576127, Alt = 65.87756411731243;

        internal static void PopulateWriter(ScenarioWriter writer)
            => writer.AddRecordingsAsTree(Mission(), branchPoints: Branches());

        internal static BranchPoint[] Branches() => new[]
        {
            ScenarioWriter.DockBranch("bp-sr3-dock", new[] { CrewUpId }, VisitId, DockUT, DepotPid, DepotGuid),
            ScenarioWriter.SeparationBranch("bp-sr3-undock", VisitId, new[] { CrewHomeId, DepotId }, UndockUT, BranchPointType.Undock),
        };

        internal static RecordingBuilder[] Mission()
        {
            uint crewPid = ScenarioWriter.DeriveVesselPersistentId(CrewUpId);
            string crewGuid = ScenarioWriter.DeriveVesselLaunchGuid(CrewUpId);
            ConfigNode depot = DriftStationVisitedFixture.HostVessel(DepotPid, Host);
            ConfigNode crew = VesselSnapshotBuilder.FlatProbeLander(CrewName, crewPid).WithType("Ship").WithLaunchGuid(crewGuid)
                .AsLanded(Lat, Lon, Alt).Build();
            ConfigNode joined = depot.CreateCopy();
            foreach (ConfigNode part in crew.GetNodes("PART"))
                joined.AddNode(part.CreateCopy());
            return new[]
            {
                Leg(CrewUpId, CrewName, crewPid, crewGuid, CrewStartUT, DockUT, TerminalState.Docked, crew),
                Leg(VisitId, DepotName, DepotPid, DepotGuid, DockUT, UndockUT, null, joined),
                Leg(CrewHomeId, CrewName, crewPid, crewGuid, UndockUT, EndUT, TerminalState.Recovered, crew),
                Leg(DepotId, DepotName, DepotPid, DepotGuid, UndockUT, EndUT, TerminalState.Landed, depot)
                    .WithTerminalPosition("Kerbin", Lat, Lon, Alt).WithSpawnedPid(DepotPid),
            };
        }

        private static RecordingBuilder Leg(string id, string name, uint pid, string guid, double from, double to,
            TerminalState? ending, ConfigNode ship)
        {
            var b = new RecordingBuilder(name).WithRecordingId(id).WithVesselPersistentId(pid).WithRecordedVesselGuid(guid);
            b.AddPoint(from, Lat, Lon, Alt);
            b.AddPoint(to, Lat, Lon, Alt);
            if (ending != null)
                b.WithTerminalState((int)ending.Value);
            b.WithGhostVisualSnapshot(ship);
            b.WithVesselSnapshot(ship);
            return b;
        }
    }
}
