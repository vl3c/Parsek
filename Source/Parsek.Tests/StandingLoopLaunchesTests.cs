using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Xunit;
using static Parsek.Tests.Generators.StandingBuilder;

namespace Parsek.Tests
{
    /// <summary>
    /// The loops of a standing that list their launches (multiplayer R7-12; design 6.1): read back to the last digit, a wrong
    /// one dropped alone, and passed over by a build that knows plain loops only.
    /// </summary>
    public class StandingLoopLaunchesTests
    {
        private static Standing Read(byte[] bytes)
        {
            Standing standing;
            string reason;
            Assert.True(StandingCodec.TryRead(bytes, out standing, out reason), reason);
            return standing;
        }

        private static byte[] With(params Action<ConfigNode>[] rows)
        {
            ConfigNode file = Node();
            ConfigNode loops = file.GetNode("STANDING").AddNode("LOOPS");
            foreach (Action<ConfigNode> row in rows)
                row(loops);
            return Bytes(file);
        }

        /// <summary>Two launches of one way: the ship on its way out as recorded, then on an orbit of the launch's own, then
        /// waiting on the ground; and a dropped stage.</summary>
        private static Action<ConfigNode> Listed(string from = "2000", string until = "", Action<ConfigNode> change = null)
        {
            return loops =>
            {
                ConfigNode row = loops.AddNode("LOOP");
                row.AddValue("kind", "listed");
                row.AddValue("tree", TreeId);
                row.AddValue("fromUT", from);
                row.AddValue("untilUT", until);
                ConfigNode way = row.AddNode("WAY");
                ConfigNode ship = way.AddNode("SHIP");
                ship.AddValue("recordingId", RecId(1));
                ship.AddValue("part", "0 10.25 100.5 0 -");
                ship.AddValue("part", "100.5 110.75 1000 0 0");
                ship.AddValue("part", "1100.5 1110.75 50 -12.5 stands");
                ConfigNode stage = way.AddNode("SHIP");
                stage.AddValue("recordingId", RecId(2));
                stage.AddValue("part", "290 300 20 0 -");
                foreach (string at in new[] { "2000.5", "78511.795550203766" })
                {
                    ConfigNode launch = row.AddNode("LAUNCH");
                    launch.AddValue("ut", at);
                    launch.AddValue("turn", "-161.81897363612165");
                    launch.AddValue("way", "0");
                    launch.AddValue("orbit", "Kerbin 25461697.473852672 0.95272807375115343 24.357678121316603 65.720480827424041 11.516826253518882 2.5162303370687873 170969.68711349694");
                }
                change?.Invoke(row);
            };
        }

        private static string Text(StandingLoop l)
        {
            return FormattableString.Invariant($"{l.TreeId} {l.FromUT:R} {l.UntilUT:R}{(l.Number > 0 ? " number " + l.Number : "")}: ")
                + string.Join("; ", l.LoopWays.Select(w => string.Join(", ", w.Ships.Select(s => s.RecordingId.Substring(30) + string.Concat(s.Parts.Select(p =>
                    FormattableString.Invariant($" [{p.AfterSeconds:R} {p.RecordedUT:R} {p.Seconds:R} {p.TurnDegrees:R} {p.Stands}{(p.InSpace ? " InSpace" : "")} {p.Orbit}]")))))))
                + " | " + string.Join(", ", l.Launches.Select(n => FormattableString.Invariant($"{n.UT:R} {n.TurnDegrees:R} {n.Way}")
                    + string.Concat(n.Orbits.Select(o => FormattableString.Invariant(
                        $" {o.bodyName} {o.semiMajorAxis:R} {o.eccentricity:R} {o.inclination:R} {o.longitudeOfAscendingNode:R} {o.argumentOfPeriapsis:R} {o.meanAnomalyAtEpoch:R} {o.epoch:R}")))));
        }

        [Fact]
        public void EveryNumber_IsRead()
        {
            Standing s = Read(With(Listed()));
            Assert.Empty(s.LoopsPassedOver);
            StandingLoop loop = Assert.Single(s.Loops);
            Assert.True(loop.IsListed);
            const string orbit = " Kerbin 25461697.473852672 0.95272807375115343 24.357678121316603 65.720480827424041 11.516826253518882 2.5162303370687873 170969.68711349694";
            Assert.Equal(TreeId + " 2000 : 01 [0 10.25 100.5 0 False -1] [100.5 110.75 1000 0 False 0] [1100.5 1110.75 50 -12.5 True -1], 02 [290 300 20 0 False -1]"
                + " | 2000.5 -161.81897363612165 0" + orbit + ", 78511.795550203766 -161.81897363612165 0" + orbit, Text(loop));
            Assert.Equal(1150.5, loop.LoopWays[0].OverUT(loop.Launches[0]) - loop.Launches[0].UT);
            Assert.Equal(6, StandingCodec.LoopRows(loop));
        }

        [Fact]
        public void ItComesBackAsWritten_OnEveryPc()
        {
            Standing s = Read(With(Listed("2000", "3000"), Listed("3000", change: r => r.GetNodes("LAUNCH")[1].SetValue("orbit",
                "Planet Nine -1E+17 1.5 0.1 0 1E-300 -2.5 1000000000.3"))));
            Assert.Empty(s.LoopsPassedOver);
            Assert.Equal("Planet Nine", s.Loops[1].Launches[1].Orbits[0].bodyName);
            byte[] bytes = StandingCodec.Write(s, 1);
            Standing back = Read(bytes);
            Assert.Equal(s.Loops.Select(Text), back.Loops.Select(Text));
            Assert.Equal(StandingCodec.Digest(s), StandingCodec.Digest(back));
            StandingDigestTests.UnderOddCulture(() =>
            {
                Assert.Equal(bytes, StandingCodec.Write(s, 1));
                Assert.Equal(bytes, StandingCodec.Write(Read(bytes), 1));
            });
        }

