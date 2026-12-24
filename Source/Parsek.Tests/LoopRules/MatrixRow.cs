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
            if (Said(Gaps.Keys) != Said(broken.Select(b => b.Rule)))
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

        internal void Check(MatrixRow row)
        {
            LoopFlight f = row.Load(world);
            if (row.Refusal != null)
            {
                output.WriteLine(f.Refusal ?? "a route");
                Assert.StartsWith("no route: " + row.Refusal, f.Refusal ?? "");
                return;
            }
            Assert.True(f.Refusal == null, row.Key + ": " + f.Refusal);
            AuditResult audit = RuleAudit.Run(f, Launches);
            Assert.Equal(Launches, audit.Launches.Count);
            List<RuleBreak> broken = Situations.Judge(f, audit);
            output.WriteLine(row.Key + " is " + Situations.Of(f, audit));
            foreach (RuleBreak b in broken)
                output.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:G4} {1}", b.Size, b));
            Assert.Equal(row.Situation, Situations.Of(f, audit));
            string against = row.Against(broken);
            Assert.True(against == null, row.Key + ": " + against + "\n" + string.Join("\n", broken) + "\n" + audit.Table());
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
        internal const string S2 = "step 2", S5Waits = "step 5.1", S5Real = "step 5.2", S5Moon = "step 5.3", S5Laps = "step 5.4",
            S5FromMoon = "step 5.5", S5Stay = "step 5.6", S5Ground = "step 5.7", S5MoonToMoon = "step 5.9", S5Landing = "step 5.12", S6 = "step 6", S7 = "step 7";

        // Entries of docs/dev/todo-and-known-bugs.md.
        internal const string ArrivalTurn = "REAIM-LANDING-ARRIVAL-TURN",
            MovedLanding = "LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING";

        // A ship is drawn beside a live station as long as it was recorded beside it, and
        // then on its own recorded path, with a step of as far as the station is from its recorded place: only an approach is
        // blended.
        internal const string Leaving = "LOOP-LEAVING-A-STATION-ENDS-IN-A-STEP";
        // Back at the station it started from, the ship is drawn beside where that station's phase at the undock puts it, but
        // the undock itself had changed the station's orbit.
        internal const string Return = "ROUTE-RETURN-TO-START-STATION-OLD-PHASE";
        // The ruling Q4 of 2026-12-10 ("docks and disappears") is older than the design rule that no part is left out.
        internal const string GoneAtDock = "LOOP-HIDES-ITS-SHIP-AT-THE-FIRST-DOCK";
        // A ship put in the past and flown on later: 188 s of its orbit lie between two of its recordings, in neither, and a
        // looped or route ship is hidden there. No bridge spans two recordings.
        internal const string NobodyRecorded = "LOOP-SHIP-HIDDEN-BETWEEN-TWO-RECORDINGS";
        // Both timed parts of the launch are the first station's; the second one is never waited for.
        internal const string SecondStation = "ROUTE-GROUND-SECOND-STATION-NOT-TIMED";
        // The station passes over the pad twice a day, once going north and once going south; the flight fits one of them.
        internal const string OtherPass = "ROUTE-GROUND-LAUNCH-ON-THE-OTHER-PASS";
        // MoonLaunchTiming refuses them by name: launch-from-the-ground-of-a-turning-moon-with-no-parking-orbit, and
        // moon-orbit-not-round. Both fly as recorded.
        internal const string MinmusGround = "LOOP-FROM-A-MOON-NOT-TIMED";
        internal const string IkeOval = "LOOP-FROM-A-MOON-NOT-TIMED";
        // An orbit round the Sun 30 million km out, on the way to Jool, Sarnus or Urlum: the split rules cut the flight at its
        // burns, and the leg round the Sun is then in more than one row. At 17 and 20 million km, to Duna and Dres, it stays one row.
        internal const string SplitAtSunBurn = "LOOP-CUT-TRANSFER-NEVER-AIMED";
        // The launch moves by whole days of the pad's planet, and Moho's day is 14 Kerbin days: the start is up to half a day
        // from the best one, and the departure is not turned either (launch-day).
        internal const string SlowPlanet = "LOOP-LAUNCH-FROM-A-SLOW-PLANET";
        // The time docked at a base is cut to 10 s only on a flight that waits for nothing: not on one aimed at another planet
        // (re-aimed-unit) and not on a loop whose copies overlap (overlapping-copies).
        internal const string BaseStay = "ROUTE-DOCKED-TIME-IN-RUN";

        // A docked base is a vessel to meet, and a vessel without an orbit is no station to time a launch by
        // (MissionPeriodicity.ClassifyVesselOrbitalConstraint): the flight is refused whole (UnsupportedRendezvous), and the
        // launch waits for neither the pad nor the moon, though both were found. The same flight without the dock is timed.
        internal const string BaseNotTimed = MatrixRow.Unfiled + "a dock at a base takes the launch times of the whole flight away";
        // A route's run ends at the dock, where the ship's line ends docked and not landed, so its way in is not turned to the
        // ground of the planet (OrbitArrivalTurn.LineEndsOnTargetSurface, not-landing): it waits at the edge and comes in with a step.
        internal const string BaseNoLanding = MatrixRow.Unfiled + "a route that ends at a base is not aimed as a landing";
    }
}
