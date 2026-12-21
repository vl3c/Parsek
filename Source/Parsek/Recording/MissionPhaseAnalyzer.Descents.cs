using System.Collections.Generic;

namespace Parsek
{
    // Stratum (a), the descents (design section 4.8.3 (iii), owner ruling 2026-12-03 18:50Z):
    // a Deorbit, a Descent and a Reentry exist only for a fall that ends on the ground, and are
    // read BACK from that end to the maneuver that put the ship on the fall. A fall brought
    // back up, and an escape brought back to an orbit in the same SOI, are orbit maneuvering
    // (4.8.4: no aborted legs). Runs after the atmosphere passes are grouped and before the
    // burns are named; the names it decides go above table 4.4.
    internal static partial class MissionPhaseAnalyzer
    {
        internal const string RuleDescentLanding = "descent-landing";
        internal const string RuleStraightDown = "straight-down";
        internal const string RuleFallCorrection = "fall-correction";
        internal const string RuleUndoneFall = "undone-fall";
        internal const string RuleUndoneEscape = "undone-escape";
        internal const string RulePeriapsisLowering = "periapsis-lowering";

        private static void ReadDescents(Ctx ctx)
        {
            ReadUndoneLeaves(ctx);
            ReadPeriapsisLowerings(ctx);
            foreach (int end in GroundEnds(ctx))
                WalkBackFromGround(ctx, end);
        }

        // ------------------------------------------------------------------ undone leaves

        // A maneuver out of an orbit onto a fall, followed before any atmosphere or ground by
        // a maneuver back to a bound clear orbit (a low-band dip between them included), and an
        // escape followed in the same SOI by a maneuver back to an orbit: every maneuver from
        // the first to the one back is an orbit change in the orbit phase.
        private static void ReadUndoneLeaves(Ctx ctx)
        {
            foreach (Maneuver m in ctx.Maneuvers)
            {
                if (m.ForcedKind.HasValue || m.Before.Kind != ProfileOrbitKind.InOrbit) continue;
                bool fall = m.After.Kind == ProfileOrbitKind.Falling && m.After.Energy != ProfileOrbitEnergy.Escaping;
                bool escape = m.After.Energy == ProfileOrbitEnergy.Escaping && string.IsNullOrEmpty(m.After.Encounter);
                if (!fall && !escape) continue;
                Maneuver back = ManeuverBackToOrbit(ctx, m, fall);
                if (back == null) continue;
                string rule = fall ? RuleUndoneFall : RuleUndoneEscape;
                foreach (Maneuver x in ctx.Maneuvers)
                    if (x.First >= m.First && x.First <= back.First && !x.ForcedKind.HasValue)
                        Force(x, ProfileBurnKind.OrbitChange, rule);
            }
        }

        // The first later maneuver on the same body whose orbit after is bound and clear, with
        // only coasts, maneuvers that keep the path falling (or escaping), and, for a fall,
        // low-band floor between; null when anything else comes first.
        private static Maneuver ManeuverBackToOrbit(Ctx ctx, Maneuver from, bool fall)
        {
            string body = ctx.Items[from.First].Body;
            for (int i = from.Last + 1; i < ctx.Items.Count; i++)
            {
                Item it = ctx.Items[i];
                if (!SameBodyStrict(it.Body, body)) return null;
                if (it.Type == ItemType.Floor)
                {
                    if (!fall || it.Regime != ProfileRegime.Low) return null;
                    continue;
                }
                if (it.Type == ItemType.Coast) continue;
                Maneuver m = it.Maneuver;
                if (m.After.Kind == ProfileOrbitKind.InOrbit) return m;
                bool stillOut = fall
                    ? m.After.Kind == ProfileOrbitKind.Falling && m.After.Energy != ProfileOrbitEnergy.Escaping
                    : m.After.Energy == ProfileOrbitEnergy.Escaping && string.IsNullOrEmpty(m.After.Encounter);
                if (!stillOut) return null;
                i = m.Last;
            }
            return null;
        }

        // ------------------------------------------------------------------ periapsis lowering

        // Bound clear to bound in-air, with an atmosphere pass group after it whose first pass
        // comes back out (aerobraking, or braking passes before a landing): a periapsis
        // lowering that opens the Aerobraking at its first burn's start (4.8.4). When the ship
        // comes down on that first pass the maneuver is the deorbit, read from the ground.
        private static void ReadPeriapsisLowerings(Ctx ctx)
        {
            foreach (Maneuver m in ctx.Maneuvers)
            {
                if (m.ForcedKind.HasValue || m.Before.Kind != ProfileOrbitKind.InOrbit || !InAirBound(m.After)) continue;
                int k = m.Last + 1;
                while (k < ctx.Items.Count && ctx.Items[k].Type == ItemType.Coast) k++;
                if (k >= ctx.Items.Count) continue;
                Item entry = ctx.Items[k];
                PassGroup g = entry.Pass;
                if (entry.Type != ItemType.Floor || g == null || g.PassFirst.Count == 0 || g.PassFirst[0] != k) continue;
                if (g.Passes > 1 || g.Exits) Force(m, ProfileBurnKind.PeriapsisLowering, RulePeriapsisLowering);
            }
        }

