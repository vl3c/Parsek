using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// S2-G1, the detection half: which lost parts are damage to a ship a committed recording left in
    /// the world, and when they become the flight's one event.
    /// </summary>
    [Collection("Sequential")]
    public class RecordedShipDamageTests : IDisposable
    {
        private const string BaseName = "Mun Base";
        private const string BaseRec = "rec-base";
        private const string LanderRec = "rec-lander";
        private const uint CraftPid = 5151u;
        private const uint SpawnPid = 4242u;
        private const string LaunchGuid = "5d1f0b6a2c7e4e0f9a3b8c1d2e4f6a7b";
        private const string SpawnGuid = "abcdefabcdefabcdefabcdefabcdefab";
        private const double BaseEndUT = 2000.0;
        private const double HitUT = 2500.0;

        private readonly List<string> logLines = new List<string>();
        private readonly bool priorSuppressCrewEvents;

        public RecordedShipDamageTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            priorSuppressCrewEvents = GameStateRecorder.SuppressCrewEvents;
            GameStateRecorder.ResetForTesting();
            GameStateRecorder.SuppressCrewEvents = false;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            RewindContext.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            UnrecordedDepartures.ResetForTesting();
            DamagedShips.ResetForTesting();
            VesselNameStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            CrewReservationManager.ResetReplacementsForTesting();
            PutBackShips.ResetForTesting();
        }

        public void Dispose()
        {
            KerbalsModule.CrewRespawnPolicyProviderForTesting = null;
            KerbalsModule.RosterLossProbeForTesting = null;
            GameStateRecorder.ResetForTesting();
            GameStateRecorder.SuppressCrewEvents = priorSuppressCrewEvents;
            EffectiveState.ResetRecoveredIndexForTesting();
            EffectiveState.ResetCachesForTesting();
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateStore.ResetForTesting();
            RewindContext.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            UnrecordedDepartures.ResetForTesting();
            DamagedShips.ResetForTesting();
            VesselNameStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            CrewReservationManager.ResetReplacementsForTesting();
            PutBackShips.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------- the world ----------

        private static Recording Landed(string id, string name, uint pid, string guid, double start, double end)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", name);
            snapshot.AddValue("sit", "LANDED");
            snapshot.AddValue("type", "Base");
            return new Recording
            {
                RecordingId = id,
                VesselName = name,
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Landed,
                PlaybackEnabled = true,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = start, bodyName = "Mun", latitude = 1, longitude = 2, altitude = 70 },
                    new TrajectoryPoint { ut = end, bodyName = "Mun", latitude = 1, longitude = 2, altitude = 70 }
                }
            };
        }

        private static Recording CommitBase(bool putBack = false)
        {
            Recording rec = Landed(BaseRec, BaseName, CraftPid, LaunchGuid, 1000, BaseEndUT);
            if (putBack)
            {
                rec.VesselSpawned = true;
                rec.SpawnedVesselPersistentId = SpawnPid;
            }
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            return rec;
        }

        /// <summary>Lander B's flight is live: its tag files every event, as in flight.</summary>
        private static void FlyLander()
        {
            GameStateRecorder.TagResolverForTesting = () => LanderRec;
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => true;
        }

        private static RecordedShipLosses Losses(params (string recordingId, double metres)[] near)
            => new RecordedShipLosses { ShipsNear = pid => near.ToList(), AnyPartStands = parts => false };

        private static LostParts Lost(params uint[] uids)
        {
            var lost = new LostParts();
            lost.Uids.AddRange(uids);
            return lost;
        }

        private static ShipHitFacts Ship(bool putBack = false)
            => new ShipHitFacts { Pid = putBack ? SpawnPid : CraftPid, TypeName = "Base" };

        /// <summary>A part of the base goes, the rest of <paramref name="lost"/> hanging on it.</summary>
        private static void PartLost(RecordedShipLosses losses, double ut, LostParts lost,
            ShipHitFacts? facts = null, Func<uint, double, bool> isFreshSpawn = null)
        {
            ShipHitFacts f = facts ?? Ship();
            losses.NoteLostPart(f, f.Pid == SpawnPid ? SpawnGuid : LaunchGuid, BaseName, lost.Uids[0], ut,
                () => lost, isFreshSpawn ?? ((pid, at) => false));
        }

        private static LostParts Pod(uint uid, params string[] crew)
        {
            LostParts lost = Lost(uid);
            lost.Vital.Add(uid);
            lost.Crew.AddRange(crew);
            return lost;
        }

        private static List<GameAction> Damages()
            => GameStateStore.Events.Where(e => e.eventType == GameStateEventType.VesselDamaged)
                .Select(e => GameStateEventConverter.ConvertEvent(e, e.recordingId)).ToList();

        private bool Skipped(string reason)
            => logLines.Any(l => l.Contains("[RestoredWorld]") && l.Contains("Recorded ship damaged:")
                && l.Contains("not noted: " + reason));

        // ---------- what is no damage ----------

        [Fact]
        public void APlainPart_CanBeDamage()
        {
            Assert.Null(RecordedShipDamage.SkipReason(Ship()));
            Assert.Null(RecordedShipDamage.SkipReason(
                new ShipHitFacts { Pid = 1u, TypeName = "Base", JointBreak = true, OwnJoint = true }));
        }

        [Theory]
        [InlineData("scene change")]
        [InlineData("the running flight records it")]
        [InlineData("ghost")]
        [InlineData("a Parsek removal or a rewind")]
        [InlineData("being unloaded")]
        [InlineData("a kerbal")]
        [InlineData("type-DeployedSciencePart")]
        [InlineData("a weld of docked parts")]
        [InlineData("not the joint that holds the part")]
        [InlineData("root part, the ship ends with it")]
        public void EverySkip_NamesItsReasonOnce_AndNotesNothing(string reason)
        {
            CommitBase();
            FlyLander();
            ShipHitFacts facts = Ship();
            switch (reason)
            {
                case "scene change": facts.SceneChange = true; break;
                case "the running flight records it": facts.LiveFlight = true; break;
                case "ghost": facts.Ghost = true; break;
                case "a Parsek removal or a rewind": facts.ParsekRemoval = true; break;
                case "being unloaded": facts.Unloaded = true; break;
                case "a kerbal": facts.Kerbal = true; break;
                case "type-DeployedSciencePart": facts.TypeName = "DeployedSciencePart"; break;
                case "a weld of docked parts": facts.Weld = true; break;
                case "not the joint that holds the part": facts.JointBreak = true; break;
                default: facts.Root = true; break;
            }
            RecordedShipLosses losses = Losses();

            PartLost(losses, HitUT, Lost(31u), facts);
            PartLost(losses, HitUT, Lost(32u), facts);
            losses.FlushDamage("test");

            Assert.Equal(reason, RecordedShipDamage.SkipReason(facts));
            Assert.Single(logLines, l => l.Contains("Recorded ship damaged:") && l.Contains("not noted: " + reason));
            Assert.Empty(Damages());
        }

        [Theory]
        [InlineData(true, TerminalState.Landed, "debris")]
        [InlineData(false, TerminalState.Destroyed, "its recording left no ship")]
        public void DebrisAndAnEndingThatLeftNoShip_AreNotNoted(bool debris, TerminalState terminal, string reason)
        {
            Recording rec = CommitBase();
            rec.IsDebris = debris;
            rec.TerminalStateValue = terminal;
            FlyLander();
            RecordedShipLosses losses = Losses();
            PartLost(losses, HitUT, Lost(31u));

            Assert.False(losses.Damage.Any);
            Assert.True(Skipped(reason));
        }

        // Each look-up walks every recording, so the other parts of the crash ask no more.
        [Fact]
        public void AShipNoRecordingLeft_IsAskedForOnceAMoment()
        {
            FlyLander();
            RecordedShipLosses losses = Losses();
            PartLost(losses, HitUT, Lost(31u));
            Assert.True(Skipped("no committed recording that ended by then left it"));
            Assert.True(losses.Damage.IsKnownNotRecorded(CraftPid, HitUT + 0.5));
            Assert.False(losses.Damage.IsKnownNotRecorded(CraftPid, HitUT + 0.6));
            Assert.False(losses.Damage.IsKnownNotRecorded(CraftPid, HitUT - 1));

            CommitBase();
            PartLost(losses, HitUT + 1, Lost(32u));
            Assert.True(losses.Damage.Any);
        }

        [Fact]
        public void AnotherLaunchOfTheCraft_IsAnotherShip()
        {
            CommitBase();
            FlyLander();
            RecordedShipLosses losses = Losses();
            losses.NoteLostPart(Ship(), "99999999999999999999999999999999", BaseName, 31u, HitUT,
                () => Lost(31u), (pid, at) => false);

            Assert.False(losses.Damage.Any);
        }

        // The first seconds of a ship Parsek put back are the spawn's; later hits are not.
        [Fact]
        public void TheSpawnDeathWindow_IsNoDamage()
        {
            CommitBase(putBack: true);
            FlyLander();
            RecordedShipLosses losses = Losses();
            Func<uint, double, bool> fresh = (pid, ut) => ut < HitUT + 0.2;

            PartLost(losses, HitUT, Lost(31u), Ship(putBack: true), fresh);
            Assert.False(losses.Damage.Any);
            Assert.True(Skipped("spawn death window"));

            PartLost(losses, HitUT + 0.3, Lost(32u), Ship(putBack: true), fresh);
            losses.FlushDamage("test");
            Assert.Equal(new[] { 32u }, Assert.Single(Damages()).LostPartUids);
        }

        // ---------- one event for a crash ----------

        [Fact]
        public void ACrashOfManyParts_IsOneEvent_AtItsFirstPart()
        {
            CommitBase();
            FlyLander();
            RecordedShipLosses losses = Losses();
            PartLost(losses, 2500.0, Lost(31u, 32u, 33u));
            PartLost(losses, 2500.0, Lost(33u));           // hung on the first, dies in a call of its own
            PartLost(losses, 2500.4, Lost(41u, 32u));
            losses.SettleDamage(2500.8);
            Assert.Empty(Damages());
            PartLost(losses, 2500.8, Lost(51u));
            losses.SettleDamage(2501.2);
            Assert.Empty(Damages());

            losses.SettleDamage(2501.4);
            losses.SettleDamage(2502);

            GameAction row = Assert.Single(Damages());
            Assert.Equal(2500.0, row.UT);
            Assert.Equal(new[] { 31u, 32u, 33u, 41u, 51u }, row.LostPartUids);
            Assert.Equal(LanderRec, row.RecordingId);
            Assert.False(losses.Damage.Any);

            PartLost(losses, 2510, Lost(61u));
            losses.SettleDamage(2511);
            Assert.Equal(2, Damages().Count);
        }

        [Fact]
        public void TwoShipsOfOneCrash_AreTwoEvents()
        {
            CommitBase();
            RecordingStore.AddRecordingWithTreeForTesting(
                Landed("rec-base-2", "Mun Base 2", 6161u, SpawnGuid, 1000, BaseEndUT));
            FlyLander();
            RecordedShipLosses losses = Losses();
            PartLost(losses, HitUT, Lost(31u));
            losses.NoteLostPart(new ShipHitFacts { Pid = 6161u, TypeName = "Base" }, SpawnGuid, "Mun Base 2", 31u,
                HitUT, () => Lost(31u), (pid, at) => false);
            losses.FlushDamage("test");

            Assert.Equal(new[] { BaseRec, "rec-base-2" }, Damages().Select(d => d.LostRecordingId).OrderBy(x => x));
        }

        // A load turned the clock back under a hit: it is over.
        [Fact]
        public void AClockBehindTheHit_EndsIt()
        {
            CommitBase();
            FlyLander();
            RecordedShipLosses losses = Losses();
            PartLost(losses, HitUT, Lost(31u));
            losses.SettleDamage(HitUT - 100);

            Assert.Single(Damages());
        }

        // The loss row is enough, and it says who died.
        [Fact]
        public void AShipLostInTheSameMoment_WritesNoDamage()
        {
            CommitBase();
            FlyLander();
            RecordedShipLosses losses = Losses();
            PartLost(losses, HitUT, Lost(31u));
            losses.Damage.ShipEnded(999u, HitUT);
            Assert.True(losses.Damage.Any);

            losses.Damage.ShipEnded(CraftPid, HitUT + 0.1);
            losses.FlushDamage("test");

            Assert.Empty(Damages());
            Assert.Contains(logLines, l => l.Contains("Recorded ship hit:") && l.Contains("dropped: the ship ends"));
        }

        // Tagged at the hit: what the player flies half a second later did not do it.
        [Fact]
        public void TheFlightIsTheOneOfTheHit()
        {
            CommitBase();
            FlyLander();
            RecordedShipLosses losses = Losses();
            PartLost(losses, HitUT, Lost(31u));
            GameStateRecorder.TagResolverForTesting = () => "rec-other";
            losses.FlushDamage("test");

            Assert.Equal(LanderRec, Assert.Single(Damages()).RecordingId);
        }

        // ---------- a piece with crew or a command part ----------

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void APodThatBreaksOff_IsLeftOutWhileItStands(bool stands)
        {
            CommitBase();
            FlyLander();
            KerbalsModule.CrewRespawnPolicyProviderForTesting = (out bool r, out double s) => { r = true; s = 7200; return true; };
            KerbalsModule.RosterLossProbeForTesting = name => !stands;
            RecordedShipLosses losses = Losses();
            losses.AnyPartStands = parts => stands && parts.Contains(41u);
            PartLost(losses, HitUT, Pod(41u, "Bill Kerman"));
            PartLost(losses, HitUT, Lost(31u));
            losses.FlushDamage("test");

            GameAction row = Assert.Single(Damages());
            Assert.Equal(stands ? new[] { 31u } : new[] { 41u, 31u }, row.LostPartUids);
            Assert.Equal(!stands, row.LosesKerbal("Bill Kerman"));
            Assert.Equal(stands, logLines.Any(l => l.Contains("Recorded ship hit:") && l.Contains("leftOut=1")
                && l.Contains("a broken-off piece with crew or a command part stands")));
        }

        [Fact]
        public void OnlyAStandingPod_IsNoEventAtAll()
        {
            CommitBase();
            FlyLander();
            RecordedShipLosses losses = Losses();
            losses.AnyPartStands = parts => true;
            PartLost(losses, HitUT, Pod(41u, "Bill Kerman"));
            losses.FlushDamage("test");

            Assert.Empty(Damages());
        }

        // Who got out of the lost module alive is not lost.
        [Fact]
        public void OnlyTheDead_AreNamed()
        {
            CommitBase();
            FlyLander();
            KerbalsModule.CrewRespawnPolicyProviderForTesting = (out bool r, out double s) => { r = false; s = 7200; return true; };
            KerbalsModule.RosterLossProbeForTesting = name => name == "Bill Kerman";
            RecordedShipLosses losses = Losses();
            PartLost(losses, HitUT, Pod(41u, "Bill Kerman", "Valentina Kerman"));
            losses.FlushDamage("test");

            GameAction row = Assert.Single(Damages());
            Assert.Equal("Bill Kerman", row.LostCrew);
            Assert.False(row.CrewRespawns);
        }

        // ---------- the ids ----------

        [Fact]
        public void TheIds_AreTheLiveOnesAndTheOnesOfTheLaunch()
        {
            var originals = new Dictionary<uint, uint> { { 31u, 1u }, { 32u, 32u }, { 33u, 31u } };

            Assert.Equal(new[] { 31u, 1u, 32u, 33u },
                RecordedShipDamage.WithOriginals(new[] { 31u, 32u, 33u }, uid => originals[uid]));
            Assert.Equal(new[] { 7u }, RecordedShipDamage.WithOriginals(new[] { 7u, 7u }, uid => 0u));
        }

        [Fact]
        public void APartWithoutAnId_IsNoLostPart()
        {
            CommitBase();
            FlyLander();
            RecordedShipLosses losses = Losses();
            PartLost(losses, HitUT, Lost(0u));
            losses.FlushDamage("test");

            Assert.Empty(Damages());
        }

        // ---------- the live wiring no unit test can reach ----------

        [Fact]
        public void EveryFrame_ThePolicySettlesTheHits()
        {
            CommitBase();
            FlyLander();
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var policy = new ParsekPlaybackPolicy(new GhostPlaybackEngine(null), host);
            policy.ShipLosses.ShipsNear = pid => new List<(string recordingId, double metres)>();
            policy.ShipLosses.AnyPartStands = parts => false;
            // A headless run has no clock, or one behind the hit: both end it.
            PartLost(policy.ShipLosses, HitUT, Lost(31u));

            policy.RunSpawnDeathChecks();

            Assert.Single(Damages());
        }

        [Fact]
        public void TheFlightFeedsTheDamage_AndEveryEndHandsItOver()
        {
            string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek");
            string Code(params string[] path)
                => SourceScanText.ReadCode(System.IO.Path.Combine(new[] { dir }.Concat(path).ToArray()));
            string flight = SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadAll(dir));
            foreach (string wired in new[]
                {
                    "GameEvents.onPartWillDie.Add(OnPartWillDieForShipDamage);",
                    "GameEvents.onPartWillDie.Remove(OnPartWillDieForShipDamage);",
                    "GameEvents.onPartJointBreak.Add(OnPartJointBreakForShipDamage);",
                    "GameEvents.onPartJointBreak.Remove(OnPartJointBreakForShipDamage);",
                    "policy?.ShipLosses.NotePartDying(part, sceneChangeInProgress);",
                    "policy?.ShipLosses.NoteJointBroke(joint, breakForce, sceneChangeInProgress);",
                    // The same event writes a dock of this frame before a torn-off part leaves it.
                    "SplitBrancher.OnPartJointBreak(joint, breakForce);",
                    "GameEvents.onPartDeCouple.Add(OnPartDeCouple);",
                    "GameEvents.onPartDeCouple.Remove(OnPartDeCouple);",
                })
                Assert.Contains(wired, flight);
            // Before the scene change stops the recorder.
            int scene = flight.IndexOf("void OnSceneChangeRequested(GameScenes scene)", StringComparison.Ordinal);
            int flush = flight.IndexOf("ParsekScenario.FlushRecordedShipDamage(\"scene change\");", scene, StringComparison.Ordinal);
            Assert.InRange(flush - scene, 1, 400);

            string commit = Code("Recording", "TreeCommitService.cs");
            int tree = commit.IndexOf("ParsekScenario.FlushRecordedShipDamage(\"CommitTree\");", StringComparison.Ordinal);
            Assert.True(tree >= 0 && tree < commit.IndexOf("bool committed = CommitTreeCore(tree, kind);", StringComparison.Ordinal));
            int direct = commit.IndexOf("ParsekScenario.FlushRecordedShipDamage(\"CommitRecordingDirect\");", StringComparison.Ordinal);
            Assert.True(direct >= 0 && direct < commit.IndexOf("RecordingStore.AddCommittedInternal(rec);", StringComparison.Ordinal));
            Assert.Contains("FlushRecordedShipDamage(\"save\");", Code("Controllers", "ParsekScenario.cs"));

            // Stock raises the break without a force for every joint it takes down on purpose.
            string live = Code("Controllers", "RecordedShipLosses.cs");
            Assert.Contains("if (joint != null && breakForce > 0f)", live);
            int ending = live.IndexOf("internal void NoteVesselEnding(Vessel v)", StringComparison.Ordinal);
            Assert.True(ending >= 0 && live.IndexOf("NoteDamagedShipEnding(v, ut);", ending, StringComparison.Ordinal) > ending);
        }
    }
}
