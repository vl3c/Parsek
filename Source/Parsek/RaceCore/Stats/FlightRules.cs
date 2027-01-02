using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// The rules of the entries that the saved flights answer (plan R9, section 4, source F). Each reads <see cref="OwnFacts"/> alone and is
    /// asked only when its ships are there. What does not count is already out of them.
    ///
    /// <para>Not here, because no flight and no shared row says it: rivals' flags visited (the rivals' flags are not in
    /// <see cref="OwnFacts"/>; <see cref="ShipFacts.StoodNear"/> answers it once they are), routes set up, and the most science in one
    /// transmission (a flight saves that an experiment ran, not what was sent).</para>
    /// </summary>
    internal static class FlightRules
    {
        /// <summary>A hull that floats has its middle a few metres under water.</summary>
        private const double DiveMetres = 10;
        private const double CrashSeconds = 2;
        private const string HopWorld = "Mun";

        /// <summary>What a supply flight can hand over in KSP without mods; the last one is parts out of a cargo container.</summary>
        internal static readonly string[] Goods = { "LiquidFuel", "Oxidizer", "MonoPropellant", "XenonGas", "Ore", FlightHandover.StoredParts };

        internal static readonly (string id, Func<OwnFacts, string, StatValue?> rule)[] All = new (string id, Func<OwnFacts, string, StatValue?> rule)[]
        {
            // Milestones without points.
            ("splashdown", (f, world) => Earliest(Ships(f).SelectMany(s => s.Landings).Where(l => l.World == world && l.Touchdown.On == Footing.Water).Select(At))),
            ("supply-flight", (f, world) => Earliest(Supplies(f).Select(s => StatValue.Of(s.What.UndockedUT, s.What.UndockedUT, s.RecordingId)))),
            ("one-piece-orbit", (f, world) => Earliest(Ships(f).Select(OrbitInOnePiece))),
            ("jetpack-orbit", (f, world) => Earliest(Of(f, FlightKind.Kerbal).Select(k => JetpackOrbit(k, world)))),

            // Statistics.
            ("landings", (f, world) => StatValue.Total(Ships(f).Sum(s => s.Landings.Count()))),
            ("dockings", (f, world) => StatValue.Total(f.Ships.Sum(s => s.Docks.Count(d => d.IsMine)))),
            ("kerbals-outside", (f, world) => StatValue.Total(f.Ships.Sum(s => s.Exits.Count))),
            ("ships-recovered", (f, world) => StatValue.Total(Ships(f).Count(s => EndedAs(s, FlightEnding.Recovered)))),
            ("ships-crashed", (f, world) => StatValue.Total(Ships(f).Count(s => EndedAs(s, FlightEnding.Destroyed)))),
            ("time-in-flight", (f, world) => StatValue.Total(Ships(f).Sum(s => s.TimeOffGround))),
            ("distance-driven", (f, world) => StatValue.Total(Ships(f).Sum(s => s.WayDriven))),
            ("debris-in-orbit", (f, world) => StatValue.Total(DebrisInOrbit(f).Count())),
            ("worlds-visited", (f, world) => StatValue.Total(f.Worlds.Count(w => f.Ships.Any(s => s.CraftKind != FlightKind.Debris && s.FirstSpan(x => x.Visits, w) != null)))),
            ("worlds-landed", (f, world) => StatValue.Total(f.Worlds.Count(w => Ships(f).Any(s => s.Landings.Any(l => l.World == w))))),
            ("fleet-space", (f, world) => StatValue.Total(Fleet(f).Count(s => !s))),
            ("fleet-ground", (f, world) => StatValue.Total(Fleet(f).Count(s => s))),
            ("supply-flights", (f, world) => StatValue.Total(Ships(f).Count(s => SuppliesOf(s).Any()))),

            // Records of a world.
            ("around-by-air", (f, world) => Best(Ships(f).Select(s => s.AroundByAir(world)), least: true)),
            ("peak", (f, world) => Best(f.Ships.Where(s => s.CraftKind != FlightKind.Debris).Select(s => s.BestOfStays(world, l => l.HighestGround)))),
            ("lowest", (f, world) => Best(f.Ships.Where(s => s.CraftKind != FlightKind.Debris).Select(s => s.BestOfStays(world, l => l.LowestGround, least: true)), least: true)),
            ("dive", (f, world) => AtLeast(DiveMetres, Best(Ships(f).Select(s => s.BestOfStays(world, l => l.Depth))))),
            ("deep-in-air", (f, world) => Best(Ships(f).Select(s => DeepestInAir(s, world)), least: true)),

            // Speed.
            ("fastest-ship", (f, world) => Best(Ships(f).Select(s => s.Best(x => x.TopOrbitSpeed)))),
            ("fastest-to-orbit", (f, world) => Best(Ships(f).Select(s => SinceLaunch(s, s.FirstOrbit(LaunchWorld(s)))), least: true)),
            ("fastest-docking", (f, world) => Best(f.Ships.Where(s => s.IsShip).Select(FirstDocking), least: true)),
            ("fastest-on-wheels", (f, world) => Best(Ships(f).Select(s => s.FastestOnWheels()))),

            // Distance.
            ("farthest-from-sun", (f, world) => Best(Ships(f).Select(s => s.Best(x => x.FarthestFromSun)))),
            ("closest-to-sun", (f, world) => Best(Ships(f).Select(s => s.Best(x => x.ClosestToSun, least: true)), least: true)),
            ("longest-drive", (f, world) => Best(Ships(f).Select(s => s.LongestDrive()))),
            ("longest-glide", (f, world) => Best(Ships(f).Select(s => s.LongestGlide()))),
            ("rover-jump", (f, world) => Best(Ships(f).Select(s => s.LongestHop(null, (from, hop) => Rolled(from) && !s.Burned(hop.FromUT, hop.UntilUT))))),
            ("jetpack-hop", (f, world) => Best(Of(f, FlightKind.Kerbal).Select(k => k.LongestHop(HopWorld, (from, hop) => true)))),
            ("longest-mission", (f, world) => Best(Ships(f).SelectMany(s => HomeFromSpace(s).Select(l => SinceLaunch(s, At(l)))))),

            // Ships.
            ("solid-boosters", (f, world) => Best(Ships(f).Select(s => s.Best(x => x.MostSolidBoosters)))),
            ("stages-home", (f, world) => Best(f.Ships.Where(s => s.CraftKind != FlightKind.Kerbal && s.LaunchId != null).GroupBy(s => s.LaunchId, StringComparer.Ordinal).Select(StagesHome))),
            ("most-stops", (f, world) => Best(Ships(f).Select(MostStops))),

            // Landings.
            ("closest-to-pad", (f, world) => Best(Ships(f).SelectMany(s => HomeFromSpace(s).Select(l => FromPad(s, l))), least: true)),
            ("parachute-jump", (f, world) => Best(Of(f, FlightKind.Kerbal).Select(ParachuteJump))),
            ("kerbals-landed", (f, world) => AtLeast(1, Best(Ships(f).SelectMany(s => s.Landings).Select(l => Of(l.Touchdown.First.Kerbals, l))))),

            // Hall of shame.
            ("biggest-crash", (f, world) => Best(f.Ships.Where(s => s.CraftKind != FlightKind.Kerbal).GroupBy(s => s.LaunchId ?? s.Key, StringComparer.Ordinal).Select(BiggestCrash))),
            ("most-crashed", (f, world) => Counted(Ships(f).Where(s => EndedAs(s, FlightEnding.Destroyed)))),
            ("most-debris", (f, world) => Counted(DebrisInOrbit(f))),
        }.Concat(Goods.Select<string, (string id, Func<OwnFacts, string, StatValue?> rule)>(name => ("supply-" + name, (f, world) => MostGiven(f, name)))).ToArray();

        private static IEnumerable<ShipFacts> Of(OwnFacts facts, FlightKind kind) => facts.Ships.Where(s => s.CraftKind == kind);

        private static IEnumerable<ShipFacts> Ships(OwnFacts facts) => Of(facts, FlightKind.Craft);

        private static StatValue? Of(double value, ShipStay stay) => StatValue.Of(value, stay.UT, stay.RecordingId);

        /// <summary>A landing as a milestone: its value is its date.</summary>
        private static StatValue? At(ShipStay stay) => Of(stay.UT, stay);

        private static StatValue? Best(IEnumerable<StatValue?> values, bool least = false)
        {
            StatValue? best = null;
            foreach (StatValue? value in values)
                best = ShipFacts.Better(best, value, least);
            return best;
        }

        private static StatValue? Earliest(IEnumerable<StatValue> dates) => Earliest(dates.Select(d => (StatValue?)d));

        private static StatValue? Earliest(IEnumerable<StatValue?> dates) => Best(dates, least: true);

        private static StatValue? AtLeast(double limit, StatValue? value) => value?.Value >= limit ? value : null;

        // ------------------------------------------------------------------ launch

        /// <summary>Null without an own launch, and for a flight that began in the air: that was no launch.</summary>
        private static string LaunchWorld(ShipFacts ship)
        {
            List<FlightStretch> stretches = ship.OwnLaunch?.Facts.Stretches;
            return stretches != null && stretches.Count > 0 && stretches[0].On != Footing.Off ? stretches[0].World : null;
        }

        /// <summary>The time from the ship's own launch to a date; null without one of them.</summary>
        private static StatValue? SinceLaunch(ShipFacts ship, StatValue? then)
        {
            ShipFlight launch = ship.OwnLaunch;
            return launch == null || then == null || LaunchWorld(ship) == null ? null : (StatValue?)StatValue.Of(then.Value.UT - launch.Facts.StartUT, then.Value.UT, then.Value.RecordingId);
        }

        /// <summary>An orbit round the world it was launched from, with everything it was launched with.</summary>
        private static StatValue? OrbitInOnePiece(ShipFacts ship)
        {
            string world = LaunchWorld(ship);
            StatValue? orbit = world == null || ship.HasUnread ? null : ship.FirstOrbit(world);
            return orbit != null && ship.Flights.All(f => f.Facts.FirstDropUT > orbit.Value.UT) ? orbit : null;
        }

        private static StatValue? JetpackOrbit(ShipFacts kerbal, string world)
        {
            foreach (ShipSpell flight in kerbal.Spells.Where(s => s.IsOff))
            {
                ShipSpell from = kerbal.BeforeIt(flight);
                if (from == null || from.On != Footing.Land || from.Last.World != world)
                    continue;
                foreach (SpellPart part in flight.Parts)
                {
                    foreach (FlightSpan orbit in part.Flight.Facts.Orbits)
                    {
                        if (orbit.World == world && orbit.FromUT >= flight.FromUT && orbit.FromUT < part.UntilUT)
                            return StatValue.Of(orbit.FromUT, orbit.FromUT, part.Flight.Facts.RecordingId);
                    }
                }
            }
            return null;
        }

        /// <summary>From the launch to the first dock off the ground with a ship of another launch.</summary>
        private static StatValue? FirstDocking(ShipFacts ship)
        {
            foreach (ShipDock dock in ship.Docks)
            {
                if (!dock.IsSameLaunch && ship.OwnLaunch?.Facts.StartUT <= dock.UT && ship.Spells.Any(s => s.IsOff && s.FromUT < dock.UT && dock.UT <= s.UntilUT + ShipFacts.SeamSeconds))
                    return SinceLaunch(ship, StatValue.Of(0, dock.UT, dock.RecordingId));
            }
            return null;
        }

        // ------------------------------------------------------------------ ends

        private static bool EndedAs(ShipFacts ship, FlightEnding ending) => ship.Last.Facts.Ending == ending && ship.Last.Counts(ship.Last.Facts.EndUT);

        private static IEnumerable<ShipFacts> DebrisInOrbit(OwnFacts facts)
        {
            return Of(facts, FlightKind.Debris).Where(d => d.Last.Facts.EndsInStableOrbit && d.Last.Counts(d.Last.Facts.EndUT));
        }

        /// <summary>How many, with the date of the last one, which made the number.</summary>
        private static StatValue? Counted(IEnumerable<ShipFacts> ended)
        {
            List<FlightFacts> ends = ended.Select(s => s.Last.Facts).OrderBy(e => e.EndUT).ThenBy(e => e.RecordingId, StringComparer.Ordinal).ToList();
            return ends.Count == 0 ? null : (StatValue?)StatValue.Of(ends.Count, ends[ends.Count - 1].EndUT, ends[ends.Count - 1].RecordingId);
        }

        /// <summary>For each ship that stands in the world now: whether it is on the ground or on water.</summary>
        private static IEnumerable<bool> Fleet(OwnFacts facts)
        {
            var left = new HashSet<string>(facts.Leftovers.Where(l => l.UntilUT == null).Select(l => l.RecordingId), StringComparer.Ordinal);
            foreach (ShipFacts ship in Ships(facts))
            {
                ShipFlight last = ship.Flights.LastOrDefault(f => left.Contains(f.Facts.RecordingId));
                if (last != null && last.Counts(last.Facts.EndUT))
                    yield return last.Facts.Ending == FlightEnding.Landed || last.Facts.Ending == FlightEnding.Splashed
                        || last.Facts.Ending == FlightEnding.Open && last.Facts.Stretches.Count > 0 && last.Facts.Stretches[last.Facts.Stretches.Count - 1].On != Footing.Off;
            }
        }

        /// <summary>
        /// The parts that a ship and what broke off it lost within two seconds. A dropped booster that hits the ground by itself is no
        /// crash of the ship.
        /// </summary>
        private static StatValue? BiggestCrash(IEnumerable<ShipFacts> launchedTogether)
        {
            var losses = launchedTogether.SelectMany(s => s.Flights.SelectMany(f => f.Facts.Losses.Where(l => f.Counts(l.UT))
                .Select(l => new { l.UT, l.Parts, f.Facts.RecordingId, s.IsShip }))).OrderBy(l => l.UT).ThenBy(l => l.RecordingId, StringComparer.Ordinal).ToList();
            StatValue? best = null;
            for (int first = 0, next; first < losses.Count; first = next)
            {
                int parts = 0;
                string ofShip = null;
                double ut = losses[first].UT;
                for (next = first; next < losses.Count && losses[next].UT - losses[first].UT <= CrashSeconds; next++)
                {
                    parts += losses[next].Parts;
                    if (ofShip != null || !losses[next].IsShip)
                        continue;
                    ofShip = losses[next].RecordingId;
                    ut = losses[next].UT;
                }
                if (ofShip != null)
                    best = ShipFacts.Better(best, StatValue.Of(parts, ut, ofShip));
            }
            return best;
        }

        /// <summary>How many pieces of one launch came down whole on the world they were launched from, the last capsule too.</summary>
        private static StatValue? StagesHome(IGrouping<string, ShipFacts> launchedTogether)
        {
            string home = launchedTogether.Select(LaunchWorld).FirstOrDefault(w => w != null);
            List<ShipStay> landed = launchedTogether.Select(s => s.Stays.LastOrDefault(l => l.IsLanding && l.World == home
                && l.Spells.Contains(s.Spells[s.Spells.Count - 1]) && s.Last.Facts.Ending != FlightEnding.Destroyed)).Where(l => l != null)
                .OrderBy(l => l.UT).ThenBy(l => l.RecordingId, StringComparer.Ordinal).ToList();
            return home == null || landed.Count == 0 ? null : Of(landed.Count, landed[landed.Count - 1]);
        }

        // ------------------------------------------------------------------ flights

        private static StatValue? DeepestInAir(ShipFacts ship, string world)
        {
            return Best(ship.Flights.Select(f =>
            {
                StatSteps lowest;
                // A ship that is gone in less than that fell, and did not fly there.
                StatStep? step = f.Facts.LowestInAir.TryGetValue(world, out lowest)
                    ? lowest.Before(Math.Min(f.CountsUntil, ship.Last.Facts.EndUT - ShipFacts.HoldSeconds)) : null;
                return step == null ? null : (StatValue?)StatValue.Of(step.Value.Value, step.Value.UT, f.Facts.RecordingId);
            }), least: true);
        }

        private static bool Rolled(ShipSpell spell)
        {
            List<FlightDrive> drives = spell.Last.Drives;
            return drives != null && drives[drives.Count - 1].RollsOut;
        }

        /// <summary>The landings back on the world it was launched from, each after a time in space since.</summary>
        private static IEnumerable<ShipStay> HomeFromSpace(ShipFacts ship)
        {
            string home = LaunchWorld(ship);
            double since = ship.OwnLaunch?.Facts.StartUT ?? double.NaN;
            return ship.Landings.Where(l => home != null && l.World == home && l.UT > since && ship.WasInSpace(since, l.UT));
        }

        private static StatValue? FromPad(ShipFacts ship, ShipStay landing)
        {
            return Of(FlightPlace.Between(ship.OwnLaunch.Facts.Stretches[0].From, landing.Place, landing.Touchdown.First.WorldRadius), landing);
        }

        /// <summary>How far above the place he came down at he left the ship, in the air.</summary>
        private static StatValue? ParachuteJump(ShipFacts kerbal)
        {
            return Best(kerbal.Landings.Where(l => kerbal.BeforeIt(l.CameFrom) == null
                && l.CameFrom.Parts.Exists(p => p.Flight.Facts.Canopies.Exists(ut => ut >= l.CameFrom.FromUT && ut <= l.UT)))
                .Select(l => Of(l.CameFrom.First.From.Altitude - l.Place.Altitude, l)));
        }

        // ------------------------------------------------------------------ supply

        /// <summary>Given to a ship of another launch, by one that was launched and flown by hand: a loop or a route makes no recording.</summary>
        private static IEnumerable<ShipHandover> SuppliesOf(ShipFacts ship)
        {
            return ship.Handovers.Where(h => ship.LaunchId != null && h.TakerKey != null && !h.IsSameLaunch);
        }

        private static IEnumerable<ShipHandover> Supplies(OwnFacts facts) => Ships(facts).SelectMany(SuppliesOf);

        private static StatValue? MostGiven(OwnFacts facts, string what)
        {
            return Best(Supplies(facts).Where(h => h.What.Given.ContainsKey(what)).Select(h => (StatValue?)StatValue.Of(h.What.Given[what], h.What.UndockedUT, h.RecordingId)));
        }

        private static StatValue? MostStops(ShipFacts ship)
        {
            StatValue? last = null;
            var takers = new HashSet<string>(StringComparer.Ordinal);
            foreach (ShipHandover handover in SuppliesOf(ship))
            {
                if (takers.Add(handover.TakerKey))
                    last = StatValue.Of(takers.Count, handover.What.UndockedUT, handover.RecordingId);
            }
            return last;
        }
    }
}
