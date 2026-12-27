using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Parsek.Tests.Race;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests
{
    /// <summary>The pure half of <c>ListHandles kind=racetimeline</c> (multiplayer R7-06).</summary>
    public class TestCommandRaceTimelineReadbackTests
    {
        [Fact]
        public void TheKindIsKnown_AndIsNotTheTimelineWindows()
        {
            ListHandlesKind kind;
            string reason;
            Assert.True(TestCommandListHandles.ParseKind("racetimeline", out kind, out reason));
            Assert.Equal(ListHandlesKind.RaceTimeline, kind);
            Assert.Equal("racetimeline", TestCommandListHandles.KindToken(kind));
            Assert.True(TestCommandListHandles.ParseKind("timeline", out kind, out reason));
            Assert.Equal(ListHandlesKind.Timeline, kind);
        }

        [Fact]
        public void EveryColumn_AndEveryLaunchAndMilestone_IsALine()
        {
            BoardFixture race = new BoardFixture()
                .Flew(Bogdan, "hop1", "t1", Day(2), Day(2) + 9).Flew(Bogdan, "hop2", "t2", Day(3), Day(3) + 9)
                .Flew(Bogdan, "mun", "t3", Day(4), Day(9)).Claims(Bogdan, "Mun/Orbit", Day(6), "mun")
                .Reached(Ana, "Mun/Orbit", Day(12));
            foreach (StandingRecording rec in race.Of(Bogdan).Recordings)
                rec.LaunchSite = "Launch Pad";
            race.Of(Bogdan).VesselNames["mun"] = "Mun Bird";
            race.Of(Bogdan).FrontierUT = Day(9);
            race.Of(Bogdan).ExportedRealTime = new DateTime(2026, 12, 26, 20, 0, 0, DateTimeKind.Utc);
            race.Of(Ana).ExportedRealTime = new DateTime(2026, 12, 27, 7, 5, 9, DateTimeKind.Utc);
            race.Of(Ana).FrontierUT = Day(12);
            List<KeyValuePair<string, string>> payload = TestCommandRaceTimelineReadback.BuildPayload(RaceRankingTests.View(race), Day(10));
            Assert.Equal(new[]
            {
                "listhandles racetimeline player index=0 id=bogdan name='Bogdan' rank=1 points=25.00 day=9 synced=2026-12-26T20:00:00Z",
                "listhandles racetimeline player index=1 id=ana name='Ana' rank=2 points=19.00 day=10 synced=2026-12-27T07:05:09Z",
                // Two launches the window shows as one line.
                "listhandles racetimeline event index=0 day=2 player=bogdan what=launch id=hop1 place=0 points=0.00 ship='none' site='Launch Pad'",
                "listhandles racetimeline event index=1 day=3 player=bogdan what=launch id=hop2 place=0 points=0.00 ship='none' site='Launch Pad'",
                "listhandles racetimeline event index=2 day=4 player=bogdan what=launch id=mun place=0 points=0.00 ship='Mun Bird' site='Launch Pad'",
                "listhandles racetimeline event index=3 day=6 player=bogdan what=milestone id=Mun/Orbit place=1 points=25.00 ship='Mun Bird' site='none'",
                "listhandles racetimeline event index=4 day=12 player=ana what=milestone id=Mun/Orbit place=2 points=19.00 ship='none' site='none'",
            }, TestCommandRaceTimelineReadback.LogLines(payload, ListHandlesKind.RaceTimeline));
            Assert.Equal(" today=10 players=2 launches=3 milestones=2", TestCommandListHandles.ChainsLogTail(payload, ListHandlesKind.RaceTimeline));
            Assert.Equal("5", TestCommandListHandles.CountFromPayload(payload, ListHandlesKind.RaceTimeline));
            Assert.Empty(TestCommandRaceTimelineReadback.LogLines(payload, ListHandlesKind.Board));
        }

        [Fact]
        public void NoBoard_IsAnAnswerToo()
        {
            List<KeyValuePair<string, string>> payload = TestCommandRaceTimelineReadback.BuildPayload(null, 0);
            Assert.Empty(TestCommandRaceTimelineReadback.LogLines(payload, ListHandlesKind.RaceTimeline));
            Assert.Equal(" today=0 players=0 launches=0 milestones=0", TestCommandRaceTimelineReadback.SummaryTail(payload));
            Assert.Equal("false", TestCommandListHandles.TruncatedFromPayload(payload));
        }
    }
}
