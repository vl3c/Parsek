using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What Losket's marks on each part of one row looked like at every moment of its flight. The saved ships
    /// are the fixed points: the one the row starts with, those of the pieces that came off it on the way and
    /// the one it ends with. In between, <see cref="GhostMarkPath"/> says when the marks were laid down. A part
    /// with no later fixed point (its ship was destroyed) is scorched by the mod's formula. Pure.
    /// </summary>
    internal sealed class GhostMarkPlan
    {
        private struct Fixed
        {
            internal double ut;
            internal GhostMarkPart part;
        }

        // Heating over a whole flight that would have left a mark (cover 0.05), and burn time (s).
        private const double CopyTellingHeat = 1e6, CopyTellingBurn = 5.0;

        private readonly Dictionary<uint, List<Fixed>> parts = new Dictionary<uint, List<Fixed>>();
        internal readonly GhostMarkPath path;

        /// <summary>The start ship was saved at the end (an old recording's only one), so the row starts clean.</summary>
        internal bool StartedClean { get; private set; }
        internal int PartCount => parts.Count;

        private GhostMarkPlan(GhostMarkPath path)
        {
            this.path = path;
        }

        /// <param name="start">The ship at the row's start; null when there is none that is not the end's.</param>
        /// <param name="between">The ships saved on the way, each with its moment.</param>
        /// <param name="end">The ship at the row's end; null when it was not kept.</param>
        /// <param name="cameOff">The row begins as a piece of another ship: when its two ships are one and the
        /// same, that is the one it came off with, not the one it ended as.</param>
        /// <returns>Null when no part carries the mod's modules.</returns>
        internal static GhostMarkPlan Build(GhostMarkPath path, double startUT, Dictionary<uint, GhostMarkPart> start,
            IEnumerable<KeyValuePair<double, Dictionary<uint, GhostMarkPart>>> between, double endUT,
            Dictionary<uint, GhostMarkPart> end, bool cameOff = false)
        {
            if (start == null && end == null) return null;
            var plan = new GhostMarkPlan(path);
            bool oneShip = start != null && end != null && AreOneShip(start, end, path);
            if (oneShip && cameOff) end = null;
            plan.StartedClean = start == null || (oneShip && !cameOff && AnyMarked(end));
            foreach (KeyValuePair<uint, GhostMarkPart> part in start ?? end)
                plan.Fix(part.Key, startUT, plan.StartedClean ? part.Value.Clean() : part.Value);
            var onTheWay = new List<KeyValuePair<double, Dictionary<uint, GhostMarkPart>>>();
            if (between != null)
                foreach (KeyValuePair<double, Dictionary<uint, GhostMarkPart>> ship in between)
                    if (ship.Value != null && ship.Key > startUT && (end == null || ship.Key < endUT)) onTheWay.Add(ship);
            onTheWay.Sort((a, b) => a.Key.CompareTo(b.Key));
            foreach (KeyValuePair<double, Dictionary<uint, GhostMarkPart>> ship in onTheWay)
                foreach (KeyValuePair<uint, GhostMarkPart> part in ship.Value)
                    if (plan.parts.ContainsKey(part.Key)) plan.Fix(part.Key, ship.Key, part.Value);
            if (end != null)
                foreach (KeyValuePair<uint, GhostMarkPart> part in end)
                    plan.Fix(part.Key, endUT, part.Value);
            return plan;
        }

        private void Fix(uint pid, double ut, GhostMarkPart part)
        {
            if (!parts.TryGetValue(pid, out List<Fixed> at)) parts[pid] = at = new List<Fixed>(2);
            at.Add(new Fixed { ut = ut, part = part });
        }

        // Both ships carry the same marks, though the flight between laid some down: one was saved for both.
        private static bool AreOneShip(Dictionary<uint, GhostMarkPart> start, Dictionary<uint, GhostMarkPart> end, GhostMarkPath path)
        {
            if (path.scorch.Total <= CopyTellingHeat && path.allEngines.Total <= CopyTellingBurn) return false;
            foreach (KeyValuePair<uint, GhostMarkPart> part in start)
                if (end.TryGetValue(part.Key, out GhostMarkPart later)
                    && (part.Value.totals.scorchDose != later.totals.scorchDose || part.Value.totals.sootDose != later.totals.sootDose))
                    return false;
            return true;
        }

        private static bool AnyMarked(Dictionary<uint, GhostMarkPart> ship)
        {
            foreach (GhostMarkPart part in ship.Values)
                if (part.totals.scorchDose > 0f || part.totals.sootDose > 0f) return true;
            return false;
        }

        /// <summary>Whether this kind of mark is ever seen on the part, so whether it is worth drawing it.</summary>
        internal bool EverDrawn(uint pid, GhostMarkKind kind)
        {
            if (!parts.TryGetValue(pid, out List<Fixed> at)) return false;
            for (int i = 0; i < at.Count; i++)
                if (at[i].part.Takes(kind) && GhostMarkLook.Show(kind, at[i].part.totals).IsDrawn) return true;
            Fixed last = at[at.Count - 1];
            return kind == GhostMarkKind.Scorch && last.part.Takes(kind)
                && GhostMarkLook.Show(kind, ScorchedOn(last, double.MaxValue)).IsDrawn;
        }

        /// <summary>The part's marks at <paramref name="ut"/>, and the saved part its set-up is read from.</summary>
        internal bool TryGet(uint pid, GhostMarkKind kind, double ut, out GhostMarkTotals totals, out GhostMarkPart setUp)
        {
            totals = default(GhostMarkTotals);
            setUp = null;
            if (!parts.TryGetValue(pid, out List<Fixed> at)) return false;
            int i = 0;
            while (i + 1 < at.Count && at[i + 1].ut <= ut) i++;
            Fixed before = at[i];
            totals = before.part.totals;
            setUp = before.part;
            if (!setUp.Takes(kind)) return false;
            if (ut <= before.ut) return true;
            if (i + 1 == at.Count)
            {
                if (kind == GhostMarkKind.Scorch) totals = ScorchedOn(before, ut);
                return true;
            }

            Fixed after = at[i + 1];
            // Washed, wiped or blown off somewhere on the way: no curve says when, so it goes at the next ship.
            if (!(after.part.totals.Dose(kind) > totals.Dose(kind))) return true;
            GhostMarkCurve curve = kind == GhostMarkKind.Scorch ? path.scorch : kind == GhostMarkKind.Soot ? path.Soot(pid) : path.dust;
            double from = curve.At(before.ut), whole = curve.At(after.ut) - from;
            if (!(whole > 0.0) && kind == GhostMarkKind.Soot)
            {
                // Its own engine never burned here: the soot is another one's.
                curve = path.allEngines;
                from = curve.At(before.ut);
                whole = curve.At(after.ut) - from;
            }
            if (!(whole > 0.0)) return true;
            totals = totals.Toward(after.part.totals, kind, (float)((curve.At(ut) - from) / whole));
            // The frame the mod laid the pattern in is set when the first mark is made.
            setUp = after.part;
            return true;
        }

        private GhostMarkTotals ScorchedOn(in Fixed last, double ut)
        {
            GhostMarkTotals totals = last.part.totals;
            if (last.part.shielded) return totals;
            totals.scorchDose += (float)(path.scorch.At(ut) - path.scorch.At(last.ut));
            Vector3d inShip = path.scorch.DirectionAt(ut) - path.scorch.DirectionAt(last.ut);
            totals.scorchDir += TrajectoryMath.PureRotateVector(TrajectoryMath.PureInverse(last.part.rotation), (UnityEngine.Vector3)inShip);
            return totals;
        }
    }
}
