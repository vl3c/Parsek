using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using Route = Parsek.ParsekFlightSplitBrancher.FiredShotRoute;

namespace Parsek.Tests
{
    /// <summary>
    /// The shots of Impact!'s gun (todo IMPACT-GUN-SHOTS): the mod builds a new vessel without any
    /// separation event, so <c>onVesselCreate</c> notes the shot and the next frame, or the focus
    /// change before it, records it as a separation of the ship that fired.
    /// </summary>
    [Collection("Sequential")]
    public class GunShotRecordingTests : IDisposable
    {
        private const uint ShipPid = 71u, ShotPid = 72u, OtherPid = 73u;
        private readonly List<string> logLines = new List<string>();
        private readonly Planetarium previousPlanetarium;

        public GunShotRecordingTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ stubs

        private static void Set(object target, Type type, string field, object value)
        {
            FieldInfo f = type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.True(f != null, type.Name + "." + field);
            f.SetValue(target, value);
        }

        private static Part PartWith(params string[] modules)
        {
            Part part = Alive<Part>();
            part.partName = "stub";
            part.children = new List<Part>();
            PartModuleList list = Uninit<PartModuleList>();
            Set(list, typeof(PartModuleList), "modules", modules.Select(name =>
            {
                PartModule module = name == "ModuleCommand" ? Alive<ModuleCommand>() : Alive<PartModule>();
                module.moduleName = name;
                return module;
            }).ToList());
            Set(list, typeof(PartModuleList), "part", part);
            Set(part, typeof(Part), "modules", list);
            return part;
        }

        private static Vessel ShipOf(uint pid, params Part[] parts)
        {
            Vessel ship = Vessel(pid, alive: true, body: null);
            ship.parts = parts.ToList();
            ship.rootPart = parts[0];
            foreach (Part part in parts) part.vessel = ship;
            return ship;
        }

        /// <summary>A shot as the event finds it: a vessel of its own, its part still under the ship's root.</summary>
        private static Vessel ShotOf(Vessel ship, string module = ParsekFlightSplitBrancher.ShotModuleName)
        {
            Vessel shot = ShipOf(ShotPid, PartWith("ModuleCommand", module));
            shot.rootPart.parent = ship?.rootPart;
            return shot;
        }

        private static ParsekFlight Flight() => Alive<ParsekFlight>();

        private int Logged(string text) => logLines.Count(l => l.Contains(text));

        // ------------------------------------------------------------------ which recorder

        [Theory]
        [InlineData(ShipPid, ShipPid, false, 0u, Route.Live)]
        // Just handed over: the live recorder still holds it until the flush that follows.
        [InlineData(ShipPid, ShipPid, true, ShipPid, Route.Live)]
        [InlineData(ShipPid, 0u, true, 0u, Route.Background)]
        // The focus came back from the shot to the gun: a member that is watched too.
        [InlineData(ShipPid, OtherPid, true, ShipPid, Route.Background)]
        [InlineData(ShipPid, 0u, false, ShipPid, Route.Watch)]
        [InlineData(ShipPid, OtherPid, false, OtherPid, Route.None)]
        [InlineData(ShipPid, 0u, false, 0u, Route.None)]
        [InlineData(0u, 0u, false, 0u, Route.None)]
        internal void AShot_GoesToWhoeverRecordsTheShipThatFired(
            uint ship, uint live, bool member, uint watched, Route expected)
        {
            var map = new Dictionary<uint, string>();
            if (member) map[ShipPid] = "rec";
            Assert.Equal(expected, ParsekFlightSplitBrancher.RouteFiredShot(ship, live, map, watched));
            if (!member)
                Assert.Equal(expected, ParsekFlightSplitBrancher.RouteFiredShot(ship, live, null, watched));
        }

        // ------------------------------------------------------------------ the event

        [Fact]
        public void AShot_IsNotedAtTheEvent_AndHandledOnce()
        {
            ParsekFlightSplitBrancher brancher = Flight().SplitBrancher;
            Vessel ship = ShipOf(ShipPid, PartWith("ModuleCommand"));
            brancher.OnVesselCreate(ShotOf(ship));
            Assert.Equal(1, Logged("Gun shot noted: shotPid=72 shipPid=71"));
            Assert.Equal(0, Logged("route="));

            brancher.RecordFiredShots("update");
            brancher.RecordFiredShots("update");
            // Nothing records the ship here, so the shot is somebody else's business.
            Assert.Equal(1, Logged("Gun shot: shotPid=72 name='Stub 72' shipPid=71 route=None ut=1000.00 (update)"));
        }

