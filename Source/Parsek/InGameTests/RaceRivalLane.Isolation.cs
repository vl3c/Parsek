using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Contracts;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The cells of multiplayer R3W-30: what a rival's ghost and its map vessel do sets off nothing in the player's own
    /// game. Stock and the career hear of a vessel through events, which only the game sends.
    /// </summary>
    public partial class RaceRivalLane
    {
        private const float IsolationSettleSeconds = 1f;
        private const float IsolationStepSeconds = 0.35f;

        [InGameTest(Category = "RaceRivalIsolation", Scene = GameScenes.FLIGHT,
            Description = "A rival's flight made in the cell goes from an orbit of the home planet into the reach of its moon and round it, its map vessel with it; the player's records, contracts, funds, science, reputation, ledger, noted events, recordings, vessels and network are as they were")]
        public IEnumerator RivalSoiCrossingChangesNothing()
        {
            IEnumerator run = CheckNothingChanges("soi", landing: false);
            while (run.MoveNext())
                yield return run.Current;
        }

        [InGameTest(Category = "RaceRivalIsolation", Scene = GameScenes.FLIGHT,
            Description = "A rival's flight made in the cell comes down from an orbit of the home planet's moon and lands on it, its map vessel with it, and stays there as what the flight left; the player's records, contracts, funds, science, reputation, ledger, noted events, recordings, vessels and network are as they were")]
        public IEnumerator RivalLandingChangesNothing()
        {
            IEnumerator run = CheckNothingChanges("landing", landing: true);
            while (run.MoveNext())
                yield return run.Current;
        }

        [InGameTest(Category = "RaceRivalIsolation", Scene = GameScenes.FLIGHT,
            Description = "With the race's writing held, as in a Mission Rewatch, a rival made from what this save shares still flies as a ghost, and no file of the race folder is added, changed or removed")]
        public IEnumerator FrozenRaceShowsRivals()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-frozen-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            ParsekFlightRivalLane lane = null;
            Func<bool> before = null;
            bool installed = false;
            try
            {
                var folder = new RaceFolder(scratch);
                if (!MakeRivalCache(scratch, folder, out _, out _, out string why))
                {
                    InGameAssert.Skip(NeedsSharedMission + why);
                    yield break;
                }
                before = RaceFreeze.Install(() => true);
                installed = true;
                InGameAssert.IsFalse(RaceFreeze.WritesAllowed(out string reason), "Writing is held");
                InGameAssert.AreEqual(RaceFreeze.ReasonRewatch, reason, "For a rewatch");
                string files = FilesOf(scratch);

                RaceRuntime race = FlagRaceOver(folder);
                ParsekFlight host = ParsekFlight.Instance;
                ParsekFlightRivalLane.Drive(ref lane, host, race, -1e9, null);
                RivalFlight flight = lane.Flights.FirstOrDefault(f => f.Playable && !f.Header.IsDebris);
                if (flight == null)
                {
                    InGameAssert.Skip("Needs a shared flight, not debris, that this install can play");
                    yield break;
                }
                double ut = flight.StartUT + 0.3 * (flight.FlightEndUT - flight.StartUT);
                float giveUp = Time.realtimeSinceStartup + 20f;
                while (lane.Map.PidOf(flight) == 0u && Time.realtimeSinceStartup < giveUp)
                {
                    ParsekFlightRivalLane.Drive(ref lane, host, race, ut, null);
                    InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                    if (flight.HasPayload && flight.IsNotDrawnAt(ut))
                        ut += 0.1 * (flight.FlightEndUT - ut);
                    yield return null;
                }
                InGameAssert.IsTrue(lane.Map.PidOf(flight) != 0u, "The rival is shown all the same, " + flight.UnplayableReason);
                lane.Dispose();
                lane = null;
                InGameAssert.AreEqual(files, FilesOf(scratch), "The race folder is as it was");
                ParsekLog.Info(LandedTag, "RaceRivalIsolation frozen OK: rec=" + flight.Header.RecordingId + " files=" + files.Split('\n').Length);
            }
            finally
            {
                if (installed)
                {
                    RaceFreeze.Install(before);
                    // Says that it is over.
                    RaceFreeze.WritesAllowed(out _);
                }
                lane?.Dispose();
                Directory.Delete(scratch, true);
            }
        }

        private static RaceRuntime FlagRaceOver(RaceFolder folder)
        {
            var link = new RaceLink(1, RaceIds.NewRaceId(), RaceIds.NewPlayerId(), 0, "", "", "", "", false, "SANDBOX", "", new string[0]);
            return RaceSession.Open(link, folder).Runtime;
        }

        private static string FilesOf(string directory)
        {
            return string.Join("\n", Directory.GetFiles(directory, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
                .Select(f => f + " " + new FileInfo(f).Length + " " + File.GetLastWriteTimeUtc(f).Ticks).ToArray());
        }

        /// <summary>Everything of the player's own game that a vessel's doings can move.</summary>
        private static string OwnGame()
        {
            var text = new StringBuilder();
            if (ProgressTracking.Instance != null)
            {
                var progress = new ConfigNode("PROGRESS");
                ProgressTracking.Instance.OnSave(progress);
                text.AppendLine(progress.ToString());
            }
            if (ContractSystem.Instance != null)
                foreach (Contract contract in ContractSystem.Instance.Contracts.Where(c => c.ContractState == Contract.State.Active))
                {
                    text.AppendLine("contract " + contract.ContractGuid + " " + contract.ContractState);
                    foreach (ContractParameter parameter in contract.AllParameters)
                        text.AppendLine("  " + parameter.GetType().Name + " " + parameter.State);
                }
            text.AppendLine(string.Format(CultureInfo.InvariantCulture, "funds={0:R} science={1:R} reputation={2:R}",
                Funding.Instance != null ? Funding.Instance.Funds : 0.0,
                ResearchAndDevelopment.Instance != null ? ResearchAndDevelopment.Instance.Science : 0f,
                Reputation.Instance != null ? Reputation.CurrentRep : 0f));
            text.AppendLine(string.Format(CultureInfo.InvariantCulture, "ledger={0} events={1} recordings={2} vessels={3}",
                Ledger.Actions.Count, GameStateStore.EventCount, RecordingStore.CommittedRecordings.Count, VesselsWithoutGhosts()));
            return text.ToString();
        }

        private static IEnumerator CheckNothingChanges(string id, bool landing)
        {
            Vessel active = FlightGlobals.ActiveVessel;
            CelestialBody home = FlightGlobals.GetHomeBody();
            CelestialBody moon = home.orbitingBodies.FirstOrDefault(b => b.hasSolidSurface);
            if (active == null || !active.LandedOrSplashed || moon == null)
            {
                InGameAssert.Skip("Needs a landed or splashed active vessel, whose own flight changes nothing, and a home planet with a moon");
                yield break;
            }
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-isolation-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            ParsekFlightRivalLane lane = null;
            var poses = new PosesAtTheDate();
            try
            {
                double start = Planetarium.GetUniversalTime() - 10.0;
                RivalFlight flight = MoonFlight(id, start, home, moon, landing);
                RaceRuntime race = FlagRaceOver(new RaceFolder(scratch));
                ParsekFlight host = ParsekFlight.Instance;
                lane = ParsekFlightRivalLane.ForTesting(host, race, RivalStore.ForTesting(flight.Header.PlayerId,
                    new StandingLook { DisplayName = "Rival", Look = 2 }, new[] { flight }));
                poses.Map = lane.Map;
                GhostMapVessels.RegisterForeignPoseProvider(poses);
                yield return new WaitForSecondsRealtime(IsolationSettleSeconds);
                string before = OwnGame();

                var bodies = new List<string>();
                var kinds = new List<string>();
                double[] dates = landing
                    ? new[] { 100.0, 900.0, 1010.0, 1300.0, 1600.0, 1900.0, 1999.0, 2100.0, 9000.0 }
                    : new[] { 100.0, 500.0, 999.0, 1001.0, 1200.0, 1500.0, 1990.0 };
                foreach (double after in dates)
                {
                    double ut = start + after;
                    poses.UT = ut;
                    // The map looks every quarter of a second.
                    for (float end = Time.realtimeSinceStartup + IsolationStepSeconds; Time.realtimeSinceStartup < end;)
                    {
                        ParsekFlightRivalLane.Drive(ref lane, host, race, ut, null);
                        InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                        yield return null;
                    }
                    uint pid = lane.Map.PidOf(flight);
                    InGameAssert.IsTrue(FlightGlobals.FindVessel(pid, out Vessel icon), "It is on the map at +" + after);
                    InGameAssert.IsTrue(icon.connection == null || icon.connection.Comm == null || icon.connection.Comm.Net == null,
                        "It is no node of the network");
                    string where = icon.orbitDriver.referenceBody.bodyName;
                    if (bodies.Count == 0 || bodies[bodies.Count - 1] != where)
                        bodies.Add(where);
                    int sample = 0;
                    string kind = flight.IsLeftoverAt(ut) ? "Leftover" : RivalMapPresence.Decide(flight, ut, true, ref sample).PlaceKind.ToString();
                    if (kinds.Count == 0 || kinds[kinds.Count - 1] != kind)
                        kinds.Add(kind);
                }
                string went = string.Join(">", bodies.ToArray()) + " " + string.Join(">", kinds.ToArray());
                InGameAssert.AreEqual(home.bodyName + ">" + moon.bodyName + (landing ? " Orbit>Sample>Leftover" : " Orbit"), went, "It went where it was sent");

                lane.Dispose();
                lane = null;
                yield return new WaitForSecondsRealtime(IsolationSettleSeconds);
                string[] was = before.Split('\n'), now = OwnGame().Split('\n');
                for (int i = 0; i < Math.Max(was.Length, now.Length); i++)
                    InGameAssert.AreEqual(i < was.Length ? was[i] : "(end)", i < now.Length ? now[i] : "(end)", "The player's own game, line " + (i + 1));
                ParsekLog.Info(LandedTag, "RaceRivalIsolation " + id + " OK: went=" + went + " compared=" + was.Length + " lines, records="
                    + (ProgressTracking.Instance != null) + " contracts=" + (ContractSystem.Instance != null));
            }
            finally
            {
                GhostMapVessels.UnregisterForeignPoseProvider(poses);
                lane?.Dispose();
                Directory.Delete(scratch, true);
            }
        }

        /// <summary>The icon placement asks for the game's date; the cell's flight is played at dates of the cell.</summary>
        private sealed class PosesAtTheDate : IForeignGhostPose
        {
            internal RivalMapPresence Map;
            internal double UT;

            public bool TryGetPose(GhostMapVesselOwner owner, double gameUT, out ForeignGhostPose pose)
            {
                return Map.TryGetPose(owner, UT, out pose);
            }

            public bool IsFilteredOut(GhostMapVesselOwner owner) => Map.IsFilteredOut(owner);
        }

        // 1000 s round the planet and 1000 s round its moon; a landing takes the second half of the latter.
        private static RivalFlight MoonFlight(string id, double start, CelestialBody home, CelestialBody moon, bool landing)
        {
            double low = moon.Radius + 20000.0;
            var header = new RivalFlightHeader
            {
                PlayerId = "rival-isolation-test", RecordingId = "isolation-" + id, TreeId = "isolation-" + id, VesselName = "Traveller " + id,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion, StartUT = start, EndUT = start + 2000.0, Playable = true,
                TerminalStateValue = landing ? TerminalState.Landed : TerminalState.Orbiting,
            };
            var points = new List<TrajectoryPoint>();
            if (landing)
            {
                double ground = Math.Max(0.0, moon.TerrainAltitude(10.0, 10.0));
                for (int i = 0; i <= 10; i++)
                    points.Add(new TrajectoryPoint
                    {
                        ut = start + 1500.0 + 50.0 * i, bodyName = moon.bodyName, latitude = 10.0, longitude = i,
                        altitude = ground + (20000.0 - ground) * (10 - i) / 10.0, rotation = Quaternion.identity, recordedGroundClearance = double.NaN,
                    });
                header.TerminalPosition = new SurfacePosition
                {
                    body = moon.bodyName, latitude = 10.0, longitude = 10.0, altitude = ground, rotation = Quaternion.identity,
                    rotationRecorded = true, situation = SurfaceSituation.Landed,
                };
                InGameAssert.IsTrue(RivalLeftover.TryAdd(ref header, new StandingLeftover { RecordingId = header.RecordingId, FromUT = header.EndUT, TypeName = "Lander" },
                    CoastBridgePlayback.LiveBodies, out string dropped), "The lander stays, got " + dropped);
            }
            var flight = new RivalFlight(header);
            var payload = new RivalFlightPayload
            {
                Points = points, TrackSections = new List<TrackSection>(), PartEvents = new List<PartEvent>(),
                OrbitSegments = new List<OrbitSegment>
                {
                    Round(home, home.Radius + Math.Max(100000.0, 1.5 * home.atmosphereDepth), start, start + 1000.0),
                    Round(moon, low, start + 1000.0, start + (landing ? 1500.0 : 2000.0)),
                },
                GhostVisualSnapshot = FlightRecorder.TryBackupSnapshot(FlightGlobals.ActiveVessel),
            };
            InGameAssert.IsTrue(flight.AttachPayload(payload, CoastBridgePlayback.LiveBodies, out string refused), "The payload, got " + refused);
            return flight;
        }

        private static OrbitSegment Round(CelestialBody body, double radius, double from, double to)
        {
            return new OrbitSegment { startUT = from, endUT = to, bodyName = body.bodyName, semiMajorAxis = radius, eccentricity = 0.01, epoch = from };
        }
    }
}