        /// <summary>A ship that waits in space, where it is recorded or on an orbit of the launch's own, and a further ship that
        /// flies the loop at the same time.</summary>
        [Fact]
        public void AShipThatHangsInSpace_AndAFurtherShip_AreReadAndWritten()
        {
            Standing s = Read(With(Listed(), Listed(change: r =>
            {
                r.SetValue("number", "2", true);
                r.GetNode("WAY").GetNodes("SHIP")[0].AddValue("part", "1150.5 1110.75 20 3 hangs0");
                r.GetNode("WAY").GetNodes("SHIP")[1].AddValue("part", "310 320 20 0 hangs");
            })));
            Assert.Empty(s.LoopsPassedOver);
            Assert.Equal(new[] { 0, 2 }, s.Loops.Select(l => l.Number));
            Assert.Contains("[1150.5 1110.75 20 3 True InSpace 0], 02 [290 300 20 0 False -1] [310 320 20 0 True InSpace -1]", Text(s.Loops[1]));
            byte[] bytes = StandingCodec.Write(s, 1);
            Assert.Equal(s.Loops.Select(Text), Read(bytes).Loops.Select(Text));
            Assert.Equal(bytes, StandingCodec.Write(Read(bytes), 1));
            Assert.DoesNotContain("number", StandingCodec.LoopsText(new List<StandingLoop> { s.Loops[0] }));
        }

        [Fact]
        public void ALaunchTurnedIntoTheOrbitOfAStation_IsReadAndWritten()
        {
            Standing s = Read(With(Listed(change: r =>
            {
                r.GetNodes("LAUNCH")[1].AddValue("tilt", "Planet Nine -12.5 170.25 6.0000000000000009");
                r.GetNodes("LAUNCH")[1].AddValue("tilt", "Mun 0 -90 -180");
            }), Listed("90000", "", r =>
            {
                r.RemoveNode("LAUNCH");
                r.GetNode("LAUNCH").SetValue("ut", "90000");
                r.GetNode("LAUNCH").AddValue("tilt", "Mun 1 2 3");
                r.GetNode("LAUNCH").AddValue("tilt", "Mun 1 2 4");
            })));
            Assert.Equal(new[] { "bad-value:tilt" }, s.LoopsPassedOver);
            byte[] bytes = StandingCodec.Write(s, 1);
            StandingLoop loop = Read(bytes).Loops.Single();
            Assert.Empty(loop.Launches[0].Tilts);
            Assert.Equal(new[] { ("Planet Nine", -12.5, 170.25, 6.0000000000000009), ("Mun", 0.0, -90.0, -180.0) },
                loop.Launches[1].Tilts.Select(t => (t.BodyName, t.AxisLatitude, t.AxisLongitude, t.Degrees)));
            Assert.Equal(bytes, StandingCodec.Write(Read(bytes), 1));
        }

        /// <summary>A flight that is at the Mun twice, turned into the orbit of another station each time.</summary>
        [Fact]
        public void ALaunchTurnedTwiceAtOneBody_IsReadAndWritten()
        {
            Assert.Empty(new[] { "20 30 5 0 - 0", "20 30 5 0 - 0 0", "20 30 5 0 - 0 10", "20 30 5 0 - 0 -1", "20 30 5 0 - 0 1 1" }.Where(part =>
                Read(With(Listed(change: r => r.GetNode("WAY").GetNodes("SHIP")[1].SetValue("part", part)))).LoopsPassedOver.Count == 0));
            Standing s = Read(With(Listed(change: r =>
            {
                r.GetNode("WAY").GetNodes("SHIP")[1].AddValue("part", "310 320 20 0 - 0 1");
                foreach (ConfigNode launch in r.GetNodes("LAUNCH"))
                    foreach (string tilt in new[] { "Mun 1 2 3", "Minmus 4 5 6", "Mun 90 0 0" })
                        launch.AddValue("tilt", tilt);
            })));
            Assert.Empty(s.LoopsPassedOver);
            StandingLoop loop = s.Loops.Single();
            Assert.Equal(new[] { 0, 1 }, loop.LoopWays[0].Ships[1].Parts.Select(p => p.Tilt));
            Assert.Equal(new[] { 3.0, 6.0, 0.0 }, loop.Launches[0].Tilts.Select(t => t.Degrees));
            byte[] bytes = StandingCodec.Write(s, 1);
            Assert.Equal(bytes, StandingCodec.Write(Read(bytes), 1));
            // A third one that no part names.
            Assert.Equal(new[] { "bad-value:tilt" }, Read(With(Listed(change: r =>
            {
                r.GetNode("WAY").GetNodes("SHIP")[1].AddValue("part", "310 320 20 0 - 0 1");
                foreach (string tilt in new[] { "Mun 1 2 3", "Mun 90 0 0", "Mun 1 2 4" })
                    r.GetNode("LAUNCH").AddValue("tilt", tilt);
            }))).LoopsPassedOver);
        }

