using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// SCANsat (todo SCANSAT-SCANNERS-AND-MAPS): the coverage a map row carries, the scanners of a
    /// spawned vessel, and the dish that is recorded by its clip. The mod itself is read by the
    /// in-game ScanSatParts cells and the lanes.
    /// </summary>
    [Collection("Sequential")]
    public class ScanSatTests : IDisposable
    {
        private readonly Planetarium previousPlanetarium;

        public ScanSatTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static short[] Map(params (int cell, int bits)[] cells)
        {
            var map = new short[ScanSatCoverage.Cells];
            foreach ((int cell, int bits) in cells) map[cell] = unchecked((short)bits);
            return map;
        }

        // ---------------------------------------------------------- another SCANsat

#pragma warning disable CS0649, IDE0051, IDE0060
        private sealed class KnownData
        {
            public KnownData(CelestialBody body) { }
            public short[,] Coverage { get; }
            public CelestialBody Body { get; }
            private void updateCoverage() { }
        }

        private sealed class WiderData
        {
            public WiderData(CelestialBody body) { }
            public int[,] Coverage { get; }
            public CelestialBody Body { get; }
            private void updateCoverage() { }
        }

        private sealed class Controller<TData>
        {
            public static object controller { get; }
            private bool loaded;
            public List<TData> GetAllData { get; }
            private void addToBodyData(CelestialBody body, TData data) { }
        }

        private static class Util
        {
            public static bool registerSensorExternal(Vessel v, ProtoPartModuleSnapshot m, Part p) => true;
        }
#pragma warning restore CS0649, IDE0051, IDE0060

        private static List<string> MissingMembers(Type controller, Type data, Type util)
        {
            ScanSatProgressAdapter.FindApi(controller, data, util, out List<string> missing);
            return missing;
        }

        // catches: maps said to be kept while every one of them is skipped for its type.
        [Fact]
        public void ACoverageOfAnotherType_IsAMissingMember()
        {
            Assert.Empty(MissingMembers(typeof(Controller<KnownData>), typeof(KnownData), typeof(Util)));
            Assert.Equal(new[] { "Coverage as short[,]" },
                MissingMembers(typeof(Controller<WiderData>), typeof(WiderData), typeof(Util)));
            Assert.Contains("RegisterSensor",
                MissingMembers(typeof(Controller<KnownData>), typeof(KnownData), null));
        }

        [Fact]
        public void AMapOfAnotherSize_IsLeftAloneWithALine()
        {
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = lines.Add;
            ParsekLog.ResetRateLimitsForTesting();
            Assert.True(ScanSatProgressAdapter.HasKnownSize(new short[360, 180], "Mun"));
            Assert.Empty(lines);
            Assert.False(ScanSatProgressAdapter.HasKnownSize(new short[720, 360], "Mun"));
            Assert.Contains("map of 'Mun' is 720 x 360 cells", Assert.Single(lines));
        }

        // ------------------------------------------------------------- the map in a row

        [Fact]
        public void AMap_ComesBackFromItsText_EveryScanKind()
        {
            short[] map = Map((0, 1), (7, 256), (8, 3), (12345, 0x8000), (ScanSatCoverage.Cells - 1, 0x81));
            string text = ScanSatCoverage.Encode(map);
            Assert.True(ModProgressRows.IsSafeText(text));
            Assert.Equal(map, ScanSatCoverage.Decode(text));
            Assert.Equal(Map(), ScanSatCoverage.Decode(ScanSatCoverage.Encode(Map())));
        }

        [Fact]
        public void AFullMap_IsSmall_AndASwathStaysSmall()
        {
            var full = Enumerable.Repeat((short)0x1FF, ScanSatCoverage.Cells).ToArray();
            Assert.InRange(ScanSatCoverage.Encode(full).Length, 1, 1000);
            // One polar pass: a strip five cells wide over every latitude.
            var swath = new short[ScanSatCoverage.Cells];
            for (int lat = 0; lat < 180; lat++)
                for (int w = 0; w < 5; w++) swath[((lat / 3 + w) % 360) * 180 + lat] = 1;
            Assert.InRange(ScanSatCoverage.Encode(swath).Length, 1, 2000);
        }

        [Theory]
        [InlineData("")]
        [InlineData("not a map")]
        public void ADamagedText_IsNoMap(string text) => Assert.Null(ScanSatCoverage.Decode(text));

        [Fact]
        public void ATextOfANewerLayout_OrAWrongLength_IsNoMap()
        {
            Assert.Null(ScanSatCoverage.Decode(ModProgressRows.PackBytes(new byte[] { 2, 0, 0 })));
            Assert.Null(ScanSatCoverage.Decode(ModProgressRows.PackBytes(new byte[] { 1, 1, 0, 9 })));
        }

        [Fact]
        public void OnlyWhatTheRowsDoNotHold_IsMissing_AndASmallGainWaits()
        {
            short[] known = Map((10, 1), (11, 2));
            short[] live = Map((10, 1 | 4), (11, 2), (12, 1));
            Assert.Equal(Map((10, 4), (12, 1)), ScanSatCoverage.Missing(known, live, 2));
            Assert.Null(ScanSatCoverage.Missing(known, live, 3));
            Assert.Null(ScanSatCoverage.Missing(live, known, 1));
            Assert.Equal(live, ScanSatCoverage.Missing(null, live, 1));
        }

        [Fact]
        public void AResetIsALostBit_NewCoverageIsNot()
        {
            Assert.True(ScanSatCoverage.HasLost(Map((5, 3)), Map((5, 1))));
            Assert.False(ScanSatCoverage.HasLost(Map((5, 1)), Map((5, 3), (6, 1))));
        }

        [Fact]
        public void Union_LeavesBothMapsAlone()
        {
            short[] a = Map((1, 1)), b = Map((1, 2), (2, 4));
            Assert.Equal(Map((1, 3), (2, 4)), ScanSatCoverage.Union(a, b));
            Assert.Equal(b, ScanSatCoverage.Union(null, b));
            Assert.Equal(Map((1, 1)), a);
            Assert.NotSame(a, ScanSatCoverage.Union(a, null));
        }

        [Fact]
        public void TheLiveMap_IsReadAndWrittenInOneCellOrder()
        {
            var adapter = new ScanSatProgressAdapter();
            var live = new short[360, 180];
            live[200, 33] = 5;
            live[0, 179] = 1;
            var delta = (short[])adapter.Diff("Kerbin", null, live, everything: true);
            Assert.Equal(Map((200 * 180 + 33, 5), (179, 1)), delta);
            Assert.Null(adapter.Diff("Kerbin", null, live, everything: false));

            var other = new short[360, 180];
            other[200, 33] = 2;
            Assert.Equal(2, ScanSatProgressAdapter.MergeCells(other, delta));
            Assert.Equal(7, other[200, 33]);
            Assert.Equal(1, other[0, 179]);
            Assert.Equal(0, ScanSatProgressAdapter.MergeCells(other, delta));
            Assert.True(adapter.IsCleared("Kerbin", delta, new short[360, 180]));
            Assert.False(adapter.IsCleared("Kerbin", delta, other));
        }

        [Fact]
        public void WithoutTheMod_NothingIsReadOrWritten()
        {
            var adapter = new ScanSatProgressAdapter();
            Assert.False(adapter.TryReadLive(out _));
            Assert.Equal(0, adapter.MergeIntoLive(new Dictionary<string, object> { ["Kerbin"] = Map((1, 1)) }));
            Assert.Equal(0, adapter.RegisterRunningScanners(null));
        }

        // ------------------------------------------------------------- the scanners of a spawned vessel

        [Theory]
        [InlineData("SCANsat", "True", true)]
        [InlineData("ModuleSCANresourceScanner", "True", true)]
        [InlineData("SCANsat", "False", false)]
        [InlineData("SCANsat", null, false)]
        [InlineData("ModuleLight", "True", false)]
        public void ARunningScanner_IsReadFromItsSavedModule(string module, string scanning, bool running)
        {
            var values = new ConfigNode("MODULE");
            if (scanning != null) values.AddValue("scanning", scanning);
            Assert.Equal(running, ScanSatProgressAdapter.IsRunningScanner(module, values));
        }

        // ------------------------------------------------------------- the dish

        internal sealed class ScannerStub : PartModule
        {
            public bool scanning;
            public string animationName;
        }

        private static ScannerStub Scanner(string clip, bool scanning = false)
        {
            ScannerStub s = Module<ScannerStub>(ModPartModuleTable.ScanSatModuleName);
            s.animationName = clip;
            s.scanning = scanning;
            return s;
        }

        [Fact]
        public void TheDish_IsWhereItsClipWasSent_NotWhetherItScans()
        {
            ScannerStub scanner = Scanner("Deploy");
            ModPartModuleEntry entry = Assert.Single(ModPartModulePoll.Cache(MakeVessel("scansat-sar", scanner), "Recorder"));
            float? speed = 0f;
            entry.sharedClipSpeed = () => speed;
            Assert.Equal(ModPartStateRead.Off, entry.ReadState());
            scanner.scanning = true;
            speed = 1f;
            Assert.Equal(ModPartStateRead.On, entry.ReadState());
            // Out of charge: the flag clears, the dish stays out.
            scanner.scanning = false;
            Assert.Equal(ModPartStateRead.On, entry.ReadState());
            speed = -1f;
            Assert.Equal(ModPartStateRead.Off, entry.ReadState());
            // No clip to read on the model: the flag answers.
            speed = null;
            scanner.scanning = true;
            Assert.Equal(ModPartStateRead.On, entry.ReadState());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EachUnfoldAndFold_IsOneEvent(bool background)
        {
            ScannerStub scanner = Scanner("Deploy");
            Vessel v = MakeVessel("scansat-sar", scanner);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            side.Poll(1010.0);
            scanner.scanning = true;
            side.Poll(1020.0);
            side.Poll(1021.0);
            scanner.scanning = false;
            side.Poll(1030.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployableExtended, 1020.0), (PartEventType.DeployableRetracted, 1030.0),
            }, side.Events().Select(e => (e.eventType, e.ut)));
        }

        [Fact]
        public void AScannerWithoutAClip_IsNotRecorded()
        {
            Assert.Null(ModPartModulePoll.Cache(MakeVessel("SCANsat.Tracker", Scanner("", true)), "Recorder"));
            ModPartModuleTable.TryGetRow(ModPartModuleTable.ScanSatModuleName, ModPartStateFamily.Deploy, out ModPartModuleRow row);
            Assert.True(ModPartModulePoll.IsOneWay(row, Scanner(null)));
            Assert.False(ModPartModulePoll.IsOneWay(row, Scanner("Deploy")));
            Assert.False(ModPartModuleTable.Covers("ModuleSCANresourceScanner"));
        }

        [Theory]
        [InlineData("True", true)]
        [InlineData("False", false)]
        public void TheSnapshot_SaysWhereTheDishStands(string scanning, bool open)
        {
            var part = new ConfigNode("PART");
            ConfigNode m = part.AddNode("MODULE");
            m.AddValue("name", "SCANsat");
            m.AddValue("scanning", scanning);
            Assert.Equal(open, GhostVisualBuilder.TryParseSnapshotPartBaseline(part).animateGenericDeployed);
        }
    }
}
