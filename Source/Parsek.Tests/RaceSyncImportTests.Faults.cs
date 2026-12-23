using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    // Every fault of the folder builder (multiplayer T-16) through the import and the readers of a scene load.
    public partial class RaceSyncImportTests
    {
        private const string Whole = "Applied 3 11/11", Previous = "KeptPrevious 2 8/8",
            // Who saw neither of two standings that do not connect cannot tell which of them was changed.
            NoneOfTheTwo = "KeptPrevious 1 3/3 !chain [chain]";

        /// <summary>The newest is refused for its own bytes, and that is her mark.</summary>
        private static string Refused(string reason)
        {
            return Previous + " !" + reason + " [" + reason + "]";
        }

        /// <summary>
        /// What a newcomer has of Ana after one look at the shared folder, and after four where that is
        /// another: the verdict, then every flight that cannot be played and why, then in brackets what the
        /// log says of her files. A word after "!" is a mark.
        /// </summary>
        internal static readonly Dictionary<RaceFault, string> Expected = new Dictionary<RaceFault, string>
        {
            { RaceFault.HalfSynced, Previous + " [still-arriving]" },
            { RaceFault.FilesNotArrived, Previous + " [file-not-there:tree-a4.cfg]" },
            { RaceFault.MissingPayload, Previous + " [file-not-there:a4.prec]" },
            { RaceFault.Placeholder, "Applied 3 9/11 a4:missing-file -> " + Whole },
            { RaceFault.SeqGap, "Applied 4 11/11" },
            { RaceFault.BrokenChain, Whole + " -> " + NoneOfTheTwo },
            { RaceFault.PrunedMiddle, Whole + " [no-standing:2]" },
            { RaceFault.DeletedLatest, "Applied 2 8/8" },
            { RaceFault.Renumbered, Refused("other-seq") },
            { RaceFault.EditedOlder, Whole + " -> " + NoneOfTheTwo },
            { RaceFault.EditedNewest, Whole },
            { RaceFault.EditedUnproven, Previous + " [still-arriving]" },
            { RaceFault.TwoMachines, "Applied 3 8/8" },
            { RaceFault.FutureStamp, Whole },
            { RaceFault.StrayNumber, Whole + " [999999999.pstd:seq-too-high]" },
            { RaceFault.OtherPlayer, Refused("other-player") },
            { RaceFault.NewerRaceFormat, "NewerFormat 2 8/8" },
            { RaceFault.NewerRecording, Whole + " a4:newer-format" },
            { RaceFault.UnsafeId, Refused("unsafe-id:id") },
            { RaceFault.NulId, Refused("unsafe-id:id") },
            { RaceFault.ConId, Refused("unsafe-id:id") },
            { RaceFault.CapitalHash, Refused("bad-value:prec") },
            { RaceFault.DuplicateRow, Refused("duplicate:REC") },
            { RaceFault.TooManyRows, Refused("too-many-rows") },
            { RaceFault.NaNInStanding, Refused("bad-number:endUT") },
            { RaceFault.InfinityInStanding, Refused("bad-number:endUT") },
            { RaceFault.NameWithTags, Whole },
            { RaceFault.NameWithLineFeed, Refused("bad-line:#") },
            { RaceFault.HalfJoinRecord, "KeptPrevious 0 0/0 [truncated]" },
            { RaceFault.NaNInTree, Whole + " a4:bad-number" },
            { RaceFault.InfinityInTree, Whole + " a4:bad-number" },
            { RaceFault.NaNInTrajectory, Whole + " a4:bad-number" },
            { RaceFault.InfinityInTrajectory, Whole + " a4:bad-number" },
            { RaceFault.DamagedTree, "Applied 3 8/11 tree-a4:not-here [other-bytes] -> " + Previous + " !changed [other-bytes, changed]" },
            { RaceFault.DamagedGhost, "Applied 3 10/11 a4:missing-file [other-bytes] -> " + Previous + " !changed [other-bytes, changed]" },
            { RaceFault.GhostUnpacksPastItsLength, Whole + " a4:unreadable" },
            { RaceFault.TrajectoryUnpacksPastTheLimit, Whole + " a4:too-large" },
            { RaceFault.TooLargeStanding, Refused("too-large") },
            { RaceFault.TooLargeGhost, "Applied 3 10/11 a4:missing-file [too-large] -> " + Previous + " !changed [too-large, changed]" },
            { RaceFault.ConflictCopies, Whole + " [000003 (1).pstd:conflict-copy, a4 (1).prec:conflict-copy]" },
            { RaceFault.TooManyFiles, "KeptPrevious 0 0/0 [too-many-entries]" },
            { RaceFault.EmptyJoinRecord, "KeptPrevious 0 0/0 [empty]" },
            { RaceFault.StandingNotText, Refused("not-text") },
            { RaceFault.TooManyLines, Refused("too-many-lines") },
            { RaceFault.TooDeep, Refused("too-deep") },
            { RaceFault.OlderRaceFormat, Refused("format-older") },
            { RaceFault.NoPlayerId, Refused("missing:playerId") },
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

        /// <summary>The same of who had her newest standing before the fault; not named: he sees nothing of it.</summary>
        private static readonly Dictionary<RaceFault, string> SeenBefore = new Dictionary<RaceFault, string>
        {
            { RaceFault.HalfSynced, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.EditedUnproven, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.OtherPlayer, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.UnsafeId, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.NulId, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.ConId, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.CapitalHash, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.DuplicateRow, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.TooManyRows, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.NaNInStanding, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.InfinityInStanding, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.NameWithLineFeed, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.TooLargeStanding, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.StandingNotText, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.TooManyLines, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.TooDeep, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.OlderRaceFormat, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.NoPlayerId, "KeptPrevious 3 11/11 !changed" },
            { RaceFault.BrokenChain, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.EditedOlder, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.EditedNewest, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.TwoMachines, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.FutureStamp, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.NewerRaceFormat, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.NewerRecording, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.NameWithTags, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.NaNInTree, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.InfinityInTree, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.NaNInTrajectory, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.InfinityInTrajectory, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.GhostUnpacksPastItsLength, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.TrajectoryUnpacksPastTheLimit, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.TooLargeGhost, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.OlderRecording, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.WrongTree, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.NoProofs, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.NotInTree, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.TwiceInTree, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.EndsBeforeItBegins, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.OrbitOfNoShape, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.UnknownBody, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.WrongRecording, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.EmptyTrajectory, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.TooMuchWork, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.GhostWithoutParts, "KeptPrevious 3 11/11 !two-versions" },
            { RaceFault.DeletedLatest, "KeptPrevious 3 11/11 !backwards" },
            { RaceFault.Renumbered, "KeptPrevious 3 11/11 !backwards !other-seq" },
            { RaceFault.SeqGap, "Applied 4 11/11" },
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

        private string Marks(string playerId)
        {
            return string.Concat(VerdictOf(playerId).Marks.Select(m => " " + Regex.Replace(m.Replace(WitnessLog.MarkPrefix, "!"), "bad-line:[0-9]+", "bad-line:#")));
        }

        private string Everything()
        {
            string[] reasons = logLines.Where(l => l.Contains("[RaceSync]") && l.Contains(Ana) && !l.Contains(" outcome=") && !l.Contains("mark cleared"))
                .Select(l => Regex.Match(l, "(?: reason=| first=)(.*)$")).Where(m => m.Success)
                .Select(m => Regex.Replace(Regex.Replace(m.Groups[1].Value, "\\.[0-9a-f]{16}", ""), "bad-line:[0-9]+", "bad-line:#"))
                .Distinct().ToArray();
            return Said(Ana) + Marks(Ana) + Unplayable(Ana) + (reasons.Length > 0 ? " [" + string.Join(", ", reasons) + "]" : "");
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
            AssertTheCacheAloneSaysTheSame();

            // Repaired: whole and without a mark, unless something was taken under the number already.
            // Of a flight's file nobody can say whether it or the standing that names it was changed: the number is taken too.
            bool taken = fault == RaceFault.TooLargeGhost || Cached(AnaCache).Any(p => p.StartsWith("standings/") && string.CompareOrdinal(p, "standings/000003") > 0);
            string before = Said(Ana);
            race.Players[0].Repair();
            WriteShared();
            Poll();
            Assert.Equal(taken ? before.Split(' ')[1] : "3", VerdictOf(Ana).AppliedSeq.ToString());
            if (!taken)
                Assert.Equal(Whole, Said(Ana) + Marks(Ana) + Unplayable(Ana));
        }

        [Theory]
        [MemberData(nameof(EveryFault))]
        public void AFault_AfterTheGoodOneWasSeen_LeavesItInEffect(string name)
        {
            WriteShared();
            Poll();
            var good = folder.Files.Where(f => f.Key.StartsWith("rivals/p_") && !f.Key.EndsWith(RacePaths.WitnessFileName))
                .ToDictionary(f => f.Key, f => f.Value);
            race.Players[0].With((RaceFault)Enum.Parse(typeof(RaceFault), name));
            WriteShared();
            StartGame();
            Poll(4);
            string expected;
            Assert.Equal(SeenBefore.TryGetValue((RaceFault)Enum.Parse(typeof(RaceFault), name), out expected) ? expected : Whole, Said(Ana) + Marks(Ana));
            Assert.Equal("", Unplayable(Ana));
            Assert.All(good, file => Assert.True(file.Value.SequenceEqual(folder.Files[file.Key]), file.Key));
            Assert.Equal("Applied 2 6/6", Said(Bo) + Marks(Bo) + Unplayable(Bo));
            AssertTheCacheAloneSaysTheSame();
        }

        /// <summary>Two scene loads, with no shared folder at hand.</summary>
        private void AssertTheCacheAloneSaysTheSame()
        {
            string index = Encoding.UTF8.GetString(folder.Files[RacePaths.RivalIndex]);
            for (int load = 0; load < 2; load++)
            {
                List<RivalStandingVerdict> loaded = RivalCache.ReadVerdicts(folder);
                foreach (RivalStandingVerdict v in last.Verdicts)
                {
                    if (!index.Contains(v.PlayerId))
                    {
                        Assert.Empty(v.Marks);
                        continue;
                    }
                    RivalStandingVerdict l = loaded.Single(x => x.PlayerId == v.PlayerId);
                    Assert.Equal(v.AppliedSeq, l.AppliedSeq);
                    Assert.Equal(v.Marks, l.Marks);
                    if (v.Marks.Count > 0)
                        Assert.Equal(v.Outcome, l.Outcome);
                }
            }
        }
    }
}
