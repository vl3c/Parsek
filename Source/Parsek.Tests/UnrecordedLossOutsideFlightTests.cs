using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship no recording covers that stock deletes at the Space Center or in the Tracking
    /// Station (<c>Vessel.CheckKill</c>'s ground half runs there, then <c>Vessel.Die</c>) leaves an
    /// unrecorded departure like one lost in flight (todo SHIP-LOST-IN-WARP-OUTSIDE-FLIGHT-NOT-NOTED).
    /// The scenario's real subscription is driven with stock's own event.
    /// </summary>
    [Collection("Sequential")]
    public class UnrecordedLossOutsideFlightTests : IDisposable
    {
        private const uint Pid = 4711;
        private const string ShipGuid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const double T = 13000.0;

        private readonly List<string> logLines = new List<string>();
        private readonly GameScenes priorScene = HighLogic.LoadedScene;
        private readonly Planetarium priorPlanetarium = Planetarium.fetch;
        private readonly ParsekScenario scenario;

        public UnrecordedLossOutsideFlightTests()
        {
            RecordingStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            UnrecordedDepartures.ResetForTesting();
            ParsekRemovalContractGuard.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var clock = (Planetarium)FormatterServices.GetUninitializedObject(typeof(Planetarium));
            MarkAlive(clock);
            clock.time = T;
            Planetarium.fetch = clock;

            scenario = new ParsekScenario();
            typeof(ParsekScenario).GetMethod("SubscribeVesselLifecycleEvents", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(scenario, null);
        }

        public void Dispose()
        {
            scenario.OnDestroy();
            HighLogic.LoadedScene = priorScene;
            Planetarium.fetch = priorPlanetarium;
            RecordingStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            UnrecordedDepartures.ResetForTesting();
            ParsekRemovalContractGuard.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // Unity's == reads an object with no native pointer as null.
        private static void MarkAlive(UnityEngine.Object o)
            => typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(o, new IntPtr(1));

        private static Vessel Ship(VesselType type = VesselType.Probe, DiscoveryLevels known = DiscoveryLevels.Owned)
        {
            var v = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            MarkAlive(v);
            v.persistentId = Pid;
            v.id = new Guid(ShipGuid);
            v.vesselName = "Doomed";
            v.vesselType = type;
            v.parts = new List<Part>();
            var info = (DiscoveryInfo)FormatterServices.GetUninitializedObject(typeof(DiscoveryInfo));
            typeof(DiscoveryInfo).GetProperty("Level").SetValue(info, known, null);
            typeof(Vessel).GetField("discoveryInfo", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .SetValue(v, info);
            return v;
        }

        private static void StockDie(Vessel v) => GameEvents.onVesselWillDestroy.Fire(v);

        [Theory]
        [InlineData(GameScenes.SPACECENTER)]
        [InlineData(GameScenes.TRACKSTATION)]
        public void AShipStockDeletesOutsideFlight_LeavesADeparture(GameScenes scene)
        {
            HighLogic.LoadedScene = scene;

            StockDie(Ship());

            UnrecordedDepartures.Entry e = Assert.Single(UnrecordedDepartures.Entries);
            Assert.Equal(Pid, e.Pid);
            Assert.Equal(ShipGuid, e.Guid);
            Assert.Equal(T, e.UT);
            Assert.Equal(UnrecordedDepartures.KindDestroyed, e.Kind);
            Assert.Contains(logLines, l => l.Contains("Unrecorded vessel left the world: pid=4711"));
        }

        [Fact]
        public void InFlight_TheFlightSceneOwnsTheNote()
        {
            HighLogic.LoadedScene = GameScenes.FLIGHT;
            StockDie(Ship());
            Assert.Empty(UnrecordedDepartures.Entries);
        }

        [Fact]
        public void ParseksOwnRemoval_AndARecordedShip_LeaveNone()
        {
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            Vessel removed = Ship();
            ParsekRemovalContractGuard.NoteRemoval(removed, removed.id, removed.persistentId, "test");
            StockDie(removed);
            using (RemovedReplayFlags.BeginParsekRemoval())
                StockDie(Ship());
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                VesselName = "Doomed", VesselPersistentId = Pid, RecordedVesselGuid = ShipGuid,
            });
            StockDie(Ship());
            Assert.Empty(UnrecordedDepartures.Entries);
        }

        [Fact]
        public void AnUntrackedAsteroidStockExpires_LeavesNone_ATrackedOneDoes()
        {
            HighLogic.LoadedScene = GameScenes.TRACKSTATION;
            StockDie(Ship(VesselType.SpaceObject, DiscoveryLevels.Presence));
            Assert.Empty(UnrecordedDepartures.Entries);
            Assert.Contains(logLines, l => l.Contains("pid=4711") && l.Contains("untracked-space-object"));

            StockDie(Ship(VesselType.SpaceObject, DiscoveryLevels.Owned));
            Assert.Single(UnrecordedDepartures.Entries);
        }

        [Fact]
        public void TheHandlerGoesWithTheScenario()
        {
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            scenario.OnDestroy();
            StockDie(Ship());
            Assert.Empty(UnrecordedDepartures.Entries);
        }
    }
}
