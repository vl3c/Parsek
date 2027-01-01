using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Tests.LoopRules
{
    /// <summary>The largest step the ship of a flight takes at once between two times, where the way it is drawn changes: from
    /// one recording to the next, onto a station or off it. What it flies meanwhile is taken off.</summary>
    internal sealed class ShipJumps
    {
        private const int Looks = 240;
        private const double Instant = 0.02;

        private readonly LoopFlight flight;
        private readonly GhostPlaybackLogic.LoopUnit built;
        private readonly List<(int Member, double From, double To)> line;
        private ReplayProbe probe;
        private object probed;

        internal double Meters { get; private set; }
        internal string Where { get; private set; } = "none";

        internal ShipJumps(LoopFlight flight, double fromUT, double toUT)
        {
            this.flight = flight;
            built = flight.Unit;
            line = RuleAudit.ShipLine(flight);
            double at = fromUT;
            ProbeGhost? ship = At(at);
            for (int i = 1; i <= Looks; i++)
            {
                double next = fromUT + (toUT - fromUT) * i / Looks;
                ProbeGhost? then = At(next);
                // A look may span more than one change.
                for (int k = 0; k < 6 && !IsDrawnAlike(ship, then); k++)
                    ship = At(at = StepOver(at, next, ship, then));
                at = next;
                ship = then;
            }
            // A look at the ship under way plays it by its own unit.
            flight.SetUnit(built);
        }

        // Returns the first instant after the change nearest to `from` that halving finds.
        private double StepOver(double from, double to, ProbeGhost? before, ProbeGhost? after)
        {
            while (to - from > Instant)
            {
                double middle = 0.5 * (from + to);
                ProbeGhost? there = At(middle);
                if (IsDrawnAlike(before, there))
                {
                    from = middle;
                    before = there;
                }
                else
                {
                    to = middle;
                    after = there;
                }
            }
            ProbeGhost? earlier = At(from - Instant), later = At(to + Instant);
            if (before == null || after == null || earlier == null || later == null)
                return to;
            Vector3d flown = 0.5 * (to - from) / Instant * (before.Value.Pos - earlier.Value.Pos + later.Value.Pos - after.Value.Pos);
            double meters = (after.Value.Pos - before.Value.Pos - flown).magnitude;
            if (meters > Meters)
            {
                Meters = meters;
                Where = string.Format(CultureInfo.InvariantCulture, "{0:F0} m at ut={1:F1}, recorded {2:F1} in row {3} to {4:F1} in row {5}",
                    meters, to, before.Value.ReplayUT, before.Value.Member, after.Value.ReplayUT, after.Value.Member);
            }
            return to;
        }

        // The ship itself: of what is drawn, what comes last in its line.
        private ProbeGhost? At(double ut)
        {
            GhostPlaybackLogic.LoopUnit unit = built.At(ut);
            object launches = (object)unit.RelaunchSchedule ?? unit.PhaseAnchorUT;
            if (probe == null || !Equals(launches, probed))
            {
                flight.SetUnit(unit);
                probe = new ReplayProbe(flight);
                probed = launches;
            }
            ProbeGhost? ship = null;
            int last = -1;
            foreach (ProbeGhost g in probe.Flight(ut))
            {
                int i = !g.Placed || g.NextCopy ? -1 : line.FindIndex(l => l.Member == g.Member);
                if (i <= last)
                    continue;
                ship = g;
                last = i;
            }
            return ship;
        }

        private static bool IsDrawnAlike(ProbeGhost? a, ProbeGhost? b)
            => a == null || b == null ? a == null && b == null
                : a.Value.Member == b.Value.Member && a.Value.Beside == b.Value.Beside && a.Value.Held == b.Value.Held
                    && a.Value.Body == b.Value.Body && a.Value.Approach == b.Value.Approach;
    }
}
