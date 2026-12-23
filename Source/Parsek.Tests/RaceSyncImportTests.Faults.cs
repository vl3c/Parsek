using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    // Every fault of the folder builder (multiplayer T-16) through the import and the readers of a scene load.
    public partial class RaceSyncImportTests
    {
        private const string Whole = "Applied 3 11/11", Previous = "KeptPrevious 2 8/8";

        /// <summary>
        /// What a newcomer has of Ana after one look at the shared folder, and after four where that is
        /// another: the verdict, then every flight that cannot be played and why, then in brackets what the
        /// log says of her files.
        /// </summary>
        internal static readonly Dictionary<RaceFault, string> Expected = new Dictionary<RaceFault, string>
        {
            { RaceFault.HalfSynced, Previous + " [still-arriving]" },
            { RaceFault.FilesNotArrived, Previous + " [file-not-there:tree-a4.cfg]" },
            { RaceFault.MissingPayload, Previous + " [file-not-there:a4.prec]" },
            { RaceFault.Placeholder, "Applied 3 9/11 a4:missing-file -> " + Whole },
            { RaceFault.SeqGap, "Applied 4 11/11" },
            { RaceFault.BrokenChain, Whole },
            { RaceFault.PrunedMiddle, Whole },
            { RaceFault.DeletedLatest, "Applied 2 8/8" },
            { RaceFault.Renumbered, Previous + " [other-seq]" },
            { RaceFault.EditedOlder, Whole },
            { RaceFault.EditedNewest, Whole },
            { RaceFault.EditedUnproven, Previous + " [still-arriving]" },
            { RaceFault.TwoMachines, "Applied 3 8/8" },
            { RaceFault.FutureStamp, Whole },
            { RaceFault.StrayNumber, Whole + " [999999999.pstd:seq-too-high]" },
            { RaceFault.OtherPlayer, Previous + " [other-player]" },
            { RaceFault.NewerRaceFormat, "NewerFormat 2 8/8" },
            { RaceFault.NewerRecording, Whole + " a4:newer-format" },
            { RaceFault.UnsafeId, Previous + " [unsafe-id:id]" },
            { RaceFault.NulId, Previous + " [unsafe-id:id]" },
            { RaceFault.ConId, Previous + " [unsafe-id:id]" },
            { RaceFault.CapitalHash, Previous + " [bad-value:prec]" },
            { RaceFault.DuplicateRow, Previous + " [duplicate:REC]" },
            { RaceFault.TooManyRows, Previous + " [too-many-rows]" },
            { RaceFault.NaNInStanding, Previous + " [bad-number:endUT]" },
            { RaceFault.InfinityInStanding, Previous + " [bad-number:endUT]" },
            { RaceFault.NameWithTags, Whole },
            { RaceFault.NameWithLineFeed, Previous + " [bad-line:#]" },
            { RaceFault.HalfJoinRecord, "KeptPrevious 0 0/0 [truncated]" },
            { RaceFault.NaNInTree, Whole + " a4:bad-number" },
            { RaceFault.InfinityInTree, Whole + " a4:bad-number" },
            { RaceFault.NaNInTrajectory, Whole + " a4:bad-number" },
            { RaceFault.InfinityInTrajectory, Whole + " a4:bad-number" },
            { RaceFault.DamagedTree, "Applied 3 8/11 tree-a4:not-here [other-bytes] -> " + Previous + " [other-bytes, changed]" },
            { RaceFault.DamagedGhost, "Applied 3 10/11 a4:missing-file [other-bytes] -> " + Previous + " [other-bytes, changed]" },
            { RaceFault.GhostUnpacksPastItsLength, Whole + " a4:unreadable" },
            { RaceFault.TrajectoryUnpacksPastTheLimit, Whole + " a4:too-large" },
            { RaceFault.TooLargeStanding, Previous + " [too-large]" },
            { RaceFault.TooLargeGhost, "Applied 3 10/11 a4:missing-file [too-large] -> " + Previous + " [too-large, changed]" },
            { RaceFault.ConflictCopies, Whole + " [000003 (1).pstd:conflict-copy, a4 (1).prec:conflict-copy]" },
            { RaceFault.TooManyFiles, "KeptPrevious 0 0/0 [too-many-entries]" },
            { RaceFault.EmptyJoinRecord, "KeptPrevious 0 0/0 [empty]" },
            { RaceFault.StandingNotText, Previous + " [not-text]" },
            { RaceFault.TooManyLines, Previous + " [too-many-lines]" },
            { RaceFault.TooDeep, Previous + " [too-deep]" },
            { RaceFault.OlderRaceFormat, Previous + " [format-older]" },
            { RaceFault.NoPlayerId, Previous + " [missing:playerId]" },
            { RaceFault.OlderRecording, Whole + " a4:older-format" },
            { RaceFault.WrongTree, Whole + " a4:wrong-tree" },
            { RaceFault.NoProofs, "Applied 3 9/11 a4:missing-file [no-proof]" },
            { RaceFault.NotInTree, Whole + " a4:not-in-tree" },
            { RaceFault.TwiceInTree, Whole + " a4:duplicate" },
            { RaceFault.EndsBeforeItBegins, Whole + " a4:bad-time" },
            { RaceFault.OrbitOfNoShape, Whole + " a4:bad-orbit" },
            { RaceFault.UnknownBody, Whole + " a4:missing-body" },
            { RaceFault.WrongRecording, Whole + " a4:wrong-recording" },
            { RaceFault.EmptyTrajectory, Whole + " a4:empty" },
            { RaceFault.TooMuchWork, Whole + " a4:too-much-work" },
            { RaceFault.GhostWithoutParts, Whole + " a4:no-parts" },
        };

        public static IEnumerable<object[]> EveryFault()
        {
            return Enum.GetNames(typeof(RaceFault)).Select(name => new object[] { name });
        }

        /// <summary>A scene load over the cache: the flights of the standing in effect that cannot be played.</summary>
        private string Unplayable(string playerId)
        {
            RivalStandingVerdict verdict = VerdictOf(playerId);
            var faults = new List<string>();
            foreach (StandingTree tree in verdict.Shared != null ? verdict.Shared.Trees : new List<StandingTree>())
            {
                byte[] bytes;
                List<RivalFlightHeader> headers;
                folder.Files.TryGetValue(verdict.CacheDir + "/payload/trees/" + RaceFileNames.Payload(tree.Id, tree.Hash, ".cfg"), out bytes);
                if (bytes == null)
                {
                    faults.Add(tree.Id + ":not-here");
                    continue;
                }
                RivalFlightLoader.TryReadHeaders(bytes, verdict.Shared, tree, RivalFlightFlattenTests.Body, out headers, out _);
                foreach (RivalFlightHeader header in headers)
                {
                    StandingRecording rec = verdict.Shared.Recordings.Single(r => r.Id == header.RecordingId);
                    string reason = header.Playable
                        ? PublicPayloadRoundTripTests.Load(new RivalFlight(header), new RivalPayloadPaths
                        {
                            TrajectoryPath = OnDisk(verdict.CacheDir, RaceFileNames.Payload(rec.Id, rec.Prec, ".prec")),
                            GhostPath = OnDisk(verdict.CacheDir, RaceFileNames.Payload(rec.Id, rec.Ghost, "_ghost.craft")),
                        })
                        : header.UnplayableReason;
                    if (reason != null)
                        faults.Add(rec.Id + ":" + reason);
                }
            }
            return string.Concat(faults.Select(f => " " + f));
        }

        private string OnDisk(string cache, string name)
        {
            byte[] bytes;
            string path = Path.Combine(temp, name);
            File.Delete(path);
            if (folder.Files.TryGetValue(cache + "/payload/" + name, out bytes))
                File.WriteAllBytes(path, bytes);
            return path;
        }

        private string Everything()
        {
            string[] reasons = logLines.Where(l => l.Contains("[RaceSync]") && l.Contains(Ana) && !l.Contains(" outcome="))
                .Select(l => Regex.Match(l, "(?: reason=| first=)(.*)$")).Where(m => m.Success)
                .Select(m => Regex.Replace(Regex.Replace(m.Groups[1].Value, "\\.[0-9a-f]{16}", ""), "bad-line:[0-9]+", "bad-line:#"))
                .Distinct().ToArray();
            return Said(Ana) + Unplayable(Ana) + (reasons.Length > 0 ? " [" + string.Join(", ", reasons) + "]" : "");
        }

        [Theory]
        [MemberData(nameof(EveryFault))]
        public void AFault_CostsThatPlayerAlone_AndNeverWhatWasGood(string name)
        {
            var fault = (RaceFault)Enum.Parse(typeof(RaceFault), name);
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            race.Players[0].With(fault);
            WriteShared();
            Poll();
            string first = Everything();
            Assert.Equal("Applied 2 6/6", Said(Bo) + Unplayable(Bo));
            Assert.Equal(1, Exported());
            Poll(3);
            string later = Everything();
            string expected;
            Assert.True(Expected.TryGetValue(fault, out expected), "no row for " + fault + ": " + first + (later != first ? " -> " + later : ""));
            Assert.Equal(expected, first + (later != first ? " -> " + later : ""));
            Assert.Equal("Applied 2 6/6", Said(Bo) + Unplayable(Bo));
            Assert.Empty(messages);

            // Repaired: whole, unless something was taken under the number already. That is R3E-19's to tell.
            bool taken = Cached(AnaCache).Any(p => string.CompareOrdinal(p, "standings/000003") > 0);
            string before = Said(Ana);
            race.Players[0].Repair();
            WriteShared();
            Poll();
            Assert.Equal(taken ? before.Split(' ')[1] : "3", VerdictOf(Ana).AppliedSeq.ToString());
            if (!taken)
                Assert.Equal(Whole, Said(Ana) + Unplayable(Ana));
        }

        [Theory]
        [MemberData(nameof(EveryFault))]
        public void AFault_AfterTheGoodOneWasSeen_LeavesItInEffect(string name)
        {
            WriteShared();
            Poll();
            var good = folder.Files.Where(f => f.Key.StartsWith("rivals/p_")).ToDictionary(f => f.Key, f => f.Value);
            race.Players[0].With((RaceFault)Enum.Parse(typeof(RaceFault), name));
            WriteShared();
            StartGame();
            Poll(4);
            // A number was left out: the same flights in the next standing.
            Assert.Equal(name == "SeqGap" ? 4 : 3, VerdictOf(Ana).AppliedSeq);
            Assert.Equal("", Unplayable(Ana));
            Assert.All(good, file => Assert.True(file.Value.SequenceEqual(folder.Files[file.Key]), file.Key));
            Assert.Equal("Applied 2 6/6", Said(Bo) + Unplayable(Bo));
        }
    }
}
