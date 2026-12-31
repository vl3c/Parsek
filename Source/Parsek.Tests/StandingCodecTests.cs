using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Xunit;
using static Parsek.Tests.Generators.StandingBuilder;

namespace Parsek.Tests
{
    /// <summary>Reading a standing (multiplayer R3E-01; design 6.1, 6.3): whole or not at all, and never a throw.</summary>
    public class StandingCodecTests
    {
        private static Standing Read(byte[] bytes)
        {
            Standing standing;
            string reason;
            Assert.True(StandingCodec.TryRead(bytes, out standing, out reason), reason);
            Assert.Null(reason);
            return standing;
        }

        private static string Refusal(byte[] bytes)
        {
            Standing standing;
            string reason;
            Assert.False(StandingCodec.TryRead(bytes, out standing, out reason));
            Assert.Null(standing);
            Assert.False(string.IsNullOrEmpty(reason));
            return reason;
        }

        [Fact]
        public void AWholeStanding()
        {
            byte[] before = { 1, 2, 3 };
            Standing s = Read(Bytes(Node(7, before)));
            Assert.Equal(7, s.Seq);
            Assert.Equal(InMemoryRaceFolder.LocalPlayerId, s.PlayerId);
            Assert.Equal(RaceFormatClass.Current, s.FormatClass);
            Assert.Equal(new DateTime(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc), s.ExportedRealTime);
            Assert.Equal(6, s.PrevSeq);
            Assert.Equal(RaceHash.Proof256(before), s.PrevHash);
            Assert.Equal(1234.5, s.FrontierUT);
            Assert.Equal("Vera", s.Look.DisplayName);
            Assert.Equal(1, s.Look.Look);
            Assert.Equal(2, s.Look.SiteSlot);
            Assert.Null(s.ShareNote);
            Assert.Null(s.Signature);

            Assert.Equal(new[] { RecId(1), RecId(2) }, s.Recordings.Select(r => r.Id));
            StandingRecording first = s.Recordings[0], second = s.Recordings[1];
            Assert.Equal(TreeId, first.TreeId);
            Assert.Equal(10.25, first.StartUT);
            Assert.Equal(1234.5, first.EndUT);
            Assert.Equal(Name, first.Prec);
            Assert.Equal(Name, first.Ghost);
            Assert.Null(second.Ghost);
            Assert.Equal(2, first.FormatVersion);
            Assert.Equal(1, first.SchemaGeneration);
            Assert.Empty(first.Tools);
            Assert.Equal("cheat infinite-fuel 99.5", Text(Assert.Single(second.Tools)));
            Assert.Equal("clipping mun-landing 99.5", Text(Assert.Single(second.Uncounted)));
            StandingTree tree = Assert.Single(s.Trees);
            Assert.Equal(TreeId + Name + Proof, tree.Id + tree.Hash + tree.Proof);
            StandingLeftover left = Assert.Single(s.Leftovers);
            Assert.Equal(RecId(1) + " 1234.5  Lander", FormattableString.Invariant($"{left.RecordingId} {left.FromUT} {left.UntilUT} {left.TypeName}"));
            StandingFlag flag = Assert.Single(s.Flags);
            Assert.Equal(new[] { RecId(1), "Landing site", "Bill Kerman", "Two lines\nof text", "Squad/Flags/default", "Mun" },
                new[] { flag.RecordingId, flag.SiteName, flag.PlacedBy, flag.Plaque, flag.FlagUrl, flag.BodyName });
            Assert.Equal(new[] { -1.5, 20.25, 1200, 1200, 1300 }, new[] { flag.Latitude, flag.Longitude, flag.Altitude, flag.UT, flag.PickupUT.Value });
            Assert.Equal(new[] { 0, 0.5, -0.5, 1 }, flag.Rotation);
            Assert.Equal("Mun Rocket", s.VesselNames[RecId(1)]);
            Assert.Equal("First Mun flight", s.MissionNames[TreeId]);
            Assert.Equal("unwatched  99.5", Text(Assert.Single(s.SaveMarks)));
            Assert.Null(s.Game.Mods);
            Assert.Null(s.Game.Difficulty);
            Assert.False(s.Game.TestTooling);
            Assert.Null(s.Game.ContentDiffers);
        }

