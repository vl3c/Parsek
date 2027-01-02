using System;
using System.Collections.Generic;
using System.IO;
using Xunit;
using Ship = Parsek.LaunchSiteRecoverPrompt.Ship;
using InTheWay = Parsek.LaunchSiteRecoverPrompt.InTheWay;
using Row = Parsek.Patches.LaunchSiteUnnamedVessels.Row;

namespace Parsek.Tests
{
    /// <summary>
    /// The launch site question at the Space Center (owner ruling 2027-01-02): which ground is a launch site,
    /// when it is asked, about which ships, and what the two answers do.
    /// </summary>
    [Collection("Sequential")]
    public class LaunchSiteRecoverPromptTests : IDisposable
    {
        private const double R = 600000.0;
        private readonly List<string> log = new List<string>();
        private readonly Stage stage = new Stage();

        public LaunchSiteRecoverPromptTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = l => log.Add(l);
            LaunchSiteRecoverPrompt.ResetForTesting();
        }

        public void Dispose()
        {
            LaunchSiteRecoverPrompt.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ----- on which launch site does a place stand -----

        private static readonly string[] Sites = { "LaunchPad", "Runway", "Desert_Airfield", "Woomerang_Launch_Site" };

        private static readonly LaunchSiteCircle[] NoCircles = new LaunchSiteCircle[0];

        private static double East(double metres) => SpawnCollisionDetector.KscRunwayLongitude + metres / (R * Math.PI / 180.0);

        private static LaunchSiteZoneHit Ground(string landedAt, double eastOfStart, double north = 0, bool home = true,
            bool stockPlace = true, LaunchSiteCircle[] circles = null, float level = 1f)
            => LaunchSiteGround.At(landedAt, home ? "Kerbin" : "Mun", home,
                SpawnCollisionDetector.KscRunwayLatitude + north / (R * Math.PI / 180.0), East(eastOfStart), R,
                circles ?? NoCircles, Sites, stockPlace, level);

        [Theory]
        [InlineData("Runway", "Runway", "KSC")]
        [InlineData("KSC_Runway_09", "Runway", "KSC")]          // the name of the level 2 runway
        [InlineData("LaunchPad", "Pad", "KSC")]
        [InlineData("KSC_Pad_Grounds", "None", null)]           // the grass around the pad
        [InlineData("KSC_R&D", "None", null)]
        [InlineData("Woomerang_Launch_Site", "Pad", "Woomerang_Launch_Site")]
        public void StocksNameOfTheGroundSaysTheSite(string landedAt, string kind, string site)
        {
            LaunchSiteZoneHit hit = Ground(landedAt, 1500, north: 4000);
            Assert.Equal(kind, hit.Kind.ToString());
            Assert.Equal(site, hit.SiteName);
            Assert.Equal(site == "KSC", hit.IsKsc);
            Assert.False(Ground(landedAt, 1500, north: 4000, home: false).IsHit);
        }

        [Fact]
        public void AModRunwayIsARunway()
        {
            var own = new[] { new LaunchSiteCircle { SiteName = "Desert_Airfield", Kind = KscExclusionZone.Runway, Latitude = -6.5, Longitude = -144 } };
            Assert.Equal(KscExclusionZone.Runway, LaunchSiteGround.SiteNamedBy("Desert_Airfield", own, Sites).Kind);
            Assert.False(LaunchSiteGround.SiteNamedBy("Desert_Airfield", own, Sites).IsKsc);
        }

        [Theory]
        [InlineData(1000, 0, 1f, true)]
        [InlineData(2300, 0, 1f, true)]
        [InlineData(1000, 20, 1f, true)]
        [InlineData(1000, 44, 1f, false)]
        [InlineData(1000, 120, 1f, false)]   // the grass beside it
        [InlineData(3200, 0, 1f, false)]     // past the far end
        [InlineData(2380, 0, 1f, true)]
        [InlineData(2380, 0, 0.5f, false)]   // a lower level ends earlier
        [InlineData(2380, 0, 0f, false)]
        [InlineData(1000, 0, 0f, true)]
        public void TheStripCountsOnlyWhereStockNeverSawTheShip(double east, double north, float level, bool onIt)
        {
            Assert.Equal(onIt, Ground(null, east, north, level: level).Kind == KscExclusionZone.Runway);
            // Stock leaves the grass beside the runway without a name: no launch site.
            Assert.False(Ground("", east, north, level: level).IsHit);
            // Another name is another ground, a moved Space Center has its strip elsewhere.
            Assert.False(Ground("KSC_Crawlerway", east, north).IsHit);
            Assert.False(Ground(null, east, north, stockPlace: false).IsHit);
        }

        [Theory]
        [InlineData("LANDED", "Runway", false, "Runway")]
        [InlineData("LANDED", "", false, "")]           // stock saw it stand there: no name
        [InlineData("LANDED", "", true, null)]          // a predicted landing saved before 1.0.7
        [InlineData("LANDED", null, false, null)]       // one Parsek wrote since
        [InlineData("FLYING", "LaunchPad", false, null)]
        public void TheNameCountsOnlyWhereStockSawTheShipStand(string sit, string landedAt, bool predicted, string name)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", sit);
            if (landedAt != null) snapshot.AddValue("landedAt", landedAt);
            var rec = new Recording { TerminalStateValue = TerminalState.Landed, TerminalPredicted = predicted };
            Assert.Equal(name, LaunchSiteGround.NameStockGave(snapshot, rec));
            // A correction takes the name out.
            VesselSnapshotOps.CorrectUnsafeSnapshotSituation(snapshot, TerminalState.Landed);
            Assert.Equal(name, LaunchSiteGround.NameStockGave(snapshot, rec));
            Assert.Equal(sit == "FLYING" ? null : landedAt, snapshot.GetValue("landedAt"));
        }

