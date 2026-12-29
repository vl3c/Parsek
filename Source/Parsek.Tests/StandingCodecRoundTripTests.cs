using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Xunit;
using static Parsek.Tests.Generators.StandingBuilder;

namespace Parsek.Tests
{
    /// <summary>Writing a standing and its last line, the proof of the rest (multiplayer R3E-04, R3E-28; design 6.1, 6.3).</summary>
    public class StandingCodecRoundTripTests
    {
        private static Standing Read(byte[] bytes)
        {
            Standing standing;
            string reason;
            Assert.True(StandingCodec.TryRead(bytes, out standing, out reason), reason);
            return standing;
        }

        /// <summary>A standing with something in every block, read from a file made by hand.</summary>
        private static Standing Full()
        {
            return Read(Bytes(Node(7, new byte[] { 1, 2, 3 })));
        }

        [Fact]
        public void EveryBlock_ComesBack()
        {
            Standing s = Full();
            s.FrontierUT = 0.1 + 0.2;
            s.Recordings[0].StartUT = -1234567.0000001;
            s.Recordings[0].LaunchSite = "Woomerang Launch Site";
            s.ShareNote = "clock-set-right";
            s.LastByClock = s.ExportedRealTime.AddDays(-40);
            s.Signature = "later";
            var completed = new[] { new StandingDebugCompletion { MilestoneId = "Mun/Orbit", UT = 0.1 + 0.2 }, new StandingDebugCompletion { MilestoneId = "FirstLaunch", UT = 5 } };
            s.DebugCompletions.AddRange(completed);
            StandingMilestone docking = s.Milestones[0];
            docking.InOrbit = true;
            s.Milestones[0] = docking;
            byte[] bytes = StandingCodec.Write(s, 1);
            Standing back = Read(bytes);
            Assert.Equal(StandingCodec.Digest(s), StandingCodec.Digest(back));
            Assert.Equal(bytes, StandingCodec.Write(back, 1));
            Assert.Equal(s.FrontierUT, back.FrontierUT);
            Assert.Equal(s.Recordings[0].StartUT, back.Recordings[0].StartUT);
            Assert.Equal("Woomerang Launch Site", back.Recordings[0].LaunchSite);
            Assert.Null(back.Recordings[1].LaunchSite);
            Assert.Equal("7 6 " + s.PrevHash + " " + s.PlayerId, back.Seq + " " + back.PrevSeq + " " + back.PrevHash + " " + back.PlayerId);
            Assert.Equal(s.ExportedRealTime, back.ExportedRealTime);
            Assert.Equal(s.LastByClock, back.LastByClock);
            Assert.Equal("clock-set-right later", back.ShareNote + " " + back.Signature);
            Assert.Equal("infinite-fuel mun-landing", back.Recordings[1].Tools[0].Detail + " " + back.Recordings[1].Uncounted[0].Detail);
            Assert.Equal("unwatched", back.SaveMarks[0].MarkKind);
            Assert.Equal(completed, back.DebugCompletions);
            Assert.Equal("Mun Rocket", back.VesselNames[RecId(1)]);
            Assert.Equal(new[] { new StandingMilestone { MilestoneId = "Mun/Landing", UT = 99.5, RecordingId = RecId(1), Since = 1, InOrbit = true },
                new StandingMilestone { MilestoneId = "ReachedSpace", UT = 0.1 + 0.2, RecordingId = "", Since = 7 } }, back.Milestones);
        }

        /// <summary>
        /// Each stage of a ship repeats the ship's parts. A share that no game can read would be the last of
        /// the race.
        /// </summary>
        [Fact]
        public void ALongCareerOfModShips_IsStillShared()
        {
            var ship = new List<PathNode>();
            for (int i = 0; i < 3500; i++)
            {
                var node = new PathNode { Id = RecId(100 + i), VesselPid = 7 };
                for (int part = 0; part < 40; part++)
                    node.Parts.Add(new PathPart { Name = "mod.part" + part, FromUT = i });
                if (i % 15 != 0)
                {
                    node.ParentIds = new[] { RecId(99 + i) };
                    node.ParentUT = i;
                }
                ship.Add(node);
            }
            Dictionary<string, List<StandingMark>> marks =
                new UncountedPathWalk(SyntheticRaceContent.Table(), new[] { RacePartSets.MakingHistory }).Run(ship);
            Standing standing = Full();
            foreach (PathNode node in ship)
            {
                var row = new StandingRecording { Id = node.Id, TreeId = TreeId, EndUT = node.ParentUT, Prec = Name, FormatVersion = 2, SchemaGeneration = 1 };
                row.Uncounted.AddRange(marks[node.Id]);
                standing.Recordings.Add(row);
            }
            Assert.Equal(standing.Recordings.Count, Read(StandingCodec.Write(standing, 1)).Recordings.Count);
        }

