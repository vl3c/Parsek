using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Kerbal Konstructs and the packs built on it (KSC Enhanced): a flight from a copy of a stock
    /// pad or runway keeps that site's name, an opened site's price and the extra recovery money are
    /// filed under the mod's name, and a copied building is a building with a readable name. The
    /// stand-ins carry the shapes of version 1.12.3.0. Todo LAUNCH-SITE-MOD-SUPPORT-PRIORITY.
    /// </summary>
    [Collection("Sequential")]
    public class KerbalKonstructsTests : IDisposable
    {
        private const double KerbinRadius = 600000.0;
        private const string PadObject = "8868fe0c-eaee-4ddd-8d9a-8d3332c6d56e";
        private readonly List<string> logLines = new List<string>();

        public KerbalKonstructsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            Reset();
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            LaunchSiteRegistry.ResetForTesting();
            ModMoneyScope.ResetForTesting();
            KerbalKonstructsCompat.ResetForTesting();
            AddedBuildings.ResetForTesting();
        }

#pragma warning disable IDE0051, IDE0060, CS0649
        private class SiteShape { public string LaunchSiteName = ""; }
        private class ModelShape { internal string title = KerbalKonstructsCompat.UntitledModel; }
        private class InstanceShape { public SiteShape launchSite; internal ModelShape model; }
        private class WindowShape
        {
            public void drawBaseManagerWindow(int windowID) { }
            public void drawBaseManagerWindow() { }
        }
