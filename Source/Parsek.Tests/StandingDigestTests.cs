using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What a share is compared by (multiplayer R3E-02; design 7.5), and what the shared state may hold at all.</summary>
    public class StandingDigestTests
    {
        private static readonly StandingLook Look = new StandingLook { DisplayName = "Vera", Look = 1, SiteSlot = 2 };

        private static PublicRecording Rec(string id, double end = -12.5, string name = "Ship", string ghostName = "33ff00ff00ff00ff", string precName = "44ff00ff00ff00ff")
        {
            return new PublicRecording(id, "t1", -1000000.25, end, name, false, "00ff00ff00ff00ff", precName, "11ff00ff00ff00ff", true, ghostName, 2, 4, new StandingMark[0]);
        }

        private static PublicState State(PublicRecording[] recs, string treeName = "Trip", params PublicTreeNotReady[] held)
        {
            var trees = new List<PublicTree> { new PublicTree("t2", "Other", new byte[] { 2 }), new PublicTree("t1", treeName, new byte[] { 1 }) };
            return new PublicState(recs.ToList(), trees, held.ToList(), new List<PublicMilestone>());
        }

        private static string Digest(PublicState state, StandingLook look)
        {
            return StandingCodec.Digest(RaceSync.Compose(state, look, default(StandingGame)));
        }

        [Fact]
        public void TheOrderFound_AndTheCulture_DoNotMatter()
        {
            string digest = Digest(State(new[] { Rec("a"), Rec("B"), Rec("c") }), Look);
            Assert.True(RaceHash.IsProof256(digest));
            Assert.Equal(digest, Digest(State(new[] { Rec("c"), Rec("B"), Rec("a") }), Look));
            UnderOddCulture(() =>
                Assert.Equal(digest, Digest(State(new[] { Rec("B"), Rec("a"), Rec("c") }), Look)));
        }

        /// <summary>A comma for the point and a sign of its own for minus: every number format that forgets the culture shows.</summary>
        internal static void UnderOddCulture(Action body)
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            var odd = (CultureInfo)new CultureInfo("de-DE").Clone();
            odd.NumberFormat.NegativeSign = "~";
            try
            {
                Thread.CurrentThread.CurrentCulture = odd;
                body();
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        [Fact]
        public void EveryChangeARivalWouldSee_ChangesIt()
        {
            var digests = new List<string>
            {
                Digest(State(new[] { Rec("a") }), Look),
                Digest(State(new[] { Rec("a"), Rec("b") }), Look),
                Digest(State(new[] { Rec("a", -12.4999) }), Look),
                Digest(State(new[] { Rec("a", name: "Ship 2") }), Look),
                Digest(State(new[] { Rec("a") }, "Trip 2"), Look),
                Digest(State(new[] { Rec("a") }), new StandingLook { DisplayName = "Ada", Look = 1, SiteSlot = 2 }),
                Digest(State(new[] { Rec("a") }), new StandingLook { DisplayName = "Vera", Look = 2, SiteSlot = 2 }),
                Digest(State(new[] { Rec("a") }), new StandingLook { DisplayName = "Vera", Look = 1, Suit = 3, SiteSlot = 2 }),
                Digest(State(new[] { Rec("a") }), new StandingLook { DisplayName = "Vera", Look = 1, SiteSlot = 3 }),
                Digest(State(new[] { Rec("a", ghostName: "11ff00ff00ff00ff") }), Look),
                Digest(State(new[] { Rec("a", ghostName: "22ff00ff00ff00ff") }), Look),
                Digest(State(new[] { Rec("a", precName: "00ff00ff00ff00ff") }), Look),
            };
            Assert.Equal(digests.Count, digests.Distinct().Count());
        }

        [Fact]
        public void WhatDiffersBetweenTwoStandingsOfOneState_IsNotInIt()
        {
            Standing s = RaceSync.Compose(State(new[] { Rec("a") }), Look, default(StandingGame));
            string digest = StandingCodec.Digest(s);
            s.Seq = 9;
            s.PrevSeq = 8;
            s.PrevHash = StandingBuilder.Proof;
            s.PlayerId = InMemoryRaceFolder.LocalPlayerId;
            s.ExportedRealTime = new DateTime(2026, 12, 22, 1, 2, 3, DateTimeKind.Utc);
            s.ShareNote = s.Signature = "x";
            Assert.Equal(digest, StandingCodec.Digest(s));
            // What the disclosure tasks (R4) add to a standing is for the rivals to see.
            s.SaveMarks.Add(new StandingMark { MarkKind = "unwatched", UT = 1 });
            string marked = StandingCodec.Digest(s);
            s.Recordings[0].Tools.Add(new StandingMark { MarkKind = "cheat", UT = 1 });
            string withTool = StandingCodec.Digest(s);
            var landing = new StandingMilestone { MilestoneId = "Mun/Landing", UT = -50, RecordingId = "a", Since = 1 };
            s.Milestones.Add(landing);
            string landed = StandingCodec.Digest(s);
            landing.InOrbit = true;
            s.Milestones[0] = landing;
            string onTheGround = landed;
            landed = StandingCodec.Digest(s);
            Assert.Equal(5, new[] { digest, marked, withTool, onTheGround, landed }.Distinct().Count());
            var station = new StandingLeftover { RecordingId = "a", FromUT = 10, TypeName = "Station" };
            var texts = new List<string> { landed };
            Action<Action> with = change =>
            {
                change();
                texts.Add(StandingCodec.Digest(s));
            };
            with(() => s.Leftovers.Add(station));
            station.UntilUT = 20;
            with(() => s.Leftovers[0] = station);
            station.TypeName = null;
            with(() => s.Leftovers[0] = station);
            station.Lost = new List<StandingLoss> { new StandingLoss { UT = 12, Parts = new List<uint> { 7 } } };
            with(() => s.Leftovers[0] = station);
            station.Lost = new List<StandingLoss> { new StandingLoss { UT = 12, Parts = new List<uint> { 7, 8 } } };
            with(() => s.Leftovers[0] = station);
            var flag = new StandingFlag { RecordingId = "a", SiteName = "Site", PlacedBy = "", Plaque = "", FlagUrl = "", BodyName = "Mun", Rotation = new double[4], UT = 5 };
            with(() => s.Flags.Add(flag));
            flag.PickupUT = 6;
            with(() => s.Flags[0] = flag);
            Assert.Equal(texts.Count, texts.Distinct().Count());
            landed = texts.Last();
            // Since when a date is shared follows from the standings before, not from the state.
            landing.Since = 9;
            s.Milestones[0] = landing;
            Assert.Equal(landed, StandingCodec.Digest(s));
        }

        [Fact]
        public void AHeldTree_IsNotInIt()
        {
            Assert.Equal(Digest(State(new[] { Rec("a") }), Look),
                Digest(State(new[] { Rec("a") }, "Trip", new PublicTreeNotReady { TreeId = "t3", Reason = "inert" }), Look));
        }

        /// <summary>
        /// A field added to one of these types is on its way to a rival. Name it here only when the
        /// design shares it: funds, science, reputation, craft files and kerbals stay in the save.
        /// </summary>
        [Fact]
        public void TheSharedState_HoldsTheseFieldsAndNoOther()
        {
            Func<Type, string> fields = type => string.Join(" ", type
                .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Select(f => f.Name));
            Assert.Equal("Recordings Trees NotReadyTrees Milestones Leftovers Flags SaveMarks DebugCompletions Loops Stats FrontierUT", fields(typeof(PublicState)));
            // Results and never what they were made of: a number, its date and the flight that shows it.
            Assert.Equal("Rows NotAsked", fields(typeof(OwnStats)));
            Assert.Equal("Id RuleNumber Value UT RecordingId", fields(typeof(StandingStat)));
            Assert.Equal("Id TreeId StartUT EndUT VesselName ParentAnchored PrecHash PrecName GhostHash GhostFromVessel GhostName Format Generation Tools Uncounted LaunchSite", fields(typeof(PublicRecording)));
            Assert.Equal("MilestoneId UT RecordingId NeverShown InOrbit Coast", fields(typeof(PublicMilestone)));
            Assert.Equal("Id Name Bytes Name64 Proof", fields(typeof(PublicTree)));
            Assert.Equal("TreeId Reason CanPass Recordings FlightIds", fields(typeof(PublicTreeNotReady)));
            Assert.Equal("DisplayName Look Suit SiteSlot", fields(typeof(StandingLook)));
            Assert.Equal("RecordingId FromUT UntilUT TypeName Lost", fields(typeof(StandingLeftover)));
            // What broke off a standing ship, by the numbers its shared craft has.
            Assert.Equal("UT Parts", fields(typeof(StandingLoss)));
            // The one place where a kerbal's name is shared (design 4.3): the player put it on the flag.
            Assert.Equal("RecordingId SiteName PlacedBy Plaque FlagUrl BodyName Latitude Longitude Altitude Rotation UT PickupUT", fields(typeof(StandingFlag)));
            // When a loop flies and what it shows: never what it carries, or the vessel it docks with (design 4.3).
            Assert.Equal("TreeId FirstUT EverySeconds StartUT FromUT UntilUT Number Ships LoopWays Launches Hides", fields(typeof(StandingLoop)));
            Assert.Equal("RecordingId StartUT EndUT DrawnUntilUT", fields(typeof(StandingLoopShip)));
            Assert.Equal("UT TurnDegrees Way Orbits Tilts Hurries Asides", fields(typeof(StandingLoopLaunch)));
            Assert.Equal("Seconds FromUT UntilUT", fields(typeof(StationHurry)));
            Assert.Equal("FromUT UntilUT Offset", fields(typeof(ShipAside)));
            // Parts of the shared craft, by number: never what a part is or holds.
            Assert.Equal("RecordingIds Parts", fields(typeof(StandingLoopHides)));
            Assert.Equal("BodyName AxisLatitude AxisLongitude Degrees", fields(typeof(StandingLoopTilt)));
            Assert.Equal("Ships", fields(typeof(StandingLoopWay)));
            Assert.Equal("RecordingId Parts Besides", fields(typeof(StandingLoopWayShip)));
            Assert.Equal("AfterSeconds RecordedUT Seconds TurnDegrees Stands InSpace Orbit Beside Tilt", fields(typeof(StandingLoopPart)));
            // The flight that left the station there and where the ship is beside it: no name of a station.
            Assert.Equal("RecordingId Orbit ByShipsClock From ComesFromUT ComesUntilUT LeavesFromUT LeavesUntilUT Then ThenX ThenY ThenZ SlidesFromUT SlidesUntilUT SlidesBack Aside WayIn AheadSeconds Places Along", fields(typeof(StandingLoopBeside)));
            // Two places round a body, and what is reckoned from them.
            Assert.Equal("From To axis degrees stretch", fields(typeof(StationAside)));
            // A date and a height.
            Assert.Equal("MeetingUT LowestRadius", fields(typeof(StationWayIn)));
            Assert.Equal("RecordedUT X Y Z RotationX RotationY RotationZ RotationW", fields(typeof(StandingLoopPlace)));
        }
    }
}
