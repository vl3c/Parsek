using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The committed folders of <see cref="FlownLoopFolders"/>. The planner's last digits depend on the machine's maths library, so
    /// the files are not held to the byte: the loops they tell are held to the ones the export tells today.
    /// </summary>
    [Collection("Sequential")]
    public class FlownLoopFoldersTests : IDisposable
    {
        private const string WriteEnv = "PARSEK_WRITE_RACE_FIXTURES";

        public FlownLoopFoldersTests()
        {
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static string Root(string name) => Race1LaneLogTests.Repo("harness", "fixtures", "race", name);

        private static string[] Under(string root) => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Select(p => p.Substring(root.Length + 1).Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal).ToArray();

        internal static Standing Told(string name)
        {
            string file = Directory.GetFiles(Path.Combine(Root(name), "players"), "*.pstd", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).Last();
            Assert.True(StandingCodec.TryRead(File.ReadAllBytes(file), out Standing standing, out string reason), reason);
            Assert.Empty(standing.LoopsPassedOver);
            return standing;
        }

        [Theory]
        [InlineData("rival-base-route")]
        [InlineData("friend-duna-loop")]
        [InlineData("friend-mun-station-loop")]
        [InlineData("friend-station-loop")]
        [InlineData("friend-supply-route")]
        [InlineData("friend-supply-route-paused")]
        [InlineData("rival-hurrying-loop")]
        [InlineData("rival-led-in-route")]
        [InlineData("rival-long-stay")]
        [InlineData("rival-tour-route")]
        public void ACommittedFolder_TellsTheLoopsTheExportTellsToday(string name)
        {
            RaceFolderBuilder race = FlownLoopFolders.Build(name);
            SortedDictionary<string, byte[]> now = race.Files();
            if (Environment.GetEnvironmentVariable(WriteEnv) == "1")
            {
                if (Directory.Exists(Root(name)))
                    Directory.Delete(Root(name), true);
                foreach (KeyValuePair<string, byte[]> file in now)
                {
                    string path = Path.Combine(Root(name), file.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, file.Value);
                }
            }
            string how = "; run this test with " + WriteEnv + "=1, then the RegenerateManifest fact of TrajectoryCodecFixtureIdentityTests with "
                + "PARSEK_WRITE_CODEC_MANIFEST=1";
            // The hash in a file's name is of its bytes.
            Assert.Equal(now.Keys.Select(WithoutHash).OrderBy(f => f, StringComparer.Ordinal), Under(Root(name)).Select(WithoutHash).OrderBy(f => f, StringComparer.Ordinal));
            string[] want = Words(StandingCodec.LoopsText(race.Players[0].Newest.Loops)), there = Words(StandingCodec.LoopsText(Told(name).Loops));
            Assert.NotEmpty(Told(name).Loops);
            // The words first: a text that is a row shorter is told by the first word that differs, not by its length.
            for (int i = 0; i < Math.Min(want.Length, there.Length); i++)
                Assert.True(IsSame(want[i], there[i]), name + ": '" + there[i] + "' is '" + want[i] + "' today, after " + string.Join(" ", want.Take(i).Skip(i - 12)) + how);
            Assert.Equal(want.Length, there.Length);
        }

        private static string WithoutHash(string path) => System.Text.RegularExpressions.Regex.Replace(path, "\\.[0-9a-f]{16}(?=[._])", "");

        // Where a circular orbit is lowest is the last digit of its numbers: the ship's place is told by the two angles together.
        private static string[] Words(string text)
        {
            string[] words = text.Split(new[] { ' ', '\t', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            double Number(int i) => double.Parse(words[i], CultureInfo.InvariantCulture);
            for (int i = 0; i + 8 < words.Length; i++)
                if (words[i] == StandingCodec.KeyOrbit && words[i + 1] == "=" && char.IsLetter(words[i + 2][0]) && Number(i + 4) < 1e-9)
                {
                    double place = (Number(i + 7) + Number(i + 8) * 180.0 / Math.PI) % 360.0;
                    words[i + 7] = (place < 0.0 ? place + 360.0 : place).ToString("R", CultureInfo.InvariantCulture);
                    words[i + 8] = "0";
                }
            return words;
        }

        private static bool IsSame(string a, string b)
        {
            return a == b || double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out double y) && Math.Abs(x - y) <= 0.05 + 1e-7 * Math.Abs(x);
        }

        /// <summary>RACE-46 launches that ship, and it stands elsewhere than the station.</summary>
        [Fact]
        public void TheStation_HasTheIdOfTheShipThePlayerLaunches()
        {
            string id = "persistentId = " + FlownLoopFolders.JumpingFleaPid;
            Assert.Contains(id, File.ReadLines(Race1LaneLogTests.Repo("harness", "fixtures", "ships", "Jumping Flea.craft")).Take(10));
            string tree = Encoding.UTF8.GetString(File.ReadAllBytes(Directory.GetFiles(Root("friend-station-loop"), "*.cfg", SearchOption.AllDirectories).Single(f => f.Contains("trees"))));
            Assert.Contains("vesselPersistentId = " + FlownLoopFolders.JumpingFleaPid, tree);
        }

        /// <summary>
        /// The orbit a lane puts the player's ship on: 100 m over the station's, near the place where the two cross. Near enough
        /// to see both, and too far for one to be taken for the other.
        /// </summary>
        [Theory]
        [InlineData("RACE-46-friends-station-dock", "friend-station-loop", 5, 157959.98)]
        [InlineData("RACE-47-friends-supply-route", "friend-supply-route", 0, 157960.03)]
        public void ThePlayersShip_IsNearTheStationWhenAShipDocks(string lane, string folder, int number, double launchUT)
        {
            const double grav = 3.5316e12, sma = 750100.0;
            string spec = File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", lane + ".toml"));
            string axis = System.Text.RegularExpressions.Regex.Match(spec, "sma = \"750100\", axisUT = \"([0-9.]+)\"").Groups[1].Value;
            double crosses = double.Parse(axis, CultureInfo.InvariantCulture);
            StandingLoopLaunch launch = Told(folder).Loops.Single().Launches[number];
            Assert.Equal(launchUT, launch.UT, 1);
            OrbitSegment station = launch.Orbits[1];
            foreach (double at in new[] { launch.UT + 5100.0, launch.UT + 5130.1, launch.UT + 5150.0 })
            {
                Assert.True(BallisticExtrapolator.TryPropagate(station, grav, at, out Vector3d there, out _));
                var own = new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = sma, epoch = crosses, startUT = crosses, endUT = crosses + 1e6 };
                Assert.True(BallisticExtrapolator.TryPropagate(own, grav, at, out Vector3d here, out _));
                Assert.InRange((there - here).magnitude, 80.0, 250.0);
            }
        }

        /// <summary>The same of RACE-49, at the Mun: the fourth launch comes to the station where that crosses the equator. The two orbits
        /// part by 7 m a second there, and the ship is beside its station from 600 s before the dock on.</summary>
        [Fact]
        public void ThePlayersShip_IsNearTheStationRoundTheMun_WhenTheShipComesToIt()
        {
            const double grav = 6.5138398e10;
            StandingLoop loop = Told("friend-mun-station-loop").Loops.Single();
            StandingLoopLaunch launch = loop.Launches[3];
            OrbitSegment station = launch.Orbits[loop.LoopWays[launch.Way].Ships.SelectMany(s => s.Besides).First().Orbit];
            Assert.Equal(212563.0, launch.UT, 1);
            Assert.InRange(Math.Abs(launch.Tilts.Single(t => t.BodyName == "Mun").Degrees), 0.5, 2.0);
            void Apart(double at, double from, double to)
            {
                Assert.True(BallisticExtrapolator.TryPropagate(station, grav, at, out Vector3d there, out _));
                Assert.True(BallisticExtrapolator.TryPropagate(Race49LaneLogTests.Teleported(), grav, at, out Vector3d here, out _));
                Assert.InRange((there - here).magnitude, from, to);
            }
            Apart(238825, 100, 250);
            Apart(238765, 400, 499);
            Apart(238885, 400, 499);
            Apart(238906, 560, 639);
        }

        /// <summary>The same of RACE-50: the ship is 150 m behind the station on the station's own orbit, all the way.</summary>
        [Theory]
        [InlineData(0, 0, 322230, 322341)]
        [InlineData(1, 2, 326105, 340181)]
        public void ThePlayersShip_FliesAlongWithTheStation(int teleport, int orbit, double from, double until)
        {
            const double grav = 3.5316e12;
            StandingLoop route = Told("rival-long-stay").Loops.Single();
            StandingLoopWay way = route.LoopWays[route.Launches[0].Way];
            StandingLoopPart stay = way.Ships.Single(s => s.Parts[0].AfterSeconds == 0.0).Parts.Last();
            Assert.Equal(322256.35, route.Launches[0].UT, 1);
            Assert.True(stay.Stands);
            Assert.Equal(326209.1, route.Launches[0].UT + stay.AfterSeconds, 1);
            Assert.Equal(328228.64, route.Launches[0].UT + stay.UntilSeconds, 2);
            for (double at = from; at <= until; at += (until - from) / 20.0)
            {
                Assert.True(BallisticExtrapolator.TryPropagate(route.Launches[0].Orbits[orbit], grav, at, out Vector3d there, out Vector3d speed));
                Assert.True(BallisticExtrapolator.TryPropagate(Race50LaneLogTests.Teleported()[teleport], grav, at, out Vector3d here, out _));
                Assert.InRange((there - here).magnitude, 149.0, 151.0);
                Assert.True(Vector3d.Dot(there - here, speed) > 0.0, "the station is ahead");
            }
        }

        /// <summary>The second launch stayed home and is in no row; the pause ends the row while the fourth is under way.</summary>
        [Fact]
        public void TheRoute_TellsTheShipsThatLeft_AndEndsWhenItIsPaused()
        {
            StandingLoop sends = Told("friend-supply-route").Loops.Single(), paused = Told("friend-supply-route-paused").Loops.Single();
            Assert.Null(sends.UntilUT);
            Assert.Equal(new[] { 157960.0, 172450.0, 179695.0, 186940.0 }, sends.Launches.Take(4).Select(l => Math.Round(l.UT)));
            Assert.Equal(new[] { 157960.0, 172450.0, 179695.0 }, paused.Launches.Select(l => Math.Round(l.UT)));
            Assert.Equal(180395.0, paused.UntilUT.Value, 1);
        }

        /// <summary>The orbits a lane's teleports with a tilt make, in order.</summary>
        internal static OrbitSegment[] Teleports(string lane)
        {
            double Read(System.Text.RegularExpressions.Group g) => double.Parse(g.Value, CultureInfo.InvariantCulture);
            return System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", lane + ".toml")),
                    "body = \"(\\w+)\", sma = \"([0-9.]+)\", inc = \"([0-9.]+)\", lan = \"([0-9.]+)\", axisUT = \"([0-9.]+)\"")
                .Cast<System.Text.RegularExpressions.Match>().Select(m => new OrbitSegment
                {
                    bodyName = m.Groups[1].Value, semiMajorAxis = Read(m.Groups[2]), inclination = Read(m.Groups[3]),
                    longitudeOfAscendingNode = Read(m.Groups[4]), epoch = Read(m.Groups[5]), startUT = Read(m.Groups[5]), endUT = Read(m.Groups[5]) + 1e6,
                }).ToArray();
        }

        /// <summary>
        /// The same of RACE-58 and RACE-59, whose stations are on slightly stretched orbits: the player's ship is on a round one, and beside
        /// the station for about a minute after each teleport.
        /// </summary>
        [Theory]
        [InlineData("RACE-58-rivals-hurrying-ship", "rival-hurrying-loop", 3.5316e12, 0, 4363019.0, 230.0)]
        [InlineData("RACE-58-rivals-hurrying-ship", "rival-hurrying-loop", 3.5316e12, 0, 4363026.0, 230.0)]
        [InlineData("RACE-58-rivals-hurrying-ship", "rival-hurrying-loop", 3.5316e12, 1, 4363160.0, 1000.0)]
        [InlineData("RACE-58-rivals-hurrying-ship", "rival-hurrying-loop", 3.5316e12, 1, 4363213.0, 1000.0)]
        [InlineData("RACE-59-rivals-ship-led-in", "rival-led-in-route", 3.0136321e11, 0, 109898261.0, 230.0)]
        [InlineData("RACE-59-rivals-ship-led-in", "rival-led-in-route", 3.0136321e11, 1, 109898561.0, 230.0)]
        [InlineData("RACE-59-rivals-ship-led-in", "rival-led-in-route", 3.0136321e11, 2, 109898751.0, 230.0)]
        public void ThePlayersShip_IsNearTheStationForAWhile(string lane, string folder, double grav, int teleport, double at, double most)
        {
            StandingLoop loop = Told(folder).Loops.Single();
            StandingLoopLaunch launch = loop.Launches[1];
            // Where the station is by the clock of the game, not by that of the ship.
            StandingLoopBeside dock = loop.LoopWays[launch.Way].Ships.SelectMany(s => s.Besides).Last(b => !b.ByShipsClock);
            Assert.True(BallisticExtrapolator.TryPropagate(launch.Orbits[dock.Orbit], grav, at, out Vector3d there, out _));
            Assert.True(BallisticExtrapolator.TryPropagate(Teleports(lane)[teleport], grav, at, out Vector3d here, out _));
            Assert.InRange((there - here).magnitude, 50.0, most);
        }

        /// <summary>What RACE-58 and RACE-59 are for is in their folders: the ship that hurries, and the one that is led in.</summary>
        [Fact]
        public void TheSecondLaunch_HurriesToItsStation()
        {
            StandingLoopLaunch launch = Told("rival-hurrying-loop").Loops.Single().Launches[1];
            Assert.Equal(4350922.87, launch.UT, 1);
            List<StationHurry> hurries = launch.HurriesOf(Race58LaneLogTests.Ship);
            Assert.Equal(2, hurries.Count);
            Assert.InRange(hurries[0].Seconds, 7.5, 8.0);
            Assert.InRange(hurries[1].Seconds, -8.0, -7.5);
        }

        [Fact]
        public void TheSecondLaunch_IsLedInToItsStation()
        {
            StandingLoop loop = Told("rival-led-in-route").Loops.Single();
            Assert.Equal(102726398.73, loop.Launches[1].UT, 1);
            StandingLoopWayShip ship = loop.LoopWays[loop.Launches[1].Way].Ships.Single(s => s.RecordingId == Race59LaneLogTests.Ship);
            Assert.InRange(ship.Besides.Single().Along.Count, 3, 200);
        }
    }
}