#pragma warning restore IDE0051, IDE0060, CS0649

        // ---------------- which site a flight starts from ----------------

        // KSC Enhanced: "KSC Runway 2" is a copy of the stock runway, so its ground says "Runway".
        [Theory]
        [InlineData(true, "KSC Runway 2", "Runway", null, "KSC Runway 2")]        // rolled out there
        [InlineData(true, "Runway", "Runway", null, "Runway")]                   // rolled out on the stock one
        [InlineData(false, "Launch Pad", "Runway", "KSC Runway 2", "KSC Runway 2")] // came back to a parked plane
        [InlineData(false, "KSC Runway 2", "Runway", null, "Runway")]              // the last launch is not this ship's
        [InlineData(false, "Launch Pad", "Mun Pad", "Other Pad", "Mun Pad")]       // the ground names a mod site itself
        [InlineData(false, "Launch Pad", null, "Launch Pad 2", "Launch Pad 2")]
        [InlineData(false, "Launch Pad", null, null, "Launch Pad")]
        [InlineData(true, null, "Runway", null, "Runway")]
        // Recorded again in the launch's own scene, after landing somewhere else.
        [InlineData(true, "Runway", "Island_Airfield", null, "Island_Airfield")]
        [InlineData(true, "Runway", "Runway", "KSC Runway 2", "KSC Runway 2")]
        [InlineData(false, null, null, null, null)]
        public void ChooseStartSite_NamesTheSiteTheShipStandsOn(
            bool fresh, string launchedFrom, string landedAt, string addedSite, string expected)
        {
            Assert.Equal(expected, FlightRecorder.ChooseStartSite(fresh, launchedFrom, landedAt, addedSite));
        }

        [Fact]
        public void AddedSiteAt_TakesTheNearestWithinItsCircle_OnTheSameBody()
        {
            double meter = 180.0 / (Math.PI * KerbinRadius);
            LaunchSiteRegistry.SpotReaderForTesting = () => new List<LaunchSiteRegistry.SpawnSpot>
            {
                new LaunchSiteRegistry.SpawnSpot { Name = "Launch Pad 2", BodyName = "Kerbin" },
                new LaunchSiteRegistry.SpawnSpot { Name = "Helipad", BodyName = "Kerbin", Latitude = 60 * meter },
                new LaunchSiteRegistry.SpawnSpot { Name = "Mun Pad", BodyName = "Mun", Latitude = 200 * meter },
            };
            Assert.Equal("Launch Pad 2", LaunchSiteRegistry.AddedSiteAt("Kerbin", 20 * meter, 0, KerbinRadius));
            Assert.Equal("Helipad", LaunchSiteRegistry.AddedSiteAt("Kerbin", 40 * meter, 0, KerbinRadius));
            Assert.Null(LaunchSiteRegistry.AddedSiteAt("Kerbin", 111 * meter, 0, KerbinRadius));
            Assert.Null(LaunchSiteRegistry.AddedSiteAt("Kerbin", 200 * meter, 0, KerbinRadius));
            Assert.Null(LaunchSiteRegistry.NearestSite(null, "Kerbin", 0, 0, KerbinRadius));
        }

        // The put-away circles and the name a flight is given must agree on what "on the site" means.
        [Fact]
        public void SiteRadius_IsThePutAwayRadius()
        {
            Assert.Equal(SpawnCollisionDetector.DefaultKscExclusionRadiusMeters, LaunchSiteRegistry.SiteRadiusMeters);
        }

        // ---------------- money ----------------

        // catches: a cheat made while some other mod's scope is open filed as that mod's.
        [Fact]
        public void CheatReason_IsTheModsOnlyInAScopeOpenedForIt()
        {
            Assert.Null(ModMoneyScope.ReasonFor(TransactionReasons.Cheating, -1));
            int before = ModMoneyScope.Open("A");
            Assert.Null(ModMoneyScope.ReasonFor(TransactionReasons.Cheating, -1));
            Assert.Equal("A", ModMoneyScope.ReasonFor(TransactionReasons.None, -1));
            ModMoneyScope.Open("B", takesCheatReason: true);
            Assert.Equal("B", ModMoneyScope.ReasonFor(TransactionReasons.Cheating, -1));
            ModMoneyScope.CloseTo(before);
            ModMoneyScope.Open("C");
            Assert.Null(ModMoneyScope.ReasonFor(TransactionReasons.Cheating, -1));
        }

        [Fact]
        public void SiteWindow_NamesThePriceAndTheRefund_UntilItReturns()
        {
            KerbalKonstructsCompat.EnterSiteWindow();
            Assert.Null(ModMoneyScope.CurrentReason);
            KerbalKonstructsCompat.NoteSiteChange("Launch Pad 2", false);
            Assert.Equal("Kerbal Konstructs: Launch Pad 2", ModMoneyScope.ReasonFor(TransactionReasons.Cheating, -1));
            KerbalKonstructsCompat.ExitSiteWindow();
            Assert.Null(ModMoneyScope.CurrentReason);

            KerbalKonstructsCompat.EnterSiteWindow();
            KerbalKonstructsCompat.NoteSiteChange("Launch Pad 2", true);
            Assert.True(ModMoneyScope.IsRefundReason(ModMoneyScope.CurrentReason, out string cost));
            Assert.Equal("Kerbal Konstructs: Launch Pad 2", cost);
            KerbalKonstructsCompat.ExitSiteWindow();
            Assert.Contains(logLines, l => l.Contains("[KerbalKonstructs]") && l.Contains("'Launch Pad 2' closed"));
        }

        // catches: a site another mod opens leaving a scope open, which would take the next cheat.
        [Fact]
        public void SiteChangeOutsideTheWindow_OpensNothing()
        {
            KerbalKonstructsCompat.NoteSiteChange("Launch Pad 2", false);
            Assert.Null(ModMoneyScope.CurrentReason);
            KerbalKonstructsCompat.EnterSiteWindow();
            KerbalKonstructsCompat.NoteSiteChange(null, false);
            Assert.Null(ModMoneyScope.CurrentReason);
            KerbalKonstructsCompat.ExitSiteWindow();
            KerbalKonstructsCompat.ExitSiteWindow();
            Assert.Null(ModMoneyScope.CurrentReason);
        }

        // Two ships of one name are two recoveries; the root part's id keeps them apart and stays
        // hidden. A ship that splits off again in a Re-Fly has that id again (its Vessel.id is new).
        [Fact]
        public void RecoveryReason_IsOnePerShip_AndReadsWithoutTheId()
        {
            string a = KerbalKonstructsCompat.RecoveryReason("Flea", 4000000000u);
            string b = KerbalKonstructsCompat.RecoveryReason("Flea", 17u);
            Assert.Equal(a, KerbalKonstructsCompat.RecoveryReason("Flea", 4000000000u));
            Assert.NotEqual(a, b);
            Assert.Equal("Kerbal Konstructs: recovery of Flea", ModMoneyScope.DisplayReason(a));
            Assert.Equal("Kerbal Konstructs: recovery of Flea",
                KerbalKonstructsCompat.RecoveryReason("Flea", 0u));
            // A ship's own name may hold a number sign.
            Assert.Equal("Kerbal Konstructs: recovery of Flea #2",
                ModMoneyScope.DisplayReason(KerbalKonstructsCompat.RecoveryReason("Flea #2", 0u)));
            Assert.Null(ModMoneyScope.DisplayReason(null));

            GameAction row = LiveOnlyIncome.BuildChangeRow(StockPool.Funds, 500.0, 10.0, a);
            Assert.Equal("Income (Kerbal Konstructs: recovery of Flea) +500", GameActionDisplay.FormatLiveOnlyIncome(row));
            Assert.False(LiveOnlyIncome.IsCheatRow(row));
        }

        // ---------------- buildings ----------------

        [Theory]
        [InlineData(PadObject, PadObject)]
        [InlineData(PadObject + "_0", PadObject)]
        [InlineData(PadObject + "_12", PadObject)]
        [InlineData(PadObject + "x", null)]
        [InlineData("SpaceCenter/LaunchPad", null)]
        [InlineData("SpaceCenter/LaunchPad/Facility/LaunchPadMedium/ksp_pad_launchPad", null)]
        [InlineData("LaunchPad", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void AddedBuildingId_NamesItsPlacedObject(string id, string expected)
        {
            Assert.Equal(expected, AddedBuildings.ObjectIdOf(id));
            if (expected != null)
                Assert.True(FacilityStatePatcher.IsDestructibleBuildingId(id));
        }

        [Fact]
        public void DestroyedAddedBuilding_ReadsAsItsSite_NotAsItsId()
        {
            var row = new GameAction { Type = GameActionType.FacilityDestruction, FacilityId = PadObject + "_3" };
            Assert.Equal("Added building destroyed", GameActionDisplay.GetDescription(row, null));
            AddedBuildings.SetNameLookup(id => id == PadObject ? "Launch Pad 2" : null);
            Assert.Equal("Launch Pad 2 destroyed", GameActionDisplay.GetDescription(row, null));
            // The pieces of one pad fold to one subject.
            Assert.Equal(FacilityDisplayNames.FacilityIdForBuilding(PadObject + "_1"),
                FacilityDisplayNames.FacilityIdForBuilding(PadObject + "_3"));
        }

        [Fact]
        public void ObjectName_IsTheSite_ElseTheModelsTitle()
        {
            IDictionary table = new Dictionary<string, InstanceShape>
            {
                ["pad"] = new InstanceShape { launchSite = new SiteShape { LaunchSiteName = "Launch Pad 2" } },
                ["lab"] = new InstanceShape { launchSite = new SiteShape(), model = new ModelShape { title = "Lab" } },
                ["bare"] = new InstanceShape { model = new ModelShape() },
            };
            Assert.Equal("Launch Pad 2", KerbalKonstructsCompat.ReadObjectName(table, "pad"));
            Assert.Equal("Lab", KerbalKonstructsCompat.ReadObjectName(table, "lab"));
            Assert.Null(KerbalKonstructsCompat.ReadObjectName(table, "bare"));
            Assert.Null(KerbalKonstructsCompat.ReadObjectName(table, "gone"));
            Assert.Null(KerbalKonstructsCompat.ReadObjectName(null, "pad"));
            Assert.Null(KerbalKonstructsCompat.ReadSiteName(new object()));
        }

        // ---------------- the hooks ----------------

        [Fact]
        public void ModAbsent_HooksAreSkipped_LoggedOnce()
        {
            Assert.False(KerbalKonstructsCompat.IsLoaded("a"));
            Assert.False(KerbalKonstructsCompat.IsLoaded("b"));
            Assert.Single(logLines, l => l.Contains("[KerbalKonstructs]") && l.Contains("not loaded"));
        }

        [Fact]
        public void FindMethod_TakesTheOneWithThatManyArguments()
        {
            MethodInfo m = KerbalKonstructsCompat.FindMethod(typeof(WindowShape), "drawBaseManagerWindow", 1);
            Assert.Single(m.GetParameters());
            Assert.Null(KerbalKonstructsCompat.FindMethod(typeof(WindowShape), "drawBaseManagerWindow", 2));
            Assert.Null(KerbalKonstructsCompat.FindMethod(null, "drawBaseManagerWindow", 1));
        }

        [Fact]
        public void Resolve_NamesAMethodTheModNoLongerHas()
        {
            Assert.Empty(KerbalKonstructsCompat.Resolve("prices", "No.Such.Type", "Open", 1));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("No.Such.Type.Open was not found"));
        }
    }
}
