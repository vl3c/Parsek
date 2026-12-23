using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;
using G = Parsek.Tests.Generators.SaveWriterDriver;
using V1 = Parsek.Tests.FormatGoldenV1Tests;

namespace Parsek.Tests
{
    /// <summary>
    /// The one-shot writer of <c>Fixtures/FormatGolden/v5/</c>, a race save that has shared twice
    /// (multiplayer R3E-04). Skipped unless <c>PARSEK_WRITE_FORMAT_GOLDEN=v5</c>; the folder is frozen
    /// once written.
    /// </summary>
    [Collection("Sequential")]
    public class FormatGoldenRaceExchangeGeneratorTests : IDisposable
    {
        private readonly string staging =
            Path.Combine(Path.GetTempPath(), "parsek-format-golden-" + Guid.NewGuid().ToString("N"));
        private readonly GameScenes originalScene = HighLogic.LoadedScene;

        public FormatGoldenRaceExchangeGeneratorTests()
        {
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            G.ResetAllStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            G.ResetAllStores();
            HighLogic.LoadedScene = originalScene;
            try { Directory.Delete(staging, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        internal sealed class WriteFormatGoldenV5FactAttribute : FactAttribute
        {
            public WriteFormatGoldenV5FactAttribute()
            {
                if (Environment.GetEnvironmentVariable(FormatGolden.WriteEnvVar) != "v5")
                    Skip = "set " + FormatGolden.WriteEnvVar + "=v5 to write Fixtures/FormatGolden/v5 "
                           + "(frozen once written; a format bump adds a new vN folder instead)";
            }
        }

        [Trait("Category", "Manual")]
        [WriteFormatGoldenV5Fact]
        public void WriteV5()
        {
            Directory.CreateDirectory(staging);
            RecordingPaths.SaveRootOverrideForTesting = staging;
            RaceCreatePlan plan = FormatGoldenRaceGeneratorTests.Plan();
            FormatGoldenRaceGeneratorTests.WriteRaceFiles(staging, plan);

            // No Re-Fly is open and none can be started: a share waits for the first, and the second
            // needs a quicksave of its own.
            ParsekScenario scenario = G.BuildState();
            scenario.ActiveReFlySessionMarker = null;
            scenario.ActiveMergeJournal = null;
            scenario.RewindPoints.Clear();
            GiveLook(G.DebrisId, "Golden Lander Debris");
            ParsekScenario.SetInstanceForTesting(scenario);
            var memory = new SyncMemory();
            var source = new RaceExportSource(memory.Files, PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false);
            var clock = new FakeClock(new DateTime(2026, 12, 22, 18, 0, 0, DateTimeKind.Utc));
            G.RunSaveWriters(scenario);
            Share(plan, source, memory, clock);

            RecordingTree layout = G.BuildLayoutTree();
            TreeCommitService.CommitTree(layout);
            MissionStore.EnsureDefaultsForTrees(new[] { layout });
            Recording probe = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == G.LayoutProbeId);
            probe.Points = G.LayoutProbeFlatPoints();
            probe.MarkFilesDirty();
            GiveLook(G.LayoutProbeId, "Golden Probe");
            ConfigNode parsek = G.RunSaveWriters(scenario);
            clock.AdvanceReal(TimeSpan.FromMinutes(90));
            Share(plan, source, memory, clock);

            FormatGoldenV1GeneratorTests.WriteSave(staging, parsek, FormatGoldenRaceGeneratorTests.MarkNode(plan.Link));
            File.WriteAllText(Path.Combine(staging, FormatGolden.ManifestFileName), FormatGolden.BuildManifestText(SaveFormat.All));

            // The shared folder as the copy-out leaves it (design 4.1).
            string race = Path.Combine(staging, "Parsek", "Race"), shared = Path.Combine(staging, "shared");
            string player = Path.Combine(shared, "players", plan.Link.PlayerId);
            Directory.CreateDirectory(shared);
            File.Copy(Path.Combine(race, "race.cfg"), Path.Combine(shared, "race.cfg"));
            foreach (string part in new[] { "standings", "payload" })
                FormatGolden.CopyTree(Path.Combine(race, "own", part), Path.Combine(player, part));
            File.Copy(Path.Combine(race, "own", "player.cfg"), Path.Combine(player, "player.cfg"));
            FormatGoldenV1GeneratorTests.Freeze(staging, 5);
        }

        /// <summary>The generated flight has no snapshot, and a flight without a look is not shared.</summary>
        private static void GiveLook(string id, string name)
        {
            Recording rec = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == id);
            rec.GhostVisualSnapshot = VesselSnapshotBuilder.ProbeShip(name, 3500000u).Build();
            rec.MarkFilesDirty();
        }

        private void Share(RaceCreatePlan plan, RaceExportSource source, SyncMemory memory, FakeClock clock)
        {
            EffectiveState.ResetCachesForTesting();
            RaceSession session = RaceSession.Open(plan.Link, RaceFolder.ForSave(staging));
            session.Sync.OnSessionStart(source, clock, null, new SyncInputs
            {
                PlayerId = plan.Link.PlayerId, RaceFormat = session.Manifest.RaceFormat, Memory = memory,
                Look = new StandingLook { DisplayName = session.DisplayName, Look = session.Look, SiteSlot = plan.Link.SiteSlot },
                LastStandingDigest = session.Local.LastStandingDigest,
            });
            while (session.Sync.Step()) { }
        }
    }

