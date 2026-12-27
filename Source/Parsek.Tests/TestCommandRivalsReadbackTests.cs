using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary><c>ListHandles kind=rivals</c> (multiplayer T-20): the wire keys, the order and the log lines.</summary>
    public class TestCommandRivalsReadbackTests
    {
        private const string Ana = "aaaaaaaa11112222333344445555aaaa";
        private const string Bob = "bbbbbbbb11112222333344445555bbbb";

        private static RivalGhostRow Ghost(string player, string rec)
            => new RivalGhostRow
            {
                PlayerId = player, RecordingId = rec, BodyName = "Kerbin", Altitude = 71234.56, Verdict = "play", HasMesh = true,
                IconBodyName = "Mun", IconAltitude = 8123.6, FromShip = 151.6,
            };

        private static RivalsReading TwoRivals()
            => new RivalsReading
            {
                RaceRuns = true, LaneExists = true,
                Rivals = new List<RivalRow>
                {
                    new RivalRow { PlayerId = Bob, SiteSlot = -1, Look = -1 },
                    new RivalRow { PlayerId = Ana, SiteSlot = 2, Look = 1, AppliedSeq = 7, Recordings = 3, FilesDone = 5, FilesTotal = 6 },
                },
                Ghosts = new List<RivalGhostRow> { Ghost(Ana, "r2"), Ghost(Ana, "r1") },
            };

        private static string Text(RivalsReading r)
            => string.Join(" ", TestCommandRivalsReadback.BuildPayload(r).Select(kv => kv.Key + "=" + kv.Value));

        [Fact]
        public void Payload_KeysOrderAndFormats()
        {
            RivalsReading r = TwoRivals();
            r.Ghosts[0] = new RivalGhostRow
            {
                PlayerId = Ana, RecordingId = "r2", Altitude = 0, Verdict = "not-drawn", IsVessel = true, Colliders = 4, InCommNet = true,
            };
            Assert.Equal("kind=rivals count=2 truncated=false lane=on"
                + " rival0=aaaaaaaa rival0slot=2 rival0look=1 rival0seq=7 rival0recs=3 rival0files=5/6 rival0ghosts=2"
                + " rival1=bbbbbbbb rival1slot=none rival1look=none rival1seq=0 rival1recs=0 rival1files=0/0 rival1ghosts=0"
                + " ghosts=2"
                + " ghost0=r1 ghost0player=aaaaaaaa ghost0body=Kerbin ghost0alt=71235 ghost0verdict=play ghost0mesh=true"
                + " ghost0vessel=false ghost0colliders=0 ghost0commNet=false ghost0iconBody=Mun ghost0iconAlt=8124 ghost0fromShip=152"
                + " ghost1=r2 ghost1player=aaaaaaaa ghost1body=none ghost1alt=none ghost1verdict=not-drawn ghost1mesh=false"
                + " ghost1vessel=true ghost1colliders=4 ghost1commNet=true ghost1iconBody=none ghost1iconAlt=none ghost1fromShip=none", Text(r));
        }

        [Fact]
        public void LogLines_OnePerRivalAndGhost_OutOfThePayload()
        {
            var payload = TestCommandRivalsReadback.BuildPayload(TwoRivals());
            Assert.Equal(new[]
            {
                "listhandles rival index=0 player=aaaaaaaa slot=2 look=1 seq=7 recs=3 files=5/6 ghosts=2",
                "listhandles rival index=1 player=bbbbbbbb slot=none look=none seq=0 recs=0 files=0/0 ghosts=0",
                "listhandles rivalGhost index=0 rec=r1 player=aaaaaaaa body=Kerbin alt=71235 verdict=play mesh=true vessel=false colliders=0 commNet=false iconBody=Mun iconAlt=8124 fromShip=152",
                "listhandles rivalGhost index=1 rec=r2 player=aaaaaaaa body=Kerbin alt=71235 verdict=play mesh=true vessel=false colliders=0 commNet=false iconBody=Mun iconAlt=8124 fromShip=152",
            }, TestCommandRivalsReadback.LogLines(payload, ListHandlesKind.Rivals));
            Assert.Empty(TestCommandRivalsReadback.LogLines(payload, ListHandlesKind.Sites));
            Assert.Equal(" lane=on ghosts=2", TestCommandListHandles.ChainsLogTail(payload, ListHandlesKind.Rivals));
        }

        [Theory]
        [InlineData(false, false, false, "no-race")]
        [InlineData(true, false, false, "none")]
        [InlineData(true, true, false, "on")]
        [InlineData(true, true, true, "stopped")]
        public void Lane_SaysWhyThereAreNoGhosts(bool race, bool exists, bool stopped, string token)
        {
            Assert.Equal("kind=rivals count=0 truncated=false lane=" + token + " ghosts=0",
                Text(new RivalsReading { RaceRuns = race, LaneExists = exists, LaneStopped = stopped }));
        }

        [Fact]
        public void MoreThanTheCap_IsCutAndSaid()
        {
            RivalsReading r = TwoRivals();
            r.Ghosts = Enumerable.Range(10, TestCommandRivalsReadback.MaxGhosts + 1).Select(i => Ghost(Ana, "r" + i)).ToList();
            string text = Text(r);
            Assert.Contains("truncated=true", text);
            Assert.Contains(" ghosts=17 ", text);
            Assert.Contains(" ghost15=r25 ", text);
            Assert.DoesNotContain(" ghost16=", text);
        }

        [Fact]
        public void Kind_IsTheLowercaseWordOnly()
        {
            Assert.True(TestCommandListHandles.ParseKind("rivals", out ListHandlesKind kind, out _));
            Assert.Equal(ListHandlesKind.Rivals, kind);
            Assert.Equal("rivals", TestCommandListHandles.KindToken(kind));
            Assert.False(TestCommandListHandles.ParseKind("Rivals", out _, out _));
        }
    }
}