        /// <summary>The first ship of the second launch falls 12 s behind its clock on its way and gets them back later: every
        /// part of it, and its end, come later by what it is behind then.</summary>
        [Fact]
        public void AShipThatHurries_IsReadAndWritten()
        {
            Standing s = Read(With(Listed(change: r =>
            {
                r.GetNodes("LAUNCH")[1].AddValue("hurry", "1 -12.000000000000002 100 200");
                r.GetNodes("LAUNCH")[1].AddValue("hurry", "1 12.000000000000002 1140 1200");
                r.GetNodes("LAUNCH")[1].AddValue("hurry", "2 0.5 290 300");
            })));
            Assert.Empty(s.LoopsPassedOver);
            byte[] bytes = StandingCodec.Write(s, 1);
            StandingLoop loop = Read(bytes).Loops.Single();
            Assert.Equal(bytes, StandingCodec.Write(Read(bytes), 1));
            StandingLoopLaunch plain = loop.Launches[0], hurried = loop.Launches[1];
            StandingLoopWayShip ship = loop.LoopWays[0].Ships[0];
            Assert.Empty(plain.Hurries);
            Assert.Null(plain.HurriesOf(RecId(1)));
            Assert.Equal(new[] { (-12.000000000000002, 100.0, 200.0), (12.000000000000002, 1140.0, 1200.0) },
                hurried.HurriesOf(RecId(1)).Select(h => (h.Seconds, Math.Round(h.FromUT - hurried.UT, 6), Math.Round(h.UntilUT - hurried.UT, 6))));
            Assert.Equal(plain.UT + 1100.5, plain.WhenAt(ship, 1100.5));
            Assert.Equal(hurried.UT + 50, hurried.WhenAt(ship, 50), 6);
            Assert.Equal(hurried.UT + 1112.5, hurried.WhenAt(ship, 1100.5), 6);
            // It is over 12 s behind when its last part ends, but for what it has got back since 1140.
            double back = 12.0 * StationHurry.Eased((loop.LoopWays[0].OverUT(hurried) - hurried.UT - 1140) / 60.0);
            Assert.Equal(1150.5 + 12.0 - back, loop.LoopWays[0].OverUT(hurried) - hurried.UT, 5);
        }

        [Theory]
        [InlineData("1 -12 100", "bad-value:hurry")]
        [InlineData("1 -12 100 200 5", "bad-value:hurry")]
        [InlineData("0 -12 100 200", "bad-value:hurry")]
        [InlineData("3 -12 100 200", "bad-value:hurry")] // a ship the way does not have
        [InlineData("-1 -12 100 200", "bad-value:hurry")]
        [InlineData("1 NaN 100 200", "bad-number:hurry")]
        [InlineData("1 -12 100 1E+19", "bad-value:hurry")]
        [InlineData("1 -12 200 100", "bad-value:hurry")]
        [InlineData("1 -80 100 200", "bad-value:hurry")] // its clock would go backwards
        [InlineData("1 80 100 200", "bad-value:hurry")]
        [InlineData("1 2 150 250|1 2 240 300", "bad-value:hurry")] // two at once
        [InlineData("1 2 300 400|1 2 100 200", "bad-value:hurry")]
        [InlineData("1 -12 -100 200", "bad-value:hurry")]
        [InlineData("1 90000 100 900000", "bad-value:hurry")]
        [InlineData("many", "bad-value:hurry")]
        public void AWrongHurry_CostsThatLoopAlone(string values, string why)
        {
            Standing s = Read(With(Listed("2000", "3000", r =>
            {
                string[] all = values == "many" ? Enumerable.Range(0, StandingCodec.MaxLoopHurries + 1).Select(i => "1 0.1 " + 10 * i + " " + (10 * i + 9)).ToArray() : values.Split('|');
                foreach (string value in all)
                    r.GetNode("LAUNCH").AddValue("hurry", value);
            }), Listed("3000")));
            Assert.Equal(new[] { why }, s.LoopsPassedOver);
            Assert.Equal(3000, Assert.Single(s.Loops).FromUT);
        }

        /// <summary>The first ship of the second launch begins to go round its orbit 60 m beside it.</summary>
        [Fact]
        public void AShipThatBeginsToCircleBesideItsStation_IsReadAndWritten()
        {
            Standing s = Read(With(Listed(change: r => r.GetNodes("LAUNCH")[1].AddValue("aside", "1 76.98 4061.85 40.5 -10.4 -40.50798141355"))));
            Assert.Empty(s.LoopsPassedOver);
            byte[] bytes = StandingCodec.Write(s, 1);
            StandingLoop loop = Read(bytes).Loops.Single();
            Assert.Equal(bytes, StandingCodec.Write(Read(bytes), 1));
            Assert.Empty(loop.Launches[0].Asides);
            ShipAside aside = loop.Launches[1].AsideOf(RecId(1)).Value;
            Assert.Null(loop.Launches[1].AsideOf(RecId(2)));
            Assert.Equal((76.98, 4061.85), (Math.Round(aside.FromUT - loop.Launches[1].UT, 6), Math.Round(aside.UntilUT - loop.Launches[1].UT, 6)));
            Assert.Equal((40.5, -10.4, -40.50798141355), (aside.Offset.x, aside.Offset.y, aside.Offset.z));
        }

        [Theory]
        [InlineData("1 100 200 1 2", "bad-value:aside")]
        [InlineData("1 100 200 1 2 3 4", "bad-value:aside")]
        [InlineData("0 100 200 1 2 3", "bad-value:aside")]
        [InlineData("3 100 200 1 2 3", "bad-value:aside")] // a ship the way does not have
        [InlineData("1 200 100 1 2 3", "bad-value:aside")]
        [InlineData("1 -100 200 1 2 3", "bad-value:aside")]
        [InlineData("1 100 1E+19 1 2 3", "bad-value:aside")]
        [InlineData("1 100 200 1 NaN 3", "bad-number:aside")]
        [InlineData("1 100 200 100001 0 0", "bad-value:aside")]
        [InlineData("1 100 200 1 2 3|1 300 400 1 2 3", "bad-value:aside")] // one a ship
        public void AWrongAside_CostsThatLoopAlone(string values, string why)
        {
            Standing s = Read(With(Listed("2000", "3000", r =>
            {
                foreach (string value in values.Split('|'))
                    r.GetNode("LAUNCH").AddValue("aside", value);
            }), Listed("3000")));
            Assert.Equal(new[] { why }, s.LoopsPassedOver);
            Assert.Equal(3000, Assert.Single(s.Loops).FromUT);
        }

