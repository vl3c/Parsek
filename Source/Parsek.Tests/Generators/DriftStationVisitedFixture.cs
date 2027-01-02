using System.IO;
using System.Linq;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The <c>drift-station-visited</c> injection preset, behind lane WSH-15: a mission APPENDED to
    /// `dkn-drift-dock-lko` that is over before the save's clock (355.83). A small crew ship docks to the DKN Station at
    /// 335, undocks at 340 and is recovered. The lane then flies the DKN Tug onto the station (contact at 401.4), so the
    /// station is used twice and the rewind of the tug lands between the two (todo
    /// REWIND-BETWEEN-TWO-DOCKINGS-SHOWS-NO-STATION).
    /// </summary>
    internal static class DriftStationVisitedFixture
    {
        internal const string Host = "dkn-drift-dock-lko";
        internal const double HostSaveUT = 355.83153320304433;
        internal const uint StationPid = 2710523000u;
        internal const string StationGuid = "b18c337347d4b0e93238b4945a5f54ef", StationName = "DKN Station";
        internal const string CrewUpId = "wsh15-crew-up", VisitId = "wsh15-visit", CrewHomeId = "wsh15-crew-home", StationId = "wsh15-station";
        internal const string CrewName = "WSH15 Crew Ship";
        internal const double CrewStartUT = 320, DockUT = 335, UndockUT = 340, EndUT = 345;

        // The station's orbit at the save's clock.
        private const double Sma = 699745.8283512796, Ecc = 0.01035403245671126, Inc = 0.08952438582271471,
            Lan = 136.7492545443099, ArgPe = 177.84990197070871, Mna = 1.7774225278322933;

        internal static void PopulateWriter(ScenarioWriter writer)
            => writer.AddRecordingsAsTree(Mission(), branchPoints: Branches());

        internal static BranchPoint[] Branches() => new[]
        {
            ScenarioWriter.DockBranch("bp-wsh15-dock", new[] { CrewUpId }, VisitId, DockUT, StationPid, StationGuid),
            ScenarioWriter.SeparationBranch("bp-wsh15-undock", VisitId, new[] { CrewHomeId, StationId }, UndockUT, BranchPointType.Undock),
        };

        internal static RecordingBuilder[] Mission()
        {
            uint crewPid = ScenarioWriter.DeriveVesselPersistentId(CrewUpId);
            string crewGuid = ScenarioWriter.DeriveVesselLaunchGuid(CrewUpId);
            ConfigNode station = HostVessel(StationPid);
            ConfigNode crew = VesselSnapshotBuilder.FlatProbeLander(CrewName, crewPid).WithType("Ship").WithLaunchGuid(crewGuid)
                .AsOrbiting(Sma, Ecc, Inc, lan: Lan, argPe: ArgPe, mna: Mna, epoch: HostSaveUT).Build();
            ConfigNode joined = station.CreateCopy();
            foreach (ConfigNode part in crew.GetNodes("PART"))
                joined.AddNode(part.CreateCopy());
            return new[]
            {
                Leg(CrewUpId, CrewName, crewPid, crewGuid, CrewStartUT, DockUT, TerminalState.Docked, crew),
                Leg(VisitId, StationName, StationPid, StationGuid, DockUT, UndockUT, null, joined),
                Leg(CrewHomeId, CrewName, crewPid, crewGuid, UndockUT, EndUT, TerminalState.Recovered, crew),
                Leg(StationId, StationName, StationPid, StationGuid, UndockUT, EndUT, TerminalState.Orbiting, station).WithSpawnedPid(StationPid),
            };
        }

        internal static ConfigNode HostVessel(uint pid, string host = Host)
        {
            ConfigNode save = FixtureCorpus.LoadNode(Path.Combine(FixtureCorpus.HarnessSavesRoot(), host, "persistent.sfs"));
            return save.GetNode("GAME").GetNode("FLIGHTSTATE").GetNodes("VESSEL")
                .Single(v => v.GetValue("persistentId") == pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        private static RecordingBuilder Leg(string id, string name, uint pid, string guid, double from, double to,
            TerminalState? ending, ConfigNode ship)
        {
            ConfigNode station = HostVessel(StationPid);
            double Read(string key) => double.Parse(station.GetValue(key), System.Globalization.CultureInfo.InvariantCulture);
            // Ground track of this orbit: 360 deg in 1957 s less Kerbin's own turn.
            double At(double ut) => Read("lon") + 0.167 * (ut - HostSaveUT);
            var b = new RecordingBuilder(name).WithRecordingId(id).WithVesselPersistentId(pid).WithRecordedVesselGuid(guid);
            b.AddPoint(from, Read("lat"), At(from), Read("alt"));
            b.AddPoint(to, Read("lat"), At(to), Read("alt"));
            if (ending != null)
                b.WithTerminalState((int)ending.Value);
            b.WithTerminalOrbit("Kerbin", Sma, Ecc, Inc, Lan, ArgPe, Mna, HostSaveUT);
            b.WithGhostVisualSnapshot(ship);
            b.WithVesselSnapshot(ship);
            return b;
        }
    }
}
