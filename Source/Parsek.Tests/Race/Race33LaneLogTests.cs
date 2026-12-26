using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-33-flyby-outside-flight (multiplayer R7-05) before it flies: <see cref="RaceLaneRig"/> plays its
    /// steps, and every pattern of the lane is matched against what that wrote. Stock's lines and the flight are by hand.
    /// </summary>
    [Collection("Sequential")]
    public class Race33LaneLogTests : RaceLaneRig
    {
        private const string Ana = "ana", Guid1 = "11111111111111111111111111111111", FlightId = "0123456789abcdef0123456789abcdef";
        private const double Left = 2000, Reported = 20000.7;

        /// <summary>The exporter asks the running game for its bodies, and there is none.</summary>
        private void KnowTheBodies()
        {
            var source = (RaceExportSource)typeof(ParsekRaceBoot).GetField("exportSource", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(boot);
            source.ReachedBody = FlybyOutsideFlightTests.Stock;
        }

        private void ReadTheBoard(string label)
        {
            KnowTheBodies();
            Sync();
            ListHandles(ListHandlesKind.Board);
            Label(label);
        }

        private static void Stock(string line)
        {
            ParsekLog.Info("Stock", line);
        }

        private Recording FlyToTheCoast(OrbitSegment coast)
        {
            Recording rec = Fly();
            string folder = Path.Combine(SaveDirectory(save), "Parsek", "Recordings");
            File.Move(Path.Combine(folder, rec.RecordingId + "_ghost.craft"), Path.Combine(folder, FlightId + "_ghost.craft"));
            rec.RecordingId = FlightId;
            rec.VesselName = "CS Mun Flyby";
            rec.ExplicitEndUT = Left;
            rec.ToolUses.RemoveAll(t => t.Kind == ToolKind.CheatTeleport);
            rec.VesselPersistentId = 7;
            rec.RecordedVesselGuid = Guid1;
            rec.VesselSnapshot = new ConfigNode("VESSEL");
            rec.VesselSnapshot.AddValue("type", "Ship");
            rec.VesselSnapshot.AddValue("sit", "ORBITING");
            FlybyOutsideFlightTests.LeaveOn(rec, coast);
            string trajectory = Path.Combine(folder, FlightId + ".prec");
            TrajectorySidecarV2.Write(trajectory, rec, 1);
            rec.PrecHash = SidecarContentHash.ComputeFile(trajectory);
            return rec;
        }

        private string PlayLane()
        {
            double crossing;
            OrbitSegment coast = FlybyOutsideFlightTests.OrbitTo("Mun", 700000, 12500000, Left, Reported, out crossing);
            RaceCreatePlan create;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(new RaceCreateRequest
            {
                RaceName = "Coast", DisplayName = "Ana", SharedFolderPath = SharedPath, SaveName = Ana, PartSets = new string[0], TestGame = true,
            }, Install(), out create, out reason), reason);
            Setup(create);
            FactCapture.ArmForLoadedSave(true, "race");
            Sync();
            Label("race33-ready");
            Stock("launchfromeditor complete scene=FLIGHT vessel=CS Mun Flyby pid=7 site=LaunchPad situation=PRELAUNCH");

            Begin(inFlight: true);
            Recording flight = FlyToTheCoast(coast);
            Stock("Silent full-fidelity auto-commit (scene-exit): tree='CS Mun Flyby' recordings=1 ");
            Commit(flight);
            Begin();
            KnowTheBodies();
            Sync();
            Label("race33-left");

            Label("race33-in-ts");
            FlybyCapture.Note("Mun/Flyby", Reported, crossing + 0.4, false, 7, Guid1, "CS Mun Flyby");
            Stock("AddEvent: MilestoneAchieved key='Mun/Flyby' tag='' ut=" + Reported.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " cseq=7 (total=9)");
            var row = new GameAction { Type = GameActionType.MilestoneAchievement, ActionId = "mun", MilestoneId = "Mun/Flyby", UT = Reported };
            Ledger.AddAction(row);
            Label("race33-passed");
            Begin();
            ReadTheBoard("race33-shared");

            List<FlybyFact> seen = FactCapture.Flybys();
            FactCapture.ForgetSaveFacts();
            LoadGame(Ana, flight);
            seen.ForEach(f => FactCapture.NoteFlyby(f));
            Ledger.AddAction(row);
            ReadTheBoard("race33-loaded");
            return string.Join("\n", log) + "\n";
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            string played;
            try
            {
                played = PlayLane();
            }
            finally
            {
                FactCapture.ArmForLoadedSave(false, "test");
                FactCapture.ResetForTesting();
            }
            played = played.Replace(session.Link.PlayerId, "p_11111111111111111111111111111111");
            string spec = File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", "RACE-33-flyby-outside-flight.toml"));
            List<string> required = SinglePlayerInertnessTests.Patterns(spec, "required").ToList(), forbidden = SinglePlayerInertnessTests.Patterns(spec, "forbidden").ToList();
            Assert.True(required.Count > 6 && forbidden.Count > 6);
            Assert.Equal("", string.Join("\n", required.Where(p => !Regex.IsMatch(played, p)).Concat(forbidden.Where(p => Regex.IsMatch(played, p)))));

            // What the lane is there for turns it red.
            foreach (KeyValuePair<string, string> defect in new Dictionary<string, string>
            {
                { "how=on-its-orbit", "how=its-orbit-does-not-lead-there" },
                { "recordedNow=False", "recordedNow=True" },
                { "points=26.00 marks='", "points=0.00 marks='p_1@20000:unverified:no-flight " },
            })
            {
                Assert.Contains(defect.Key, played);
                string broken = played.Replace(defect.Key, defect.Value);
                Assert.NotEmpty(required.Where(p => !Regex.IsMatch(broken, p)));
            }
        }
    }
}