        /// <summary>A ship that leaves a station by its own clock, and comes over from that one to the next.</summary>
        [Fact]
        public void AStationByTheClockOfTheShip_AndTheOneItComesFrom_AreReadAndWritten()
        {
            Standing s = Read(With(FromOneStationToTheNext("clock", "ship", "from", "1")));
            Assert.Empty(s.LoopsPassedOver);
            byte[] bytes = StandingCodec.Write(s, 1);
            List<StandingLoopBeside> besides = Read(bytes).Loops.Single().LoopWays[0].Ships[0].Besides;
            Assert.Equal(new[] { (true, 0), (false, 1) }, besides.Select(b => (b.ByShipsClock, b.From)));
            Assert.Equal(bytes, StandingCodec.Write(Read(bytes), 1));
            Assert.True(LoopLaunches.IsSameBeside(besides[0], s.Loops[0].LoopWays[0].Ships[0].Besides[0]));
            besides[0].ByShipsClock = false;
            besides[1].From = 0;
            Assert.False(LoopLaunches.IsSameBeside(besides[0], s.Loops[0].LoopWays[0].Ships[0].Besides[0]));
            Assert.False(LoopLaunches.IsSameBeside(besides[1], s.Loops[0].LoopWays[0].Ships[0].Besides[1]));
        }

        [Theory]
        [InlineData("clock", "game", null, null, "bad-value:clock")]
        [InlineData(null, null, "from", "2", "bad-value:from")] // itself
        [InlineData(null, null, "from", "0", "bad-value:from")]
        [InlineData(null, null, "from", "x", "bad-value:from")]
        [InlineData(null, null, "comes", null, "bad-value:from")] // it comes from one, and never comes over
        public void AWrongStationToComeFrom_IsPassedOver(string first, string itsValue, string second, string value, string why)
            => Assert.Equal(why, Assert.Single(Read(With(FromOneStationToTheNext(first, itsValue, second, value))).LoopsPassedOver));

        private static Action<ConfigNode> FromOneStationToTheNext(string first, string itsValue, string second, string value) => loops =>
        {
            WithAStation()(loops);
            ConfigNode ship = loops.GetNode("LOOP").GetNode("WAY").GetNodes("SHIP")[0], from = ship.GetNode("BESIDE");
            ConfigNode to = from.CreateCopy();
            to.name = "BESIDE";
            ship.AddNode(to);
            if (first != null)
                from.SetValue(first, itsValue, true);
            if (value == null)
                to.SetValue("from", "1", true);
            if (value == null)
                to.RemoveValues(second);
            else
                to.SetValue(second, value, true);
        };

        [Fact]
        public void OneShip_HasOneRowAtADate()
        {
            Action<ConfigNode> second = Listed(change: r => r.SetValue("number", "1", true));
            Standing s = Read(With(Listed(), second, second));
            Assert.Equal(new[] { "loops-overlap" }, s.LoopsPassedOver);
            Assert.Equal(new[] { 0, 1 }, s.Loops.Select(l => l.Number));
        }

        /// <summary>
        /// The build before this one reads the kind first and passes over every kind but "even", whatever else the row holds.
        /// This one does the same with a kind it does not know, by the same line.
        /// </summary>
        [Fact]
        public void ABuildThatDoesNotKnowTheKind_DropsThatLoopAlone()
        {
            Standing s = Read(With(Listed("2000", "3000", r => r.SetValue("kind", "listed-too")), l => AddLoop(l, "3000")));
            Assert.Equal(new[] { "unknown-kind:listed-too" }, s.LoopsPassedOver);
            Assert.False(Assert.Single(s.Loops).IsListed);
            Assert.Equal(2, s.Recordings.Count);
        }

