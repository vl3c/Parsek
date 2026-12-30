using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// One MKS base through random histories: it earns 1 a second while it stands, somebody presses
    /// the button now and then, visits are saved or thrown away, and the player rewinds one to three
    /// times, also to saves of older timelines. The mod's debts go back with each rewind; a saved visit
    /// makes the base a replay until its end and gives it back with a new, empty debt.
    /// </summary>
    [Collection("Sequential")]
    public class ColonyPaymentHistoryTests : IDisposable
    {
        private const uint Base = 7u;
        private const int Histories = 30000;

        public ColonyPaymentHistoryTests() => ParsekLog.SuppressLogging = true;

        public void Dispose() => ParsekLog.ResetTestOverrides();

        // What the mod owes the base under one vessel id: the seconds it earned and was not paid for.
        private sealed class Debt
        {
            internal HashSet<int> Seconds = new HashSet<int>();
            internal int EarnedBy;
            internal Debt Copy() => new Debt { Seconds = new HashSet<int>(Seconds), EarnedBy = EarnedBy };
        }

        private sealed class World
        {
            internal List<Debt> Debts = new List<Debt> { new Debt() };
            internal bool BaseStands = true;
            internal World Copy() => new World { Debts = Debts.Select(d => d.Copy()).ToList(), BaseStands = BaseStands };
        }

        private sealed class Visit { internal int End; internal long Filed; }

        private sealed class History
        {
            internal readonly List<(GameAction row, HashSet<int> seconds)> Paid = new List<(GameAction, HashSet<int>)>();
            internal readonly List<Visit> Saved = new List<Visit>();
            internal readonly List<TimelineBreak> Rewinds = new List<TimelineBreak>();
            internal bool OlderSaves;

            internal double Credited()
            {
                IEnumerable<GameAction> visits = Saved.Select(v => new GameAction
                    { UT = v.End, CaptureSequence = v.Filed, Type = GameActionType.KerbalAssignment, RecordingId = "v" + v.Filed });
                return Paid.Sum(p => p.seconds.Count) - LiveOnlyIncome.DecideAbsorb(
                    RecalculationEngine.SortActions(Paid.Select(p => p.row).Concat(visits).ToList()), Rewinds, 1,
                    part => Saved.Select(v => new LiveOnlyIncome.SavedLabFlight { RecordingId = "v" + v.Filed, EndUT = v.End }).ToList())
                    .Sum(d => d.Absorbed);
            }

            // What was paid on the timeline the player is on, and on the way to its saved visits.
            internal int PaidHere() => Paid.Where(p =>
            {
                int own = TimelineBreak.TimelineOf(p.row.CaptureSequence, Rewinds);
                return TimelineBreak.IsOnTimeline(p.row.UT, own, Rewinds.Count, Rewinds) || Saved.Any(v => v.End >= p.row.UT
                    && TimelineBreak.IsOnTimeline(p.row.UT, own, TimelineBreak.TimelineOf(v.Filed, Rewinds), Rewinds));
            }).SelectMany(p => p.seconds).Distinct().Count();

            public override string ToString() => "paid " + string.Join(" ", Paid.Select(p => $"({p.row.UT} by {p.row.EarnedUT}: {p.seconds.Count} #{p.row.CaptureSequence})"))
                + " visits " + string.Join(" ", Saved.Select(v => $"(#{v.Filed} to {v.End})"))
                + " rewinds " + string.Join(" ", Rewinds.Select(b => $"(#{b.CaptureHighWater} to {b.UT} of {b.SavedOnPlusOne - 1})"));
        }

        private static History Play(Random random)
        {
            var history = new History();
            var saves = new List<Dictionary<int, World>>();
            var world = new World();
            long filed = 0;
            int ut = 0, rewinds = random.Next(1, 4);
            for (int timeline = 0; ; timeline++)
            {
                saves.Add(new Dictionary<int, World>());
                int end = ut + random.Next(4, 14);
                int comesBack = history.Saved.Where(v => v.End > ut).Select(v => v.End).DefaultIfEmpty(-1).Max();
                if (comesBack >= 0)
                {
                    world.BaseStands = false;
                    end = Math.Max(end, comesBack + random.Next(1, 6));
                }
                double pressed = random.NextDouble() * 0.4;
                bool visiting = false, kept = false;
                while (ut < end)
                {
                    saves[timeline][ut++] = world.Copy();
                    if (world.BaseStands)
                    {
                        Debt own = world.Debts.Last();
                        own.Seconds.Add(ut);
                        own.EarnedBy = ut;
                    }
                    if (random.NextDouble() < pressed)
                        foreach (Debt debt in world.Debts.Where(d => d.Seconds.Count > 0))
                        {
                            GameAction row = LiveOnlyIncome.BuildChangeRow(StockPool.Science, debt.Seconds.Count, ut, "MKS: Duna colony");
                            row.CaptureSequence = ++filed;
                            row.PayerPartId = Base;
                            row.EarnedUT = debt.EarnedBy;
                            history.Paid.Add((row, new HashSet<int>(debt.Seconds)));
                            debt.Seconds.Clear();
                        }
                    if (!world.BaseStands && ut == comesBack)
                    {
                        world.BaseStands = true;
                        world.Debts.Add(new Debt { EarnedBy = ut });
                    }
                    else if (visiting && random.NextDouble() < 0.4)
                    {
                        filed++;
                        if (kept) history.Saved.Add(new Visit { End = ut, Filed = filed });
                        visiting = false;
                    }
                    else if (world.BaseStands && !visiting && random.NextDouble() < 0.25)
                    {
                        visiting = true;
                        kept = random.Next(3) > 0;
                    }
                }
                saves[timeline][ut] = world.Copy();
                if (timeline == rewinds)
                    return history;
                int from = random.Next(3) == 0 ? random.Next(0, timeline + 1) : timeline;
                history.OlderSaves |= from != timeline;
                List<int> dates = saves[from].Keys.OrderBy(d => d).ToList();
                ut = dates[random.Next(dates.Count)];
                world = saves[from][ut].Copy();
                history.Rewinds.Add(new TimelineBreak
                    { CaptureHighWater = filed, UT = ut, Kind = "PlainRewind", SavedOnPlusOne = from + 1 });
            }
        }

        // catches: a second of the base's life paid twice, on any history; and money really earned that is
        // taken away, on any history whose rewinds go back along the timeline the player is on. After a
        // rewind to a save of an older timeline a little can be missing (3 histories in 1000), because
        // the mod does not say when a debt began.
        [Fact]
        public void NoSecondIsPaidTwice_AndNoneIsTakenAway()
        {
            var random = new Random(20261230);
            var twice = new List<string>();
            var lost = new List<string>();
            int missing = 0;
            for (int i = 0; i < Histories; i++)
            {
                History history = Play(random);
                double credited = history.Credited();
                if (credited > history.Paid.SelectMany(p => p.seconds).Distinct().Count() + 0.01)
                    twice.Add(credited + " " + history);
                if (credited < history.PaidHere() - 0.01)
                {
                    missing++;
                    if (!history.OlderSaves) lost.Add(credited + " " + history);
                }
            }

            Assert.True(twice.Count == 0, twice.Count + " paid twice: " + twice.OrderBy(t => t.Length).FirstOrDefault());
            Assert.True(lost.Count == 0, lost.Count + " lost money: " + lost.OrderBy(t => t.Length).FirstOrDefault());
            Assert.InRange(missing, 0, Histories / 200);
        }
    }
}
