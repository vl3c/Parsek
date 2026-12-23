using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live checks for ResearchBodies, planets hidden until found (todo RESEARCHBODIES-SUPPORT),
    /// on the <c>modded-discovery</c> install (lane RBD-1). The xUnit layer runs the rules on
    /// stand-ins; only the real mod proves that the hooks bind to its methods, that its money
    /// calls reach the currency door inside the scope, and that a value written back shows as
    /// the stock discovery level. Each cell calls the mod's own methods, never a copy of them,
    /// and puts the planet it used back.
    /// </summary>
    public class ResearchBodiesInGameTests
    {
        private const string Category = "ResearchBodies";
        private const string Tag = "ResearchBodiesTest";
        private const string ObservatoryId = "SpaceCenter/Observatory";
        private const uint TestVesselPid = 3987654321;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A vessel of a replayed flight handed to ResearchBodies' own arrival method finds no planet and is paid nothing; the same vessel as a real one finds it and is paid under the planet's name")]
        public void ReplayFindsNoPlanet_RealVesselDoes()
        {
            ResearchBodiesLive live = RequireLive();
            CelestialBody planet = RequireHidden(live);
            MethodInfo arrive = ResearchBodiesCompat.ResolveProcessVessel(ResearchBodiesCompat.ResolveController());
            InGameAssert.IsNotNull(arrive, "ProcessVesselToSOI(CelestialBody, Vessel) was not found");
            object controller = ResearchBodiesCompat.ResolveController()
                .GetField("instance", BindingFlags.Static | BindingFlags.Public).GetValue(null);

            // Never activated, so stock's own Vessel start code does not run; the mod reads only
            // the vessel's persistent id here.
            var holder = new GameObject("ParsekResearchBodiesArrivalProbe");
            holder.SetActive(false);
            Vessel vessel = holder.AddComponent<Vessel>();
            vessel.persistentId = TestVesselPid;

            HashSet<uint> ghosts = GhostMapPresence.ghostMapVesselPids;
            using (var undo = new Undo(live, planet))
            {
                try
                {
                    double before = ResearchAndDevelopment.Instance.Science;
                    ghosts.Add(TestVesselPid);
                    arrive.Invoke(controller, new object[] { planet, vessel });
                    InGameAssert.IsTrue(live.HiddenPlanets().Contains(planet.bodyName),
                        "a replayed flight found " + planet.bodyName);
                    InGameAssert.ApproxEqual(before, ResearchAndDevelopment.Instance.Science, 0.001,
                        "a replayed flight was paid science");
                    InGameAssert.AreEqual(0, undo.NewRows().Count, "a replayed flight filed a ledger row");

                    ghosts.Remove(TestVesselPid);
                    arrive.Invoke(controller, new object[] { planet, vessel });
                    ResearchBodiesProgress found = ReadOne(live, planet);
                    InGameAssert.IsTrue(found.Found, "the real vessel did not find " + planet.bodyName);
                    double paid = ResearchAndDevelopment.Instance.Science - before;
                    InGameAssert.IsTrue(paid > 0.0, "the find paid no science");
                    List<GameAction> rows = undo.NewRows();
                    InGameAssert.ApproxEqual(paid, rows.Sum(r => (double)r.ScienceAwarded), 0.01,
                        "the rows must carry what the mod paid: " + Describe(rows));
                    InGameAssert.IsTrue(rows.All(r => r.IncomeReason == "ResearchBodies: " + planet.bodyName),
                        "every row must name the planet: " + Describe(rows));
                    ParsekLog.Info(Tag, "arrival live check passed: replayFound=0 realFound=1 percent="
                        + found.Percent.ToString(IC) + " rows=" + rows.Count.ToString(IC)
                        + " science=" + paid.ToString("R", IC));
                }
                finally
                {
                    ghosts.Remove(TestVesselPid);
                    UnityEngine.Object.Destroy(holder);
                }
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "Starting and stopping a research plan through ResearchBodies files its bills and its refund under the planet's name, and a recalculation has nothing left to adjust")]
        public IEnumerator ResearchPlanMoneyIsFiledOnce()
        {
            ResearchBodiesLive live = RequireLive();
            CelestialBody planet = RequireHidden(live);
            Type controller = ResearchBodiesCompat.ResolveController();
            MethodInfo launch = controller.GetMethod("LaunchResearchPlan", BindingFlags.Static | BindingFlags.Public);
            MethodInfo stop = controller.GetMethod(ResearchBodiesCompat.StopPlanMethod, BindingFlags.Static | BindingFlags.Public);
            string reason = "ResearchBodies: " + planet.bodyName;

            using (var undo = new Undo(live, planet))
            {
                LedgerOrchestrator.RecalculateAndPatch();
                if (undo.Adjustments.Count > 0)
                {
                    InGameAssert.Skip("a pool already disagrees with the ledger before the plan, so its own rows cannot be told apart");
                    yield break;
                }
                // Research needs a found planet; the mod's window offers no hidden one.
                live.SetForTesting(planet.bodyName, ResearchBodiesProgress.Of(true, 0));
                double start = Funding.Instance.Funds;

                launch.Invoke(null, new object[] { planet });
                double charged = start - Funding.Instance.Funds;
                InGameAssert.IsTrue(charged > 0.0, "the plan charged nothing");
                List<GameAction> bills = undo.NewRows();
                InGameAssert.ApproxEqual(charged, bills.Sum(r => (double)r.FundsSpent), 0.5,
                    "the rows must carry what the mod charged: " + Describe(bills));
                InGameAssert.IsTrue(bills.All(r => r.Type == GameActionType.FundsSpending && r.IncomeReason == reason),
                    "every bill must name the planet: " + Describe(bills));
                yield return null;
                yield return null;
                LedgerOrchestrator.RecalculateAndPatch();
                InGameAssert.ApproxEqual(start - charged, Funding.Instance.Funds, 0.5, "the recalculation moved the bill");

                double beforeStop = Funding.Instance.Funds;
                stop.Invoke(null, new object[] { planet });
                double refunded = Funding.Instance.Funds - beforeStop;
                InGameAssert.IsTrue(refunded > 0.0, "stopping the plan refunded nothing");
                List<GameAction> refunds = undo.NewRows().Where(r => !bills.Contains(r)).ToList();
                InGameAssert.AreEqual(1, refunds.Count, "one refund row: " + Describe(refunds));
                InGameAssert.AreEqual(reason + ModMoneyScope.RefundSuffix, refunds[0].IncomeReason, "the refund must name the planet");
                InGameAssert.AreEqual(ResearchBodiesProgress.Of(true, 0), ReadOne(live, planet), "a stopped plan keeps the planet found");
                yield return null;
                yield return null;
                LedgerOrchestrator.RecalculateAndPatch();
                InGameAssert.ApproxEqual(start - charged + refunded, Funding.Instance.Funds, 0.5,
                    "the recalculation moved the refund");
                InGameAssert.AreEqual(0, undo.Adjustments.Count, "the recalculation filed an adjustment for the mod's money");

                ParsekLog.Info(Tag, "research plan live check passed: bills=" + bills.Count.ToString(IC)
                    + " charged=" + charged.ToString("F0", IC) + " refunded=" + refunded.ToString("F0", IC)
                    + " adjustments=0");
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A planet put back to hidden as a rewind's load does is raised to what the timeline knows and shows at the stock discovery level the mod gives it")]
        public void FoundPlanetIsShownAgain()
        {
            ResearchBodiesLive live = RequireLive();
            CelestialBody planet = RequireHidden(live);
            using (new Undo(live, planet))
            {
                DiscoveryLevels hidden = planet.DiscoveryInfo.Level;
                InGameAssert.AreEqual(DiscoveryLevels.Presence, hidden, "a hidden planet's stock level");
                InGameAssert.AreEqual(1, live.RaiseTo(Known(planet, true, 0)), "found");
                DiscoveryLevels found = planet.DiscoveryInfo.Level;
                InGameAssert.AreEqual(DiscoveryLevels.Appearance, found, "a found planet's stock level");
                InGameAssert.AreEqual(1, live.RaiseTo(Known(planet, true, 60)), "researched");
                DiscoveryLevels researched = planet.DiscoveryInfo.Level;
                InGameAssert.AreEqual(DiscoveryLevels.Owned, researched, "a researched planet's stock level");
                InGameAssert.AreEqual(0, live.RaiseTo(Known(planet, true, 30)), "a lower value must change nothing");
                InGameAssert.AreEqual(ResearchBodiesProgress.Of(true, 60), ReadOne(live, planet), "the kept value");
                ParsekLog.Info(Tag, "planet shown live check passed: hidden=" + hidden + " found=" + found
                    + " researched=" + researched);
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A planet found through ResearchBodies' own telescope method gets one dated row on the timeline; hidden again as a rewind's load does, it stays hidden until the clock reaches that row and is found again from then on")]
        public IEnumerator FoundPlanetComesBackAtItsDate()
        {
            ResearchBodiesLive live = RequireLive();
            CelestialBody planet = RequireHidden(live);
            MethodInfo find = ResearchBodiesCompat.ResolveController()
                .GetMethod("FoundBody", BindingFlags.Static | BindingFlags.Public);
            InGameAssert.IsNotNull(find, "FoundBody was not found");
            using (var undo = new Undo(live, planet))
            {
                try
                {
                    // Past the keeper's first look after a load, which files with no text.
                    yield return new WaitForSecondsRealtime(1f);
                    double foundUT = Planetarium.GetUniversalTime();
                    find.Invoke(null, new object[] { 0, planet, null, null });
                    for (float end = Time.realtimeSinceStartup + 5f;
                         undo.ProgressRows().Count == 0 && Time.realtimeSinceStartup < end;)
                        yield return null;
                    List<GameAction> rows = undo.ProgressRows();
                    InGameAssert.AreEqual(1, rows.Count, "one row for one find: " + Describe(rows));
                    GameAction row = rows[0];
                    InGameAssert.AreEqual(planet.bodyName, row.ModSubject, "the planet of the row");
                    InGameAssert.AreEqual("Discovered: " + planet.bodyName, row.ModLabel, "the Timeline text");
                    InGameAssert.IsTrue(row.UT >= foundUT && row.UT <= foundUT + 2.0, "the date of the row");

                    double backUT = Planetarium.GetUniversalTime() + 5.0;
                    var ahead = new List<GameAction>
                    {
                        new GameAction
                        {
                            UT = backUT, Type = GameActionType.ModProgress, ModId = row.ModId,
                            ModSubject = row.ModSubject, ModPayload = row.ModPayload, ModLabel = row.ModLabel
                        }
                    };
                    live.SetForTesting(planet.bodyName, default(ResearchBodiesProgress));
                    ModProgressKeeper.RowsForTesting = () => ahead;
                    ModProgressKeeper.OnScenarioLoad();
                    double lastHiddenUT = double.NaN;
                    double shownUT = double.NaN;
                    for (float end = Time.realtimeSinceStartup + 30f; Time.realtimeSinceStartup < end;)
                    {
                        yield return null;
                        double now = Planetarium.GetUniversalTime();
                        if (ReadOne(live, planet).Found) { shownUT = now; break; }
                        lastHiddenUT = now;
                    }
                    InGameAssert.IsFalse(double.IsNaN(shownUT), planet.bodyName + " did not come back");
                    InGameAssert.IsTrue(lastHiddenUT > backUT - 1.0 && shownUT >= backUT && shownUT <= backUT + 2.0,
                        string.Format(IC, "due at UT {0:F2}, last hidden at {1:F2}, back at {2:F2}", backUT, lastHiddenUT, shownUT));
                    InGameAssert.AreEqual(DiscoveryLevels.Appearance, planet.DiscoveryInfo.Level, "its stock level once back");
                    yield return new WaitForSecondsRealtime(1f);
                    InGameAssert.AreEqual(1, undo.ProgressRows().Count, "what the timeline gave back is not filed again");
                    ParsekLog.Info(Tag, "planet comes back live check passed: rows=1 earlyBy=0 lateBySeconds="
                        + (shownUT - backUT).ToString("F2", IC));
                }
                finally
                {
                    ModProgressKeeper.RowsForTesting = null;
                }
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "The upgraded Observatory is on the ledger at its own level 2, and a recalculation does not upgrade it again (needs the lane's upgrade step first)")]
        public void ObservatoryUpgradeIsFiledAtItsOwnLevel()
        {
            RequireLive();
            List<GameAction> rows = Ledger.Actions.Where(a => a != null
                && a.Type == GameActionType.FacilityUpgrade && a.FacilityId == ObservatoryId).ToList();
            if (rows.Count == 0)
            {
                InGameAssert.Skip("the Observatory was not upgraded in this save");
                return;
            }
            InGameAssert.AreEqual(1, rows.Count, "one row for one upgrade");
            InGameAssert.AreEqual(2, rows[0].ToLevel, "the Observatory has two levels");

            int upgrades = 0;
            EventData<Upgradeables.UpgradeableFacility, int>.OnEvent onUpgrading = (f, level) => upgrades++;
            GameEvents.OnKSCFacilityUpgrading.Add(onUpgrading);
            try
            {
                LedgerOrchestrator.RecalculateAndPatch();
            }
            finally
            {
                GameEvents.OnKSCFacilityUpgrading.Remove(onUpgrading);
            }
            InGameAssert.AreEqual(0, upgrades, "a recalculation upgraded a building again");
            float normalized = ScenarioUpgradeableFacilities.GetFacilityLevel(ObservatoryId);
            InGameAssert.ApproxEqual(1.0, normalized, 0.001, "the Observatory must stay at its top level");
            ParsekLog.Info(Tag, "observatory live check passed: rows=1 toLevel=2 upgradesOnRecalculation=0");
        }

        // ------------------------------------------------------------------------------

        private static ResearchBodiesLive RequireLive()
        {
            if (ResearchBodiesCompat.ResolveController() == null)
                InGameAssert.Skip("needs the modded-discovery install (ResearchBodies)");
            if (Funding.Instance == null || ResearchAndDevelopment.Instance == null || !LedgerOrchestrator.IsInitialized)
                InGameAssert.Skip("needs a career with the ledger loaded");
            ResearchBodiesLive live = ResearchBodiesLive.TryBind();
            InGameAssert.IsNotNull(live, "Parsek could not bind to the loaded ResearchBodies");
            Dictionary<string, ResearchBodiesProgress> state;
            InGameAssert.IsTrue(live.TryRead(out state), "ResearchBodies is loaded but not live in this scene");
            return live;
        }

        /// <summary>A hidden planet that circles the sun, so finding it finds no parent too.</summary>
        private static CelestialBody RequireHidden(ResearchBodiesLive live)
        {
            List<string> hidden = live.HiddenPlanets();
            CelestialBody planet = FlightGlobals.Bodies.FirstOrDefault(b => b != null
                && hidden.Contains(b.bodyName) && b.referenceBody == Planetarium.fetch.Sun
                && b != Planetarium.fetch.Sun);
            if (planet == null)
                InGameAssert.Skip("every planet is already found in this save");
            return planet;
        }

        private static ResearchBodiesProgress ReadOne(ResearchBodiesLive live, CelestialBody planet)
        {
            Dictionary<string, ResearchBodiesProgress> state;
            ResearchBodiesProgress value;
            return live.TryRead(out state) && state.TryGetValue(planet.bodyName, out value)
                ? value : default(ResearchBodiesProgress);
        }

        private static Dictionary<string, ResearchBodiesProgress> Known(CelestialBody planet, bool found, int percent)
        {
            return new Dictionary<string, ResearchBodiesProgress>
            {
                { planet.bodyName, ResearchBodiesProgress.Of(found, percent) }
            };
        }

        private static string Describe(List<GameAction> rows)
        {
            return "[" + string.Join(", ", rows.Select(r => r.Type + "/" + (r.IncomeReason ?? "-")).ToArray()) + "]";
        }

        /// <summary>Puts back the planet, the rows the cell filed, both pools and the stock pool
        /// reference; collects the adjustments a recalculation wants meanwhile.</summary>
        private sealed class Undo : IDisposable
        {
            internal readonly List<GameAction> Adjustments = new List<GameAction>();
            private readonly ResearchBodiesLive live;
            private readonly string planet;
            private readonly HashSet<string> known;
            private readonly double funds;
            private readonly float science;
            private readonly ConfigNode reference = new ConfigNode("STOCK_POOL_REFERENCE_SNAPSHOT");
            private readonly Action<GameAction> priorSink;
            private readonly IDictionary vesselsAtPlanets;
            private readonly bool hadVessels;

            internal Undo(ResearchBodiesLive live, CelestialBody planet)
            {
                this.live = live;
                this.planet = planet.bodyName;
                known = new HashSet<string>(Ledger.Actions.Where(a => a != null).Select(a => a.ActionId),
                    StringComparer.Ordinal);
                funds = Funding.Instance.Funds;
                science = ResearchAndDevelopment.Instance.Science;
                StockPoolReference.SaveTo(reference);
                Type database = HarmonyLib.AccessTools.TypeByName("ResearchBodies.Database");
                vesselsAtPlanets = database.GetField("VesselsInSOI").GetValue(
                    database.GetField("instance", BindingFlags.Static | BindingFlags.Public).GetValue(null)) as IDictionary;
                InGameAssert.IsNotNull(vesselsAtPlanets, "Database.VesselsInSOI was not found");
                hadVessels = vesselsAtPlanets.Contains(this.planet);
                priorSink = KspStatePatcher.StockPoolAdjustmentSinkForTesting;
                KspStatePatcher.StockPoolAdjustmentSinkForTesting = Adjustments.Add;
            }

            /// <summary>The money rows; the planet's own progress rows are
            /// <see cref="ProgressRows"/>.</summary>
            internal List<GameAction> NewRows()
            {
                return Ledger.Actions.Where(a => a != null && !known.Contains(a.ActionId)
                    && a.Type != GameActionType.ModProgress).ToList();
            }

            internal List<GameAction> ProgressRows()
            {
                return Ledger.Actions.Where(a => a != null && !known.Contains(a.ActionId)
                    && a.Type == GameActionType.ModProgress).ToList();
            }

            public void Dispose()
            {
                try
                {
                    // Left behind, the test's vessel would be billed for research each month, and
                    // research on a hidden planet hangs the mod.
                    if (!hadVessels)
                        vesselsAtPlanets.Remove(planet);
                    live.SetForTesting(planet, default(ResearchBodiesProgress));
                    using (SuppressionGuard.Resources())
                    {
                        Funding.Instance.SetFunds(funds, TransactionReasons.None);
                        ResearchAndDevelopment.Instance.SetScience(science, TransactionReasons.None);
                    }
                    int rows = Ledger.RemoveWhere(a => a != null && !known.Contains(a.ActionId),
                        "research-bodies-test-cleanup").Count;
                    ModProgressKeeper.OnScenarioLoad(); // it still knows the find just removed
                    StockPoolReference.LoadFrom(reference, "in-game-test-restore");
                    LedgerOrchestrator.RecalculateAndPatch();
                    StockPoolReference.LoadFrom(reference, "in-game-test-restore");
                    ParsekLog.Verbose(Tag, "cleanup: planet=" + planet + " rowsRemoved=" + rows.ToString(IC));
                }
                finally
                {
                    KspStatePatcher.StockPoolAdjustmentSinkForTesting = priorSink;
                }
            }
        }
    }
}