        [Fact]
        public void AnyOtherNewVessel_IsNoShot()
        {
            ParsekFlightSplitBrancher brancher = Flight().SplitBrancher;
            Vessel ship = ShipOf(ShipPid, PartWith("ModuleCommand"));
            brancher.OnVesselCreate(null);
            brancher.OnVesselCreate(ShipOf(OtherPid, PartWith("ModuleCommand")));
            brancher.OnVesselCreate(ShotOf(ship, "KineticImpactorExperiment"));
            brancher.RecordFiredShots("update");
            Assert.Empty(logLines);
        }

        [Fact]
        public void AShotWithoutAShip_IsRefusedWithAWarning()
        {
            ParsekFlightSplitBrancher brancher = Flight().SplitBrancher;
            brancher.OnVesselCreate(ShotOf(null));
            brancher.RecordFiredShots("update");
            Assert.Equal(1, Logged("Gun shot not recorded: the ship that fired it is unknown (shotPid=72)"));
            Assert.Single(logLines);
        }

        [Fact]
        public void AShotDestroyedBeforeTheNextFrame_IsNotRecorded()
        {
            ParsekFlightSplitBrancher brancher = Flight().SplitBrancher;
            Vessel shot = ShotOf(ShipOf(ShipPid, PartWith("ModuleCommand")));
            brancher.OnVesselCreate(shot);
            Set(shot, typeof(UnityEngine.Object), "m_CachedPtr", IntPtr.Zero);
            brancher.RecordFiredShots("update");
            Assert.Equal(1, Logged("Gun shot not recorded: the shot is gone (update)"));
        }

        [Fact]
        public void AShotFiredWhileATreeIsRestored_Waits()
        {
            ParsekFlightSplitBrancher brancher = Flight().SplitBrancher;
            brancher.OnVesselCreate(ShotOf(ShipOf(ShipPid, PartWith("ModuleCommand"))));
            bool before = ParsekFlight.restoringActiveTree;
            try
            {
                ParsekFlight.restoringActiveTree = true;
                brancher.RecordFiredShots("update");
                Assert.Equal(0, Logged("route="));
            }
            finally
            {
                ParsekFlight.restoringActiveTree = before;
            }
            brancher.RecordFiredShots("update");
            Assert.Equal(1, Logged("route=None"));
        }

        // ------------------------------------------------------------------ no Re-Fly for a shot

        [Fact]
        public void AShot_IsNoReFlySlot_AndTheGunShipIs()
        {
            Assert.False(ParsekFlight.IsReFlyControllableVessel(
                ShipOf(ShotPid, PartWith("ModuleCommand", ParsekFlightSplitBrancher.ShotModuleName))));
            Assert.Equal(1, Logged("command=0 rock=0 shot=1 controllable=False"));
            Assert.True(ParsekFlight.IsReFlyControllableVessel(
                ShipOf(ShipPid, PartWith("ModuleCommand"), PartWith("KineticImpactorExperiment"))));
        }

        // ------------------------------------------------------------------ wiring

        private static string Method(string source, string signature)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, signature);
            return SourceScanText.BraceMatchedBlock(source, source.IndexOf('{', at));
        }

        private static string Code(string file)
            => SourceScanText.ReadCode(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "Parsek", "Controllers", file)));

        [Fact]
        public void TheEventIsSubscribedAndLeft_AndShotsAreRecordedBeforeTheFocusOrTheRecordingMoves()
        {
            string flight = Code("ParsekFlight.cs");
            Assert.Contains("GameEvents.onVesselCreate.Add(OnVesselCreateForGunShot);", flight);
            Assert.Contains("GameEvents.onVesselCreate.Remove(OnVesselCreateForGunShot);", flight);
            Assert.Contains("SplitBrancher.RecordFiredShots(\"update\");", flight);

            string onSwitch = Method(Code("ParsekFlight.SwitchContinuation.cs"),
                "internal void OnVesselSwitchComplete(Vessel newVessel)");
            int shots = onSwitch.IndexOf("RecordFiredShots(\"vessel-switch\")", StringComparison.Ordinal);
            Assert.InRange(shots, 0, onSwitch.IndexOf("MoveLiveRecorderToBackground(", StringComparison.Ordinal));
            string farBuild = Method(Code("ParsekFlight.SwitchContinuation.cs"),
                "internal void LeaveRecordedShipyardBeforeStockSaves(Vessel ship)");
            shots = farBuild.IndexOf("RecordFiredShots(", StringComparison.Ordinal);
            Assert.InRange(shots, 0, farBuild.IndexOf("MoveLiveRecorderToBackground(", StringComparison.Ordinal));

            string flush = Method(Code("ParsekFlightSplitBrancher.cs"), "internal bool FlushPendingSplits(");
            Assert.InRange(flush.IndexOf("RecordFiredShots(reason, parentRecorderHint)", StringComparison.Ordinal), 0,
                flush.IndexOf("EmitPendingSplitNow(", StringComparison.Ordinal));
        }
    }
}