        /// <summary>
        /// What the player had of the others: by their ids, whatever the order they came in, and not part of what
        /// makes a standing new. Two games that see each other's news would else answer each other for ever.
        /// </summary>
        [Fact]
        public void Receipts_ComeBackInOneOrder_AndAreNoNews()
        {
            Standing none = Full(), one = Full(), other = Full();
            Assert.Empty(none.Seen);
            Assert.DoesNotContain("SEEN", Encoding.UTF8.GetString(StandingCodec.Write(none, 1)));
            string a = InMemoryRaceFolder.PlayerId('2'), b = InMemoryRaceFolder.PlayerId('3');
            foreach (KeyValuePair<Standing, string[]> s in new Dictionary<Standing, string[]> { { one, new[] { b, a } }, { other, new[] { a, b } } })
            {
                foreach (string id in s.Value)
                {
                    s.Key.Seen.Add(id, id == a ? 12 : 3);
                    s.Key.SeenProofs.Add(id, new string(id == a ? 'c' : 'd', 64));
                }
            }
            byte[] bytes = StandingCodec.Write(one, 1);
            Assert.Equal(bytes, StandingCodec.Write(other, 1));
            Standing back = Read(bytes);
            Assert.Equal(new[] { a + " 12 " + new string('c', 64), b + " 3 " + new string('d', 64) },
                back.Seen.Select(s => s.Key + " " + s.Value + " " + back.SeenProofs[s.Key]));
            Assert.Equal(bytes, StandingCodec.Write(back, 1));
            Assert.Equal(StandingCodec.Digest(none), StandingCodec.Digest(back));
        }

        [Fact]
        public void TheText_IsTheSameOnEveryPc()
        {
            Standing s = Full();
            byte[] bytes = StandingCodec.Write(s, 1);
            Assert.NotEqual(0xEF, bytes[0]);
            Assert.DoesNotContain((byte)'\r', bytes);
            StandingDigestTests.UnderOddCulture(() =>
            {
                Assert.Equal(bytes, StandingCodec.Write(s, 1));
                Assert.Equal(bytes, StandingCodec.Write(Read(bytes), 1));
            });
            string[] top = Encoding.UTF8.GetString(bytes).Split('\n').Where(l => l.StartsWith("\t") && !l.StartsWith("\t\t") && l.Trim().Length > 1)
                .Select(l => l.Split('=')[0].Trim()).ToArray();
            Assert.Equal(new[] { "raceFormat", "seq", "playerId", "exportedRealTime", "prevSeq", "prevHash", "frontierUT",
                "LOOK", "RECORDINGS", "TREES", "MILESTONES", "LEFTOVERS", "FLAGS", "NAMES", "DISCLOSURE" }, top);
        }

        /// <summary>The plaque is what the player typed, up to a thousand characters on many lines, and any of them may look like the file's own text.</summary>
        [Theory]
        [InlineData("")]
        [InlineData(" two blanks \t")]
        [InlineData("one\r\ntwo\n\n{ three }\nfour = 4 // five /// six")]
        [InlineData("//")]
        [InlineData("100% %0041 %")]
        [InlineData("\u2028 \u0085 \u0000 \ud83d\ude80 \u0219")]
        public void APlaque_ComesBackAsTyped(string typed)
        {
            Standing s = Full();
            StandingFlag flag = s.Flags[0];
            flag.SiteName = flag.PlacedBy = flag.Plaque = flag.FlagUrl = typed;
            flag.PickupUT = null;
            s.Flags[0] = flag;
            byte[] bytes = StandingCodec.Write(s, 1);
            StandingFlag back = Assert.Single(Read(bytes).Flags);
            Assert.Equal(new[] { typed, typed, typed, typed }, new[] { back.SiteName, back.PlacedBy, back.Plaque, back.FlagUrl });
            Assert.Null(back.PickupUT);
            Assert.Equal(bytes, StandingCodec.Write(Read(bytes), 1));
        }

