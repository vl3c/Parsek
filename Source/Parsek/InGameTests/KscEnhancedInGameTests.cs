using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using KSP.UI.Screens;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live checks of the KSC Enhanced pack on the real Kerbal Konstructs (todo
    /// LAUNCH-SITE-MOD-SUPPORT-PRIORITY): a second and third launch pad, a second runway and a
    /// helipad beside the stock ones, closed in a career until they are paid for. Consumers: lanes
    /// <c>KSCE-1</c> (sandbox) and <c>KSCE-2</c> (career) on the <c>modded-sites</c> install. Every
    /// cell calls the mod's own methods; a career cell puts the save's money and rows back.
    /// </summary>
    public class KscEnhancedInGameTests
    {
        private const string Category = "KscEnhanced";
        private const string Tag = "KscEnhancedTest";
        private const string PadSite = "Launch Pad 2";
        private static readonly string[] Sites =
        {
            PadSite, "Launch Pad 3", "KSC Runway 2", "KSC - Large Helipad 1",
        };
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "Each launch site KSC Enhanced adds has one put-away circle where the game spawns a ship on it, is told from the stock pad and runway beside it, and leaves the space center where stock has it")]
        public void EachNewSite_IsItsOwnPlace()
        {
            RequireSite(PadSite);
            foreach (string site in Sites)
            {
                PSystemSetup.SpaceCenterFacility facility = PSystemSetup.Instance.GetSpaceCenterFacility(site);
                InGameAssert.IsTrue(facility != null && facility.spawnPoints != null && facility.spawnPoints.Length > 0,
                    site + " has a spawn point");
                CelestialBody body = facility.hostBody;
                body.GetLatLonAlt(facility.spawnPoints[0].GetSpawnPointTransform().position,
                    out double lat, out double lon, out _);
                List<LaunchSiteCircle> circles = LaunchSiteExclusionZones.GetAltSiteCircles()
                    .Where(c => c.SiteName == site).ToList();
                InGameAssert.AreEqual(1, circles.Count, "circles of " + site);
                double off = LaunchAreaGeometry.SurfaceDistanceMeters(
                    circles[0].Latitude, circles[0].Longitude, lat, lon, body.Radius);
                InGameAssert.IsTrue(off < 5.0, string.Format(IC, "{0} circle is {1:F1} m from its spawn point", site, off));
                InGameAssert.AreEqual(site, LaunchSiteRegistry.AddedSiteAt(body.name, lat, lon, body.Radius),
                    "the site a ship on it stands on");
                double fromPad = LaunchAreaGeometry.SurfaceDistanceMeters(HomeSpaceCenter.StockPadLatitude,
                    HomeSpaceCenter.StockPadLongitude, lat, lon, body.Radius);
                ParsekLog.Info(Tag, string.Format(IC,
                    "site check passed: name='{0}' kind={1} offMeters={2:F1} fromStockPadMeters={3:F0}",
                    site, circles[0].Kind, off, fromPad));
            }
            HomeSpaceCenter home = LiveHomeSpaceCenter.Current;
            InGameAssert.AreEqual(0, home.Version, "the space center stays where stock has it");
            double radius = FlightGlobals.GetHomeBody().Radius;
            InGameAssert.IsNull(LaunchSiteRegistry.AddedSiteAt(FlightGlobals.GetHomeBody().name,
                home.PadLatitude, home.PadLongitude, radius), "the stock pad is no added site");
            InGameAssert.IsNull(LaunchSiteRegistry.AddedSiteAt(FlightGlobals.GetHomeBody().name,
                home.RunwayStartLatitude, home.RunwayStartLongitude, radius), "the stock runway is no added site");
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "Opening and closing Launch Pad 2 in a career files the price and the refund once under the mod's name, and a recalculation has nothing left to adjust")]
        public IEnumerator OpeningAPad_IsFiledOnceUnderItsName()
        {
            object site = RequireCareerSite(PadSite);
            double price = Convert.ToDouble(Read(site, "OpenCost"), IC);
            double refund = Convert.ToDouble(Read(site, "CloseValue"), IC);
            using (var undo = new Undo(site))
            {
                double start = Funding.Instance.Funds;
                Change(site, "OpenLaunchSite", -price);
                List<GameAction> paid = undo.NewRows();
                InGameAssert.AreEqual(1, paid.Count, "one row for one opening: " + Describe(paid));
                InGameAssert.AreEqual(GameActionType.FundsSpending, paid[0].Type, "the price is a spending");
                InGameAssert.AreEqual("Kerbal Konstructs: " + PadSite, paid[0].IncomeReason, "its reason");
                InGameAssert.ApproxEqual(price, paid[0].FundsSpent, 0.5, "its amount");
                yield return null;
                yield return null;
                LedgerOrchestrator.RecalculateAndPatch();
                InGameAssert.ApproxEqual(start - price, Funding.Instance.Funds, 0.5, "the recalculation moved the price");
                InGameAssert.IsTrue(IsOpen(site), "the pad stays open over a recalculation");

                Change(site, "CloseLaunchSite", refund);
                List<GameAction> back = undo.NewRows().Where(r => !paid.Contains(r)).ToList();
                InGameAssert.AreEqual(1, back.Count, "one row for one refund: " + Describe(back));
                InGameAssert.AreEqual("Kerbal Konstructs: " + PadSite + ModMoneyScope.RefundSuffix, back[0].IncomeReason,
                    "the refund's reason");
                yield return null;
                yield return null;
                LedgerOrchestrator.RecalculateAndPatch();
                InGameAssert.ApproxEqual(start - price + refund, Funding.Instance.Funds, 0.5,
                    "the recalculation moved the refund");
                InGameAssert.AreEqual(0, undo.Adjustments.Count, "the recalculation filed an adjustment for the mod's money");
                ParsekLog.Info(Tag, string.Format(IC,
                    "opening check passed: site='{0}' price={1:F0} refund={2:F0} adjustments=0", PadSite, price, refund));
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A building of Launch Pad 2 that is destroyed has a readable row and stays down over a recalculation; paying for the pad again stands it up, files the repair, and it stays up; two rebuilt at once by the mod's repair-all stay up too")]
        public IEnumerator ADestroyedPad_StandsAgainWhenItIsReopened()
        {
            object site = RequireCareerSite(PadSite);
            DestructibleBuilding building = null;
            for (float end = Time.realtimeSinceStartup + 10f; building == null && Time.realtimeSinceStartup < end;)
            {
                building = Read(Read(site, "staticInstance"), "destructible") as DestructibleBuilding;
                if (building == null)
                    yield return null;
            }
            InGameAssert.IsTrue(building != null, PadSite + " has a building that can be destroyed");
            InGameAssert.IsTrue(AddedBuildings.ObjectIdOf(building.id) != null, "an added building's id: " + building.id);
            InGameAssert.AreEqual(PadSite, FacilityDisplayNames.ResolveBuildingDisplayName(building.id),
                "the name the Timeline shows");
            // The pad's own building and one more of the same copy.
            var placed = (GameObject)Read(Read(site, "staticInstance"), "gameObject");
            List<DestructibleBuilding> two = placed.GetComponentsInChildren<DestructibleBuilding>(true)
                .OrderBy(b => b == building ? 0 : 1).Take(2).ToList();
            InGameAssert.AreEqual(2, two.Count, "buildings of " + PadSite);
            using (var undo = new Undo(site))
            {
                try
                {
                    Change(site, "OpenLaunchSite", -Convert.ToDouble(Read(site, "OpenCost"), IC));
                    building.Demolish();
                    for (float end = Time.realtimeSinceStartup + 40f;
                         !building.IsDestroyed && Time.realtimeSinceStartup < end;)
                        yield return null;
                    InGameAssert.IsTrue(building.IsDestroyed, "the building came down");
                    InGameAssert.AreEqual(1, RowsOf(undo, GameActionType.FacilityDestruction, building).Count,
                        "one row for its collapse: " + Describe(undo.NewRows()));
                    LedgerOrchestrator.RecalculateAndPatch();
                    yield return null;
                    InGameAssert.IsTrue(building.IsDestroyed, "a recalculation leaves it down");
                    InGameAssert.IsFalse(IsOpen(site), "the mod closes a destroyed pad");

                    // Without a second price, which the lane's career could not pay.
                    Change(site, "OpenLaunchSite", 0.0);
                    InGameAssert.IsFalse(building.IsDestroyed, "the mod stands it up again");
                    InGameAssert.AreEqual(1, RowsOf(undo, GameActionType.FacilityRepair, building).Count,
                        "one row for its repair: " + Describe(undo.NewRows()));
                    LedgerOrchestrator.RecalculateAndPatch();
                    for (int i = 0; i < 30; i++)
                        yield return null;
                    InGameAssert.IsTrue(building.IsIntact, "it stays up over a recalculation");
                    ParsekLog.Info(Tag, "building check passed: id=" + building.id + " collapseRows=1 repairRows=1 standsAfterRecalculation=1");

                    // Two at once, rebuilt by the mod's "repair all".
                    foreach (DestructibleBuilding one in two)
                        one.Demolish();
                    for (float end = Time.realtimeSinceStartup + 40f;
                         !two.All(b => b.IsDestroyed) && Time.realtimeSinceStartup < end;)
                        yield return null;
                    InGameAssert.IsTrue(two.All(b => b.IsDestroyed), "both buildings came down");
                    AccessTools.Method(AccessTools.TypeByName(KerbalKonstructsCompat.KscWindowTypeName),
                        KerbalKonstructsCompat.RepairAllMethod).Invoke(null, null);
                    for (int i = 0; i < 30; i++)
                        yield return null;
                    InGameAssert.IsTrue(two.All(b => b.IsIntact), "both stay up after the mod repairs all");
                    foreach (DestructibleBuilding one in two)
                        InGameAssert.IsTrue(RowsOf(undo, GameActionType.FacilityRepair, one).Count >= 1,
                            "a repair row for " + one.id);
                    ParsekLog.Info(Tag, "repair all check passed: buildings=2 stand=2");
                }
                finally
                {
                    foreach (DestructibleBuilding one in two)
                        one.Reset();
                }
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "The extra money Kerbal Konstructs pays for a ship recovered near an open added pad is one row under the mod's name and the ship's, and a recalculation has nothing left to adjust")]
        public IEnumerator ARecoveryNearAnOpenPad_FilesTheExtraMoney()
        {
            object site = RequireCareerSite(PadSite);
            Type main = AccessTools.TypeByName(KerbalKonstructsCompat.MainTypeName);
            object mod = AccessTools.Field(main, "instance").GetValue(null);
            MethodInfo recover = KerbalKonstructsCompat.FindMethod(main, KerbalKonstructsCompat.RecoveryMethod, 3);
            InGameAssert.IsTrue(mod != null && recover != null, "the mod's recovery method was not found");
            LaunchSiteRegistry.SpawnSpot spot = SpotOf(PadSite);
            // The mod reads the position and Parsek the name and launch id; nothing else is filled.
            var vessel = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            vessel.latitude = spot.Latitude;
            vessel.longitude = spot.Longitude;
            vessel.vesselName = "Pad Test Ship";
            vessel.vesselID = Guid.NewGuid();
            var holder = new GameObject("ParsekKscEnhancedRecoveryProbe");
            holder.SetActive(false);
            MissionRecoveryDialog dialog = holder.AddComponent<MissionRecoveryDialog>();
            using (var undo = new Undo(site))
            {
                try
                {
                    Invoke("OpenLaunchSite", site);
                    double start = Funding.Instance.Funds;
                    dialog.fundsEarned = 980.0;
                    recover.Invoke(mod, new object[] { vessel, dialog, 0.98f });
                    double extra = Funding.Instance.Funds - start;
                    InGameAssert.ApproxEqual(20.0, extra, 0.5, "what the mod pays on top");
                    List<GameAction> rows = undo.NewRows();
                    InGameAssert.AreEqual(1, rows.Count, "one row for the extra money: " + Describe(rows));
                    InGameAssert.AreEqual("Kerbal Konstructs: recovery of Pad Test Ship",
                        ModMoneyScope.DisplayReason(rows[0].IncomeReason), "its reason");
                    yield return null;
                    yield return null;
                    LedgerOrchestrator.RecalculateAndPatch();
                    InGameAssert.ApproxEqual(start + extra, Funding.Instance.Funds, 0.5, "the recalculation moved it");
                    InGameAssert.AreEqual(0, undo.Adjustments.Count, "the recalculation filed an adjustment for the mod's money");
                    ParsekLog.Info(Tag, "recovery check passed: extra=" + extra.ToString("F0", IC) + " rows=1 adjustments=0");
                }
                finally
                {
                    UnityEngine.Object.Destroy(holder);
                }
            }
        }

        // ------------------------------------------------------------------------------

        private static object RequireSite(string name)
        {
            Type manager = AccessTools.TypeByName(KerbalKonstructsCompat.SiteManagerTypeName);
            if (manager == null || !LaunchSiteRegistry.TryGetBody(name, out _))
                InGameAssert.Skip("needs the modded-sites install (Kerbal Konstructs and KSC Enhanced)");
            object site = AccessTools.Method(manager, "GetLaunchSiteByName").Invoke(null, new object[] { name });
            InGameAssert.IsNotNull(site, "the mod knows no site " + name);
            return site;
        }

        private static object RequireCareerSite(string name)
        {
            object site = RequireSite(name);
            if (Funding.Instance == null || !LedgerOrchestrator.IsInitialized)
                InGameAssert.Skip("needs a career with the ledger loaded (lane KSCE-2)");
            InGameAssert.IsFalse(IsOpen(site), name + " starts closed in a career");
            return site;
        }

        private static LaunchSiteRegistry.SpawnSpot SpotOf(string site)
        {
            LaunchSiteCircle circle = LaunchSiteExclusionZones.GetAltSiteCircles().First(c => c.SiteName == site);
            return new LaunchSiteRegistry.SpawnSpot { Name = site, Latitude = circle.Latitude, Longitude = circle.Longitude };
        }

        /// <summary>What the Open and Close buttons of the mod's site window do in one call: the
        /// change, then its money under stock's Cheating reason.</summary>
        private static void Change(object site, string method, double funds)
        {
            KerbalKonstructsCompat.EnterSiteWindow();
            try
            {
                Invoke(method, site);
                if (funds != 0.0)
                    Funding.Instance.AddFunds(funds, TransactionReasons.Cheating);
            }
            finally
            {
                KerbalKonstructsCompat.ExitSiteWindow();
            }
        }

        private static void Invoke(string method, object site)
        {
            KerbalKonstructsCompat.FindMethod(AccessTools.TypeByName(KerbalKonstructsCompat.SiteManagerTypeName), method, 1)
                .Invoke(null, new[] { site });
        }

        private static object Read(object target, string field)
        {
            InGameAssert.IsNotNull(target, "no object to read " + field + " from");
            FieldInfo info = AccessTools.Field(target.GetType(), field);
            InGameAssert.IsNotNull(info, target.GetType().Name + "." + field + " was not found");
            return info.GetValue(target);
        }

        private static bool IsOpen(object site)
        {
            return (bool)AccessTools.Property(site.GetType(), "isOpen").GetValue(site, null);
        }

        private static List<GameAction> RowsOf(Undo undo, GameActionType type, DestructibleBuilding building)
        {
            return undo.NewRows().Where(r => r.Type == type && r.FacilityId == building.id).ToList();
        }

        private static string Describe(List<GameAction> rows)
        {
            return "[" + string.Join(", ", rows.Select(
                r => r.Type + "/" + (r.IncomeReason ?? r.FacilityId ?? "-")).ToArray()) + "]";
        }

        /// <summary>Closes the site and puts back the funds, the rows the cell filed and the stock
        /// pool reference; collects the adjustments a recalculation wants meanwhile.</summary>
        private sealed class Undo : IDisposable
        {
            internal readonly List<GameAction> Adjustments = new List<GameAction>();
            internal readonly double StartFunds;
            private readonly object site;
            private readonly HashSet<string> known;
            private readonly ConfigNode reference = new ConfigNode("STOCK_POOL_REFERENCE_SNAPSHOT");
            private readonly Action<GameAction> priorSink;

            internal Undo(object site)
            {
                this.site = site;
                known = new HashSet<string>(Ledger.Actions.Where(a => a != null).Select(a => a.ActionId),
                    StringComparer.Ordinal);
                StartFunds = Funding.Instance.Funds;
                StockPoolReference.SaveTo(reference);
                priorSink = KspStatePatcher.StockPoolAdjustmentSinkForTesting;
                KspStatePatcher.StockPoolAdjustmentSinkForTesting = Adjustments.Add;
            }

            internal List<GameAction> NewRows()
            {
                return Ledger.Actions.Where(a => a != null && !known.Contains(a.ActionId)).ToList();
            }

            public void Dispose()
            {
                try
                {
                    Invoke("CloseLaunchSite", site);
                    using (SuppressionGuard.Resources())
                        Funding.Instance.SetFunds(StartFunds, TransactionReasons.None);
                    int rows = Ledger.RemoveWhere(a => a != null && !known.Contains(a.ActionId),
                        "ksc-enhanced-test-cleanup").Count;
                    StockPoolReference.LoadFrom(reference, "in-game-test-restore");
                    LedgerOrchestrator.RecalculateAndPatch();
                    StockPoolReference.LoadFrom(reference, "in-game-test-restore");
                    ParsekLog.Verbose(Tag, "cleanup: rowsRemoved=" + rows.ToString(IC));
                }
                finally
                {
                    KspStatePatcher.StockPoolAdjustmentSinkForTesting = priorSink;
                }
            }
        }
    }
}