        [Fact]
        public void TheIslandAirfieldIsALaunchSiteOnlyWithMakingHistory()
        {
            LaunchSiteRegistry.ReaderForTesting = () => new List<LaunchSiteRegistry.Entry>();
            try
            {
                Assert.False(LaunchSiteGround.SiteNamedBy("Island_Airfield", null, LaunchSiteRegistry.HomeSiteNames()).IsHit);
                Assert.True(LaunchSiteGround.SiteNamedBy("KSC_Runway_09", null, LaunchSiteRegistry.HomeSiteNames()).IsHit);
                LaunchSiteRegistry.ReaderForTesting = () => new List<LaunchSiteRegistry.Entry>
                    { new LaunchSiteRegistry.Entry { Name = "Island_Airfield", BodyName = HomeWorld.HomeBodyName } };
                Assert.True(LaunchSiteGround.SiteNamedBy("Island_Airfield", null, LaunchSiteRegistry.HomeSiteNames()).IsHit);
            }
            finally { LaunchSiteRegistry.ReaderForTesting = null; }
        }

        // ----- which arrival asks -----

        [Theory]
        [InlineData("InSessionOther", null, false, true)]
        [InlineData("InSessionOther", null, true, false)]   // from the editors
        [InlineData("StockRevert", null, false, true)]
        [InlineData("QuickloadFlight", null, false, true)]
        [InlineData("PlainRewind", null, false, false)]
        [InlineData("ReFlyStart", null, false, false)]
        [InlineData("DiscardReFly", null, false, false)]
        [InlineData("Cold", LoadReconcilePolicy.ColdReasonMainMenu, false, true)]
        [InlineData("Cold", LoadReconcilePolicy.ColdReasonSaveFile, false, true)]
        [InlineData("Cold", LoadReconcilePolicy.ColdReasonRewatchReturn, false, false)]
        [InlineData("Cold", LoadReconcilePolicy.ColdReasonOffTimelineReturn, false, false)]
        [InlineData("Cold", LoadReconcilePolicy.ColdReasonBatch, false, false)]
        public void ARewindNeverStopsOnTheQuestion(string kind, string coldReason, bool fromEditor, bool asks)
            => Assert.Equal(asks, LaunchSiteRecoverPrompt.AsksOnArrival(
                (LoadKind)Enum.Parse(typeof(LoadKind), kind), coldReason, fromEditor));

