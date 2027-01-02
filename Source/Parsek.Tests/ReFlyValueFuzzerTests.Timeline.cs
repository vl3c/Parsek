using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The timeline half of the career fuzzer: random play with several rewinds in a row, a
    /// quickload (F9) before and after a rewind, a Re-Fly followed by a rewind, strategies with
    /// their conversion legs, contracts that expire, and science sent and recovered. Each time
    /// travel records the timeline break the game records, and every purchase and launch asks
    /// the real click reservation. After every step the owner's rules are checked:
    /// <list type="number">
    ///   <item>FUNDS: a purchase or launch the click allows never takes funds below 0 at any
    ///         later UT (owner ruling 2026-12-23);</item>
    ///   <item>VALUE: no step lowers what a once-only reward, a science subject or a recovery
    ///         has earned in the whole timeline;</item>
    ///   <item>RECORDS: each record step pays once per career;</item>
    ///   <item>REPLAY: the same timeline walked twice, walked after a save and load, and walked
    ///         up to a moment gives the same career;</item>
    ///   <item>QUICKLOAD: F9 gives back exactly the career of the quicksave.</item>
    /// </list>
    /// <c>PARSEK_FUZZ_ITERATIONS</c> and <c>PARSEK_FUZZ_SEED</c> run it deeper and on new seeds.
    /// </summary>
    public partial class ReFlyValueFuzzerTests
    {
        private const int TimelineDefaultIterations = 60;
        private const int TimelineOps = 22;

        private static readonly string[] StrategyIds = { "OutsourcedRnD", "AppreciationCampaign" };
        private static readonly string[] TechIds = { "basicRocketry", "stability", "survivability", "aviation", "science101" };

        private sealed class Launch
        {
            internal string Id;
            internal double UT;
            internal int Breaks;
        }

        private sealed class Quicksave
        {
            internal ConfigNode Ledger;
            internal double Clock;
            internal string Digest;
            internal List<LedgerTombstone> Tombstones;
            internal List<Slot> Slots;
            internal List<Launch> Launches;
            internal List<Recording> Recordings;
            internal List<string> Kerbals;
        }

        private sealed class Timeline
        {
            internal Career C;
            internal readonly List<Launch> Launches = new List<Launch>();
            internal readonly List<Quicksave> Saves = new List<Quicksave>();
            internal int RewindsInARow;
            internal bool LastWasReFlyMerge;
            internal bool RewoundSinceSave;
        }

        private readonly SortedDictionary<string, int> reached = new SortedDictionary<string, int>(StringComparer.Ordinal);

        private void Reach(string what)
        {
            int n;
            reached.TryGetValue(what, out n);
            reached[what] = n + 1;
        }

        [Fact]
        public void RandomTimelines_OwnerRulesHoldAfterEveryStep()
        {
            int iterations = ResolveIterations(TimelineDefaultIterations);
            int offset = ResolveSeedOffset();
            for (int it = 0; it < iterations; it++)
                RunTimeline(offset + it);

            string summary = string.Join(" ", reached.Select(kv => kv.Key + "=" + kv.Value.ToString(IC)));
            output.WriteLine("Timeline fuzzer: " + iterations.ToString(IC) + " careers [" + summary + "]");
            // Replaying one failing career (PARSEK_FUZZ_SEED with 1 iteration) reaches little.
            if (iterations < TimelineDefaultIterations) return;
            foreach (string what in new[]
            {
                "launch", "launchRefused", "purchase", "purchaseRefused", "boughtEarlier", "rewind",
                "rewindTwiceInARow", "quickload", "quickloadAfterRewind", "reflyThenRewind", "strategyOn",
                "strategyOff", "conversionLeg", "deadlineFail", "scienceSent", "scienceRecovered", "contractCancel",
            })
                Assert.True(reached.ContainsKey(what), "the run never reached: " + what + ". " + summary);
        }

        private void RunTimeline(int iteration)
        {
            ResetAll();
            StockShadowTakeBack.ResetForTesting();
            ClickReservationGate.ResetForTesting();
            LedgerOrchestrator.Initialize();
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            var t = new Timeline { C = new Career(new Random(BaseSeed * 31 + iteration), iteration, scenario) };
            var c = t.C;
            c.NoteTimeTravel = (ut, kind) => StockShadowTakeBack.AddBreakForTesting(
                CaptureSequence.CurrentHighWater(), ut, kind, 0);
            c.Seed();
            try
            {
                for (int op = 0; op < TimelineOps; op++)
                {
                    c.Op = op;
                    Step(t);
                    CheckReplay(c);
                }
            }
            finally
            {
                ClickReservationGate.ResetForTesting();
                StockShadowTakeBack.ResetForTesting();
            }
        }

        private void Step(Timeline t)
        {
            var c = t.C;
            var earned = Earned(c);
            int roll = c.Rng.Next(100);
            bool rewound = false, refly = false, quickload = false;
            string what;
            if (t.Launches.Count == 0 || roll < 27) { what = "launch"; LaunchFlight(t); }
            else if (roll < 40) { what = "rewind"; rewound = RewindToLaunch(t); }
            else if (roll < 46) { what = "quicksave"; Save(t); }
            else if (roll < 53) { what = "quickload"; quickload = Load(t); }
            else if (roll < 62) { what = "accept contract"; AcceptContract(c); }
            else if (roll < 65) { what = "cancel contract"; CancelContract(c); }
            else if (roll < 79) { what = "purchase"; Purchase(c); }
            else if (roll < 85) { what = "strategy"; ToggleStrategy(c); }
            else if (roll < 90) { what = "wait"; PassTime(c, c.Clock + Amount(c.Rng, 50f, 900f)); }
            else
            {
                what = "Re-Fly";
                int merged = stats.Merged;
                double before = c.Clock;
                ReFly(c);
                refly = stats.Merged > merged;
                if (!refly) c.Clock = before;
            }

            if (rewound)
            {
                t.RewindsInARow++;
                if (t.RewindsInARow == 2) Reach("rewindTwiceInARow");
                if (t.LastWasReFlyMerge) Reach("reflyThenRewind");
                t.RewoundSinceSave = true;
            }
            else if (what != "rewind")
            {
                t.RewindsInARow = 0;
            }
            t.LastWasReFlyMerge = refly;
            if (!quickload)
                AssertNothingEarnedLost(c, earned, Earned(c), what);
        }

        // ------------------------------------------------------------ steps

        private void LaunchFlight(Timeline t)
        {
            var c = t.C;
            double launch = c.Clock;
            float cost = Amount(c.Rng, 1000f, 15000f);
            string rec = c.Id("rec");
            if (!Click(c, StockPool.Funds, cost))
            {
                Reach("launchRefused");
                c.Log("launch refused cost=" + R(cost));
                return;
            }
            double minBefore = LowestFundsFrom(c, launch);
            t.Launches.Add(new Launch { Id = rec, UT = launch, Breaks = StockShadowTakeBack.Breaks.Count });
            double sep = launch + Amount(c.Rng, 20f, 200f);
            double end = sep + Amount(c.Rng, 20f, 600f);
            bool crash = c.Rng.Next(100) < 35;
            var crew = PickFreeCrew(c, launch, c.Rng.Next(0, 3));
            AddRecording(rec, launch, end, crash);
            Ledger.AddAction(new GameAction
            {
                ActionId = c.Id("build"), Type = GameActionType.FundsSpending, UT = launch, RecordingId = rec,
                FundsSpent = cost, FundsSpendingSource = FundsSpendingSource.VesselBuild,
            });
            AssertClickKeepsFundsAboveZero(c, launch, minBefore, "launch " + rec);

            var moments = new SortedSet<double>();
            int events = c.Rng.Next(1, 5);
            for (int i = 0; i < events; i++) moments.Add(Between(c.Rng, launch, crash ? sep : end));
            foreach (double ut in moments)
            {
                ExpireContracts(c, c.Clock, ut);
                c.Clock = ut;
                FlightEvent(c, rec, ut);
            }
            ExpireContracts(c, c.Clock, end);
            c.Clock = end;
            if (crash)
            {
                var losses = new List<GameAction>();
                AddCrashLosses(c, losses, rec, crew, launch, end);
                foreach (var row in losses) Ledger.AddAction(row);
            }
            else
            {
                if (c.Rng.Next(2) == 0) Science(c, rec, end, sent: false);
                Ledger.AddAction(new GameAction
                {
                    ActionId = c.Id("recovery"), Type = GameActionType.FundsEarning, UT = end, RecordingId = rec,
                    FundsAwarded = cost * (float)c.Rng.NextDouble(), FundsSource = FundsEarningSource.Recovery,
                });
                foreach (string k in crew) Ledger.AddAction(CrewRow(c, rec, k, launch, end, KerbalEndState.Recovered));
            }
            c.Slots.Add(new Slot { OriginId = rec, TipId = rec, RewindUT = sep, EndUT = end, Crew = crew });
            Reach("launch");
            c.Log($"launch rec={rec} cost={R(cost)} launch={R(launch)} sep={R(sep)} end={R(end)} crash={crash}");
        }

        /// <summary>One thing stock pays or charges at <paramref name="ut"/>, given what stock
        /// holds there: what the timeline reached at or before it is not paid again, because
        /// Parsek mirrors it into stock (design 3.15 step 5, prevention).</summary>
        private void FlightEvent(Career c, string rec, double ut)
        {
            int kind = c.Rng.Next(10);
            if (kind < 3)
            {
                Science(c, rec, ut, sent: true);
            }
            else if (kind < 5)
            {
                string id = PickMilestone(c);
                if (Els().Any(a => a.Type == GameActionType.MilestoneAchievement && a.MilestoneId == id && a.UT <= ut)) return;
                var row = Milestone(c, rec, ut, id);
                Ledger.AddAction(row);
                Convert(c, rec, ut, "MilestoneAchievement|Funds|" + id, row.MilestoneFundsAwarded);
            }
            else if (kind < 6)
            {
                var row = RecordRow(c, new List<GameAction>(), rec, ut);
                if (row != null) Ledger.AddAction(row);
            }
            else
            {
                var open = OpenContracts(c, ut);
                if (open.Count == 0) return;
                var spec = open[c.Rng.Next(open.Count)];
                if (kind < 8)
                {
                    int p = c.Rng.Next(spec.ParamFunds.Length);
                    string param = "p" + p.ToString(IC);
                    if (Els().Any(a => a.Type == GameActionType.ContractParameterComplete && a.ContractId == spec.Id
                        && a.ContractParameterId == param && a.UT <= ut)) return;
                    Ledger.AddAction(new GameAction
                    {
                        ActionId = c.Id("param"), Type = GameActionType.ContractParameterComplete, UT = ut, RecordingId = rec,
                        ContractId = spec.Id, ContractParameterId = param, FundsReward = spec.ParamFunds[p],
                    });
                }
                else if (kind < 9)
                {
                    Ledger.AddAction(new GameAction
                    {
                        ActionId = c.Id("complete"), Type = GameActionType.ContractComplete, UT = ut, RecordingId = rec,
                        ContractId = spec.Id, FundsReward = spec.FundsReward, RepReward = spec.RepReward,
                        ScienceReward = spec.ScienceReward,
                    });
                    Convert(c, rec, ut, "ContractComplete|Funds|" + spec.Id, spec.FundsReward);
                }
                else if (!HasCommittedOutcome(spec.Id))
                {
                    // ContractEarlyFailPatch refuses the fail of a contract with a committed outcome.
                    Ledger.AddAction(new GameAction
                    {
                        ActionId = c.Id("fail"), Type = GameActionType.ContractFail, UT = ut, RecordingId = rec,
                        ContractId = spec.Id, FundsPenalty = spec.FundsPenalty, RepPenalty = spec.RepPenalty,
                    });
                    Reach("contractFail");
                }
            }
        }

        private void Science(Career c, string rec, double ut, bool sent)
        {
            string subject = SubjectIds[c.Rng.Next(SubjectIds.Length)];
            float cap = c.SubjectCap[subject];
            float held = Els().Where(a => a.Type == GameActionType.ScienceEarning && a.SubjectId == subject && a.UT <= ut)
                .Sum(a => a.ScienceAwarded);
            float left = cap - held;
            if (left < 0.01f) return;
            Ledger.AddAction(new GameAction
            {
                ActionId = c.Id("sci"), Type = GameActionType.ScienceEarning, UT = ut, RecordingId = rec,
                SubjectId = subject, SubjectMaxValue = cap,
                ScienceAwarded = left * (sent ? Amount(c.Rng, 0.2f, 0.6f) : Amount(c.Rng, 0.7f, 1f)),
                Method = sent ? ScienceMethod.Transmitted : ScienceMethod.Recovered,
            });
            Reach(sent ? "scienceSent" : "scienceRecovered");
        }

        /// <summary>An active strategy takes a share of the award's funds and pays science.</summary>
        private void Convert(Career c, string rec, double ut, string cause, float funds)
        {
            if (!(funds > 0f) || !StrategyIds.Any(s => StrategyOnAt(s, ut))) return;
            Ledger.AddAction(new GameAction
            {
                ActionId = c.Id("legout"), Type = GameActionType.FundsSpending, UT = ut, RecordingId = rec,
                FundsSpent = funds * 0.25f, FundsSpendingSource = FundsSpendingSource.StrategyConverter, ConversionCause = cause,
            });
            Ledger.AddAction(new GameAction
            {
                ActionId = c.Id("legin"), Type = GameActionType.StrategyScienceCredit, UT = ut, RecordingId = rec,
                ScienceAwarded = funds * 0.0005f, ConversionCause = cause,
            });
            Reach("conversionLeg");
        }

        private bool RewindToLaunch(Timeline t)
        {
            var c = t.C;
            var past = t.Launches.Where(l => l.UT < c.Clock).ToList();
            if (past.Count == 0) return false;
            var to = past[c.Rng.Next(past.Count)];
            StockShadowTakeBack.AddBreakForTesting(
                CaptureSequence.CurrentHighWater(), to.UT, LoadKind.PlainRewind.ToString(), to.Breaks + 1);
            c.Log($"rewind clock {R(c.Clock)} -> {R(to.UT)} (launch of {to.Id})");
            c.Clock = to.UT;
            Reach("rewind");
            return true;
        }

        private void Save(Timeline t)
        {
            var c = t.C;
            t.Saves.Add(new Quicksave
            {
                Ledger = Ledger.BuildSaveNode(),
                Clock = c.Clock,
                Digest = Digest(c),
                Tombstones = new List<LedgerTombstone>(c.Scenario.LedgerTombstones),
                Slots = c.Slots.Select(Copy).ToList(),
                Launches = new List<Launch>(t.Launches),
                Recordings = RecordingStore.CommittedRecordings.ToList(),
                Kerbals = new List<string>(c.Kerbals),
            });
            t.RewoundSinceSave = false;
            c.Log("quicksave");
        }

        private static Slot Copy(Slot s) => new Slot
        {
            OriginId = s.OriginId, TipId = s.TipId, RewindUT = s.RewindUT, EndUT = s.EndUT,
            Crew = new List<string>(s.Crew), ReFlown = s.ReFlown,
        };

        /// <summary>F9 is a cold load: the save's own ledger, with its breaks, recordings and
        /// tombstones, replaces memory (design-load-restores-the-save.md).</summary>
        private bool Load(Timeline t)
        {
            var c = t.C;
            if (t.Saves.Count == 0) return false;
            var s = t.Saves[c.Rng.Next(t.Saves.Count)];
            RecordingStore.ResetForTesting();
            foreach (var rec in s.Recordings)
                AddRecording(rec.RecordingId, rec.ExplicitStartUT, rec.ExplicitEndUT, rec.TerminalStateValue == TerminalState.Destroyed);
            Assert.True(Ledger.LoadFromNode(s.Ledger.CreateCopy()));
            c.Scenario.LedgerTombstones = new List<LedgerTombstone>(s.Tombstones);
            c.Scenario.BumpTombstoneStateVersion();
            EffectiveState.ResetCachesForTesting();
            Ledger.Reconcile(new HashSet<string>(s.Recordings.Select(r => r.RecordingId), StringComparer.Ordinal),
                s.Clock, preserveFutureTimelineActions: true);
            c.Slots.Clear();
            c.Slots.AddRange(s.Slots.Select(Copy));
            t.Launches.Clear();
            t.Launches.AddRange(s.Launches);
            c.Kerbals.Clear();
            c.Kerbals.AddRange(s.Kerbals);
            c.Clock = s.Clock;
            c.Log("quickload to clock " + R(s.Clock));
            string now = Digest(c);
            if (now != s.Digest)
                Fail(c, "quickload", "F9 did not give back the quicksave's career:\n  saved  " + s.Digest + "\n  loaded " + now);
            Reach("quickload");
            if (t.RewoundSinceSave) Reach("quickloadAfterRewind");
            return true;
        }

        private void CancelContract(Career c)
        {
            double now = c.Clock;
            var open = OpenContracts(c, now).Where(s => !HasCommittedOutcome(s.Id)).ToList();
            if (open.Count == 0) return;
            var spec = open[c.Rng.Next(open.Count)];
            Ledger.AddAction(new GameAction
            {
                ActionId = c.Id("cancel"), Type = GameActionType.ContractCancel, UT = now, ContractId = spec.Id,
                FundsPenalty = spec.FundsPenalty, RepPenalty = spec.RepPenalty,
            });
            c.Clock += 1.0;
            Reach("contractCancel");
            c.Log("cancel contract=" + spec.Id);
        }

        private void Purchase(Career c)
        {
            double now = c.Clock;
            GameAction row;
            StockPool pool = StockPool.Funds;
            float cost;
            int kind = c.Rng.Next(4);
            if (kind == 0)
            {
                string node = TechIds[c.Rng.Next(TechIds.Length)];
                if (Els().Any(a => a.Type == GameActionType.ScienceSpending && a.NodeId == node && a.UT <= now)) return;
                cost = 5f + 9f * Array.IndexOf(TechIds, node);
                pool = StockPool.Science;
                row = new GameAction { Type = GameActionType.ScienceSpending, NodeId = node, Cost = cost };
                if (Els().Any(a => a.Type == GameActionType.ScienceSpending && a.NodeId == node)) Reach("boughtEarlier");
            }
            else if (kind == 1)
            {
                string facility = Facilities[c.Rng.Next(Facilities.Length)];
                int level = 1 + Els().Where(a => a.Type == GameActionType.FacilityUpgrade && a.FacilityId == facility && a.UT <= now)
                    .Select(a => a.ToLevel).DefaultIfEmpty(1).Max();
                if (level > 3) return;
                cost = 6000f * level;
                row = new GameAction { Type = GameActionType.FacilityUpgrade, FacilityId = facility, ToLevel = level, FacilityCost = cost };
            }
            else if (kind == 2)
            {
                string part = "part" + c.Rng.Next(5).ToString(IC);
                if (Els().Any(a => a.Type == GameActionType.FundsSpending && a.DedupKey == part && a.UT <= now)) return;
                cost = 3000f;
                row = new GameAction
                {
                    Type = GameActionType.FundsSpending, FundsSpent = cost, DedupKey = part,
                    FundsSpendingSource = FundsSpendingSource.Other,
                };
                if (Els().Any(a => a.Type == GameActionType.FundsSpending && a.DedupKey == part)) Reach("boughtEarlier");
            }
            else
            {
                if (c.Kerbals.Count > 8) return;
                cost = Amount(c.Rng, 1000f, 15000f);
                string name = "Hire" + c.NextId.ToString(IC) + " Kerman";
                row = new GameAction { Type = GameActionType.KerbalHire, KerbalName = name, KerbalRole = "Pilot", HireCost = cost };
            }
            if (!Click(c, pool, cost))
            {
                Reach("purchaseRefused");
                return;
            }
            double minBefore = LowestFundsFrom(c, now);
            row.ActionId = c.Id("buy");
            row.UT = now;
            if (row.Type == GameActionType.KerbalHire) c.Kerbals.Add(row.KerbalName);
            Ledger.AddAction(row);
            c.Clock += 1.0;
            Reach("purchase");
            c.Log($"purchase {row.Type} id={row.ActionId} cost={R(cost)} ut={R(now)}");
            AssertClickKeepsFundsAboveZero(c, now, minBefore, "purchase " + row.ActionId);
        }

        private void ToggleStrategy(Career c)
        {
            double now = c.Clock;
            string id = StrategyIds[c.Rng.Next(StrategyIds.Length)];
            bool ahead = Els().Any(a => a.StrategyId == id && a.UT > now
                && (a.Type == GameActionType.StrategyActivate || a.Type == GameActionType.StrategyDeactivate));
            if (ahead) return;
            if (StrategyOnAt(id, now))
            {
                Ledger.AddAction(new GameAction { ActionId = c.Id("stratoff"), Type = GameActionType.StrategyDeactivate, UT = now, StrategyId = id });
                Reach("strategyOff");
                c.Log("strategy off " + id);
            }
            else
            {
                float cost = Amount(c.Rng, 1000f, 8000f);
                if (!Click(c, StockPool.Funds, cost)) return;
                double minBefore = LowestFundsFrom(c, now);
                Ledger.AddAction(new GameAction
                {
                    ActionId = c.Id("straton"), Type = GameActionType.StrategyActivate, UT = now, StrategyId = id,
                    SourceResource = StrategyResource.Funds, TargetResource = StrategyResource.Science,
                    Commitment = 0.25f, SetupCost = cost,
                });
                Reach("strategyOn");
                c.Log($"strategy on {id} cost={R(cost)}");
                AssertClickKeepsFundsAboveZero(c, now, minBefore, "strategy " + id);
            }
            c.Clock += 1.0;
        }

        private void PassTime(Career c, double to)
        {
            ExpireContracts(c, c.Clock, to);
            c.Clock = to;
            c.Log("wait until " + R(to));
        }

        /// <summary>Stock fails an open contract when the clock passes its deadline and Parsek
        /// files that row under no flight (design 8.6), unless its outcome is committed.</summary>
        private void ExpireContracts(Career c, double from, double to)
        {
            foreach (var spec in c.Contracts.Where(s => s.DeadlineUT > from && s.DeadlineUT <= to)
                .OrderBy(s => s.DeadlineUT).ToList())
            {
                if (HasCommittedOutcome(spec.Id)
                    || !Els().Any(a => a.Type == GameActionType.ContractAccept && a.ContractId == spec.Id && a.UT <= spec.DeadlineUT))
                    continue;
                Ledger.AddAction(new GameAction
                {
                    ActionId = c.Id("expire"), Type = GameActionType.ContractFail, UT = spec.DeadlineUT, ContractId = spec.Id,
                    FundsPenalty = spec.FundsPenalty, RepPenalty = spec.RepPenalty,
                });
                Reach("deadlineFail");
                c.Log("contract expired " + spec.Id + " ut=" + R(spec.DeadlineUT));
            }
        }

        // ------------------------------------------------------------ what stock holds

        private static bool HasCommittedOutcome(string contractId) => Els().Any(a => a.ContractId == contractId
            && (a.Type == GameActionType.ContractComplete || a.Type == GameActionType.ContractFail
                || a.Type == GameActionType.ContractCancel));

        private static List<ContractSpec> OpenContracts(Career c, double ut)
        {
            var els = Els();
            return c.Contracts.Where(s => (double.IsNaN(s.DeadlineUT) || ut < s.DeadlineUT)
                && els.Any(a => a.Type == GameActionType.ContractAccept && a.ContractId == s.Id && a.UT <= ut)
                && !els.Any(a => a.ContractId == s.Id && a.UT <= ut
                    && (a.Type == GameActionType.ContractComplete || a.Type == GameActionType.ContractFail
                        || a.Type == GameActionType.ContractCancel))).ToList();
        }

        private static bool StrategyOnAt(string id, double ut)
        {
            var rows = Els().Where(a => a.StrategyId == id && a.UT <= ut
                && (a.Type == GameActionType.StrategyActivate || a.Type == GameActionType.StrategyDeactivate)).ToList();
            rows.Sort(RecalculationEngine.CompareWalkOrder);
            return rows.Count > 0 && rows[rows.Count - 1].Type == GameActionType.StrategyActivate;
        }

        /// <summary>The real click: stock's own affordability against the pool Parsek writes at
        /// now, then the click reservation.</summary>
        private static bool Click(Career c, StockPool pool, double cost)
        {
            var rows = new List<GameAction>(Els());
            double funds = RecalculationEngine.ProbeModuleAtCutoff<FundsModule>(LedgerOrchestrator.Modules, rows, c.Clock).GetAvailableFunds();
            double science = RecalculationEngine.ProbeModuleAtCutoff<ScienceModule>(LedgerOrchestrator.Modules, rows, c.Clock).GetAvailableScience();
            ClickReservationGate.LivePoolProviderForTesting = p =>
                p == StockPool.Funds ? funds : p == StockPool.Science ? science : double.NaN;
            if ((pool == StockPool.Funds ? funds : science) < cost) return false;
            return !ClickReservation.EvaluatePurchase(ClickReservationGate.SnapshotAt(c.Clock), pool, cost).Refused;
        }

        // ------------------------------------------------------------ owner rules

        private double LowestFundsFrom(Career c, double ut) => MinFrom(Walk(Els(), c.DeadlineClock()), ut, s => s.Funds);

        private void AssertClickKeepsFundsAboveZero(Career c, double now, double minBefore, string where)
        {
            double min = LowestFundsFrom(c, now);
            if (min < Math.Min(0.0, minBefore) - Eps)
                Fail(c, where, $"funds fall to {R(min)} after an allowed click at ut={R(now)} (lowest before it {R(minBefore)})");
        }

        /// <summary>What the whole timeline has earned, per thing that earns.</summary>
        private static Dictionary<string, double> Earned(Career c)
        {
            var earned = new Dictionary<string, double>(StringComparer.Ordinal);
            var rows = new List<GameAction>(Els());
            RecalculationEngine.Recalculate(LedgerOrchestrator.Modules, rows, null, c.DeadlineClock());
            foreach (var a in rows)
            {
                if (!a.Effective) continue;
                switch (a.Type)
                {
                    case GameActionType.MilestoneAchievement:
                        Add(earned, "milestone " + a.MilestoneId, a.CreditedMilestoneFunds); break;
                    case GameActionType.ContractComplete:
                        Add(earned, "contract " + a.ContractId, a.FundsReward); break;
                    case GameActionType.ContractParameterComplete:
                        Add(earned, "parameter " + a.ContractId + "/" + a.ContractParameterId, a.FundsReward); break;
                    case GameActionType.ScienceEarning:
                        Add(earned, "subject " + a.SubjectId, a.EffectiveScience); break;
                    case GameActionType.FundsEarning:
                        Add(earned, "recovery " + a.ActionId, a.FundsAwarded); break;
                }
            }
            return earned;
        }

        /// <summary>A world-first pays its best award once, a contract and each of its
        /// parameters once, and a science subject never more than it holds.</summary>
        private void AssertEachRewardPaidOnce(Career c, Dictionary<string, double> earned, string where)
        {
            foreach (var kv in earned)
            {
                string name = kv.Key.Substring(kv.Key.IndexOf(' ') + 1);
                double once;
                if (kv.Key == "milestone " + RecordId || kv.Key.StartsWith("recovery ", StringComparison.Ordinal)) continue;
                if (kv.Key.StartsWith("milestone ", StringComparison.Ordinal))
                    once = Els().Where(a => a.MilestoneId == name && a.Type == GameActionType.MilestoneAchievement).Max(a => a.MilestoneFundsAwarded);
                else if (kv.Key.StartsWith("contract ", StringComparison.Ordinal))
                    once = c.Contracts.First(s => s.Id == name).FundsReward;
                else if (kv.Key.StartsWith("parameter ", StringComparison.Ordinal))
                    once = c.Contracts.First(s => name.StartsWith(s.Id + "/", StringComparison.Ordinal)).ParamFunds[name[name.Length - 1] - '0'];
                else
                    once = c.SubjectCap[name];
                if (kv.Value > once + Eps)
                    Fail(c, where, $"{kv.Key} paid {R(kv.Value)}, once is {R(once)}");
            }
        }

        private static HashSet<string> ScienceRowsPaidNothing(List<GameAction> rows, double clock)
        {
            RecalculationEngine.Recalculate(LedgerOrchestrator.Modules, new List<GameAction>(rows), null, clock);
            return new HashSet<string>(rows.Where(a => a.Type == GameActionType.ScienceEarning && !(a.EffectiveScience > 0f))
                .Select(a => a.ActionId), StringComparer.Ordinal);
        }

        private static void Add(Dictionary<string, double> map, string key, double amount)
        {
            double have;
            map.TryGetValue(key, out have);
            map[key] = have + amount;
        }

        private void AssertNothingEarnedLost(Career c, Dictionary<string, double> before, Dictionary<string, double> after, string where)
        {
            foreach (var kv in before)
            {
                double now;
                after.TryGetValue(kv.Key, out now);
                if (now < kv.Value - Eps)
                    Fail(c, where, $"earned value lost: {kv.Key} {R(kv.Value)} -> {R(now)}");
            }
            AssertEachRewardPaidOnce(c, after, where);
            double paid;
            after.TryGetValue("milestone " + RecordId, out paid);
            var steps = new HashSet<int>(Els().Where(a => a.MilestoneRecordBand != null).SelectMany(a => a.MilestoneRecordBand).Select(b => b.Index));
            double once = steps.Sum(i => (double)c.RecordFunds[i - 1]);
            if (Math.Abs(paid - once) > Eps)
                Fail(c, where, $"record steps [{string.Join(",", steps.OrderBy(i => i))}] paid {R(paid)}, once each is {R(once)}");
        }

        /// <summary>The same timeline gives the same career: twice, through a save, and up to a moment.</summary>
        private void CheckReplay(Career c)
        {
            string first = Digest(c);
            if (first != Digest(c)) Fail(c, "replay", "a second replay differs");

            var walk = Walk(Els(), c.DeadlineClock());
            bool shareTaken = ConversionTakenAheadOfACommittedCost();
            foreach (var s in walk.Samples)
                if (!shareTaken && (s.Funds < -Eps || s.Science < -Eps))
                    Fail(c, "pools", $"below 0 at ut={R(s.UT)}: funds={R(s.Funds)} science={R(s.Science)}");
            double at = c.Rng.NextDouble() * (c.DeadlineClock() + 10.0);
            foreach (double ut in new[] { c.Clock, at })
            {
                RecalculationEngine.Recalculate(LedgerOrchestrator.Modules, new List<GameAction>(Els()), ut);
                var whole = At(walk, ut);
                double funds = LedgerOrchestrator.Funds.GetRunningBalance(), science = LedgerOrchestrator.Science.GetRunningScience();
                if (Math.Abs(funds - whole.Funds) > Eps || Math.Abs(science - whole.Science) > Eps)
                    Fail(c, "replay", $"replayed up to ut={R(ut)}: funds={R(funds)} sci={R(science)}, the whole timeline has " +
                        $"funds={R(whole.Funds)} sci={R(whole.Science)} there");
            }

            ConfigNode saved = Ledger.BuildSaveNode();
            Assert.True(Ledger.LoadFromNode(saved));
            EffectiveState.ResetCachesForTesting();
            string loaded = Digest(c);
            if (first != loaded) Fail(c, "replay", "a save and load changed the career:\n  before " + first + "\n  after  " + loaded);
        }

        /// <summary>The one known way below 0 with no purchase at fault (todo
        /// STRATEGY-SHARE-LEAVES-A-COMMITTED-COST-SHORT, the owner decides): a strategy switched
        /// on after a rewind takes its share of a reward a committed cost already relied on.</summary>
        private static bool ConversionTakenAheadOfACommittedCost()
        {
            var els = Els();
            return els.Any(leg => leg.FundsSpendingSource == FundsSpendingSource.StrategyConverter
                && leg.Type == GameActionType.FundsSpending
                && els.Any(cost => cost.UT > leg.UT && cost.CaptureSequence < leg.CaptureSequence
                    && ReservedFloorPlan.IsAnyPoolCostRow(cost)));
        }

        private static string Digest(Career c)
        {
            var sb = new StringBuilder();
            foreach (var s in Walk(Els(), c.DeadlineClock()).Samples)
                sb.Append(s.UT.ToString("R", IC)).Append(':').Append(s.Funds.ToString("F3", IC)).Append('/')
                    .Append(s.Science.ToString("F3", IC)).Append('/').Append(s.Reputation.ToString("F3", IC)).Append(' ');
            foreach (var kv in Earned(c).OrderBy(x => x.Key, StringComparer.Ordinal))
                sb.Append(kv.Key).Append('=').Append(kv.Value.ToString("F3", IC)).Append(' ');
            return sb.ToString();
        }

        private static int ResolveSeedOffset()
        {
            return FuzzSettings.SeedOffset;
        }
    }
}