        private static string Text(StandingMark mark)
        {
            return mark.MarkKind + " " + mark.Detail + " " + mark.UT.ToString("R", CultureInfo.InvariantCulture);
        }

        [Theory]
        [InlineData("1300 7 8", "1300.5 9", "1300:7,8 1300.5:9")]
        [InlineData("1300 7", "1299 9", null)]       // not in the order of the dates
        [InlineData("1200 7", null, null)]           // before it was left
        [InlineData("1300", null, null)]
        [InlineData("1300 x", null, null)]
        [InlineData("1300 -7", null, null)]
        [InlineData("NaN 7", null, null)]
        [InlineData("Infinity 7", null, null)]
        public void WhatAStandingShipLost(string first, string second, string told)
        {
            ConfigNode file = Node();
            ConfigNode row = file.GetNode("STANDING").GetNode("LEFTOVERS").GetNode("L");
            row.AddValue("lost", first);
            if (second != null)
                row.AddValue("lost", second);
            if (told == null)
            {
                Assert.Contains("lost", Refusal(Bytes(file)));
                return;
            }
            Standing s = Read(Bytes(file));
            Assert.Equal(told, string.Join(" ", s.Leftovers[0].Lost.Select(l => FormattableString.Invariant($"{l.UT}:") + string.Join(",", l.Parts))));
            string text = StandingCodec.StandsText(s.Leftovers, s.Flags);
            Assert.Contains("lost = " + first, text);
            Assert.Contains("lost = " + second, text);
        }

        [Fact]
        public void TheFirstStanding_AndOneWithNoFlights()
        {
            ConfigNode file = Node();
            foreach (string block in new[] { "RECORDINGS", "TREES", "NAMES", "DISCLOSURE", "LEFTOVERS", "FLAGS" })
                file.GetNode("STANDING").RemoveNode(block);
            Standing s = Read(Bytes(file));
            Assert.Equal(0, s.PrevSeq);
            Assert.Null(s.PrevHash);
            Assert.Empty(s.Recordings);
            Assert.Empty(s.Trees);
            Assert.Empty(s.SaveMarks);
            Assert.Empty(s.DebugCompletions);
            Assert.Empty(s.Leftovers);
            Assert.Empty(s.Flags);
        }

        [Fact]
        public void WhatThisBuildDoesNotKnow_IsPassedOver()
        {
            ConfigNode file = Node();
            ConfigNode s = file.GetNode("STANDING");
            s.AddValue("later", "x");
            s.AddNode("LATER").AddNode("ROW").AddValue("id", "../..");
            s.GetNode("RECORDINGS").GetNodes("REC")[0].AddNode("TOOL").AddValue("kind", "a-later-kind");
            s.GetNode("RECORDINGS").GetNodes("REC")[0].GetNode("TOOL").AddValue("ut", "1");
            Assert.Equal("a-later-kind", Read(Bytes(file)).Recordings[0].Tools[0].MarkKind);
        }

        [Fact]
        public void TheSuitIsTheColorsOwn_UntilTheFileNamesAnother()
        {
            ConfigNode file = Node();
            Assert.Equal(1, Read(Bytes(file)).Look.Wears);
            file.GetNode("STANDING").GetNode("LOOK").AddValue("suit", "3");
            StandingLook look = Read(Bytes(file)).Look;
            Assert.Equal(1, look.Look);
            Assert.Equal(3, look.Wears);
        }

        [Fact]
        public void ANewerFormat_ReadsAsOne()
        {
            ConfigNode file = Node();
            file.GetNode("STANDING").SetValue("raceFormat", "2");
            Assert.Equal(RaceFormatClass.Newer, Read(Bytes(file)).FormatClass);
            file.GetNode("STANDING").GetNode("LOOK").SetValue("look", "99");
            Assert.Equal("format-newer", Refusal(Bytes(file)));
            file.GetNode("STANDING").SetValue("raceFormat", "0");
            Assert.Equal("format-older", Refusal(Bytes(file)));
        }