        [Fact]
        public void TheArrivalIsTheLastLoad()
        {
            LaunchSiteRecoverPrompt.NoteLoad(GameScenes.FLIGHT, LoadKind.InSessionOther, null);
            LaunchSiteRecoverPrompt.NoteLoad(GameScenes.SPACECENTER, LoadKind.InSessionOther, null);
            LaunchSiteRecoverPrompt.Begin(stage);
            Assert.Contains(log, l => l.Contains("fromEditor=False asksAboutShipsFound=True"));
            LaunchSiteRecoverPrompt.NoteLoad(GameScenes.EDITOR, LoadKind.InSessionOther, null);
            LaunchSiteRecoverPrompt.NoteLoad(GameScenes.SPACECENTER, LoadKind.InSessionOther, null);
            LaunchSiteRecoverPrompt.Begin(stage);
            Assert.Contains(log, l => l.Contains("fromEditor=True asksAboutShipsFound=False"));
            LaunchSiteRecoverPrompt.NoteLoad(GameScenes.SPACECENTER, LoadKind.PlainRewind, null);
            LaunchSiteRecoverPrompt.Begin(stage);
            Assert.Contains(log, l => l.Contains("kind=PlainRewind coldReason=- fromEditor=False asksAboutShipsFound=False"));
        }

        // ----- which ships -----

        private static Row Standing(uint pid, Action<Row[]> change = null)
        {
            var r = new[] { new Row { Pid = pid, Name = "S" + pid, Type = VesselType.Ship, OnSurface = true, BodyIsHome = true } };
            change?.Invoke(r);
            return r[0];
        }

        [Fact]
        public void OnlyRealShipsAndKerbalsOnASiteAreAskedAbout()
        {
            var site = new LaunchSiteZoneHit { Kind = KscExclusionZone.Runway, SiteName = "KSC", IsKsc = true };
            var rows = new List<Row>
            {
                Standing(1),
                Standing(2, r => r[0].Prelaunch = true),
                Standing(3, r => r[0].IsGhost = true),
                Standing(4, r => r[0].Type = VesselType.Debris),
                Standing(5, r => r[0].Type = VesselType.Flag),
                Standing(6, r => r[0].Type = VesselType.SpaceObject),
                Standing(7, r => r[0].Type = VesselType.Base),
                Standing(8, r => r[0].Type = VesselType.DeployedSciencePart),
                Standing(9, r => r[0].BodyIsHome = false),
                Standing(10, r => r[0].OnSurface = false),
                Standing(11, r => r[0].LandedAt = "elsewhere"),
                Standing(12, r => r[0].Type = VesselType.EVA),
                // Stock itself names the ground under these: it would recover them at the next launch.
                Standing(13, r => { r[0].Type = VesselType.Base; r[0].LandedAt = "KSC_Runway_09"; }),
                Standing(14, r => { r[0].Type = VesselType.DeployedSciencePart; r[0].LandedAt = "LaunchPad"; }),
                Standing(15, r => { r[0].Type = VesselType.Base; r[0].LandedAt = "KSC_Pad_Grounds"; }),
                Standing(16, r => { r[0].Type = VesselType.Debris; r[0].LandedAt = "Runway"; }),
                default,
            };
            List<Ship> ships = LaunchSiteRecoverStage.SelectShips(
                rows, v => v.LandedAt == "elsewhere" ? LaunchSiteZoneHit.None : site, Sites);
            Assert.Equal(new uint[] { 1, 12, 13, 14 }, ships.ConvertAll(s => s.Pid).ToArray());
            Assert.Equal("S1", ships[0].Name);
        }