        // ------------------------------------------------------------------ ground ends

        // Where falls end on the ground, as the index of the item that ends each one: a surface
        // item entered from the air, the low band or space (a touchdown or splashdown, however
        // short); and the line's end when it ends on a floor run with no surface after it
        // (destroyed there, or the recording stops) or in space on a falling path.
        private static List<int> GroundEnds(Ctx ctx)
        {
            var ends = new List<int>();
            List<Item> items = ctx.Items;
            for (int k = 1; k < items.Count; k++)
            {
                Item it = items[k], prev = items[k - 1];
                if (it.Type == ItemType.Floor && it.Regime == ProfileRegime.Surface
                    && !(prev.Type == ItemType.Floor && prev.Regime == ProfileRegime.Surface))
                    ends.Add(k);
            }
            if (items.Count == 0) return ends;
            Item last = items[items.Count - 1];
            if (last.Type == ItemType.Floor && last.Regime != ProfileRegime.Surface)
                ends.Add(items.Count);
            else if (IsSpaceItem(last))
            {
                ProfileOrbit o = last.Type == ItemType.Coast ? last.EndOrbit : ManeuverAfter(last);
                if (o.Kind == ProfileOrbitKind.Falling && o.Energy != ProfileOrbitEnergy.Escaping)
                    ends.Add(items.Count);
            }
            return ends;
        }

        // Walk back from the end of a fall (item `end`, exclusive) over its floor run (on an
        // atmosphere body the whole pass group: passes that came back out first are braking
        // passes), the coasts on it and the maneuvers that keep it falling, to the maneuver that
        // put the ship on it: from a bound clear orbit, the deorbit; straight down from a leg on
        // an airless body, the landing burn that opens the Descent. A coast that went around, an
        // SOI change, an unknown side or a name a stay rule decided stops the walk with no edge
        // (the entry and the low band stay the fallbacks).
        private static void WalkBackFromGround(Ctx ctx, int end)
        {
            List<Item> items = ctx.Items;
            int j = end - 1;
            string body = null;
            while (j >= 0 && items[j].Type == ItemType.Floor && items[j].Regime != ProfileRegime.Surface)
            {
                body = items[j].Body;
                PassGroup g = items[j].Pass;
                if (g != null && g.PassFirst.Count > 0 && g.PassFirst[0] < j) j = g.PassFirst[0];
                j--;
            }
            if (j < 0 || !IsSpaceItem(items[j])) return;
            if (body == null) body = items[j].Body;
            bool airless = !ctx.HasAtmosphere(body);
            var onFall = new List<Maneuver>();
            Maneuver opener = null;
            for (; j >= 0; j--)
            {
                Item it = items[j];
                if (!IsSpaceItem(it) || !SameBodyStrict(it.Body, body)) break;
                if (it.Type == ItemType.Coast)
                {
                    if (WentAround(ctx, it)) break;
                    continue;
                }
                Maneuver m = it.Maneuver;
                j = m.First;
                if (m.ForcedKind.HasValue)
                {
                    if (m.ForcedKind == ProfileBurnKind.PeriapsisLowering) opener = m;
                    break;
                }
                if (m.After.Kind != ProfileOrbitKind.Falling || m.After.Energy == ProfileOrbitEnergy.Escaping) break;
                if (m.Before.Kind == ProfileOrbitKind.InOrbit)
                {
                    Force(m, ProfileBurnKind.Deorbit, RuleDeorbit);
                    opener = m;
                    break;
                }
                if (m.Before.Kind == ProfileOrbitKind.Falling && m.Before.Energy != ProfileOrbitEnergy.Escaping)
                {
                    onFall.Add(m);
                    continue;
                }
                bool arriving = m.Before.Kind == ProfileOrbitKind.Leaving || m.Before.Kind == ProfileOrbitKind.Falling;
                if (arriving && airless)
                {
                    Force(m, ProfileBurnKind.Landing, RuleStraightDown);
                    m.OpensDescent = true;
                    opener = m;
                }
                break;
            }
            if (opener == null) return;
            foreach (Maneuver m in onFall)
            {
                if (airless) Force(m, ProfileBurnKind.Landing, RuleDescentLanding);
                else Force(m, ProfileBurnKind.Correction, RuleFallCorrection);
            }
        }
    }
}