        [Theory]
        [InlineData("", "seq", null, "missing:seq")]
        [InlineData("", "seq", "0", "bad-value:seq")]
        [InlineData("", "seq", "1000000000", "bad-value:seq")]
        [InlineData("", "playerId", "p_1", "unsafe-id:playerId")]
        [InlineData("", "exportedRealTime", "yesterday", "bad-value:exportedRealTime")]
        [InlineData("", "prevSeq", null, "bad-value:prevHash")]
        [InlineData("", "prevHash", null, "bad-value:prevHash")]
        [InlineData("", "prevHash", "00", "bad-value:prevHash")]
        [InlineData("", "prevSeq", "5", "bad-value:prevSeq")]
        [InlineData("", "prevSeq", "0", "bad-value:prevSeq")]
        [InlineData("", "frontierUT", "NaN", "bad-number:frontierUT")]
        [InlineData("", "frontierUT", "1,5", "bad-value:frontierUT")]
        [InlineData("LOOK", null, null, "missing:LOOK")]
        [InlineData("LOOK", "look", "99", "bad-value:look")]
        [InlineData("LOOK", "suit", "4", "bad-value:suit")]
        [InlineData("LOOK", "siteSlot", "-1", "bad-value:siteSlot")]
        [InlineData("RECORDINGS/REC", "id", "..", "unsafe-id:id")]
        [InlineData("RECORDINGS/REC", "id", "NUL", "unsafe-id:id")]
        [InlineData("RECORDINGS/REC", "tree", "a:b", "unsafe-id:tree")]
        [InlineData("RECORDINGS/REC", "startUT", "Infinity", "bad-number:startUT")]
        [InlineData("RECORDINGS/REC", "endUT", null, "missing:endUT")]
        [InlineData("RECORDINGS/REC", "prec", "../../x", "bad-value:prec")]
        [InlineData("RECORDINGS/REC", "ghost", "zz", "bad-value:ghost")]
        [InlineData("RECORDINGS/REC", "recordingFormatVersion", "two", "bad-value:recordingFormatVersion")]
        [InlineData("TREES/TREE", "proof", "00", "bad-value:proof")]
        [InlineData("MILESTONES/M", "id", null, "missing:id")]
        [InlineData("MILESTONES/M", "ut", "NaN", "bad-number:ut")]
        [InlineData("MILESTONES/M", "recordingId", "../x", "unsafe-id:recordingId")]
        [InlineData("MILESTONES/M", "since", null, "missing:since")]
        [InlineData("MILESTONES/M", "since", "0", "bad-value:since")]
        // No standing before this one is newer than it.
        [InlineData("MILESTONES/M", "since", "6", "bad-value:since")]
        [InlineData("LEFTOVERS/L", "recordingId", null, "missing:recordingId")]
        [InlineData("LEFTOVERS/L", "recordingId", "..", "unsafe-id:recordingId")]
        [InlineData("LEFTOVERS/L", "fromUT", "NaN", "bad-number:fromUT")]
        [InlineData("LEFTOVERS/L", "untilUT", "soon", "bad-value:untilUT")]
        [InlineData("LEFTOVERS/L", "untilUT", "1234.4", "bad-value:untilUT")]
        [InlineData("FLAGS/F", "recordingId", null, "missing:recordingId")]
        [InlineData("FLAGS/F", "body", "", "missing:body")]
        [InlineData("FLAGS/F", "lat", null, "missing:lat")]
        [InlineData("FLAGS/F", "lon", "Infinity", "bad-number:lon")]
        [InlineData("FLAGS/F", "alt", "high", "bad-value:alt")]
        [InlineData("FLAGS/F", "rot", null, "missing:rot")]
        [InlineData("FLAGS/F", "rot", "0,0,1", "bad-value:rot")]
        [InlineData("FLAGS/F", "rot", "0,0,0,0,1", "bad-value:rot")]
        [InlineData("FLAGS/F", "rot", "0,0,NaN,1", "bad-value:rot")]
        [InlineData("FLAGS/F", "ut", "NaN", "bad-number:ut")]
        [InlineData("FLAGS/F", "pickupUT", "1199", "bad-value:pickupUT")]
        [InlineData("NAMES/VESSEL", "id", "", "missing:id")]
        [InlineData("DISCLOSURE/SAVE_MARK", "ut", "-Infinity", "bad-number:ut")]
        public void OneWrongValue_RefusesTheFile(string path, string key, string value, string why)
        {
            ConfigNode file = Node(5, new byte[] { 1 }), node = file.GetNode("STANDING"), parent = file;
            foreach (string name in path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                parent = node;
                node = node.GetNode(name);
            }
            if (key == null)
                parent.RemoveNode(node.name);
            else
                node.RemoveValue(key);
            if (value != null)
                node.AddValue(key, value);
            Assert.Equal(why, Refusal(Bytes(file)));
        }