        // ----- the texts -----

        [Fact]
        public void TheTextsAreShortAndPlain()
        {
            LaunchSiteZoneHit Site(KscExclusionZone kind, string name)
                => new LaunchSiteZoneHit { Kind = kind, SiteName = name, IsKsc = name == "KSC" };
            string pad = LaunchSiteRecoverDialog.BuildMessage("Kerbal X", Site(KscExclusionZone.Pad, "KSC"));
            string runway = LaunchSiteRecoverDialog.BuildMessage("Aeris 3A", Site(KscExclusionZone.Runway, "KSC"));
            string other = LaunchSiteRecoverDialog.BuildMessage("Rover", Site(KscExclusionZone.Pad, "Woomerang_Launch_Site"));
            Assert.Equal("Kerbal X stands on the launch pad. Recover it to keep the launch pad free.", pad);
            Assert.Equal("Aeris 3A stands on the runway. Recover it to keep the runway free.", runway);
            Assert.StartsWith("Rover stands on the launch site ", other);
            Assert.EndsWith(". Recover it to keep the launch site free.", other);
            Assert.StartsWith("A ship stands", LaunchSiteRecoverDialog.BuildMessage("", Site(KscExclusionZone.Pad, "KSC")));
            foreach (string text in new[] { pad, runway, other, LaunchSiteRecoverDialog.Title })
                Assert.DoesNotContain("ghost", text.ToLowerInvariant());
        }

        // ----- a visit -----

        private sealed class Stage : LaunchSiteRecoverPrompt.IStage
        {
            public readonly List<Ship> World = new List<Ship>();
            public readonly List<string> Did = new List<string>();
            public InTheWay Holds;
            public bool RecoverWorks = true;
            public string PressFails;
            public Action Recover, Fly;

            public bool DialogOpen { get; private set; }
            public List<Ship> ReadShips() => new List<Ship>(World);
            public InTheWay ReadInTheWay(bool buildingScreenOpen, int frames)
            {
                InTheWay h = Holds;
                h.BuildingScreen |= buildingScreenOpen;
                return h;
            }
            public string Show(Ship ship, Action onRecover, Action onFly)
            {
                DialogOpen = true;
                Recover = onRecover;
                Fly = onFly;
                Did.Add("show " + ship.Name);
                return "text";
            }
            public void Esc() => DialogOpen = false;
            public void ForgetDialog() => DialogOpen = false;
            public void CloseDialog() { DialogOpen = false; Did.Add("close"); }
            public string PressMarker(uint pid, string handler)
            {
                Assert.False(DialogOpen);
                Did.Add(handler + " " + pid);
                if (PressFails == null && RecoverWorks && handler == "RecoverVessel")
                    World.RemoveAll(s => s.Pid == pid);
                return PressFails;
            }
            public bool StandsInTheWorld(uint pid) => World.Exists(s => s.Pid == pid);
            public void DropWarpRequest() => Did.Add("drop-warp");
            public void Add(uint pid) => World.Add(new Ship
            {
                Pid = pid, Name = "S" + pid,
                Site = new LaunchSiteZoneHit { Kind = KscExclusionZone.Runway, SiteName = "KSC", IsKsc = true },
            });
            public string Log => string.Join("; ", Did.ToArray());
        }

        private LaunchSiteRecoverPrompt Visit(LoadKind kind = LoadKind.InSessionOther)
        {
            LaunchSiteRecoverPrompt.NoteLoad(GameScenes.SPACECENTER, kind, null);
            return LaunchSiteRecoverPrompt.Begin(stage);
        }

        private static void Run(LaunchSiteRecoverPrompt visit, int frames, bool building = false)
        {
            for (int i = 0; i < frames; i++) visit.Tick(building);
        }

