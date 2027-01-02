using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The shared-folder builder (multiplayer T-16): what it builds reads back whole through the readers a
    /// rival's game has, and each fault does the damage it is named after and no other.
    /// </summary>
    [Collection("Sequential")]
    public partial class RaceFolderBuilderTests : IDisposable
    {
        private readonly string temp = Path.Combine(Path.GetTempPath(), "parsek-race-builder-" + Guid.NewGuid().ToString("N"));

        public RaceFolderBuilderTests()
        {
            Reset();
            Directory.CreateDirectory(temp);
        }

        public void Dispose()
        {
            Reset();
            Directory.Delete(temp, true);
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            RaceFreeze.ResetForTesting();
            RaceGate.Clear(out _);
        }

        /// <summary>Ana has shared three times, two missions of three flights in all; Bo twice.</summary>
        private static RaceFolderBuilder TwoPlayers()
        {
            var race = new RaceFolderBuilder();
            race.Player("Ana")
                .Fly(RaceFolderBuilder.Flight("a1", 100, 150, "Hopper")).Share("2026-12-22T18:30:00Z")
                .Fly(RaceFolderBuilder.Flight("a2", 200, 260, "Lander"), RaceFolderBuilder.Flight("a3", 210, 250)).Share("2026-12-22T19:00:00Z")
                .Fly(RaceFolderBuilder.Flight("a4", 300, 400, "Orbiter").WithTerminalOrbit("Kerbin", 700000, 0.01, 0, 0, 0, 0, 400))
                .Share("2026-12-22T19:30:00Z");
            race.Player("Bo")
                .Fly(RaceFolderBuilder.Flight("b1", 90, 120)).Share("2026-12-22T18:40:00Z")
                .Fly(RaceFolderBuilder.Flight("b2", 130, 170)).Share("2026-12-22T18:50:00Z");
            return race;
        }

        private static InMemoryRaceFolder Written(RaceFolderBuilder race)
        {
            var folder = new InMemoryRaceFolder();
            race.WriteTo(folder);
            return folder;
        }

        // ------------------------------------------------------------------ a rival's game over the folder

        private static T Read<T>(InMemoryRaceFolder folder, string path, Func<ConfigNode, T> read)
        {
            ConfigNode node;
            string reason;
            Assert.True(RaceCfgText.TryParse(folder.Files[path], out node, out reason), path + ": " + reason);
            return read(node);
        }

        private static Standing StandingOf(InMemoryRaceFolder folder, RacePlayerBuilder player, int seq)
        {
            Standing standing;
            string reason;
            Assert.True(StandingCodec.TryRead(folder.Files["players/" + player.Id + "/standings/" + RaceFileNames.Standing(seq)],
                out standing, out reason), reason);
            return standing;
        }

        /// <summary>
        /// What the readers of this build say of one player: the newest standing that reads, the newest whose
        /// files are all there, then every fault, each under the number or the file it is about. What a rival's
        /// game makes of it is <see cref="RaceSyncImportTests.Expected"/>.
        /// </summary>
        private string Verdict(InMemoryRaceFolder folder, RacePlayerBuilder player)
        {
            string home = "players/" + player.Id + "/";
            var faults = new List<string>();
            foreach (string refused in RacePlayerFolders.Read(folder, InMemoryRaceFolder.RaceId).Refused.Where(r => r.StartsWith(player.Id)))
                faults.Add("player.cfg:" + refused.Split(':')[1]);
            // The scan reads the own mirror, which has the same layout.
            var asOwn = new InMemoryRaceFolder();
            foreach (KeyValuePair<string, byte[]> file in folder.Files.Where(f => f.Key.StartsWith(home + "standings/")))
                asOwn.Files["own/" + file.Key.Substring(home.Length)] = file.Value;
            OwnMirrorState scan = OwnMirror.Scan(asOwn, player.Id);
            if (scan.ListReason != null)
                faults.Add(scan.ListReason);
            faults.AddRange(scan.Refused);
            faults.AddRange(scan.Ignored);
            if (scan.ChainBrokenAt != 0)
                faults.Add("chain-broken:" + scan.ChainBrokenAt);
            if (scan.Gaps != 0)
                faults.Add("gaps:" + scan.Gaps);
            if (scan.Latest != null && scan.Latest.FormatClass == RaceFormatClass.Newer)
                faults.Add(RaceLinkCodec.ReasonFormatNewer);
            int complete = 0;
            foreach (int seq in scan.Standings.Keys)
            {
                List<string> files = FileFaults(folder, home, StandingOf(folder, player, seq));
                if (!files.Exists(f => f.EndsWith(RaceReadReasons.NotFound)))
                    complete = seq;
                if (seq == scan.Latest.Seq)
                    faults.AddRange(files);
            }
            return (scan.Latest?.Seq ?? 0) + "/" + complete + string.Concat(faults.Select(f => " " + f));
        }

        private List<string> FileFaults(InMemoryRaceFolder folder, string home, Standing s)
        {
            var faults = new List<string>();
            foreach (StandingTree tree in s.Trees)
            {
                byte[] bytes;
                ConfigNode file;
                string reason;
                if (!folder.TryRead(home + "payload/trees/" + RaceFileNames.Payload(tree.Id, tree.Hash, ".cfg"), StandingCodec.MaxBytes, out bytes, out reason))
                    faults.Add(tree.Id + ".cfg:" + reason);
                else if (RaceHash.Proof256(bytes) != tree.Proof)
                    faults.Add(tree.Id + ".cfg:proof");
                else
                {
                    Assert.True(RaceCfgText.TryParse(bytes, StandingCodec.MaxLines, out file, out reason), reason);
                    RecordingTree loaded = RecordingTree.Load(file.GetNode("RECORDING_TREE"));
                    foreach (StandingRecording rec in s.Recordings.Where(r => r.TreeId == tree.Id))
                    {
                        if (!loaded.Recordings.ContainsKey(rec.Id))
                        {
                            faults.Add(rec.Id + ":not-in-tree");
                            continue;
                        }
                        ConfigNode proofs = file.GetNode("PROOFS")?.GetNodes("P").Single(p => p.GetValue("id") == rec.Id) ?? new ConfigNode();
                        string fault = FlightFault(folder, home, rec, loaded.Recordings[rec.Id], proofs);
                        if (fault != null)
                            faults.Add(rec.Id + fault);
                    }
                }
            }
            return faults;
        }

        private string FlightFault(InMemoryRaceFolder folder, string home, StandingRecording rec, Recording header, ConfigNode proofs)
        {
            var paths = new RivalPayloadPaths { TrajectoryPath = Path.Combine(temp, "x.prec"), GhostPath = Path.Combine(temp, "x_ghost.craft") };
            foreach (bool trajectory in new[] { true, false })
            {
                string suffix = trajectory ? ".prec" : "_ghost.craft", reason;
                byte[] bytes;
                if (!folder.TryRead(home + "payload/" + RaceFileNames.Payload(rec.Id, trajectory ? rec.Prec : rec.Ghost, suffix),
                        trajectory ? TrajectorySidecarV2.MaxBodyBytes : SnapshotSidecarCodec.MaxPayloadBytes, out bytes, out reason))
                    return suffix + ":" + reason;
                if (RaceHash.Proof256(bytes) != proofs.GetValue(trajectory ? "prec" : "ghost"))
                    return suffix + ":proof";
                File.WriteAllBytes(trajectory ? paths.TrajectoryPath : paths.GhostPath, bytes);
            }
            string refused = PublicPayloadRoundTripTests.Load(new RivalFlight(PublicPayloadRoundTripTests.HeaderOf(header)), paths);
            return refused != null ? ":" + refused : null;
        }

        // ------------------------------------------------------------------ a race without a fault

        [Fact]
        public void AFolder_ReadsBackWhole_AndEveryFlightPlays()
        {
            RaceFolderBuilder race = TwoPlayers().EndsAt("2027-01-31T20:00:00Z").NoRetakes();
            InMemoryRaceFolder folder = Written(race);
            RaceManifest manifest = Read(folder, "race.cfg", node =>
            {
                RaceManifest read;
                string reason;
                Assert.True(RaceManifestCodec.TryReadRace(node, out read, out reason), reason);
                return read;
            });
            Assert.True(manifest.NoRetakes);
            Assert.Equal(new DateTime(2027, 1, 31, 20, 0, 0, DateTimeKind.Utc), manifest.EndRealTime);
            // What a new player's setup reads it with.
            RaceJoinView view;
            string refused;
            Assert.True(RaceJoinView.TryRead(folder, out view, out refused), refused);

            RacePlayerFolders players = RacePlayerFolders.Read(folder, manifest.RaceId);
            Assert.Equal("Ana 0 0|Bo 1 1", string.Join("|", RaceSlots.OrderPlayers(players.Players)
                .Select(p => p.DisplayName + " " + p.Look + " " + p.SiteSlot)));
            Assert.All(players.Players, p => Assert.True(p.HasShared));
            Assert.Equal("3/3", Verdict(folder, race.Players[0]));
            Assert.Equal("2/2", Verdict(folder, race.Players[1]));

            Standing newest = StandingOf(folder, race.Players[0], 3);
            Assert.Equal(new[] { "a1", "a2", "a3", "a4" }, newest.Recordings.Select(r => r.Id));
            Assert.Equal(new[] { "tree-a1", "tree-a2", "tree-a4" }, newest.Trees.Select(t => t.Id));
            Assert.Equal(new DateTime(2026, 12, 22, 19, 30, 0, DateTimeKind.Utc), newest.ExportedRealTime);
            Assert.Equal("Lander 200 260", newest.VesselNames["a2"] + " " + newest.Recordings[1].StartUT + " " + newest.Recordings[1].EndUT);
            Assert.Equal(400, newest.FrontierUT);
            Assert.All(newest.Recordings, r => Assert.Equal(RaceFormat.RecordingLayout, r.FormatVersion));
        }

        [Fact]
        public void AHistory_IsOneChain_OfWhatThePlayerSharedAtEachTime()
        {
            var race = new RaceFolderBuilder();
            RacePlayerBuilder ana = race.Player("Ana").Fly(RaceFolderBuilder.Flight("a1", 100, 150)).Share("2026-12-22T18:30:00Z")
                .Says(s => s.Recordings[0].Tools.Add(new StandingMark { MarkKind = "cheat", Detail = "infinite-fuel", UT = 120 }))
                .Fly(RaceFolderBuilder.Flight("a2", 200, 260)).Share("2026-12-22T19:00:00Z");
            string first = ana.Newest.Recordings[0].Prec;
            // Flown on, by a clock that was set back.
            ana.Fly(RaceFolderBuilder.Flight("a1", 100, 190)).Share("2026-12-20T12:00:00Z").TakeBack("a2");
            ana.Look.DisplayName = "Ana II";
            ana.Share("2026-12-22T21:00:00Z");
            InMemoryRaceFolder folder = Written(race);
            Assert.Equal("4/4", Verdict(folder, ana));
            Standing[] all = Enumerable.Range(1, 4).Select(seq => StandingOf(folder, ana, seq)).ToArray();
            Assert.Equal("a1|a1 a2|a1 a2|a1", string.Join("|", all.Select(s => string.Join(" ", s.Recordings.Select(r => r.Id)))));
            Assert.Equal("cheat infinite-fuel 120", string.Join(" ", all[0].Recordings[0].Tools.Select(t => t.MarkKind + " " + t.Detail + " " + t.UT)));
            Assert.Equal(first, all[1].Recordings[0].Prec);
            Assert.NotEqual(first, all[2].Recordings[0].Prec);
            Assert.True(all[2].ExportedRealTime < all[1].ExportedRealTime);
            Assert.Equal("Ana Ana II", all[2].Look.DisplayName + " " + all[3].Look.DisplayName);
            // Who joins sees him by the name he has now.
            Assert.Equal("Ana II", RacePlayerFolders.Read(folder, InMemoryRaceFolder.RaceId).Players.Single().DisplayName);
        }

        [Fact]
        public void TheSameCalls_GiveTheSameBytes_InEveryCultureAndFolder()
        {
            SortedDictionary<string, byte[]> files = TwoPlayers().Files();
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            var disk = new RaceFolder(Path.Combine(temp, "shared"));
            try
            {
                TwoPlayers().WriteTo(disk);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
            string root = Path.Combine(temp, "shared") + Path.DirectorySeparatorChar;
            string[] there = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Select(p => p.Substring(root.Length).Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Assert.Equal(files.Keys, there);
            Assert.All(there, path => Assert.Equal(RaceHash.Proof256(files[path]), RaceHash.Proof256(File.ReadAllBytes(root + path))));
        }

        [Fact]
        public void TheExport_LeavesTheTestsOwnStateAsItWas()
        {
            RecordingPaths.SaveRootOverrideForTesting = temp;
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = lines.Add;
            RacePlayerBuilder ana = TwoPlayers().Players[0];
            Assert.Empty(lines);
            Assert.Equal(temp, RecordingPaths.SaveRootOverrideForTesting);
            RecordingPaths.SaveRootOverrideForTesting = null;
            Assert.Empty(RecordingStore.CommittedRecordings);
            Assert.Empty(RecordingStore.CommittedTrees);
            Assert.Contains("Unchanged", Assert.Throws<InvalidOperationException>(() => ana.Share("2026-12-22T20:00:00Z")).Message);

            // The export would share the test's own flights as Ana's.
            RecordingStore.AddCommittedInternal(new Recording { RecordingId = "mine" });
            ana.Fly(RaceFolderBuilder.Flight("a5", 500, 510));
            Assert.Throws<InvalidOperationException>(() => ana.Share("2026-12-22T20:00:00Z"));
            Assert.Equal("mine", Assert.Single(RecordingStore.CommittedRecordings).RecordingId);
        }

        // ------------------------------------------------------------------ the race and who is in it

        [Fact]
        public void ATestGame_IsMarkedInTheFile_AndTheFileReads()
        {
            RaceManifest read = null;
            string reason;
            Func<RaceFolderBuilder, bool> mark = race => Read(Written(race), "race.cfg", node =>
            {
                Assert.True(RaceManifestCodec.TryReadRace(node, out read, out reason), reason);
                return read.TestGame;
            });
            Assert.False(mark(new RaceFolderBuilder()));
            Assert.True(mark(new RaceFolderBuilder().TestGame()));
        }

        [Fact]
        public void ADeletedRaceFile_LeavesThePlayers()
        {
            RaceFolderBuilder race = TwoPlayers();
            InMemoryRaceFolder folder = Written(race);
            byte[] honest = folder.Files["race.cfg"];
            race.WithoutRaceFile().WriteTo(folder);
            string reason;
            Assert.False(folder.TryRead("race.cfg", RaceCfgText.MaxBytes, out _, out reason));
            Assert.Equal(RaceReadReasons.NotFound, reason);
            Assert.Equal("3/3", Verdict(folder, race.Players[0]));
            race.WithoutRaceFile(false).WriteTo(folder);
            Assert.Equal(honest, folder.Files["race.cfg"]);
        }

        [Fact]
        public void TwoWhoJoinedTogether_AndAFifthWhoseRecordIsLate()
        {
            var race = new RaceFolderBuilder();
            foreach (string name in new[] { "Ana", "Bo", "Cy", "Dan" })
                race.Player(name, site: name == "Cy" ? 1 : (int?)null)
                    .Fly(RaceFolderBuilder.Flight("f-" + name, 100, 150)).Share("2026-12-22T19:00:00Z");
            race.Player("Eve", joined: "2026-12-22T17:56:00Z");
            List<PlayerManifest> read = RacePlayerFolders.Read(Written(race), InMemoryRaceFolder.RaceId).Players, ignored;
            Assert.Equal("Eve", RaceSlots.OrderPlayers(read)[0].DisplayName);
            List<PlayerManifest> seated = RaceSlots.RacePlayers(read, out ignored);
            Assert.Equal("Ana Bo Cy Dan", string.Join(" ", seated.Select(p => p.DisplayName)));
            Assert.Equal("Eve", Assert.Single(ignored).DisplayName);
            RaceClash clash = RaceSlots.ResolveClashes(seated, race.Players[2].Id, true);
            Assert.Equal(race.Players[1].Id, clash.SameSiteAs);
            Assert.True(clash.LaterAtSite);
        }

        // ------------------------------------------------------------------ the faults

        private const string Trajectory = "a4.prec:", Ghost = "a4_ghost.craft:", Tree = "tree-a4.cfg:";

        /// <summary>
        /// What today's readers make of Ana's folder with the fault: newest standing that reads / newest that
        /// is all there, then the reasons. A row that says no more than a whole folder does is a fault
        /// that waits for its reader; its own cell below has its shape.
        /// </summary>
        private static readonly Dictionary<RaceFault, string> Expected = new Dictionary<RaceFault, string>
        {
            { RaceFault.HalfSynced, "2/2 000003.pstd:still-arriving" },
            { RaceFault.FilesNotArrived, "3/2 " + Tree + "not-found" },
            { RaceFault.MissingPayload, "3/2 " + Trajectory + "not-found" },
            { RaceFault.Placeholder, "3/3" },
            { RaceFault.SeqGap, "4/4" },
            { RaceFault.BrokenChain, "3/3 chain-broken:3" },
            { RaceFault.PrunedMiddle, "3/3 gaps:1" },
            { RaceFault.DeletedLatest, "2/2" },
            { RaceFault.Renumbered, "2/2 000004.pstd:other-seq" },
            { RaceFault.EditedOlder, "3/3 chain-broken:3" },
            { RaceFault.EditedNewest, "3/3" },
            { RaceFault.EditedUnproven, "2/2 000003.pstd:still-arriving" },
            { RaceFault.TwoMachines, "3/3" },
            { RaceFault.FutureStamp, "3/3" },
            { RaceFault.StrayNumber, "3/3 999999999.pstd:seq-too-high" },
            { RaceFault.OtherPlayer, "2/2 000003.pstd:other-player" },
            { RaceFault.NewerRaceFormat, "3/3 format-newer" },
            { RaceFault.NewerRecording, "3/3 a4:newer-format" },
            { RaceFault.UnsafeId, "2/2 000003.pstd:unsafe-id:id" },
            { RaceFault.NulId, "2/2 000003.pstd:unsafe-id:id" },
            { RaceFault.ConId, "2/2 000003.pstd:unsafe-id:id" },
            { RaceFault.CapitalHash, "2/2 000003.pstd:bad-value:prec" },
            { RaceFault.DuplicateRow, "2/2 000003.pstd:duplicate:REC" },
            { RaceFault.TooManyRows, "2/2 000003.pstd:too-many-rows" },
            { RaceFault.NaNInStanding, "2/2 000003.pstd:bad-number:endUT" },
            { RaceFault.InfinityInStanding, "2/2 000003.pstd:bad-number:endUT" },
            { RaceFault.NameWithTags, "3/3" },
            { RaceFault.NameWithLineFeed, "2/2 000003.pstd:bad-line:#" },
            { RaceFault.HalfJoinRecord, "3/3 player.cfg:truncated" },
            { RaceFault.NaNInTree, "3/3 a4:bad-number" },
            { RaceFault.InfinityInTree, "3/3" }, // R3W-03's header check, which is not here yet
            { RaceFault.NaNInTrajectory, "3/3 a4:bad-number" },
            { RaceFault.InfinityInTrajectory, "3/3 a4:bad-number" },
            { RaceFault.DamagedTree, "3/3 " + Tree + "proof" },
            { RaceFault.DamagedGhost, "3/3 " + Ghost + "proof" },
            { RaceFault.GhostUnpacksPastItsLength, "3/3 a4:unreadable" },
            { RaceFault.TrajectoryUnpacksPastTheLimit, "3/3 a4:too-large" },
            { RaceFault.TooLargeStanding, "2/2 000003.pstd:too-large" },
            { RaceFault.TooLargeGhost, "3/3 " + Ghost + "too-large" },
            { RaceFault.ConflictCopies, "3/3 000003 (1).pstd:conflict-copy 000003 (Ana's conflicted copy 2026-12-22).pstd:conflict-copy"
                + " 000003-conflict-20261222-200000.pstd:conflict-copy" },
            { RaceFault.TooManyFiles, "0/0 too-many-entries" },
            { RaceFault.EmptyJoinRecord, "3/3 player.cfg:empty" },
            { RaceFault.StandingNotText, "2/2 000003.pstd:not-text" },
            { RaceFault.TooManyLines, "2/2 000003.pstd:too-many-lines" },
            { RaceFault.TooDeep, "2/2 000003.pstd:too-deep" },
            { RaceFault.OlderRaceFormat, "2/2 000003.pstd:format-older" },
            { RaceFault.NoPlayerId, "2/2 000003.pstd:missing:playerId" },
            { RaceFault.OlderRecording, "3/3" },
            { RaceFault.WrongTree, "3/3" },
            { RaceFault.NoProofs, "3/3 a4.prec:proof" },
            { RaceFault.NotInTree, "3/3 a4:not-in-tree" },
            { RaceFault.TwiceInTree, "3/3" },
            { RaceFault.EndsBeforeItBegins, "3/3" },
            { RaceFault.OrbitOfNoShape, "3/3 a4:bad-number" },
            { RaceFault.UnknownBody, "3/3" },
            { RaceFault.WrongRecording, "3/3 a4:wrong-recording" },
            { RaceFault.EmptyTrajectory, "3/3 a4:empty" },
            { RaceFault.TooMuchWork, "3/3 a4:too-much-work" },
            { RaceFault.GhostWithoutParts, "3/3 a4:no-parts" },
        };

        public static IEnumerable<object[]> EveryFault()
        {
            return Enum.GetNames(typeof(RaceFault)).Select(name => new object[] { name });
        }

        [Theory]
        [MemberData(nameof(EveryFault))]
        public void AFault_IsWhatTheReadersSay_OfThatPlayerAlone_UntilItIsRepaired(string name)
        {
            var fault = (RaceFault)Enum.Parse(typeof(RaceFault), name);
            RaceFolderBuilder race = TwoPlayers();
            InMemoryRaceFolder folder = Written(race);
            var honest = new Dictionary<string, byte[]>(folder.Files);
            race.Players[0].With(fault);
            race.WriteTo(folder);
            string verdict = Regex.Replace(Verdict(folder, race.Players[0]), "bad-line:[0-9]+", "bad-line:#");
            Assert.True(Expected.ContainsKey(fault), "no row for " + fault + ": " + verdict);
            Assert.Equal(Expected[fault], verdict);
            Assert.Equal("2/2", Verdict(folder, race.Players[1]));

            race.Players[0].Repair();
            race.WriteTo(folder);
            Assert.Equal(honest.Keys.OrderBy(k => k, StringComparer.Ordinal), folder.Files.Keys.OrderBy(k => k, StringComparer.Ordinal));
            Assert.All(honest, file => Assert.True(file.Value.SequenceEqual(folder.Files[file.Key]), file.Key));
        }

        /// <summary>Where the readers declare why they refuse a file of another player. </summary>
        private static readonly Type[] ReasonTables =
        {
            typeof(RaceReadReasons), typeof(RaceCfgText), typeof(RaceLinkCodec), typeof(StandingCodec), typeof(OwnMirror),
            typeof(RivalStandingCheck), typeof(RivalFlightLoader),
        };

        /// <summary>Reasons that no content of a shared folder can cause.</summary>
        private static readonly string[] NotOfTheContent =
        {
            RaceReadReasons.NoRoot, // there is no folder
            RaceReadReasons.UnsafePath, // an unsafe id is refused before a path is made of it
            RaceReadReasons.AlreadyExists, RaceReadReasons.CannotDelete, RaceReadReasons.FrozenPrefix, // writing
            RaceReadReasons.IoPrefix, // the disk
            RaceReadReasons.Offline, RaceReadReasons.OtherBytes, // the copy: the folder is away, or the file is not the one asked for
            RaceReadReasons.KeptOnline, // the PC: the sync program has not brought the file
            RaceLinkCodec.ReasonNoNode, // a file that reads has one
            RivalFlightLoader.ReasonUnsafeId, // the standing's reader refuses it before a flight is asked for
            StandingCodec.ReasonLoopRowsFull, StandingCodec.ReasonLoopOverlaps, StandingCodec.UnknownLoopKindPrefix,
            StandingCodec.NotSharedPrefix, // a loop row alone is left out, the file is read (StandingLoopsTests)
            StandingCodec.ReasonStatRowsFull, // so is a number (StandingStatsTests)
        };

        [Fact]
        public void EveryReasonToRefuseAFile_HasAFaultThatGivesIt()
        {
            string[] reasons = ReasonTables.SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                .Where(f => f.IsLiteral && f.FieldType == typeof(string) && (f.DeclaringType == typeof(RaceReadReasons)
                    || f.Name.StartsWith("Reason") || f.Name.StartsWith("Ignored") || f.Name.EndsWith("Prefix") && f.Name != "ProofLinePrefix"))
                .Select(f => (string)f.GetRawConstantValue()).ToArray();
            Assert.Contains(StandingCodec.UnsafeIdPrefix, reasons);
            Assert.Contains(OwnMirror.IgnoredSeqTooHigh, reasons);
            Assert.All(NotOfTheContent, r => Assert.Contains(r, reasons));
            string said = string.Join(" ", Expected.Values.Concat(RaceSyncImportTests.Expected.Values));
            Func<string, bool> given = reason => Regex.IsMatch(said, "(?<![a-z-])" + Regex.Escape(reason) + (reason.EndsWith(":") ? "" : "(?![a-z:-])"));
            Assert.Equal("", string.Join(", ", reasons.Except(NotOfTheContent).Where(r => !given(r))));
        }

        // ------------------------------------------------------------------ what today's readers cannot tell

        private static Standing Newest(RaceFault fault, out RaceFolderBuilder race, out byte[] honest, out byte[] shared)
        {
            race = TwoPlayers();
            honest = Written(race).Files["players/" + race.Players[0].Id + "/standings/000003.pstd"];
            race.Players[0].With(fault);
            InMemoryRaceFolder folder = Written(race);
            shared = folder.Files["players/" + race.Players[0].Id + "/standings/000003.pstd"];
            return StandingOf(folder, race.Players[0], 3);
        }

        /// <summary>One number, two files that both prove themselves: a witness has to tell them apart (R3E-19).</summary>
        [Fact]
        public void AnEditedNewest_AndASecondMachine_AreOtherFilesUnderTheSameNumber()
        {
            RaceFolderBuilder race;
            byte[] honest, shared;
            Standing edited = Newest(RaceFault.EditedNewest, out race, out honest, out shared);
            Assert.NotEqual(RaceHash.Proof256(honest), RaceHash.Proof256(shared));
            Assert.Equal(race.Players[0].Newest.PrevHash, edited.PrevHash);
            Assert.Equal(290, edited.Recordings.Single(r => r.Id == "a4").StartUT);

            Standing other = Newest(RaceFault.TwoMachines, out race, out honest, out shared);
            Assert.NotEqual(RaceHash.Proof256(honest), RaceHash.Proof256(shared));
            Assert.Equal(race.Players[0].Newest.PrevHash, other.PrevHash);
            Assert.Equal(new[] { "a1", "a2", "a3" }, other.Recordings.Select(r => r.Id));
            Assert.Equal(260, other.FrontierUT);
            Assert.NotEqual(race.Players[0].Newest.ExportedRealTime, other.ExportedRealTime);
        }

        [Fact]
        public void AStampAhead_IsTenYearsAhead()
        {
            Assert.Equal(new DateTime(2036, 12, 22, 19, 30, 0, DateTimeKind.Utc), Newest(RaceFault.FutureStamp, out _, out _, out _).ExportedRealTime);
        }

        /// <summary>The raw text comes through the readers; whoever shows it cleans it (R3E-18).</summary>
        [Fact]
        public void ATaggedName_ComesThroughRaw_AndCleansToOneLine()
        {
            RaceFolderBuilder race;
            Standing s = Newest(RaceFault.NameWithTags, out race, out _, out _);
            string joined = RacePlayerFolders.Read(Written(race), InMemoryRaceFolder.RaceId).Players.Single(p => p.PlayerId == race.Players[0].Id).DisplayName;
            foreach (string name in new[] { s.Look.DisplayName, s.VesselNames["a4"], joined })
            {
                Assert.Contains("<b>", name);
                Assert.Contains("\u2028", name);
                string clean = RaceText.CleanName(name);
                Assert.DoesNotContain("<", clean);
                Assert.DoesNotContain("\u2028", clean);
                Assert.Contains("Ana", clean);
            }
        }

        [Fact]
        public void Placeholders_AreListedFiles_OfTheNewestFlight()
        {
            RaceFolderBuilder race = TwoPlayers();
            Assert.Empty(race.Placeholders());
            race.Players[0].With(RaceFault.Placeholder);
            Standing newest = race.Players[0].Newest;
            StandingRecording last = newest.Recordings.Single(r => r.Id == "a4");
            string payload = "players/" + race.Players[0].Id + "/payload/";
            Assert.Equal(new[] { payload + "a4." + last.Prec + ".prec", payload + "a4." + last.Ghost + "_ghost.craft" }, race.Placeholders());
            Assert.All(race.Placeholders(), path => Assert.Contains(path, race.Files().Keys));
        }

        /// <summary>One flight in a newer format hides itself and no other (design 8, case 14).</summary>
        [Fact]
        public void ANewerRecording_StandsBesideReadableOnes()
        {
            Standing s = Newest(RaceFault.NewerRecording, out _, out _, out _);
            Assert.Equal("2 2 2 3", string.Join(" ", s.Recordings.Select(r => r.FormatVersion)));
        }

        /// <summary>The loader says no more than that it cannot read the ghost, which many things can be.</summary>
        [Fact]
        public void AGhostThatUnpacksTooFar_IsStoppedByItsLength()
        {
            RaceFolderBuilder race = TwoPlayers();
            StandingRecording honest = race.Players[0].Newest.Recordings.Single(r => r.Id == "a4");
            race.Players[0].With(RaceFault.GhostUnpacksPastItsLength);
            KeyValuePair<string, byte[]> file = race.Players[0].Files()
                .Single(f => f.Key.StartsWith("payload/a4.") && f.Key.EndsWith("_ghost.craft") && !f.Key.Contains(honest.Ghost));
            string path = Path.Combine(temp, "x_ghost.craft");
            File.WriteAllBytes(path, file.Value);
            SnapshotSidecarProbe probe;
            Assert.False(SnapshotSidecarCodec.TryReadVerifiedPayload(path, out _, out probe));
            Assert.Equal("uncompressed length mismatch", probe.FailureReason);
            Assert.True(probe.UncompressedLength <= SnapshotSidecarCodec.MaxPayloadBytes);
        }

        [Theory]
        [InlineData("NaNInTree", "NaN")]
        [InlineData("InfinityInTree", "Infinity")]
        public void ATreeFile_CanHoldANumberThatIsNone(string fault, string number)
        {
            RaceFolderBuilder race = TwoPlayers();
            race.Players[0].With((RaceFault)Enum.Parse(typeof(RaceFault), fault));
            InMemoryRaceFolder folder = Written(race);
            StandingTree tree = StandingOf(folder, race.Players[0], 3).Trees.Single(t => t.Id == "tree-a4");
            string text = Encoding.UTF8.GetString(folder.Files["players/" + race.Players[0].Id + "/payload/trees/tree-a4." + tree.Hash + ".cfg"]);
            Assert.Contains("tOrbSma = " + number + "\r\n", text);
        }

        /// <summary>A reader of the copies would take an edited standing for the real one.</summary>
        [Fact]
        public void ConflictCopies_AreStandingsOfTheirOwn_AndTheRealOneIsUntouched()
        {
            RaceFolderBuilder race;
            byte[] honest, shared;
            Newest(RaceFault.ConflictCopies, out race, out honest, out shared);
            Assert.Equal(honest, shared);
            SortedDictionary<string, byte[]> files = race.Players[0].Files();
            Standing copy;
            Assert.True(StandingCodec.TryRead(files["standings/000003 (1).pstd"], out copy, out _));
            Assert.NotEqual(StandingCodec.Digest(race.Players[0].Newest), StandingCodec.Digest(copy));
            Assert.Equal(3, files.Keys.Count(p => p.StartsWith("payload/a4.") && p.EndsWith(".prec")
                && (p.Contains("(") || p.Contains("conflict"))));
        }

        [Fact]
        public void Faults_AddUp_AndOneThatCannotBeDoneSaysSo()
        {
            RaceFolderBuilder race = TwoPlayers();
            race.Players[0].With(RaceFault.DamagedGhost).With(RaceFault.PrunedMiddle);
            Assert.Equal("3/3 gaps:1 " + Ghost + "proof", Verdict(Written(race), race.Players[0]));
            race.Players[0].Repair().With(RaceFault.HalfSynced).With(RaceFault.EditedNewest);
            Assert.Throws<InvalidOperationException>(() => race.Files());
            race.Players[0].Repair();
            race.Player("Cy").Fly(RaceFolderBuilder.Flight("c1", 10, 20)).Share("2026-12-22T20:00:00Z").With(RaceFault.HalfSynced);
            Assert.Throws<InvalidOperationException>(() => race.Files());
        }
    }
}
