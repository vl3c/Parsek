using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The launches of a flight from a moon to a station round its own planet and back to that moon (rules file section
    // 6, plan-route-catch-up-hop.md section 11).
    //
    // The station is timed: the ship docks with it on each of its laps. Both ways follow from that. The path of
    // each is turned to where the moon is when the ship leaves it, or comes back to it (MoonTurn), and what is left
    // of a lap is waited out in the low orbit beside the station, or the coast is flown a little longer or shorter
    // (MoonWay). The moon's own ground, where it does not follow the planet, is waited for in the low orbit round the
    // moon: after the launch from it, and before the landing on it.
    //
    // A station round the moon at either end is timed too. The ship leaves the first when that passes the place the path
    // is turned to (StationOverhead), and the way to the planet's station takes up the rest. It comes back on a pass of the
    // last, and the way there takes up the rest.
    // Nothing here names a body or knows a route. Pure.
    internal sealed class MoonRoundTrip : LowOrbitMeeting
    {
        // The passes asked for one that can be flown: the moon may stand too far aside for months.
        private const int StepsProbed = 4096;
        private const int StepsWanted = 64;
        // The passes of the moon's station tried for one the way back can be flown to.
        private const int MostPasses = 16;

        /// <summary>The four parts of the flight that a launch can change; null where it changes nothing.</summary>
        internal struct FourWays
        {
            /// <summary>From the moon's ground.</summary>
            public MoonWay Up;
            /// <summary>To the station.</summary>
            public MoonWay ToPlanet;
            /// <summary>From the station.</summary>
            public MoonWay Back;
            /// <summary>To the moon's ground.</summary>
            public MoonWay Down;
            /// <summary>The part at the moon turns with its ground up to the edge of its space: no low orbit was flown
            /// there, or the moon takes its ground along.</summary>
            public bool LeavesGround, ComesToGround;
            /// <summary>When the station round the moon it leaves, or comes back to, passes the turned path; null for none.</summary>
            public StationOverhead LeavesStation, ComesToStation;

            internal MoonWay[] All() => new[] { Up, ToPlanet, Back, Down };
        }

        private sealed class RoundLaunch : Launch
        {
            private readonly MoonWay.FlownWay[] flown;
            internal override MoonLaunch? OfTheMoon { get; }
            private readonly double nextLeftoverSeconds;

            internal override double LeftoverAtLaterDock(int laterDock) => nextLeftoverSeconds;

            internal RoundLaunch(MoonRoundTrip trip, double atMoonSeconds, double backSeconds, MoonWay.FlownWay[] flown, PathChange[] changes)
                : base(atMoonSeconds - flown[0].Seconds, atMoonSeconds + flown[1].Seconds, flown[0].Wait,
                    trip.ways.ToPlanet.LateAtStation(atMoonSeconds, flown[1]), changes,
                    new LoopPathLaunch(atMoonSeconds - flown[0].Seconds, trip.leavesMoonUT, changes, trip.trip.BodyAt, comesBackUT: trip.comesBackUT))
            {
                this.flown = flown;
                nextLeftoverSeconds = trip.ways.ComesToStation?.LeftoverOrNaN(backSeconds) ?? LeftoverSeconds;
                OfTheMoon = new MoonLaunch(atMoonSeconds, flown[2].Way, flown[1].Way, backSeconds - atMoonSeconds);
            }

            // What it leaves at the planet, or on the moon between the two visits, is over ground that has turned.
            internal override bool LeavesStagesOut => true;

            internal override LadderCircling WaitAt(double ut)
                => Array.Find(flown, f => f.Wait != null && f.Wait.AtUT == ut).Wait;

            internal override LadderWait[] ToWaits()
            {
                var waits = new List<LadderWait>();
                foreach (PathChange c in Changes)
                    if (Wait == null || c.AtUT != Wait.AtUT)
                        waits.Add(new LadderWait
                        {
                            Kind = WaitAt(c.AtUT) != null ? WaitKind.LowOrbit : WaitKind.CoastStretch, AtUT = c.AtUT, Steps = 1, StepSeconds = c.Seconds,
                        });
                return waits.Count > 0 ? waits.ToArray() : null;
            }

            internal override string Words()
                => $"beside the station=[{flown[1].Wait}] then=[{flown[2].Wait}] before the landing=[{flown[3].Wait}] ";
        }

        private readonly MoonTurn moon;
        private readonly FourWays ways;
        private readonly MoonTrip trip;
        // A recorded instant of each visit past which nothing of it is changed, and before which nothing is.
        private readonly double leavesMoonUT, comesBackUT;

        internal override MoonTurn Moon => moon;
        internal override string Name => "moon round trip";
        internal override IEnumerable<LowOrbitWait> LowOrbitWaits => Array.ConvertAll(ways.All(), way => way?.LowOrbit);

        /// <summary>The share of the station's laps a launch can be taken on, of those asked (0 to 1).</summary>
        internal double UsableShare { get; private set; }

        private MoonRoundTrip(MoonTurn moon, in MoonTrip trip, in FourWays ways, LowOrbitCompanions companions)
            : base(ways.Up?.LowOrbit, companions)
        {
            this.moon = moon;
            this.ways = ways;
            this.trip = trip;
            string planet = trip.PlanetName;
            leavesMoonUT = trip.CrossingUTs[0];
            comesBackUT = Array.Find(trip.ShipCrossings, c => c.To != planet).UT;
            PeriodSeconds = ways.LeavesStation?.PeriodSeconds ?? ways.ToPlanet.Tie.LapSeconds;
            BiasSeconds = ways.LeavesStation?.BiasSeconds ?? ways.ToPlanet.Tie.BiasSeconds;
            LoopPathTurn leaves = ways.LeavesGround ? moon.PathTurnOverTheGround : ways.Up == null ? moon.PathTurn
                : moon.PathTurn.Between(ways.Up.TurnsAtUT, ways.Up.Tie.PathTurnAt(trip.MoonName), double.NaN, null);
            LoopPathTurn comes = ways.ComesToGround ? moon.PathTurnOverTheGround : ways.Down == null ? moon.PathTurn
                : moon.PathTurn.Between(double.NaN, null, ways.Down.TurnsAtUT, ways.Down.Tie.PathTurnAt(trip.MoonName));
            PathTurn = ways.ToPlanet.Tie.PathTurnAt(planet).Between(ways.ToPlanet.TurnsAtUT, leaves, ways.Back.TurnsAtUT, comes);
        }

        /// <summary>The launches that meet the station both ways of <paramref name="trip"/> are tied to, with the path
        /// turned to <paramref name="moon"/>, whose launches must be any time. Null with <paramref name="reason"/> when
        /// no lap of it within reach can be flown. Pure.</summary>
        internal static MoonRoundTrip TryBuild(
            MoonTurn moon, in MoonTrip trip, in FourWays ways, LowOrbitCompanions companions, out string reason)
        {
            reason = "the flight cannot follow its moon at any time";
            if (!moon.AnyTime || moon.Bends == null)
                return null;
            var round = new MoonRoundTrip(moon, trip, ways, companions);
            // The launch at step 0 is the recorded one, which always fits and tells nothing.
            int good = 0, asked = 0;
            while (asked < StepsProbed && (asked < StepsWanted || good == 0))
                if (round.TryReadLaunch(++asked, out _))
                    good++;
            round.UsableShare = good / (double)asked;
            reason = good > 0 ? null : $"no launch can be flown [{round}]";
            return good > 0 ? round : null;
        }

        /// <summary>The launch that docks on lap <paramref name="step"/> of the station, or leaves the one round the moon on
        /// that pass; false when one of its parts cannot be flown. Pure.</summary>
        internal override bool TryReadLaunch(long step, out Launch launch)
        {
            launch = null;
            double docks = step * PeriodSeconds - BiasSeconds, leaves;
            var flown = new MoonWay.FlownWay[4];
            if (ways.LeavesStation == null)
            {
                if (!ways.ToPlanet.TryFlyFromStation(docks, out leaves, out flown[1]) || (ways.Up != null && !ways.Up.TryFly(leaves, out flown[0])))
                    return false;
            }
            else
            {
                if (!ways.LeavesStation.TryReadExactPass(step, out leaves) || !ways.ToPlanet.TryFly(leaves, out flown[1]))
                    return false;
                docks = leaves + flown[1].Seconds;
            }
            if (!TryComeBack(docks, out double comesBack, out flown[2]) || (ways.Down != null && !ways.Down.TryFly(comesBack, out flown[3])))
                return false;
            RoundLaunch found = Make(leaves, comesBack, flown);
            if (!moon.TryAim(found.OfTheMoon.Value, out _))
                return false;
            launch = found;
            return true;
        }

        // Back from the planet's station: at any time, or on the first pass of the moon's station the way there can be flown to.
        private bool TryComeBack(double docks, out double comesBack, out MoonWay.FlownWay flown)
        {
            StationOverhead passes = ways.ComesToStation;
            if (passes == null)
                return ways.Back.TryFlyFromStation(docks, out comesBack, out flown);
            long next = (long)Math.Floor((docks + passes.BiasSeconds) / passes.PeriodSeconds);
            for (int i = 0; i <= MostPasses; i++)
                if (passes.TryReadExactPass(next + i, out comesBack) && ways.Back.TryFlyBetween(docks, comesBack, out flown))
                    return true;
            comesBack = double.NaN;
            flown = default;
            return false;
        }

        internal override long StepOf(double leavesAfterSeconds, double arrivesAfterSeconds)
            => base.StepOf(leavesAfterSeconds, ways.LeavesStation != null ? leavesAfterSeconds : arrivesAfterSeconds);

        private RoundLaunch Make(double leaves, double comesBack, MoonWay.FlownWay[] flown)
        {
            var changes = new List<PathChange>();
            MoonWay[] all = ways.All();
            for (int i = 0; i < all.Length; i++)
                all[i]?.AddChanges(flown[i], changes);
            return new RoundLaunch(this, leaves, comesBack, flown, changes.ToArray());
        }

        internal override Launch Restore(
            double leavesAfterSeconds, LadderCircling circling, IReadOnlyList<LadderWait> later, out string problem)
        {
            problem = null;
            MoonWay[] all = ways.All();
            double[] waits = new double[4], extras = new double[4];
            waits[0] = circling?.Seconds ?? 0.0;
            for (int i = 0; i < (later?.Count ?? 0); i++)
            {
                LadderWait saved = later[i];
                bool circles = saved.Kind == WaitKind.LowOrbit;
                int way = !circles && saved.Kind != WaitKind.CoastStretch ? -1
                    : Array.FindIndex(all, w => w != null && (circles ? w.WaitsAt(saved.AtUT) : w.StretchesAt(saved.AtUT)));
                if (way < 0)
                {
                    problem = saved + ": " + StationLadder.WaitPlaceGone;
                    return null;
                }
                (circles ? waits : extras)[way] = saved.Steps * saved.StepSeconds;
            }
            double leaves = leavesAfterSeconds + waits[0], docks = leaves + waits[1] + extras[1], comesBack = docks + waits[2] + extras[2];
            var flown = new MoonWay.FlownWay[4];
            for (int i = 0; i < all.Length; i++)
                if (all[i] != null ? !all[i].TryRestore(i < 2 ? leaves : comesBack, waits[i], extras[i], out flown[i]) : waits[i] != 0.0)
                {
                    problem = "a low orbit it waited in is gone";
                    return null;
                }
            return Make(leaves, comesBack, flown);
        }

        /// <summary>How the station passes a dock <paramref name="offsetSeconds"/> after the recorded one.</summary>
        public override bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
        {
            leftoverSeconds = Leftover(offsetSeconds);
            missMeters = 0.0;
            return !double.IsNaN(leftoverSeconds);
        }

        public override double LeftoverOrNaN(double offsetSeconds)
            => TryReadLaunch(StepOf(offsetSeconds, offsetSeconds), out _) ? Leftover(offsetSeconds) : double.NaN;

        private double Leftover(double offsetSeconds)
            => offsetSeconds - (StepOf(offsetSeconds, offsetSeconds) * PeriodSeconds - BiasSeconds);

        public override string ToString()
            => "moon=[" + moon + "] up=[" + (ways.Up?.ToString() ?? "as recorded") + "] to the station=[" + ways.ToPlanet + "] back=[" + ways.Back
                + "] down=[" + (ways.Down?.ToString() ?? "as recorded") + "]"
                + (ways.LeavesStation == null ? "" : " from its station=[" + ways.LeavesStation + "]")
                + (ways.ComesToStation == null ? "" : " to its station=[" + ways.ComesToStation + "]") + " beside=[" + Companions + "] flown="
                + UsableShare.ToString("F3", CultureInfo.InvariantCulture);
    }
}