        [Fact]
        public void TwoRowsWithOneId()
        {
            ConfigNode file = Node();
            AddRec(file.GetNode("STANDING").GetNode("RECORDINGS"), RecId(1));
            Assert.Equal("duplicate:REC", Refusal(Bytes(file)));
            file = Node();
            file.GetNode("STANDING").GetNode("TREES").AddNode(file.GetNode("STANDING").GetNode("TREES").GetNode("TREE").CreateCopy());
            Assert.Equal("duplicate:TREE", Refusal(Bytes(file)));
            file = Node();
            AddMilestone(file.GetNode("STANDING").GetNode("MILESTONES"), "Mun/Landing", "9.95E1", 1);
            Assert.Equal("duplicate:M", Refusal(Bytes(file)));
            file = Node();
            AddLeftover(file.GetNode("STANDING").GetNode("LEFTOVERS"), RecId(1), "50", "60", "");
            Assert.Equal("duplicate:L", Refusal(Bytes(file)));
            // A flight can plant several flags.
            file = Node();
            AddFlag(file.GetNode("STANDING").GetNode("FLAGS"), RecId(1), "");
            Assert.Equal(new double?[] { 1300, null }, Read(Bytes(file)).Flags.Select(f => f.PickupUT));
            file = Node();
            ConfigNode seen = file.GetNode("STANDING").AddNode("SEEN");
            for (int i = 1; i <= 2; i++)
            {
                ConfigNode row = seen.AddNode("RIVAL");
                row.AddValue("playerId", InMemoryRaceFolder.PlayerId('2'));
                row.AddValue("seq", i.ToString(CultureInfo.InvariantCulture));
                row.AddValue("hash", Proof);
            }
            Assert.Equal("duplicate:RIVAL", Refusal(Bytes(file)));
        }

        /// <summary>A receipt is refused with its file, like every other row (R3E-19).</summary>
        [Theory]
        [InlineData("playerId", null, "missing:playerId")]
        [InlineData("playerId", "p_1", "unsafe-id:playerId")]
        [InlineData("playerId", InMemoryRaceFolder.LocalPlayerId, "unsafe-id:playerId")]
        [InlineData("seq", null, "missing:seq")]
        [InlineData("seq", "0", "bad-value:seq")]
        [InlineData("seq", "-4", "bad-value:seq")]
        [InlineData("seq", "1000000000", "bad-value:seq")]
        [InlineData("hash", null, "missing:hash")]
        [InlineData("hash", "00", "bad-value:hash")]
        [InlineData("hash", "aaaaaaaaaaaaaaaa", "bad-value:hash")]
        public void OneWrongReceipt_RefusesTheFile(string key, string value, string why)
        {
            ConfigNode file = Node(), seen = file.GetNode("STANDING").AddNode("SEEN");
            foreach (char player in "23")
            {
                ConfigNode row = seen.AddNode("RIVAL");
                row.AddValue("playerId", InMemoryRaceFolder.PlayerId(player));
                row.AddValue("seq", "4");
                row.AddValue("hash", Proof);
            }
            Assert.Equal(2, Read(Bytes(file)).Seen.Count);
            ConfigNode second = seen.GetNodes("RIVAL")[1];
            second.RemoveValue(key);
            if (value != null)
                second.AddValue(key, value);
            Assert.Equal(why, Refusal(Bytes(file)));
        }

