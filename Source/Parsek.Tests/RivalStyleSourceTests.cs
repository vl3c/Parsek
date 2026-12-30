using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary><see cref="RivalStyleSource"/> (multiplayer R3W-15) over a store built from two rivals' files.</summary>
    [Collection("Sequential")]
    public class RivalStyleSourceTests : IDisposable
    {
        private readonly RivalStore store;
        private readonly RivalStyleSource styles;

        public RivalStyleSourceTests()
        {
            Reset();
            var race = new RaceFolderBuilder();
            RacePlayerBuilder ana = race.Player("Ana")
                .Fly(RaceFolderBuilder.Flight("a1", 100, 150, "Kerbal X"), RaceFolderBuilder.Flight("a2", 110, 140, "Hauler"))
                .Share("2026-12-22T18:30:00Z");
            RacePlayerBuilder bo = race.Player("Bo")
                .Fly(RaceFolderBuilder.Flight("a1", 200, 250, "Hopper")).Share("2026-12-22T18:40:00Z");
            var folder = new InMemoryRaceFolder();
            new RivalCacheBuilder(ana, bo).WriteTo(folder);
            store = RivalStore.Build(RivalCache.ReadVerdicts(folder), folder, RivalFlightFlattenTests.Body, GameCalendar.StockKerbin);
            styles = new RivalStyleSource(store.Looks);
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            RaceGate.Clear(out _);
        }

        [Fact]
        public void OneStylePerPlayer_WithTheNameAndTheColorOfTheLook()
        {
            Assert.Equal(3, store.Flights.Count);
            PlaybackTrajectoryStyle[] all = store.Flights.Select((f, i) => styles.StyleFor(i, f)).ToArray();
            Assert.Same(all[0], all[1]);
            Assert.NotSame(all[0], all[2]);
            Assert.Equal(new[] { "Ana: ", "Ana: ", "Bo: " }, all.Select(s => s.LabelPrefix));
            Assert.Equal(new[] { "Ana: Kerbal X", "Ana: Hauler", "Bo: Hopper" }, store.Flights.Select(styles.LabelOf));
        }

        [Fact]
        public void EachLookHasItsOwnColor()
        {
            var looks = Enumerable.Range(0, RaceLookTable.LookCount)
                .ToDictionary(i => i == 1 ? store.Flights[0].Header.PlayerId : "p" + i, i => new StandingLook { DisplayName = "N" + i, Look = i });
            Color color = new RivalStyleSource(looks).StyleOf(store.Flights[0]).Color;

            int rgb = RaceLookTable.LookAt(1).UiRgb;
            Color32 bytes = color;
            Assert.Equal(rgb, bytes.r << 16 | bytes.g << 8 | bytes.b);
            Assert.Equal(1f, color.a);
        }

        [Fact]
        public void EveryKerbalOfARival_IsBuiltInTheRivalsLook()
        {
            var looks = new Dictionary<string, StandingLook>
            {
                [store.Flights[0].Header.PlayerId] = new StandingLook { DisplayName = "Ana", Look = 1 },
            };
            var ana = new RivalStyleSource(looks);
            GhostBuildOptions options = ana.OptionsFor(0, store.Flights[0]);

            Assert.Same(options, ana.OptionsFor(1, store.Flights[1]));
            Assert.Equal(1, Assert.IsType<RaceLookDresser>(options.Dresser).Look);
            Assert.Null(ana.OptionsFor(2, store.Flights[2]));
            looks[store.Flights[0].Header.PlayerId] = new StandingLook { DisplayName = "Ana", Look = 1, Suit = 3 };
            var other = new RivalStyleSource(looks);
            Assert.Equal(3, Assert.IsType<RaceLookDresser>(other.OptionsFor(0, store.Flights[0]).Dresser).Look);
            Assert.Equal(ana.StyleOf(store.Flights[0]).Color, other.StyleOf(store.Flights[0]).Color);
            Assert.Null(ana.OptionsFor(0, new Recording { RecordingId = "a1" }));
        }

        [Fact]
        public void NoStyle_ForTheOwnRecordings_AndForAPlayerWithoutALook()
        {
            Assert.Null(styles.StyleFor(0, new Recording { RecordingId = "a1" }));
            var none = new RivalStyleSource(new Dictionary<string, StandingLook>());
            Assert.Null(none.StyleFor(0, store.Flights[0]));
            Assert.Null(none.LabelOf(store.Flights[0]));
        }

        [Fact]
        public void DebrisHasAStyleAndNoLabel()
        {
            RivalFlightHeader header = store.Flights[0].Header;
            header.IsDebris = true;
            var debris = new RivalFlight(header);
            Assert.NotNull(styles.StyleOf(debris));
            Assert.Null(styles.LabelOf(debris));
        }
    }
}
