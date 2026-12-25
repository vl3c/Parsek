using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>A rule that a flight breaks today and how far off its worst launch is, in the unit of
    /// <see cref="RuleBreak.Size"/>.</summary>
    internal struct Off
    {
        internal LoopRule Rule;
        internal double Size;

        private static Off By(LoopRule rule, double size) => new Off { Rule = rule, Size = size };
        internal static Off Ground(double metres) => By(LoopRule.Ground, metres);
        internal static Off Dock(double metres) => By(LoopRule.Dock, metres);
        internal static Off EdgeJump(double spheres) => By(LoopRule.EdgeJump, spheres);
        internal static Off EdgeWait(double seconds) => By(LoopRule.EdgeWait, seconds);
        internal static Off Wait(double seconds) => By(LoopRule.Wait, seconds);
        internal static Off Rare(double years) => By(LoopRule.Rare, years);
        internal static Off Parts(double seconds) => By(LoopRule.Parts, seconds);
        internal static Off Seen(double times) => By(LoopRule.Seen, times);
        internal static Off Jump(double metres) => By(LoopRule.Jump, metres);
    }

    /// <summary>One flight held to the rules as a loop or a route, and the rules it is known not to meet yet.</summary>
    internal sealed class MatrixRow
    {
        internal string Situation, Mode, Name;
        internal Func<LoopWorld, LoopFlight> Load;
        /// <summary>The plan step or todo id that will meet each rule the flight breaks today, and the size measured when the row
        /// was written. Empty: it meets them all.</summary>
        internal readonly Dictionary<LoopRule, string> Gaps = new Dictionary<LoopRule, string>();
        internal readonly Dictionary<LoopRule, double> Sizes = new Dictionary<LoopRule, double>();
        /// <summary>The gaps of <see cref="GapByRounding"/>.</summary>
        private readonly HashSet<LoopRule> byRounding = new HashSet<LoopRule>();
        /// <summary>What the product says when it makes no route of the flight; null when it makes one.</summary>
        internal string Refusal;

        internal const string And = " + ";
        /// <summary>A break that nobody has written down yet: its row carries the finding.</summary>
        internal const string Unfiled = "unfiled: ";
        internal const string Loop = "loop", Route = "route";
        /// <summary>A gap may grow by this much before its row fails.</summary>
        private const double Slack = 1.25;

        internal string Key => Situation + " " + Mode + " " + Name;
        internal IEnumerable<string> Owners => Gaps.Values.SelectMany(g => g.Split(new[] { And }, StringSplitOptions.None));
        internal MatrixRow Meets() => this;

        /// <summary>A rule with two causes names both owners in two calls, and keeps the larger size.</summary>
        internal MatrixRow Gap(string owner, params Off[] off)
        {
            foreach (Off o in off)
            {
                bool had = Gaps.TryGetValue(o.Rule, out string first);
                Gaps[o.Rule] = had ? first + And + owner : owner;
                Sizes[o.Rule] = had ? Math.Max(Sizes[o.Rule], o.Size) : o.Size;
            }
            return this;
        }

        /// <summary>A gap that the last digits of the arithmetic decide: there on one runtime (the game's is mono), gone on
        /// another. Its size is still held. Only for a fault with an open todo of its own that says so.</summary>
        internal MatrixRow GapByRounding(string owner, Off off)
        {
            byRounding.Add(off.Rule);
            return Gap(owner, off);
        }

        /// <summary>The product makes no route of it and says so. That is right only when it delivers nothing, see
        /// <see cref="MatrixTests.Delivers"/>.</summary>
        internal MatrixRow Refused(string saying)
        {
            Refusal = saying;
            return this;
        }

        /// <summary>What the row and the game disagree about, or null.</summary>
        internal string Against(List<RuleBreak> broken)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            string Said(IEnumerable<LoopRule> rules) => string.Join(", ", rules.OrderBy(r => r));
            if (Said(Gaps.Keys.Where(r => !byRounding.Contains(r) || broken.Any(b => b.Rule == r))) != Said(broken.Select(b => b.Rule)))
                return "the row names [" + Said(Gaps.Keys) + "], the game breaks [" + Said(broken.Select(b => b.Rule)) + "]";
            List<string> worse = broken.Where(b => b.Size > Slack * Sizes[b.Rule])
                .Select(b => string.Format(ic, "{0} is {1:G4}, the row has {2:G4}", b.Rule, b.Size, Sizes[b.Rule])).ToList();
            return worse.Count > 0 ? "a known gap has grown: " + string.Join("; ", worse) : null;
        }
    }

    /// <summary>The body every matrix class shares: a world, and one row held to the game.</summary>
    public abstract class MatrixTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        protected MatrixTests(ITestOutputHelper output) : this(output, () => LoopWorld.Stock()) { }

        // The world is made after the reset, which takes a world's seams out of the product.
        private protected MatrixTests(ITestOutputHelper output, Func<LoopWorld> make)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = make();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        internal const int Launches = 5;

        internal void Check(MatrixRow row) => Check(row, row.Load, Launches);

        /// <summary>Holds the flight to its row: every ship that is looked at, or the recorded ship alone, or the further ones
        /// alone.</summary>
        internal void Check(MatrixRow row, Func<LoopWorld, LoopFlight> load, int launches, bool recordedShip = true, bool furtherShips = true)
        {
            LoopFlight f = load(world);
            if (row.Refusal != null)
            {
                output.WriteLine(f.Refusal ?? "a route");
                Assert.StartsWith("no route: " + row.Refusal, f.Refusal ?? "");
                return;
            }
            Assert.True(f.Refusal == null, row.Key + ": " + f.Refusal);
            // Of a flight that leaves at every window the second ship and the last are held to the row as well.
            var ships = new List<LoopFlight>();
            if (recordedShip)
                ships.Add(f);
            for (int ship = 1; furtherShips && ship < f.Ships; ship += Math.Max(1, f.Ships - 2))
                ships.Add(f.FurtherShip(ship));
            Assert.NotEmpty(ships);
            var worst = new SortedDictionary<LoopRule, RuleBreak>();
            var answers = new SortedDictionary<OwnerAnswer, double>();
            List<AuditLaunch> everyLaunch = null;
            var tables = new System.Text.StringBuilder();
            foreach (LoopFlight of in ships)
            {
                AuditResult audit = RuleAudit.Run(of, launches);
                Assert.Equal(launches, audit.Launches.Count);
                Assert.Equal(row.Situation, Situations.Of(of, audit));
                if (f.Ships > 1 && everyLaunch == null)
                    everyLaunch = f.LaunchesOfAllShips(audit.Launches.Max(l => l.EndUT - l.LaunchUT));
                foreach (RuleBreak b in Situations.Judge(of, audit))
                    if (!worst.TryGetValue(b.Rule, out RuleBreak had) || !(b.Size <= had.Size))
                        worst[b.Rule] = b;
                foreach (KeyValuePair<OwnerAnswer, double> b in OwnerAnswers.Judge(of, audit, everyLaunch))
                    answers[b.Key] = answers.TryGetValue(b.Key, out double had) ? Math.Max(had, b.Value) : b.Value;
                tables.Append(of.Name + "\n" + audit.Table() + "\n");
            }
            List<RuleBreak> broken = worst.Values.ToList();
            output.WriteLine(row.Key + " with " + f.Ships + " ships");
            foreach (RuleBreak b in broken)
                output.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:G4} {1}", b.Size, b));
            string against = row.Against(broken);
            Assert.True(against == null, row.Key + ": " + against + "\n" + string.Join("\n", broken) + "\n" + tables);
            string unanswered = OwnerAnswersToday.Against(row.Key, answers);
            Assert.True(unanswered == null, row.Key + ": " + unanswered + "\n" + tables);
        }

        /// <summary>Whether the rules want a supply route of the flight: it takes cargo on at the space center, a station or a base,
        /// and brings it to a station or a base that it did not start from.</summary>
        internal static bool Delivers(Stop[] stops)
        {
            Stop start = stops[0];
            bool loaded = start.Kind == StopKind.Station || start.Kind == StopKind.Base || start.Kind == StopKind.Ground && (start.Body == "Kerbin" || start.Name != null);
            return loaded && stops.Skip(1).Any(s => (s.Kind == StopKind.Station || s.Kind == StopKind.Base) && s.Name != start.Name);
        }

        internal static string DocsDev => Path.Combine(FixtureCorpus.HarnessSavesRoot(), "..", "..", "..", "docs", "dev");

        /// <summary>Every flight has a row as a loop and one as a route, under a section it was made for, and is a route exactly
        /// when it delivers.</summary>
        internal static void CheckCovers(IReadOnlyList<ForgedFlights.Entry> flights, IReadOnlyList<MatrixRow> rows)
        {
            Assert.Equal(flights.SelectMany(e => new[] { e.Name + " " + MatrixRow.Loop, e.Name + " " + MatrixRow.Route }).OrderBy(x => x, StringComparer.Ordinal),
                rows.Select(r => r.Name + " " + r.Mode).OrderBy(x => x, StringComparer.Ordinal));
            Assert.All(rows, r =>
            {
                ForgedFlights.Entry e = flights.Single(x => x.Name == r.Name);
                Assert.Contains(r.Situation, e.Sections);
                Assert.True(r.Mode == MatrixRow.Loop || (r.Refusal == null) == Delivers(e.Stops()), r.Name);
            });
        }

        /// <summary>Every row has an owner that is still open for each of its gaps.</summary>
        internal static void CheckOwners(IEnumerable<MatrixRow> rows)
        {
            string todo = File.ReadAllText(Path.Combine(DocsDev, "todo-and-known-bugs.md"));
            foreach (string owner in rows.SelectMany(r => r.Owners).Distinct())
                Assert.True(Regex.IsMatch(owner, @"^step [2-8](\.([1-9]|1[0-2]))?$") || owner.StartsWith(MatrixRow.Unfiled, StringComparison.Ordinal)
                    || Regex.IsMatch(todo, @"^## " + Regex.Escape(owner) + ":", RegexOptions.Multiline), owner);
        }
    }

    /// <summary>Who owns the gaps of the matrix.</summary>
    internal static class Owner
    {
        // Steps of docs/dev/plans/plan-one-launch-planner.md; 5.x is line x of its section 4.3.
        internal const string S5Waits = "step 5.1", S5Real = "step 5.2", S5Moon = "step 5.3", S5Laps = "step 5.4",
            S5FromMoon = "step 5.5", S5Stay = "step 5.6", S5Ground = "step 5.7", S5MoonToMoon = "step 5.9", S5Landing = "step 5.12", S6 = "step 6", S7 = "step 7";

        // Entries of docs/dev/todo-and-known-bugs.md.
        internal const string ArrivalTurn = "REAIM-LANDING-ARRIVAL-TURN";
        internal const string ArcSearch = "LOOP-ARC-SEARCH-STOPS-EARLY";

        // A flight with a moon after its first station, which nothing times.
        internal const string LoopStations = "LOOPS-FOLLOW-STATIONS";
        // The ship leaves a station whose orbit is not quite the recorded one, and nothing was recorded beside it.
        internal const string LeavesB = "LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP";
        // A last orbit tilted a hair is left at another place than recorded: up to 2.4 km beside it where the way down begins.
        internal const string LandingStep = "LOOP-LANDING-WAIT-ENDS-WITH-A-SMALL-STEP";
        // A ship put in the past and flown on later: 188 s of its orbit lie between two of its recordings, in neither, and a
        // looped or route ship is hidden there. No bridge spans two recordings.
        internal const string NobodyRecorded = "LOOP-SHIP-HIDDEN-BETWEEN-TWO-RECORDINGS";
        // A next station is timed round one body alone; one round another body is flown to as recorded.
        internal const string SecondStation = "ROUTE-NEXT-STATION-ROUND-ANOTHER-BODY";
        // The time docked at a base is cut to 10 s only on a flight that waits for nothing: not on one aimed at another planet
        // (re-aimed-unit) and not on a loop whose copies overlap (overlapping-copies).
        internal const string BaseStay = "ROUTE-DOCKED-TIME-IN-RUN";
        internal const string DockedWaits = "SEVERAL-MOON-STATIONS-DOCKED-WAIT";
        // A probe let go on the way to another planet: its way and the carrier's are not read as one flight, and nothing times it.
        internal const string LetGoOnTheWay = "LOOP-PROBES-LET-GO-ON-THE-WAY-MISS-THEIR-MOONS";
    }
}