        [Fact]
        public void HalfACharacter_IsReplaced()
        {
            Assert.Equal("a_b_", RaceCfgText.Unescape(RaceCfgText.Escape("a\ud83db\ude80")));
        }

        /// <summary>A name with a blank at its end reads back without it, and must not look new each time.</summary>
        [Fact]
        public void ANameThatIsTrimmed_IsTheSameTheNextTime()
        {
            Standing s = Full();
            s.VesselNames[RecId(1)] = "Mun Rocket ";
            Standing back = Read(StandingCodec.Write(s, 1));
            Assert.Equal("Mun Rocket", back.VesselNames[RecId(1)]);
            Assert.Equal(StandingCodec.Digest(back), StandingCodec.Digest(Read(StandingCodec.Write(back, 1))));
        }

        // ------------------------------------------------------------------ the line that proves the rest

        /// <summary>
        /// Every line boundary is a text that a cfg reader takes or refuses for a reason of its own; the
        /// one that says less than was shared is the dangerous one, so none may read.
        /// </summary>
        [Fact]
        public void EveryCut_IsStillArriving()
        {
            byte[] whole = StandingCodec.Write(Full(), 1);
            for (int cut = 0; cut < whole.Length; cut++)
            {
                Standing standing;
                string reason;
                Assert.False(StandingCodec.TryRead(whole.Take(cut).ToArray(), out standing, out reason));
                Assert.Equal("still-arriving", reason);
            }
            // A file is often made at its full length first and filled in later.
            var filling = new byte[whole.Length];
            Array.Copy(whole, filling, whole.Length / 2);
            Standing none;
            string why;
            Assert.False(StandingCodec.TryRead(filling, out none, out why));
            Assert.Equal("still-arriving", why);
        }

        [Fact]
        public void OnlyTheLineOfThisText_IsAProof()
        {
            byte[] whole = StandingCodec.Write(Full(), 1);
            string text = Encoding.UTF8.GetString(whole);
            int start = text.IndexOf("// parsek-proof ", StringComparison.Ordinal);
            string line = text.Substring(start);
            Assert.Equal("// parsek-proof " + start + " " + RaceHash.Proof256(whole.Take(start).ToArray()) + "\n", line);
            foreach (string bad in new[]
            {
                text.Substring(0, start), text + "\n", text + line, text.Replace("seq = 7", "seq = 8"), text.Replace("\n", "\r\n"),
                text.Substring(0, start) + line.ToUpperInvariant(), text.Substring(0, start) + " " + line, text.TrimEnd('\n'),
                text.Substring(0, start) + "// parsek-proof 0" + line.Substring(16), line, "\n" + line,
            })
            {
                Standing standing;
                string reason;
                Assert.False(StandingCodec.TryRead(Encoding.UTF8.GetBytes(bad), out standing, out reason));
                Assert.Equal("still-arriving", reason);
            }
        }