        [Fact]
        public void OneShipAfterTheOther_EachRecovered()
        {
            stage.Add(1);
            stage.Add(2);
            LaunchSiteRecoverPrompt visit = Visit();
            Run(visit, LaunchSiteRecoverPrompt.SettleFrames - 1);
            Assert.Equal("", stage.Log);
            Assert.True(LaunchSiteRecoverPrompt.HoldsWarp());
            Run(visit, 60);
            Assert.Equal("show S1", stage.Log);
            Assert.Equal(1u, visit.StandingPid);
            stage.Recover();
            Run(visit, 60);
            Assert.Equal("show S1; RecoverVessel 1; show S2", stage.Log);
            Assert.True(LaunchSiteRecoverPrompt.HoldsWarp());
            stage.Recover();
            Run(visit, 60);
            Assert.Equal("show S1; RecoverVessel 1; show S2; RecoverVessel 2", stage.Log);
            Assert.True(visit.FoundClear);
            Assert.False(LaunchSiteRecoverPrompt.HoldsWarp());
            Assert.Contains(log, l => l.Contains("[LaunchSiteAsk]") && l.Contains("Launch site cleared: ship='S2' pid=2 recovered"));
        }

        [Fact]
        public void EscDoesNotCloseIt()
        {
            stage.Add(1);
            LaunchSiteRecoverPrompt visit = Visit();
            Run(visit, 90);
            stage.Esc();
            Run(visit, 1);
            Assert.True(stage.DialogOpen);
            Assert.Equal("show S1; show S1", stage.Log);
        }