    /// <summary>
    /// Loads a race save that has shared twice, and its shared folder (<c>Fixtures/FormatGolden/v5/</c>),
    /// through the production readers. A red cell means that a race under way no longer reads on a later
    /// build, on the player's own PC or on a rival's; fix the reader, never the golden.
    /// </summary>
    [Collection("Sequential")]
    public class FormatGoldenRaceExchangeTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly GameScenes originalScene = HighLogic.LoadedScene;
        private readonly string saveDir =
            Path.Combine(Path.GetTempPath(), "parsek-golden-v5-" + Guid.NewGuid().ToString("N"));
        private readonly string race;
        private readonly RaceLink link;

        public FormatGoldenRaceExchangeTests()
        {
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            G.ResetAllStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = logLines.Add;
            Directory.CreateDirectory(saveDir);
            V1.StageFrom(5, "", saveDir);
            race = Path.Combine(saveDir, "Parsek", "Race");
            ConfigNode root = ConfigNode.Load(Path.Combine(saveDir, "persistent.sfs"));
            string reason;
            Assert.True(RaceLinkCodec.TryRead(ScenarioNodeLookup.FindInGameNode(root.GetNode("GAME"), RaceFormat.ScenarioModuleName),
                out link, out reason), reason);
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            G.ResetAllStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            HighLogic.LoadedScene = originalScene;
            try { Directory.Delete(saveDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private string PlayerDir => Path.Combine(saveDir, "shared", "players", link.PlayerId);

        private Standing Read(int seq)
        {
            Standing standing;
            string reason;
            Assert.True(StandingCodec.TryRead(File.ReadAllBytes(Path.Combine(PlayerDir, "standings", RaceFileNames.Standing(seq))),
                out standing, out reason), reason);
            return standing;
        }

        private byte[] Payload(string name, string hash, string proof)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(PlayerDir, "payload", name));
            Assert.Equal(hash, RaceHash.Name64(bytes));
            Assert.Equal(proof, RaceHash.Proof256(bytes));
            return bytes;
        }

        private static ConfigNode TreeFile(byte[] bytes)
        {
            ConfigNode file;
            string reason;
            Assert.True(RaceCfgText.TryParse(bytes, StandingCodec.MaxLines, out file, out reason), reason);
            return file;
        }

        [Fact]
        public void TheManifest_NamesEveryFormat()
        {
            Dictionary<string, int> manifest = FormatGolden.ReadManifest(Path.Combine(saveDir, FormatGolden.ManifestFileName));
            Assert.Equal(1, manifest["race-exchange"]);
            Assert.Equal(1, manifest["race-link"]);
            Assert.Equal(2, manifest["recording-format"]);
        }

        [Fact]
        public void TheOwnMirror_IsAWholeChain()
        {
            OwnMirrorState mirror = OwnMirror.Scan(RaceFolder.ForSave(saveDir), link.PlayerId);
            Assert.Null(mirror.ListReason);
            Assert.Equal(new[] { 1, 2 }, mirror.Standings.Keys);
            Assert.Equal(0, mirror.ChainBrokenAt);
            Assert.Equal(0, mirror.Gaps);
            Assert.Empty(mirror.Ignored);
            Assert.Empty(mirror.Refused);
            Assert.Equal(mirror.Standings[1], mirror.Latest.PrevHash);
            Assert.Equal(new DateTime(2026, 12, 22, 19, 30, 0, DateTimeKind.Utc), mirror.Latest.ExportedRealTime);
            Assert.Null(mirror.Latest.ShareNote);
        }

        [Fact]
        public void EveryStanding_ReadsWithWhatItShares()
        {
            Standing first = Read(1), second = Read(2);
            Assert.Equal(RaceFormat.Classify(1, RaceFormat.Current), first.FormatClass);
            Assert.Equal("Vera 2 0", second.Look.DisplayName + " " + second.Look.Look + " " + second.Look.SiteSlot);
            Assert.Equal(new[] { G.LanderTreeId, G.RoverTreeId }, first.Trees.Select(t => t.Id));
            Assert.Equal(new[] { G.LanderTreeId, G.RoverTreeId, G.LayoutTreeId }, second.Trees.Select(t => t.Id));
            // The upper stage was flown again: only the flight that replaced it is shared.
            Assert.Equal(new[] { G.RootId, G.DebrisId, G.ReflyId, G.RoverId }, first.Recordings.Select(r => r.Id));
            Assert.Equal(new[] { G.LayoutRootId, G.LayoutProbeId },
                second.Recordings.Select(r => r.Id).Except(first.Recordings.Select(r => r.Id)));
            Assert.Equal(G.LanderMissionName, second.MissionNames[G.LanderTreeId]);
            Assert.Equal(G.RoverDecisionName, second.VesselNames[G.RoverId]);
            Assert.Equal(second.Recordings.Max(r => r.EndUT), second.FrontierUT);
            Assert.All(second.Recordings, r => Assert.True(r.EndUT > r.StartUT && r.FormatVersion == 2 && r.SchemaGeneration == 4));
        }

        /// <summary>As a rival's game takes them: the proof of each file from the file above it, then the flight.</summary>
        [Fact]
        public void EveryFileOfTheStandings_ProvesItself_AndPlays()
        {
            int flights = 0;
            foreach (Standing standing in new[] { Read(1), Read(2) })
            {
                foreach (StandingTree tree in standing.Trees)
                {
                    ConfigNode file = TreeFile(Payload(Path.Combine("trees", RaceFileNames.Payload(tree.Id, tree.Hash, ".cfg")), tree.Hash, tree.Proof));
                    RecordingTree loaded = RecordingTree.Load(file.GetNode("RECORDING_TREE"));
                    StandingRecording[] rows = standing.Recordings.Where(r => r.TreeId == tree.Id).ToArray();
                    ConfigNode[] proofs = file.GetNode("PROOFS").GetNodes("P");
                    Assert.Equal(rows.Select(r => r.Id), proofs.Select(p => p.GetValue("id")));
                    Assert.Equal(rows.Select(r => r.Id), loaded.Recordings.Keys.OrderBy(k => k, StringComparer.Ordinal));
                    for (int i = 0; i < rows.Length; i++)
                    {
                        string prec = RaceFileNames.Payload(rows[i].Id, rows[i].Prec, ".prec");
                        string ghost = RaceFileNames.Payload(rows[i].Id, rows[i].Ghost, "_ghost.craft");
                        Payload(prec, rows[i].Prec, proofs[i].GetValue("prec"));
                        Payload(ghost, rows[i].Ghost, proofs[i].GetValue("ghost"));
                        string reason = PublicPayloadRoundTripTests.Load(
                            new RivalFlight(PublicPayloadRoundTripTests.HeaderOf(loaded.Recordings[rows[i].Id])), new RivalPayloadPaths
                            {
                                TrajectoryPath = Path.Combine(PlayerDir, "payload", prec),
                                GhostPath = Path.Combine(PlayerDir, "payload", ghost),
                            });
                        Assert.True(reason == null, prec + ": " + reason);
                        flights++;
                    }
                }
            }
            Assert.Equal(10, flights);
        }

        [Fact]
        public void TheSharedFolder_HoldsTheOwnFiles_AndNoOther()
        {
            Func<string, string[]> files = root => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Select(p => p.Substring(root.Length + 1).Replace('\\', '/') + " " + FormatGolden.Sha256(p))
                .Where(l => !l.StartsWith("index.cfg ")).OrderBy(l => l, StringComparer.Ordinal).ToArray();
            string[] own = files(Path.Combine(race, "own"));
            Assert.Equal(own, files(PlayerDir));
            // Two standings, the join record, two files for each of six flights and three trees.
            Assert.Equal(18, own.Length);
            Assert.Equal(File.ReadAllBytes(Path.Combine(race, "race.cfg")), File.ReadAllBytes(Path.Combine(saveDir, "shared", "race.cfg")));
        }

        [Fact]
        public void TheIndex_KnowsEveryPayloadFile_AndTheSettingsTheLastDigest()
        {
            var index = new OwnMirrorIndex();
            string reason;
            Assert.True(index.TryRead(File.ReadAllBytes(Path.Combine(race, "own", "index.cfg")), out reason), reason);
            Assert.Equal(12, index.Count);
            RaceSession session = RaceSession.Open(link, RaceFolder.ForSave(saveDir));
            Assert.DoesNotContain(logLines, l => l.Contains("not used"));
            Assert.True(RaceHash.IsProof256(session.Local.LastStandingDigest));
        }

        [Fact]
        public void NothingPrivate_IsInTheSharedFolder()
        {
            string[] kerbals = PublicPayloadFixtures.Kerbals(saveDir).Concat(new[] { "Kerman", "Jedlong" }).ToArray();
            int read = 0;
            foreach (string path in Directory.GetFiles(Path.Combine(saveDir, "shared"), "*", SearchOption.AllDirectories))
            {
                byte[] bytes = File.ReadAllBytes(path);
                if (path.EndsWith("_ghost.craft"))
                {
                    SnapshotSidecarProbe probe;
                    Assert.True(SnapshotSidecarCodec.TryReadVerifiedPayload(path, out bytes, out probe), probe.FailureReason);
                }
                else if (path.EndsWith(".prec"))
                {
                    TrajectorySidecarProbe probe;
                    var flight = new RecordingTrajectoryPayload();
                    Assert.True(TrajectorySidecarBinary.TryProbe(path, out probe));
                    TrajectorySidecarBinary.Decode(path, probe, flight);
                    Assert.All(flight.Points, p => Assert.True(p.funds == 0 && p.science == 0 && p.reputation == 0));
                    continue;
                }
                string text = Encoding.UTF8.GetString(bytes);
                Assert.DoesNotContain(kerbals, k => text.Contains(k));
                Assert.DoesNotContain("saveFolder", text);
                read++;
            }
            Assert.Equal(13, read);
        }

        [Fact]
        public void TheParsekNodeLoads()
        {
            V1.LoadSave(saveDir, V1.ScenarioOf(saveDir), G.SaveUT);
            Assert.Equal(3, RecordingStore.CommittedTrees.Count);
            Assert.All(RecordingStore.CommittedRecordings, r => Assert.False(r.SidecarLoadFailed, r.RecordingId));
        }
    }
}