        [Fact]
        public void StocksReader_TakesTheLineForAComment()
        {
            string path = Path.Combine(Path.GetTempPath(), "parsek-standing-" + Guid.NewGuid().ToString("N") + ".cfg");
            try
            {
                File.WriteAllBytes(path, StandingCodec.Write(Full(), 1));
                ConfigNode file = ConfigNode.Load(path);
                Assert.Equal(0, file.values.Count);
                ConfigNode standing = Assert.Single(file.GetNodes());
                Assert.Equal("STANDING", standing.name);
                Assert.Equal("7", standing.GetValue("seq"));
                Assert.Equal(2, standing.GetNode("RECORDINGS").GetNodes("REC").Length);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }

    /// <summary><c>own/index.cfg</c>: what is derived once stays known, and nothing wrong in the file is believed.</summary>
    public class OwnMirrorIndexTests
    {
        private static readonly string File1 = "a." + new string('1', 16) + ".prec", File2 = "a." + new string('2', 16) + ".prec";

        private static string Find(OwnMirrorIndex index, string from)
        {
            string hash, proof;
            return index.TryFind("a", from, out hash, out proof) ? hash.Substring(0, 1) + proof.Substring(0, 1) : null;
        }

        private static string Fill(char c)
        {
            return new string(c, 64);
        }

        [Fact]
        public void ComesBackFromItsFile()
        {
            var index = new OwnMirrorIndex();
            index.Add(File2, Fill('b'), "Prec:2");
            index.Add(File1, Fill('a'), "Prec:1");
            foreach (string name in new[] { File1, "000002.pstd", "000001.pstd" })
                Assert.True(index.NoteCopiedOut(name));
            Assert.False(index.NoteCopiedOut("000001.pstd"));
            Assert.False(index.NoteCopiedOut("000001 (1).pstd"));
            byte[] bytes, again;
            string reason;
            Assert.True(index.TryWrite(out bytes, out reason), reason);
            var back = new OwnMirrorIndex();
            Assert.True(back.TryRead(bytes, out reason), reason);
            Assert.Equal(2, back.Count);
            Assert.Equal("1a", Find(back, "Prec:1"));
            Assert.Equal("2b", Find(back, "Prec:2"));
            Assert.Null(Find(back, "Prec:3"));
            Assert.Equal(Fill('a'), back.ProofOf(File1));
            Assert.Null(back.ProofOf("000001.pstd"));
            Assert.True(back.IsCopiedOut(File1) && back.IsCopiedOut("000001.pstd") && back.IsCopiedOut("000002.pstd"));
            Assert.False(back.IsCopiedOut(File2));
            Assert.True(back.TryWrite(out again, out reason), reason);
            Assert.Equal(bytes, again);
        }

        /// <summary>A save written again without a change has other bytes that make the same shared file.</summary>
        [Fact]
        public void AFileFromNewBytes_IsKnownByThem_AndOneThatIsGoneByNone()
        {
            var index = new OwnMirrorIndex();
            index.Add(File1, Fill('a'), "Prec:1");
            index.Add(File1, Fill('a'), "Prec:2");
            Assert.Equal(1, index.Count);
            Assert.Null(Find(index, "Prec:1"));
            Assert.Equal("1a", Find(index, "Prec:2"));
            index.Add(File2, Fill('b'), "Prec:2");
            index.KeepOnly(new[] { File2 });
            Assert.Equal("2b", Find(index, "Prec:2"));
            index.KeepOnly(new string[0]);
            Assert.Equal(0, index.Count);
            Assert.Null(Find(index, "Prec:2"));
        }

        [Theory]
        [InlineData("", "empty")]
        [InlineData("x = 1\n", "missing:indexVersion")]
        [InlineData("indexVersion = 2\nFILE\n{\n}\n", "other-version")]
        [InlineData("indexVersion = 1\nFILE\n{\n", "truncated")]
        public void AFileThatDoesNotRead_IsNotUsed(string text, string why)
        {
            string reason;
            var index = new OwnMirrorIndex();
            Assert.False(index.TryRead(Encoding.UTF8.GetBytes(text), out reason));
            Assert.Equal(why, reason);
            Assert.Equal(0, index.Count);
        }

        [Fact]
        public void ARowThatIsWrong_IsPassedOver()
        {
            var text = new StringBuilder("indexVersion = 1\n");
            Action<string, string, string> row = (name, proof, from) => text.Append("FILE\n{\n")
                .Append(name == null ? "" : "name = " + name + "\n").Append("proof = " + proof + "\n").Append("from = " + from + "\n}\n");
            row("../x.prec", Fill('a'), "Prec:1");
            row(null, Fill('a'), "Prec:1");
            row(File1, "zz", "Prec:1");
            row(File1, Fill('a'), "");
            row("000001.pstd", Fill('a'), "Prec:1");
            row(File2, Fill('b'), "Prec:2");
            string reason;
            var index = new OwnMirrorIndex();
            Assert.True(index.TryRead(Encoding.UTF8.GetBytes(text.ToString()), out reason), reason);
            Assert.Equal("2b", Find(index, "Prec:2"));
            Assert.Null(Find(index, "Prec:1"));
        }
    }
}