        [Fact]
        public void NoStandingInIt()
        {
            Assert.Equal("missing:STANDING", Refusal(Bytes(InMemoryRaceFolder.RaceCfg())));
            Assert.Equal("still-arriving", Refusal(new byte[0]));
            Assert.Equal("still-arriving", Refusal(null));
        }

        [Fact]
        public void EveryCut_IsRefused_AndNoDamagedByteThrows()
        {
            byte[] whole = Bytes(Node(5, new byte[] { 1 }));
            for (int cut = 0; cut < whole.Length; cut++)
                Assert.Equal("still-arriving", Refusal(whole.Take(cut).ToArray()));
            foreach (byte damage in new byte[] { 0, (byte)'{', (byte)'}', (byte)'\n', (byte)'=', (byte)'9', 0xFF })
            {
                for (int i = 0; i < whole.Length; i++)
                {
                    byte[] bytes = (byte[])whole.Clone();
                    bytes[i] = damage;
                    if (bytes[i] != whole[i])
                        Assert.Equal("still-arriving", Refusal(bytes));
                    // Proved again, as a writer with a fault would: whatever it says, nothing throws.
                    bytes = StandingCodec.WithProof(bytes);
                    Standing standing;
                    string reason;
                    Assert.Equal(StandingCodec.TryRead(bytes, out standing, out reason), reason == null);
                }
            }
        }

        [Fact]
        public void ALongCareer_ReadsInTime_AndOneRowTooManyDoesNot()
        {
            byte[] most = Career(StandingCodec.MaxRows - 5);
            var watch = Stopwatch.StartNew();
            Assert.Equal(StandingCodec.MaxRows - 5, Read(most).Recordings.Count);
            Console.WriteLine("standing of " + most.Length + " bytes read in " + watch.ElapsedMilliseconds + " ms");
            // Stock's reader takes minutes for a text of this length.
            Assert.True(watch.Elapsed.TotalSeconds < 8, watch.Elapsed.ToString());
            Assert.Equal("too-many-rows", Refusal(Career(StandingCodec.MaxRows - 4)));
        }

        /// <summary>The window reads these words out, so the longest text there can be must cost nothing.</summary>
        [Fact]
        public void WhatAGameDiffersIn_HasALength()
        {
            ConfigNode file = Node(5, new byte[] { 1 }), disclosure = file.GetNode("STANDING").GetNode("DISCLOSURE");
            string most = new string('a', StandingCodec.MaxContentDiffers);
            disclosure.SetValue("contentDiffers", most, true);
            Assert.Equal(most, Read(Bytes(file)).Game.ContentDiffers);
            disclosure.SetValue("contentDiffers", most + "a", true);
            Assert.Equal("bad-value:contentDiffers", Refusal(Bytes(file)));
        }

        /// <summary>STANDING, LOOK, RECORDINGS, LATER and its row, and <paramref name="recs"/> recordings.</summary>
        private static byte[] Career(int recs)
        {
            string text = "STANDING\n{\nraceFormat = 1\nseq = 1\nplayerId = " + InMemoryRaceFolder.LocalPlayerId
                + "\nexportedRealTime = 2026-12-22T10:00:00Z\nfrontierUT = 1\nLOOK\n{\ndisplayName = V\nlook = 0\nsiteSlot = 0\n}\n"
                + "LATER\n{\nROW\n{\n}\n}\nRECORDINGS\n{\n";
            var all = new StringBuilder(text);
            for (int i = 0; i < recs; i++)
                all.Append("REC\n{\nid = ").Append(RecId(i)).Append("\ntree = ").Append(TreeId)
                    .Append("\nstartUT = 1\nendUT = 2\nprec = ").Append(Name)
                    .Append("\nrecordingFormatVersion = 2\nrecordingSchemaGeneration = 1\n}\n");
            return StandingCodec.WithProof(Encoding.UTF8.GetBytes(all.Append("}\n}\n").ToString()));
        }
    }
}
