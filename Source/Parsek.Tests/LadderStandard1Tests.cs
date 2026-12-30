using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Contracts;
using FinePrint;
using FinePrint.Utilities;
using KSPAchievements;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The ladder <c>standard-1</c> as data (multiplayer R4-02, design 7.9).</summary>
    public class LadderStandard1Tests
    {
        // Points per step: flyby, orbit, landing, kerbal, return from orbit, return from the surface.
        // Once a released build can name standard-1, its points are that game's for good: a retune is a new ladder id.
        private const string Golden = @"
            Mun     26 25 31 12 25  31
            Minmus  29 28 35 14 28  35
            Moho    56 54 67 27 54  67
            Eve     44 42 53 21 42  79
            Gilly   50 48 60 24 48  60
            Duna    44 42 53 21 42  79
            Ike     44 42 53 21 42  53
            Dres    50 48 60 24 48  60
            Jool    50 48  -  - 48   -
            Laythe  62 60 74 30 60 112
            Vall    62 60 74 30 60  74
            Tylo    62 60 74 30 60  74
            Bop     62 60 74 30 60  74
            Pol     62 60 74 30 60  74
            Eeloo   74 71 89 36 71  89";

        /// <summary>The extra entries of each world, behind its steps (design 7.9, R7-15).</summary>
        private static readonly Dictionary<string, string[]> Extra = new Dictionary<string, string[]>
        {
            { "Kerbin", new[] { "Anomaly 5", "KSCLanding 5", "RunwayLanding 5", "LaunchPadLanding 5", "AllMoons 35", "Flags5 21", "Flags10 30", "Flags14 36" } },
            { "Mun", new[] { "Anomaly 17" } }, { "Minmus", new[] { "Anomaly 19" } }, { "Moho", new[] { "Anomaly 36" } },
            { "Eve", new[] { "Anomaly 28" } }, { "Gilly", new[] { "Anomaly 32" } }, { "Duna", new[] { "Anomaly 28" } },
            { "Ike", new[] { "Anomaly 28" } }, { "Dres", new[] { "Anomaly 32" } }, { "Jool", new[] { "AllMoons 74" } },
            { "Laythe", new[] { "Anomaly 40" } }, { "Vall", new[] { "Anomaly 40" } }, { "Tylo", new[] { "Anomaly 40" } },
            { "Bop", new[] { "Anomaly 40" } }, { "Pol", new[] { "Anomaly 40" } }, { "Eeloo", new[] { "Anomaly 47" } },
        };

        /// <summary>Every point of interest in stock 1.12.5's progress tree, with the launch sites that are no anomaly.</summary>
        private const string PointsOfInterest = @"
            Kerbin  KSC2 UFO Pyramids Monolith01 Monolith02 Randolith Anniversary1 Anniversary2
            Mun     ArmstrongMemorial UFO RockArch00 RockArch01 RockArch02 Monolith00 Monolith01 Monolith02 Randolith
            Minmus  Monolith00 Randolith
            Moho    Randolith
            Eve     Randolith
            Gilly   Randolith
            Duna    Pyramid MSL Face Randolith Anniversary4
            Ike     Randolith Anniversary5
            Dres    Randolith Anniversary6
            Laythe  Randolith Anniversary7
            Vall    Icehenge Randolith
            Tylo    Cave Randolith
            Bop     DeadKraken Randolith
            Pol     Randolith
            Eeloo   Randolith Anniversary3";

        private static readonly string[] LaunchSites =
        {
            "IslandAirfield", "Desert_Airfield", "Woomerang_Launch_Site", "Crater_Launch_Site", "MahiMahi_Launch_Site", "Cove_Launch_Site",
            "GlacierLake_Launch_Site",
        };

        private static bool IsExtra(LadderMilestone row)
        {
            string[] extra;
            string body = RaceLadder.BodyOf(row.Id);
            return body != null && Extra.TryGetValue(body, out extra) && extra.Any(e => body + "/" + e.Split(' ')[0] == row.Id);
        }

        private static IEnumerable<LadderMilestone> Steady => LadderStandard1.Rows.Where(r => !IsExtra(r));

        /// <summary>
        /// <c>CelestialBody.scienceValues.RecoveryValue</c>. It is in the game's assets, not in its code:
        /// <see cref="CareersWerePaidWhatTheFormulaSays"/> holds each to what stock paid in a career there.
        /// </summary>
        internal static readonly Dictionary<string, double> RecoveryValues = new Dictionary<string, double>
        {
            { "Kerbin", 1 }, { "Mun", 2 }, { "Minmus", 2.5 }, { "Moho", 7 }, { "Eve", 5 }, { "Gilly", 6 }, { "Duna", 5 }, { "Ike", 5 },
            { "Dres", 6 }, { "Jool", 6 }, { "Laythe", 8 }, { "Vall", 8 }, { "Tylo", 8 }, { "Bop", 8 }, { "Pol", 8 }, { "Eeloo", 10 },
        };

        private static readonly string[] Steps =
        {
            "Flyby", "Orbit", "Landing Splashdown", "SurfaceEVA FlagPlant", "ReturnFromOrbit", "ReturnFromSurface",
        };

        [Fact]
        public void TheTable()
        {
            var expected = new List<string>
            {
                "ReachedSpace = 16", "Kerbin/Orbit = 24", "Kerbin/Spacewalk = 12", "Kerbin/Rendezvous = 24", "Kerbin/Docking = 5",
                "Kerbin/ReturnFromOrbit = 24",
            };
            foreach (string line in Golden.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] cells = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                for (int step = 1; step < cells.Length; step++)
                    if (cells[step] != "-")
                        expected.Add(string.Join(" ", Steps[step - 1].Split(' ').Select(s => cells[0] + "/" + s)) + " = " + cells[step]);
            }
            Assert.Equal(expected, Steady.Select(r => string.Join(" ", r.StockIds) + " = " + r.Points));
            Assert.Equal(93, Steady.Count());
            Assert.Equal(4560, Steady.Sum(r => r.Points));
        }

        // ------------------------------------------------------------------ the extra entries (R7-15)

        /// <summary>Owner, 2026-12-28: "with points, but there are extra entries in the scoring table".</summary>
        [Fact]
        public void TheExtraEntries_AreListedBehindTheStepsOfTheirWorld()
        {
            var worlds = LadderStandard1.Rows.Where(r => RaceLadder.BodyOf(r.Id) != null).GroupBy(r => RaceLadder.BodyOf(r.Id)).ToList();
            foreach (IGrouping<string, LadderMilestone> world in worlds)
                Assert.Equal(Extra[world.Key].Select(e => world.Key + "/" + e), world.SkipWhile(r => !IsExtra(r)).Select(r => r.Id + " " + r.Points));
            Assert.Equal(23, LadderStandard1.Rows.Count(IsExtra));
            Assert.Equal(683, LadderStandard1.Rows.Where(IsExtra).Sum(r => r.Points));
            Assert.Equal(116, LadderStandard1.Rows.Count);
            Assert.Equal(5243, LadderStandard1.Rows.Sum(r => r.Points));
            // The rows of one world stand together.
            Assert.Equal(LadderStandard1.Rows.Where(r => RaceLadder.BodyOf(r.Id) != null).Select(r => r.Id), worlds.SelectMany(w => w).Select(r => r.Id));
        }

        [Fact]
        public void AnAnomaly_IsAnyOfItsWorldsObjects_ButNoLaunchSite()
        {
            var anomalies = LadderStandard1.Rows.Where(r => r.Id.EndsWith("/Anomaly", StringComparison.Ordinal)).ToDictionary(r => r.Id, r => r.StockIds);
            foreach (string line in PointsOfInterest.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] cells = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                Assert.Equal(cells.Skip(1).Select(name => new PointOfInterest(cells[0], name, "", false).Id), anomalies[cells[0] + "/Anomaly"]);
                Assert.True(anomalies.Remove(cells[0] + "/Anomaly"));
            }
            Assert.Empty(anomalies);
            Assert.DoesNotContain(LadderStandard1.Rows.SelectMany(r => r.StockIds), id => LaunchSites.Any(site => id.EndsWith(site, StringComparison.Ordinal)));
        }

        [Fact]
        public void TheLandingsAtHome_AreStocksOwn()
        {
            foreach (string at in new[] { "KSC", "Runway", "LaunchPad" })
                Assert.Equal(new TargetedLanding(at, ReturnFrom.SubOrbit).Id, LadderStandard1.Rows.Single(r => r.Id == "Kerbin/" + at + "Landing").StockIds.Single());
        }

        [Fact]
        public void ASet_IsMadeOfIdsThatScoreInRowsOfTheirOwn()
        {
            var sets = LadderStandard1.Rows.Where(r => r.IsSet).ToList();
            var own = new HashSet<string>(LadderStandard1.Rows.SelectMany(r => r.StockIds));
            Assert.Equal(5, sets.Count);
            Assert.All(sets, s => Assert.Empty(s.StockIds));
            Assert.All(sets, s => Assert.All(s.Parts.SelectMany(p => p), id => Assert.Contains(id, own)));
            Assert.All(sets, s => Assert.Equal(s.Parts.Sum(p => p.Length), s.Parts.SelectMany(p => p).Distinct().Count()));
            // The worlds with a surface, without Kerbin: "the furthest" is a flag on every one of them.
            string[] landable = Steady.Where(r => r.StockIds.Any(id => id.EndsWith("/FlagPlant", StringComparison.Ordinal))).Select(r => RaceLadder.BodyOf(r.Id)).ToArray();
            foreach (LadderMilestone flags in sets.Where(s => s.Id.StartsWith("Kerbin/Flags", StringComparison.Ordinal)))
            {
                Assert.Equal(landable.Select(b => b + "/FlagPlant"), flags.Parts.Select(p => p.Single()));
                Assert.Equal("Kerbin/Flags" + flags.PartsNeeded, flags.Id);
            }
            Assert.Equal(14, landable.Length);
            Assert.Equal(new[] { 2, 5 }, sets.Where(s => s.Id.EndsWith("/AllMoons", StringComparison.Ordinal)).Select(s => s.PartsNeeded));
            Assert.All(sets.Where(s => s.Id.EndsWith("/AllMoons", StringComparison.Ordinal)), s => Assert.Equal(s.Parts.Count, s.PartsNeeded));
        }

        // ------------------------------------------------------------------ what stock pays

        /// <summary>
        /// The funds of <c>ProgressUtilities.WorldFirstStandardReward(PROGRESS, Funds, type, body)</c> at a funds multiplier
        /// of 1 (KSP 1.12.5, decompiled): <c>BaseReward x PassiveBaseRatio x score x prestige x (1 + (R - 1) x PassiveBodyRatio)</c>.
        /// The four constants, the scores near Kerbin and the prestige are asked of the game's own code. The scores
        /// elsewhere are copied from <c>ScoreProgressType</c>, which needs a living body to tell them; stock takes the prestige
        /// without a body (<c>ProgressTypePrestige(progress)</c>), so it is Kerbin's everywhere.
        /// </summary>
        /// <param name="body">Of the row: a point of interest's own id has no body in front.</param>
        private static double StockPays(string id, string body)
        {
            bool home = body == null || body == "Kerbin", outlier = false;
            ProgressType type;
            double away;
            switch (id.StartsWith("POI", StringComparison.Ordinal) ? "POI" : id.Substring(id.IndexOf('/') + 1))
            {
                case "POI": type = ProgressType.POINTOFINTEREST; away = 0.8; break;
                case "KSCLanding":
                case "RunwayLanding":
                case "LaunchPadLanding": type = ProgressType.STUNT; away = double.NaN; break;
                case "ReachedSpace": type = ProgressType.REACHSPACE; away = 0.8; break;
                case "Flyby": type = ProgressType.FLYBY; away = 1; break;
                case "Orbit": type = ProgressType.ORBIT; away = 0.8; break;
                case "Rendezvous": type = ProgressType.RENDEZVOUS; away = 0.8; break;
                case "Docking": type = ProgressType.DOCKING; away = 0.8; break;
                case "Spacewalk": type = ProgressType.SPACEWALK; away = 0.6; break;
                case "Landing": type = ProgressType.LANDING; away = 1.5; break;
                case "Splashdown": type = ProgressType.SPLASHDOWN; away = 1.5; break;
                case "SurfaceEVA": type = ProgressType.SURFACEEVA; away = 0.6; break;
                case "FlagPlant": type = ProgressType.FLAGPLANT; away = 0.6; break;
                case "ReturnFromOrbit": type = ProgressType.ORBITRETURN; away = 0.8; break;
                case "ReturnFromSurface":
                    type = ProgressType.LANDINGRETURN;
                    away = 1.5;
                    // OutlierWorldFirstContract: a body with an atmosphere.
                    outlier = new[] { "Eve", "Duna", "Jool", "Laythe" }.Contains(body);
                    break;
                default: throw new ArgumentException(id);
            }
            double score = home ? ProgressUtilities.ScoreProgressType(type, null) : away;
            Contract.ContractPrestige prestige = ProgressUtilities.ProgressTypePrestige(type);
            // GameVariables.contractPrestigeTrivial, Significant and Exceptional.
            double factor = prestige == Contract.ContractPrestige.Trivial ? 1 : prestige == Contract.ContractPrestige.Significant ? 1.25 : 1.5;
            return ContractDefs.Progression.Funds.BaseReward * (double)ContractDefs.Progression.PassiveBaseRatio * score
                * (outlier ? ContractDefs.Progression.OutlierMilestoneMultiplier : 1) * factor
                * (body == null ? 1 : 1 + (RecoveryValues[body] - 1) * ContractDefs.Progression.PassiveBodyRatio);
        }

        /// <summary>R7-04: one point for each 1,000 funds, rounded, for every id of every row.</summary>
        [Fact]
        public void TheRows_AreWorthWhatStockPays()
        {
            Assert.All(LadderStandard1.Rows, row => Assert.All(row.StockIds, id =>
            {
                double thousands = StockPays(id, RaceLadder.BodyOf(row.Id)) / 1000;
                Assert.True(Math.Abs(thousands - Math.Floor(thousands) - 0.5) > 0.01, id + " is on the edge between two points");
                Assert.Equal(id + " " + Math.Round(thousands), id + " " + row.Points);
            }));
        }

        /// <summary>Between them, a payment at every body.</summary>
        private static readonly string[] PaidSaves =
        {
            "cs-career-mun2", "bdock-recorded", "vall-transfer-recorded", "bop-orbit-recorded", "dres-orbit-recorded",
            "duna-direct-recorded", "eeloo-orbit-recorded", "eve-orbit-recorded", "gilly-orbit-recorded", "ike-orbit-recorded", "laythe-orbit-recorded",
            "minmus-orbit-recorded", "moho-orbit-recorded", "mun-landing-recorded", "pol-orbit-recorded", "tylo-orbit-recorded",
        };

        /// <summary>
        /// What stock paid in careers that were flown, by the ledgers of their saves. Some ran with
        /// ProbesBeforeCrew, which halves every payment. Together they went to each body of the ladder.
        /// </summary>
        [Fact]
        public void CareersWerePaidWhatTheFormulaSays()
        {
            var bodies = new HashSet<string>();
            var ids = new HashSet<string>();
            foreach (string save in PaidSaves)
            {
                ConfigNode ledger = FixtureCorpus.LoadTextNode(Path.Combine(FixtureCorpus.HarnessSavesRoot(), save, "Parsek", "GameState", "ledger.pgld"));
                foreach (ConfigNode row in ledger.GetNodes("GAME_ACTION"))
                {
                    string id = row.GetValue("milestoneId");
                    double paid;
                    RaceLadder ladder;
                    Assert.True(RaceLadder.TryGet("standard-1", out ladder));
                    if (id == null || !ladder.TryGetRow(id, out _)
                        || !double.TryParse(row.GetValue("milestoneFundsAwarded"), NumberStyles.Float, CultureInfo.InvariantCulture, out paid) || paid == 0)
                        continue;
                    double full = StockPays(id, RaceLadder.BodyOf(id));
                    Assert.True(Math.Abs(paid - full) < 1 || Math.Abs(2 * paid - full) < 1, save + ": " + id + " paid " + paid + ", the formula says " + full);
                    ids.Add(id);
                    if (RaceLadder.BodyOf(id) != null)
                        bodies.Add(RaceLadder.BodyOf(id));
                }
            }
            Assert.Equal(RecoveryValues.Keys.OrderBy(b => b, StringComparer.Ordinal), bodies.OrderBy(b => b, StringComparer.Ordinal));
            Assert.Superset(new HashSet<string> { "ReachedSpace", "Kerbin/Orbit", "Kerbin/ReturnFromOrbit", "Kerbin/Rendezvous", "Kerbin/Docking" }, ids);
        }

        [Fact]
        public void EachStockId_IsInOneRow_AndEachRowButAnExtraOneIsNamedByItsFirst()
        {
            List<string> ids = LadderStandard1.Rows.SelectMany(r => r.StockIds).ToList();
            Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
            Assert.All(Steady, r => Assert.Equal(r.StockIds[0], r.Id));
            Assert.Equal(LadderStandard1.Rows.Count, LadderStandard1.Rows.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count());
            // A file that claims the name of an extra entry claims nothing.
            Assert.DoesNotContain(LadderStandard1.Rows.Where(IsExtra), r => ids.Contains(r.Id));
            Assert.All(LadderStandard1.Rows, r => Assert.True(r.Points > 0));
        }

        /// <summary>
        /// The ids against stock's own node classes: the class gives the text after the body, and a
        /// <c>body</c> field is what makes the ledger put the body before it.
        /// </summary>
        [Fact]
        public void EachStep_IsAnIdOfAStockNode_AsTheLedgerSpellsIt()
        {
            var nodes = new ProgressNode[]
            {
                new CelestialBodyFlyby(null), new CelestialBodyOrbit(null), new CelestialBodyLanding(null),
                new CelestialBodySplashdown(null), new SurfaceEVA(null), new FlagPlant(null),
                new CelestialBodyReturn(null, ReturnFrom.Orbit), new CelestialBodyReturn(null, ReturnFrom.Surface),
                new Spacewalk(null), new Rendezvous(null), new Docking(null),
            };
            Assert.All(nodes, n => Assert.NotNull(GameStateRecorder.FindProgressNodeBodyField(n.GetType())));
            Assert.Equal(nodes.Select(n => n.Id).OrderBy(s => s, StringComparer.Ordinal),
                Steady.SelectMany(r => r.StockIds).Where(id => id.Contains("/"))
                    .Select(id => id.Substring(id.IndexOf('/') + 1)).Distinct().OrderBy(s => s, StringComparer.Ordinal));

            Assert.Equal("ReachedSpace", GameStateRecorder.QualifyMilestoneId(new ReachSpace()));
            Assert.Equal("ReachedSpace", LadderStandard1.Rows.Single(r => !r.Id.Contains("/")).Id);
        }

        [Fact]
        public void NoRowIsARecordThatRepeats()
        {
            Assert.All(LadderStandard1.Rows.SelectMany(r => r.StockIds),
                id => Assert.False(MilestonesModule.IsRepeatableWorldRecordMilestone(id)));
        }

        [Fact]
        public void OnlyTheShippedLadderIsKnown()
        {
            Assert.True(RaceLadder.IsKnown("standard-1"));
            foreach (string other in new[] { "standard-2", "Standard-1", "", null })
                Assert.False(RaceLadder.IsKnown(other));
        }

        [Fact]
        public void EveryStockIdFindsItsRow()
        {
            RaceLadder ladder;
            int row;
            Assert.True(RaceLadder.TryGet("standard-1", out ladder));
            Assert.Same(LadderStandard1.Rows, ladder.Rows);
            for (int i = 0; i < ladder.Rows.Count; i++)
            {
                Assert.All(ladder.Rows[i].StockIds, id => Assert.True(ladder.TryGetRow(id, out row) && row == i));
                Assert.Equal(ladder.Rows[i].Id == "ReachedSpace" ? null : ladder.Rows[i].Id.Split('/')[0], RaceLadder.BodyOf(ladder.Rows[i].Id));
            }
            Assert.False(ladder.TryGetRow("Mun/landing", out row));
        }
    }
}