        [Fact]
        public void FlyGoesThroughTheMarker_AndDropsTheWarp()
        {
            stage.Add(1);
            LaunchSiteRecoverPrompt visit = Visit();
            Run(visit, 90);
            stage.Fly();
            Assert.Equal("show S1; drop-warp", stage.Log);
            Run(visit, 2);
            Assert.Equal("show S1; drop-warp; FlyVessel 1", stage.Log);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnAnswerThatDoesNothing_IsNotAskedAgain(bool throwsBack)
        {
            stage.Add(1);
            stage.RecoverWorks = false;
            stage.PressFails = throwsBack ? "markers=False" : null;
            LaunchSiteRecoverPrompt visit = Visit();
            Run(visit, 90);
            stage.Recover();
            Run(visit, 600);
            Assert.Equal("show S1; RecoverVessel 1", stage.Log);
            Assert.False(LaunchSiteRecoverPrompt.HoldsWarp());
            Assert.Contains(log, l => l.Contains("[WARN]") && l.Contains("Launch site answer Recover had no effect: ship='S1' pid=1"));
        }

        [Fact]
        public void AfterARewind_OnlyAShipThatComesLaterIsAskedAbout()
        {
            stage.Add(1);
            LaunchSiteRecoverPrompt visit = Visit(LoadKind.PlainRewind);
            Assert.False(LaunchSiteRecoverPrompt.HoldsWarp());
            Run(visit, 200);
            Assert.Equal("", stage.Log);
            stage.Add(2);
            Run(visit, 60);
            Assert.Equal("show S2", stage.Log);
        }

        [Fact]
        public void AShipThatComesBackDuringTheVisit_IsAskedAboutAtOnce()
        {
            LaunchSiteRecoverPrompt visit = Visit();
            Run(visit, 200);
            stage.Add(7);
            Run(visit, 60);
            Assert.Equal("show S7", stage.Log);
        }

        [Fact]
        public void TheQuestionWaitsForWhatStandsInFrontOfIt()
        {
            Assert.Null(LaunchSiteRecoverPrompt.WhyItWaits(default));
            stage.Add(1);
            LaunchSiteRecoverPrompt visit = Visit();
            foreach (InTheWay h in new[]
            {
                new InTheWay { ReFlyOrMergeJournal = true }, new InTheWay { Rewatch = true }, new InTheWay { OtherDialog = true },
                new InTheWay { RecoverySummary = true }, new InTheWay { NoMarkers = true },
            })
            {
                stage.Holds = h;
                Run(visit, 90);
                Assert.Equal("", stage.Log);
                // A Re-Fly or a rewatch does not hold a warp: nothing is asked while it runs.
                Assert.Equal(!h.ReFlyOrMergeJournal && !h.Rewatch, LaunchSiteRecoverPrompt.HoldsWarp());
            }
            stage.Holds = default;
            Run(visit, 90, building: true);
            Assert.Equal("", stage.Log);
            Run(visit, 60);
            Assert.Equal("show S1", stage.Log);
        }

        [Fact]
        public void LeavingTheSpaceCenterTakesTheDialogDown()
        {
            stage.Add(1);
            LaunchSiteRecoverPrompt visit = Visit();
            Run(visit, 90);
            visit.End();
            Assert.Equal("show S1; close; drop-warp", stage.Log);
            Assert.Null(LaunchSiteRecoverPrompt.Current);
            Assert.False(LaunchSiteRecoverPrompt.HoldsWarp());
        }

        [Fact]
        public void AWarpThePlayerWalkedAwayFrom_DoesNotRunInTheNextScene()
        {
            // The scene closes while the warp still waits for the first look.
            stage.Add(1);
            LaunchSiteRecoverPrompt visit = Visit();
            Run(visit, 5);
            Assert.True(LaunchSiteRecoverPrompt.HoldsWarp());
            visit.End();
            Assert.Equal("drop-warp", stage.Log);
            // A visit that is over already has nothing to drop.
            visit.End();
            Assert.Equal("drop-warp", stage.Log);

            WarpToTimeRequest.SetDeferredKscWarp(2, 3, 4, 5);
            Assert.False(WarpToTimeConsumer.TakeDeferredKscWarp(GameScenes.EDITOR, out _, out _, out _, out _));
            Assert.False(WarpToTimeRequest.HasDeferredKscWarp);
            Assert.Contains(log, l => l.Contains("Deferred flight warp not run: the player has left the Space Center for EDITOR"));
            WarpToTimeRequest.SetDeferredKscWarp(2, 3, 4, 5);
            Assert.True(WarpToTimeConsumer.TakeDeferredKscWarp(GameScenes.SPACECENTER, out int y, out int d, out int h, out int m));
            Assert.Equal("2 3 4 5", $"{y} {d} {h} {m}");
            Assert.False(WarpToTimeConsumer.TakeDeferredKscWarp(GameScenes.SPACECENTER, out _, out _, out _, out _));
        }

        [Fact]
        public void AnOpenBuildingScreenAlone_DoesNotHoldTheWarp()
        {
            LaunchSiteRecoverPrompt visit = Visit();
            Run(visit, 2 * LaunchSiteRecoverPrompt.SettleFrames, building: true);
            Assert.False(LaunchSiteRecoverPrompt.HoldsWarp());
            // A ship that is there is asked about when the screen closes, and holds it.
            stage.Add(1);
            Run(visit, 60, building: true);
            Assert.True(LaunchSiteRecoverPrompt.HoldsWarp());
            Assert.Equal("", stage.Log);
            Run(visit, 60);
            Assert.Equal("show S1", stage.Log);
        }

        [Fact]
        public void TheAdministrationBuildingIsABuildingScreen()
        {
            var markers = new KscMarkerRefresh();
            Assert.False(markers.BuildingScreenOpen);
            markers.OnAdministrationOpen();
            Assert.True(markers.BuildingScreenOpen);
            markers.OnAdministrationClose();
            Assert.False(markers.BuildingScreenOpen);
            string code = Code("Controllers/KscMarkerRefresh.cs");
            foreach (string half in new[] { "Spawn.Add(OnAdministrationOpen)", "Despawn.Add(OnAdministrationClose)",
                "Spawn.Remove(OnAdministrationOpen)", "Despawn.Remove(OnAdministrationClose)" })
                Assert.Contains("GameEvents.onGUIAdministrationFacility" + half, code);
        }

        [Fact]
        public void WithAutomation_ItComesOnlyToTheLaneThatAsks()
        {
            stage.Add(1);
            LaunchSiteRecoverPrompt.HeldForAutomation = true;
            LaunchSiteRecoverPrompt visit = Visit();
            Run(visit, 200);
            Assert.Equal("", stage.Log);
            Assert.False(LaunchSiteRecoverPrompt.HoldsWarp());
            // Held back, not hidden: the log names each ship once, one that comes later too.
            stage.Add(2);
            Run(visit, 200);
            Assert.Equal("", stage.Log);
            Assert.Single(log, l => l.Contains("Launch site question held back for automation: ship='S1' pid=1 "));
            Assert.Single(log, l => l.Contains("Launch site question held back for automation: ship='S2' pid=2 "));
            stage.World.RemoveAll(s => s.Pid == 2);
            // An arrival that would not have asked names nothing.
            log.Clear();
            Run(Visit(LoadKind.PlainRewind), 200);
            Assert.DoesNotContain(log, l => l.Contains("held back for automation"));

            LaunchSiteRecoverPrompt.LaneWantsNextArrival = true;
            Run(Visit(), 90);
            Assert.Equal("show S1", stage.Log);
            Assert.False(LaunchSiteRecoverPrompt.LaneWantsNextArrival);

            // op=raise asks on any arrival, and the answer is then followed.
            stage.Did.Clear();
            visit = Visit(LoadKind.PlainRewind);
            Assert.True(visit.AskNow());
            stage.Recover();
            Run(visit, 60);
            Assert.Equal("show S1; RecoverVessel 1", stage.Log);
            Assert.False(visit.AskNow());

            // Asked again right after an answer, that answer is seen through first.
            stage.Add(3);
            stage.Add(4);
            Assert.True(visit.AskNow());
            stage.Recover();
            Assert.True(visit.AskNow());
            Assert.Equal(4u, visit.StandingPid);
        }

        // ----- the wiring -----

        private static string Code(string rel) => SourceScanText.ReadCode(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", rel));

        [Fact]
        public void TheSpaceCenterRunsIt_AndTheDeferredWarpWaits()
        {
            string ksc = Code("Controllers/ParsekKSC.cs");
            Assert.Contains("LaunchSiteRecoverPrompt.Current?.Tick(markerRefresh.BuildingScreenOpen);", ksc);
            string stageCode = Code("Controllers/LaunchSiteRecoverStage.cs");
            Assert.Contains("visit = LaunchSiteRecoverPrompt.Begin(this);", stageCode);
            Assert.Contains("private void OnDestroy() => visit?.End();", stageCode);
            Assert.Contains("LaunchSiteRecoverPrompt.NoteLoad(HighLogic.LoadedScene, refined, facts.ColdReason);",
                Code("Controllers/ParsekScenario.LoadSteps.cs"));
            string warp = Code("Controllers/WarpToTimeConsumer.cs");
            int wait = warp.IndexOf("LaunchSiteRecoverPrompt.HoldsWarp()", StringComparison.Ordinal);
            Assert.InRange(wait, 1, warp.IndexOf(
                "TakeDeferredKscWarp(HighLogic.LoadedScene, out int year", StringComparison.Ordinal));
            foreach (string path in new[] { "Controllers/VesselSpawner.cs", "Controllers/VesselSpawner.Respawn.cs" })
                Assert.Contains("NameTheRunwayUnderneath(spawnNode, nameSource);", Code(path));
            Assert.Contains("LaunchSiteRecoverPrompt.HeldForAutomation = true;", Code("TestCommands/ParsekTestCommandAddon.cs"));
        }
    }
}