        [Theory]
        [InlineData("", "tree", "../x", "unsafe-id:tree")]
        [InlineData("", "fromUT", "NaN", "bad-number:fromUT")]
        [InlineData("", "untilUT", "1999", "bad-value:untilUT")]
        [InlineData("WAY/SHIP", "recordingId", "0000000000000000000000000000000f", "not-shared:0000000000000000000000000000000f")]
        [InlineData("WAY/SHIP", "recordingId", "00000000000000000000000000000002", "duplicate:SHIP")]
        [InlineData("WAY/SHIP", "part", "0 NaN 100.5 0 -", "bad-number:part")]
        [InlineData("WAY/SHIP", "part", "0 10.25 Infinity 0 -", "bad-number:part")]
        [InlineData("WAY/SHIP", "part", "0 10,25 100.5 0 -", "bad-value:part")]
        [InlineData("WAY/SHIP", "part", "-1 10.25 100.5 0 -", "bad-value:part")]
        [InlineData("WAY/SHIP", "part", "0 10.25 0 0 -", "bad-value:part")]
        [InlineData("WAY/SHIP", "part", "0 10.25 -5 0 -", "bad-value:part")]
        [InlineData("WAY/SHIP", "part", "0 10.25 100.6 0 -", "bad-value:part")] // into the next one
        [InlineData("WAY/SHIP", "part", "0 10.25 100.5 361 -", "bad-value:part")]
        [InlineData("WAY/SHIP", "part", "0 10.25 100.5 0", "bad-value:part")]
        [InlineData("WAY/SHIP", "part", "0 10.25 100.5 0 -1", "bad-value:part")]
        [InlineData("WAY/SHIP", "part", "0 10.25 100.5 0 hangs-1", "bad-value:part")]
        [InlineData("WAY/SHIP", "part", "0 10.25 100.5 0 hangsup", "bad-value:part")]
        [InlineData("WAY/SHIP", "part", "0 10.25 100.5 0 hangs1", "bad-value:orbit")]
        [InlineData("", "number", "0", "bad-value:number")]
        [InlineData("", "number", "-1", "bad-value:number")]
        [InlineData("", "number", "100", "bad-value:number")]
        [InlineData("", "number", "two", "bad-value:number")]
        [InlineData("WAY/SHIP", "part", "0 10.25 100.5 0 1", "bad-value:orbit")] // an orbit the launches do not have
        [InlineData("LAUNCH", "ut", "", "missing:ut")]
        [InlineData("LAUNCH", "ut", "NaN", "bad-number:ut")]
        [InlineData("LAUNCH", "ut", "78000", "bad-value:ut")] // still under way when the next one leaves
        [InlineData("LAUNCH", "ut", "90000", "bad-value:ut")] // after the next one
        [InlineData("LAUNCH", "turn", "-400", "bad-value:turn")]
        [InlineData("LAUNCH", "way", "1", "bad-value:way")]
        [InlineData("LAUNCH", "way", "-1", "bad-value:way")]
        [InlineData("LAUNCH", "orbit", "Kerbin 25461697 0.95 24 65 11 2.5", "bad-value:orbit")]
        [InlineData("LAUNCH", "orbit", "Kerbin 25461697 0.95 24 65 11 2.5 NaN", "bad-number:orbit")]
        [InlineData("LAUNCH", "orbit", "Kerbin -25461697 0.95 24 65 11 2.5 100", "bad-value:orbit")]
        [InlineData("LAUNCH", "orbit", "Kerbin 25461697 1.5 24 65 11 2.5 100", "bad-value:orbit")]
        [InlineData("LAUNCH", "orbit", "Kerbin 25461697 -0.5 24 65 11 2.5 100", "bad-value:orbit")]
        [InlineData("LAUNCH", "tilt", "Mun 10 20", "bad-value:tilt")]
        [InlineData("LAUNCH", "tilt", "10 20 30", "bad-value:tilt")]
        [InlineData("LAUNCH", "tilt", "Mun 10 20 NaN", "bad-number:tilt")]
        [InlineData("LAUNCH", "tilt", "Mun 91 20 30", "bad-value:tilt")]
        [InlineData("LAUNCH", "tilt", "Mun 10 -361 30", "bad-value:tilt")]
        [InlineData("LAUNCH", "tilt", "Mun 10 20 181", "bad-value:tilt")]
        public void OneWrongValue_CostsThatLoopAlone(string path, string key, string value, string why)
        {
            Standing s = Read(With(Listed("2000", "3000", row =>
            {
                foreach (string name in path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
                    row = row.GetNode(name);
                row.SetValue(key, value, true);
            }), Listed("3000")));
            Assert.Equal(new[] { why }, s.LoopsPassedOver);
            Assert.Equal(3000, Assert.Single(s.Loops).FromUT);
        }

        private static Action<ConfigNode> WithHidden(string parts, params string[] ids)
            => Listed("2000", "3000", row =>
            {
                ConfigNode hides = row.AddNode("HIDES");
                foreach (string id in ids)
                    hides.AddValue("recordingId", id);
                if (parts != null)
                    hides.AddValue("parts", parts);
            });

        /// <summary>The parts of a station that a docked ship's recording has too.</summary>
        [Fact]
        public void HiddenParts_AreReadAndWritten()
        {
            Standing read = Read(With(WithHidden("7 100000 4294967295", RecId(1), RecId(2))));
            Assert.Empty(read.LoopsPassedOver);
            StandingLoop loop = Read(StandingCodec.Write(read, 1)).Loops.Single();
            Assert.Equal(new[] { 7u, 100000u, 4294967295u }, loop.HiddenPartsOf(RecId(1)));
            Assert.Same(loop.HiddenPartsOf(RecId(1)), loop.HiddenPartsOf(RecId(2)));
            Assert.Null(loop.HiddenPartsOf(RecId(3)));
            Assert.Equal(7, StandingCodec.LoopRows(loop)); // the LOOP, 1 WAY, 2 SHIPs, 1 HIDES, 2 LAUNCHes
        }

        [Theory]
        [InlineData("7", null, "missing:recordingId")]
        [InlineData("7", "3", "bad-value:recordingId")] // not a ship of the loop
        [InlineData("7", "1 1", "bad-value:recordingId")]
        [InlineData(null, "1", "bad-value:parts")]
        [InlineData("", "1", "bad-value:parts")]
        [InlineData("7  8", "1", "bad-value:parts")]
        [InlineData("-7", "1", "bad-value:parts")]
        [InlineData("4294967296", "1", "bad-value:parts")]
        [InlineData("many", "1", "bad-value:parts")]
        public void WrongHiddenParts_CostThatLoopAlone(string parts, string ids, string why)
        {
            string[] of = ids == null ? new string[0] : ids.Split(' ').Select(i => RecId(int.Parse(i))).ToArray();
            Standing s = Read(With(WithHidden(parts == "many" ? string.Join(" ", Enumerable.Range(1, StandingCodec.MaxLoopHiddenParts + 1)) : parts, of), Listed("3000")));
            Assert.Equal(new[] { why }, s.LoopsPassedOver);
            Assert.Equal(3000, Assert.Single(s.Loops).FromUT);
        }

        private static Action<ConfigNode> WithAStation(string key = null, string value = null, string part = "0 10.25 100.5 0 - 1")
        {
            return Listed(change: row =>
            {
                ConfigNode ship = row.GetNode("WAY").GetNodes("SHIP")[0], beside = ship.AddNode("BESIDE");
                beside.AddValue("recordingId", RecId(2));
                beside.AddValue("orbit", "0");
                beside.AddValue("comes", "20 40");
                beside.AddValue("then", "Kerbin 25461697 0.95 24 65 11 2.5 100 1 -2 3");
                beside.AddValue("at", "20 150.5 0 -3 0 0 0 1");
                beside.AddValue("at", "110.75 5 0.25 0 0 0 1 0");
                ship.SetValue("part", part, 0);
                if (value != null)
                    beside.SetValue(key, value, 0, true);
                else if (key != null)
                    beside.RemoveValues(key);
            });
        }

        [Fact]
        public void AShipBesideAStation_IsReadAndWritten()
        {
            Standing read = Read(With(WithAStation()));
            Assert.Empty(read.LoopsPassedOver);
            StandingLoop loop = Read(StandingCodec.Write(read, 1)).Loops.Single();
            StandingLoopWayShip ship = loop.LoopWays[0].Ships[0];
            StandingLoopBeside beside = ship.Besides.Single();
            Assert.Equal(new[] { 1, 0, 0 }, ship.Parts.Select(p => p.Beside));
            Assert.Equal((RecId(2), 0, 20.0, 40.0), (beside.RecordingId, beside.Orbit, beside.ComesFromUT.Value, beside.ComesUntilUT.Value));
            Assert.Null(beside.LeavesFromUT);
            Assert.Equal((25461697.0, 1.0, -2.0, 3.0), (beside.Then.Value.semiMajorAxis, beside.ThenX, beside.ThenY, beside.ThenZ));
            Assert.Equal(new[] { (20.0, 150.5, 1f), (110.75, 5.0, 0f) }, beside.Places.Select(p => (p.RecordedUT, p.X, p.RotationW)));
            Assert.Equal(7, StandingCodec.LoopRows(loop)); // every node in the LOOP, and itself: 1 WAY, 2 SHIPs, 1 BESIDE, 2 LAUNCHes
            Assert.True(LoopLaunches.IsSameBeside(beside, read.Loops[0].LoopWays[0].Ships[0].Besides[0]));
        }

        /// <summary>A ship that slides over to a station no coast reaches, or back from one.</summary>
        [Theory]
        [InlineData("slides", false)]
        [InlineData("slidesBack", true)]
        public void AShipThatSlides_IsReadAndWritten(string key, bool back)
        {
            Standing read = Read(With(WithAStation(key, "15.5 40")));
            Assert.Empty(read.LoopsPassedOver);
            StandingLoopBeside was = read.Loops.Single().LoopWays[0].Ships[0].Besides.Single();
            StandingLoopBeside beside = Read(StandingCodec.Write(read, 1)).Loops.Single().LoopWays[0].Ships[0].Besides.Single();
            Assert.Equal((15.5, 40.0, back), (beside.SlidesFromUT.Value, beside.SlidesUntilUT.Value, beside.SlidesBack));
            Assert.True(LoopLaunches.IsSameBeside(was, beside));
            beside.SlidesFromUT = 17.0;
            Assert.False(LoopLaunches.IsSameBeside(was, beside));
            beside.SlidesFromUT = was.SlidesFromUT;
            beside.SlidesBack = !back;
            Assert.False(LoopLaunches.IsSameBeside(was, beside));
            beside.SlidesBack = back;
            beside.AheadSeconds = 0.0004;
            Assert.True(LoopLaunches.IsSameBeside(was, beside));
            beside.AheadSeconds = 0.17;
            Assert.False(LoopLaunches.IsSameBeside(was, beside));
        }

        /// <summary>A way in to a station that may be on a wholly different orbit than it was.</summary>
        [Fact]
        public void AWayInToAStation_IsReadAndWritten()
        {
            Standing read = Read(With(WayIn("slides", "38.25 600000")));
            Assert.Empty(read.LoopsPassedOver);
            StandingLoopBeside was = read.Loops.Single().LoopWays[0].Ships[0].Besides.Single();
            StandingLoopBeside beside = Read(StandingCodec.Write(read, 1)).Loops.Single().LoopWays[0].Ships[0].Besides.Single();
            Assert.Equal((38.25, 600000.0), (beside.WayIn.Value.MeetingUT, beside.WayIn.Value.LowestRadius));
            Assert.True(LoopLaunches.IsSameBeside(was, beside));
            beside.WayIn = new StationWayIn { MeetingUT = 37.0, LowestRadius = 600000.0 };
            Assert.False(LoopLaunches.IsSameBeside(was, beside));
            beside.WayIn = null;
            Assert.False(LoopLaunches.IsSameBeside(was, beside));
        }

        [Theory]
        [InlineData("slides", "38.25", "bad-value:wayIn")]
        [InlineData("slides", "15 600000", "bad-value:wayIn")]
        [InlineData("slides", "38.25 0", "bad-value:wayIn")]
        [InlineData("slides", "38.25 1E+30", "bad-number:wayIn")]
        [InlineData("slidesBack", "38.25 600000", "bad-value:wayIn")]
        [InlineData(null, "38.25 600000", "bad-value:wayIn")]
        public void AWayIn_NeedsTheDatesItGoesBetween_AMeetingAfterThem_AndAHeight(string slides, string way, string why)
            => Assert.Equal(why, Assert.Single(Read(With(WayIn(slides, way))).LoopsPassedOver));

        private static Action<ConfigNode> WayIn(string slides, string way) => loops =>
        {
            WithAStation(slides ?? "comes", "20 40")(loops);
            loops.GetNode("LOOP").GetNode("WAY").GetNodes("SHIP")[0].GetNode("BESIDE").AddValue("wayIn", way);
        };

        /// <summary>A ship that circles before it is back on its own path, on the way there and on the way back.</summary>
        [Theory]
        [InlineData("slides")]
        [InlineData("slidesBack")]
        public void AShipThatCirclesAside_IsReadAndWritten(string key)
        {
            Standing read = Read(With(Aside(key, "700000 0 10.5 0 -710000 -3")));
            Assert.Empty(read.LoopsPassedOver);
            StandingLoopBeside was = read.Loops.Single().LoopWays[0].Ships[0].Besides.Single();
            StandingLoopBeside beside = Read(StandingCodec.Write(read, 1)).Loops.Single().LoopWays[0].Ships[0].Besides.Single();
            Assert.Equal(0.0, (new Vector3d(700000, 0, 10.5) - beside.Aside.Value.From).magnitude, 9);
            Assert.Equal(0.0, (new Vector3d(0, -710000, -3) - beside.Aside.Value.To).magnitude, 9);
            Assert.True(LoopLaunches.IsSameBeside(was, beside));
            beside.Aside = new StationAside(beside.Aside.Value.From, new Vector3d(0, -710100, -3));
            Assert.False(LoopLaunches.IsSameBeside(was, beside));
            beside.Aside = null;
            Assert.False(LoopLaunches.IsSameBeside(was, beside));
        }

        [Theory]
        [InlineData("slides", "700000 0 10 0 -710000", "bad-value:circlesAside")]
        [InlineData("slides", "0 0 0 0 -710000 0", "bad-value:circlesAside")]
        [InlineData("slides", "700000 0 0 0 1E+30 0", "bad-number:circlesAside")]
        [InlineData(null, "700000 0 0 0 -710000 0", "bad-value:circlesAside")]
        public void AShipThatCirclesAside_NeedsTwoPlaces_AndTheDatesItGoesBetween(string slides, string aside, string why)
            => Assert.Equal(why, Assert.Single(Read(With(Aside(slides, aside))).LoopsPassedOver));

        private static Action<ConfigNode> Aside(string slides, string aside) => loops =>
        {
            WithAStation(slides ?? "comes", "20 40")(loops);
            loops.GetNode("LOOP").GetNode("WAY").GetNodes("SHIP")[0].GetNode("BESIDE").AddValue("circlesAside", aside);
        };

        [Fact]
        public void AShipWhosePathIsAheadOfItsStation_IsReadAndWritten()
        {
            Standing read = Read(With(WithAStation("ahead", "-0.1625")));
            Assert.Empty(read.LoopsPassedOver);
            Assert.Equal(-0.1625, Read(StandingCodec.Write(read, 1)).Loops.Single().LoopWays[0].Ships[0].Besides.Single().AheadSeconds);
        }

        [Fact]
        public void AShipSlides_OneWayOnly_AndOnlyWhereItsPathMoves()
        {
            Action<ConfigNode> of(Action<ConfigNode> change) => loops =>
            {
                WithAStation("slidesBack", "20 40")(loops);
                change(loops.GetNode("LOOP").GetNode("WAY").GetNodes("SHIP")[0].GetNode("BESIDE"));
            };
            Assert.Equal("bad-value:slidesBack", Assert.Single(Read(With(of(b => b.AddValue("slides", "20 40")))).LoopsPassedOver));
            Assert.Equal("bad-value:slidesBack", Assert.Single(Read(With(of(b => b.RemoveValues("then")))).LoopsPassedOver));
        }

        [Theory]
        [InlineData("orbit", "1", "bad-value:orbit")] // an orbit the launches do not have
        [InlineData("orbit", "-1", "bad-value:orbit")]
        [InlineData("orbit", null, "missing:orbit")]
        [InlineData("comes", "40 20", "bad-value:comes")]
        [InlineData("comes", "20", "bad-value:comes")]
        [InlineData("comes", "20 NaN", "bad-number:comes")]
        [InlineData("leaves", "20 20", "bad-value:leaves")]
        [InlineData("slides", "40 20", "bad-value:slides")]
        [InlineData("ahead", "NaN", "bad-number:ahead")]
        [InlineData("ahead", "soon", "bad-value:ahead")]
        [InlineData("slides", "20 NaN", "bad-number:slides")]
        [InlineData("then", "Kerbin 25461697 0.95 24 65 11 2.5 100 1 -2", "bad-value:orbit")]
        [InlineData("then", "1 2 3", "bad-value:then")]
        [InlineData("then", "Kerbin 25461697 0.95 24 65 11 2.5 100 1 -2 1E+19", "bad-number:then")]
        [InlineData("at", "20 150.5 0 -3 0 0 0", "bad-value:at")]
        [InlineData("at", "20 NaN 0 -3 0 0 0 1", "bad-number:at")]
        [InlineData("at", "20 150000 0 -3 0 0 0 1", "bad-value:at")] // farther than any ship is told
        [InlineData("at", "20 150.5 0 -3 0 0 0 0", "bad-value:at")]
        [InlineData("at", "120 150.5 0 -3 0 0 0 1", "bad-value:at")] // after the next one
        [InlineData("recordingId", "../x", "unsafe-id:recordingId")]
        public void OneWrongValueOfAStation_CostsThatLoopAlone(string key, string value, string why)
        {
            Standing read = Read(With(WithAStation(key, value), Listed("90000")));
            Assert.Equal(why, Assert.Single(read.LoopsPassedOver));
        }

        private static Action<ConfigNode> LedAlong(bool withPlaces, params string[] rows) => loops =>
        {
            WithAStation()(loops);
            ConfigNode beside = loops.GetNode("LOOP").GetNode("WAY").GetNodes("SHIP")[0].GetNode("BESIDE");
            beside.RemoveValues("then");
            beside.RemoveValues("comes");
            if (!withPlaces)
                beside.RemoveValues("at");
            foreach (string row in rows)
                beside.AddValue("along", row);
        };

        /// <summary>A ship that is led in along its station's orbit, with the places beside it where it is near, or without any.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AShipLedInAlongTheOrbitOfItsStation_IsReadAndWritten(bool withPlaces)
        {
            Standing read = Read(With(LedAlong(withPlaces, "20 812.5 -90000000.25 3", "110.75 5 -40 0.25")));
            Assert.Empty(read.LoopsPassedOver);
            StandingLoopBeside beside = Read(StandingCodec.Write(read, 1)).Loops.Single().LoopWays[0].Ships[0].Besides.Single();
            Assert.Equal(withPlaces ? 2 : 0, beside.Places.Count);
            Assert.Equal(new[] { (20.0, 812.5, -90000000.25, 3.0), (110.75, 5.0, -40.0, 0.25) }, beside.Along.Select(p => (p.RecordedUT, p.X, p.Y, p.Z)));
        }

        [Theory]
        [InlineData("bad-value:along", "20 1 2 3")] // one place is no way
        [InlineData("bad-value:along", "20 1 2 3", "20 1 2 3")]
        [InlineData("bad-value:along", "20 1 2 3", "30 1 2")]
        [InlineData("bad-value:along", "20 1 2 3", "30 1 2 1E+19")]
        [InlineData("bad-number:along", "20 1 2 3", "30 NaN 2 3")]
        [InlineData("missing:at")]
        public void AWrongWayAlongTheOrbit_CostsThatLoopAlone(string why, params string[] rows)
        {
            Standing read = Read(With(LedAlong(false, rows), Listed("90000")));
            Assert.Equal(why, Assert.Single(read.LoopsPassedOver));
            Assert.Single(read.Loops);
        }

        /// <summary>A ship with no place beside the station stays on its own path: it must say how that path moves, and that the
        /// ship does not come over.</summary>
        [Theory]
        [InlineData("comes")]
        [InlineData("then")]
        public void AShipWithNoPlaceBesideTheStation_NeedsBoth(string missing)
        {
            Action<ConfigNode> without(params string[] keys) => loops =>
            {
                WithAStation()(loops);
                foreach (string key in keys)
                    loops.GetNode("LOOP").GetNode("WAY").GetNodes("SHIP")[0].GetNode("BESIDE").RemoveValues(key);
            };
            Assert.Empty(Read(With(without("at"))).LoopsPassedOver);
            Assert.Equal("missing:at", Assert.Single(Read(With(without("at", missing))).LoopsPassedOver));
        }

        [Theory]
        [InlineData("0 10.25 100.5 0 - 2")]
        [InlineData("0 10.25 100.5 0 - 0")]
        [InlineData("0 10.25 100.5 0 - 1 1 1")]
        public void APartBesideAStationThatIsNotThere_IsPassedOver(string part)
            => Assert.Equal("bad-value:part", Assert.Single(Read(With(WithAStation(part: part))).LoopsPassedOver));

        [Theory]
        [InlineData("WAY", "missing:LAUNCH")]
        [InlineData("LAUNCH", "missing:LAUNCH")]
        [InlineData("WAY/SHIP", "missing:SHIP")]
        [InlineData("WAY/SHIP/part", "missing:part")]
        public void ARowWithNothingToShow_IsPassedOver(string path, string why)
        {
            Standing s = Read(With(Listed(change: row =>
            {
                string[] names = path.Split('/');
                for (int i = 0; i + 1 < names.Length; i++)
                    row = row.GetNode(names[i]);
                row.RemoveNodes(names[names.Length - 1]);
                row.RemoveValues(names[names.Length - 1]);
            })));
            Assert.Equal(new[] { path == "WAY" ? "bad-value:way" : why }, s.LoopsPassedOver);
        }

        [Fact]
        public void MoreThanTheMost_IsPassedOver()
        {
            Action<ConfigNode, int> launches = (row, count) =>
            {
                for (int i = 2; i < count; i++)
                {
                    ConfigNode last = row.GetNodes("LAUNCH")[1].CreateCopy();
                    last.SetValue("ut", (78511.795550203766 + 2000.0 * i).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    row.AddNode(last);
                }
            };
            Assert.Equal(StandingCodec.MaxLoopLaunches, Read(With(Listed(change: r => launches(r, StandingCodec.MaxLoopLaunches)))).Loops.Single().Launches.Count);
            Assert.Equal(new[] { "bad-value:ut" }, Read(With(Listed(change: r => launches(r, StandingCodec.MaxLoopLaunches + 1)))).LoopsPassedOver);
            Assert.True(LoopLaunches.MostAhead + LoopLaunches.MostPast < StandingCodec.MaxLoopLaunches);
            Assert.Equal(new[] { "bad-value:part" }, Read(With(Listed(change: r =>
            {
                ConfigNode stage = r.GetNode("WAY").GetNodes("SHIP")[1];
                for (int i = 1; i <= StandingCodec.MaxLoopParts; i++)
                    stage.AddValue("part", (290 + 20 * i) + " 300 20 0 -");
            }))).LoopsPassedOver);
        }

        /// <summary>A slide over to a station that moved is told as up to 40 orbits: a launch with many of them is read, and one with more
        /// than the writer tells is not.</summary>
        [Fact]
        public void ALaunchWithManyOrbits_IsRead()
        {
            Action<ConfigNode, int> orbits = (row, count) =>
            {
                row.GetNode("WAY").GetNodes("SHIP")[1].SetValue("part", "290 300 20 0 " + (count - 1));
                foreach (ConfigNode launch in row.GetNodes("LAUNCH"))
                    for (int i = 1; i < count; i++)
                        launch.AddValue("orbit", launch.GetValue("orbit"));
            };
            Standing read = Read(With(Listed(change: r => orbits(r, StandingCodec.MaxLoopOrbits))));
            Assert.Empty(read.LoopsPassedOver);
            Assert.Equal(StandingCodec.MaxLoopOrbits, read.Loops.Single().Launches[0].Orbits.Count);
            Assert.Equal(new[] { "bad-value:part" }, Read(With(Listed(change: r => orbits(r, StandingCodec.MaxLoopOrbits + 1)))).LoopsPassedOver);
        }

        [Fact]
        public void TheOrbitsOfALaunch_AreCountedWithThoseOfItsStations()
        {
            var launch = new DrawnLaunch();
            var ship = new LaunchShip();
            launch.Ships.Add(ship);
            var from = new LaunchSide();
            var side = new LaunchSide { From = from };
            var orbit = new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = 750000.0 };
            ship.Stretches.Add(new LaunchStretch());
            ship.Stretches.Add(new LaunchStretch { Orbit = orbit });
            ship.Stretches.Add(new LaunchStretch { Orbit = orbit, AtStation = side });
            orbit.argumentOfPeriapsis = 1.0;
            ship.Stretches.Add(new LaunchStretch { Orbit = orbit, AtStation = side });
            Assert.Equal(4, LaunchStretchReader.OrbitsOf(launch));
        }

        /// <summary>Of a plain and a listed loop of one mission only one can fly at a date.</summary>
        [Fact]
        public void TheTwoKinds_ShareTheDates()
        {
            Standing s = Read(With(l => AddLoop(l, "2000", "3000"), Listed("2999", "4000"), Listed("3000"), l => AddLoop(l, "9000")));
            Assert.Equal(new[] { "loops-overlap", "loops-overlap" }, s.LoopsPassedOver);
            Assert.Equal(new[] { false, true }, s.Loops.Select(l => l.IsListed));
        }
    }
}
