using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The crew's open flight log on a recorded snapshot (<see cref="CrewFlightLogSnapshot"/>,
    /// REWIND-LOSES-OPEN-CREW-XP) and the career-log entries a recovery takes
    /// (<see cref="GameStateRecorder.ExtractJustArchivedCareerEntries"/>, GAP4-3).
    /// </summary>
    [Collection("Sequential")]
    public class CrewFlightLogSnapshotTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public CrewFlightLogSnapshotTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static FlightLog Log(int counter, params string[] entries)
        {
            var log = new FlightLog();
            foreach (string e in entries)
            {
                string[] p = e.Split(':');
                log.AddEntry(new FlightLog.Entry(int.Parse(p[0]), p[1], p.Length > 2 ? p[2] : null));
            }
            while (log.Flight < counter) log.AddFlight();
            return log;
        }

        private static ProtoCrewMember Kerbal(FlightLog career, FlightLog open)
        {
            var pcm = (ProtoCrewMember)FormatterServices.GetUninitializedObject(typeof(ProtoCrewMember));
            pcm.careerLog = career;
            pcm.flightLog = open;
            return pcm;
        }

        private static string Text(FlightLog log) =>
            string.Join(" ", CrewFlightLogSnapshot.ReadLog(log).Select(e => e.Flight + ":" + e.Type + ":" + e.Target));

        /// <summary>A committed flight's snapshot, written to a file and read back.</summary>
        private static ConfigNode Snapshot(string seated, string recordedName, FlightLog open)
        {
            var snap = new ConfigNode("VESSEL");
            snap.AddNode("PART").AddValue("crew", seated);
            CrewFlightLogSnapshot.WriteKerbal(snap, recordedName, CrewFlightLogSnapshot.ReadLog(open));
            string path = Path.GetTempFileName();
            try
            {
                snap.Save(path);
                return ConfigNode.Load(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static readonly FlightLog MunTrip =
            Log(3, "3:Launch:Kerbin", "3:Orbit:Mun", "3:Land:Mun", "3:PlantFlag:Mun");

        [Fact]
        public void Spawn_AfterARewind_GivesTheOpenEntriesBack()
        {
            // The rewind loaded the roster of the launch: open log empty, same flight number.
            ProtoCrewMember jeb = Kerbal(Log(3, "2:Orbit:Kerbin", "2:Recover"), Log(3));

            CrewFlightLogSnapshot.RestoreForSpawnCore(Snapshot("Jeb", "Jeb", MunTrip), n => jeb, "test");

            Assert.Equal("3:Launch:Kerbin 3:Orbit:Mun 3:Land:Mun 3:PlantFlag:Mun", Text(jeb.flightLog));
            Assert.Equal("2:Orbit:Kerbin 2:Recover:", Text(jeb.careerLog));
            Assert.Contains(logLines, l => l.Contains("[CrewFlightLog]") && l.Contains("'Jeb' outcome=Added"));
        }

        [Fact]
        public void Spawn_AddsOnlyWhatTheOpenLogLacks_UnderItsOwnNumber()
        {
            ProtoCrewMember jeb = Kerbal(Log(5), Log(5, "5:Launch:Kerbin", "5:Orbit:Mun"));
            ConfigNode snap = Snapshot("Jeb", "Jeb", MunTrip);

            CrewFlightLogSnapshot.RestoreForSpawnCore(snap, n => jeb, "test");
            Assert.Equal("5:Launch:Kerbin 5:Orbit:Mun 5:Land:Mun 5:PlantFlag:Mun", Text(jeb.flightLog));

            CrewFlightLogSnapshot.RestoreForSpawnCore(snap, n => jeb, "test");
            Assert.Equal(4, jeb.flightLog.Count);
            Assert.Contains(logLines, l => l.Contains("outcome=AlreadyOpen"));
        }

        [Fact]
        public void Spawn_OfAFlightAlreadyBanked_AddsNothing()
        {
            ProtoCrewMember jeb = Kerbal(Log(4, "3:Orbit:Mun", "3:Land:Mun", "3:Recover"), Log(4));

            CrewFlightLogSnapshot.RestoreForSpawnCore(Snapshot("Jeb", "Jeb", MunTrip), n => jeb, "test");

            Assert.Equal(0, jeb.flightLog.Count);
            Assert.Contains(logLines, l => l.Contains("outcome=AlreadyBanked"));
        }

        [Fact]
        public void Spawn_AfterALabLevelUp_TakesTheRecordedFlightNumber()
        {
            // The lab archived flight 3 and moved the counter to 4 before the recorded end.
            ProtoCrewMember jeb = Kerbal(Log(3), Log(3));

            CrewFlightLogSnapshot.RestoreForSpawnCore(Snapshot("Jeb", "Jeb", Log(4, "4:Flyby:Minmus")), n => jeb, "test");

            Assert.Equal("4:Flyby:Minmus", Text(jeb.flightLog));
            Assert.Equal(4, jeb.flightLog.Flight);
            Assert.Equal(4, jeb.careerLog.Flight);
        }

        [Fact]
        public void Spawn_NeverCreditsAnotherKerbal_AndAnOldSnapshotStaysAsItWas()
        {
            ProtoCrewMember jeb = Kerbal(Log(3), Log(3));

            // The seat was mapped from the stand-in back to the original; the deeds are the stand-in's.
            CrewFlightLogSnapshot.RestoreForSpawnCore(Snapshot("Jeb", "Standin Kerman", MunTrip), n => jeb, "test");
            CrewFlightLogSnapshot.RestoreForSpawnCore(Snapshot("Jeb", "Jeb", new FlightLog()), n => jeb, "test");

            Assert.Equal(0, jeb.flightLog.Count);
            Assert.Contains(logLines, l => l.Contains("'Standin Kerman' outcome=NotAboard recorded=4"));
            Assert.False(Snapshot("Jeb", "Jeb", new FlightLog()).HasNode(CrewFlightLogSnapshot.NodeName));
        }

        /// <summary>The live halves need KSP: the capture sits in the one snapshot seam, and both
        /// spawn primitives restore after the load, before the new vessel is announced.</summary>
        [Fact]
        public void TheSnapshotSeamCaptures_AndBothSpawnPrimitivesRestoreAfterTheLoad()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            Assert.Contains("CrewFlightLogSnapshot.CaptureFromLiveVessel(vessel, node);",
                SourceTextCache.ReadAllText(System.IO.Path.Combine(root, "Recording", "FlightRecorder.LiveSnapshot.cs")));
            foreach (string file in new[] { "VesselSpawner.cs", "VesselSpawner.Respawn.cs" })
            {
                string text = SourceTextCache.ReadAllText(System.IO.Path.Combine(root, "Controllers", file));
                int load = text.IndexOf("pv.Load(HighLogic.CurrentGame.flightState);", StringComparison.Ordinal);
                int restore = text.IndexOf("CrewFlightLogSnapshot.RestoreForSpawnLive(spawnNode", StringComparison.Ordinal);
                int announce = text.IndexOf("GameEvents.onNewVesselCreated.Fire(pv.vesselRef);", StringComparison.Ordinal);
                Assert.True(load > 0 && load < restore && restore < announce, file);
            }
        }

        [Theory]
        // GAP4-3: a level-up in a lab archived flight 1 and advanced the number; the trip home is flight 2.
        [InlineData("0:Orbit:Kerbin 0:Recover 1:Orbit:Mun 1:Land:Mun 2:Land:Kerbin 2:Recover",
            "1:Orbit:Mun 1:Land:Mun 2:Land:Kerbin 2:Recover:")]
        // The flight before ended in a recovery or a death: only the last one was archived now.
        [InlineData("0:Orbit:Kerbin 0:Recover 1:Land:Mun 1:Recover", "1:Land:Mun 1:Recover:")]
        [InlineData("0:Orbit:Kerbin 0:Die 1:Land:Mun 1:Recover", "1:Land:Mun 1:Recover:")]
        // A bought training level is no flight.
        [InlineData("0:Training2:Kerbin 1:Recover", "1:Recover:")]
        // A finished flight whose missing entry the ledger put back later stays another flight's.
        [InlineData("0:Orbit:Kerbin 0:Recover 0:Land:Mun 1:Orbit:Kerbin 1:Recover", "1:Orbit:Kerbin 1:Recover:")]
        public void Recovery_TakesEveryEntryArchivedSinceTheLastFinishedFlight(string career, string expected)
        {
            ProtoCrewMember jeb = Kerbal(Log(3, career.Split(' ')), new FlightLog());

            Assert.Equal(expected, string.Join(" ", GameStateRecorder.ExtractJustArchivedCareerEntries(jeb)
                .Select(e => e.Flight + ":" + e.Type + ":" + e.Target)));
        }
    }
}
