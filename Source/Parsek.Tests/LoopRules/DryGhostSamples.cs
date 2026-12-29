using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Writes the sample file (<see cref="GhostSampleLog"/>) that a lane would bring home if the game drew exactly the calculated
    /// flight: every half second beside each joint of the recordings and on a grid between them. It proves the way from the file
    /// to the verdict with no game, and is what the planted faults of the comparison's own tests are cut from.
    /// </summary>
    internal sealed class DryGhostSamples
    {
        private const double Step = 0.5, BesideJoint = 4.0;
        private const int Grid = 80;

        private readonly LoopWorld world;
        private readonly LoopFlight flight;
        private readonly TextWriter to;
        private readonly List<Recording> own;
        private int frame;
        private double real;
        private bool begun;

        internal DryGhostSamples(LoopWorld world, LoopFlight flight, TextWriter to)
        {
            world.SpinBodies();
            world.JoinOrbits();
            this.world = world;
            this.flight = flight;
            this.to = to;
            own = flight.Committed.Where(r => r.TreeId == flight.Tree.Id).ToList();
        }

        private void Begin(string mission, double ut)
        {
            if (!begun)
                foreach (string name in world.Names)
                {
                    LoopWorldBody b = world.Row(name);
                    var line = new GhostSampleLog.Line("body").Put("name", b.Name).Put("parent", b.Parent).Put("radius", b.Radius, "R").Put("mu", b.Mu, "R")
                        .Put("day", b.RotationPeriod, "R").Put("turn0", b.InitialRotationDeg, "R").Put("locked", b.TidallyLocked ? 1 : 0)
                        .Put("soi", double.IsInfinity(b.Soi) ? double.MaxValue : b.Soi, "R").Put("air", b.AtmosphereDepth, "R")
                        .Put("turnsBelow", b.TurnsBelow, "R");
                    if (b.Parent != null)
                        line.Put("sma", b.Sma, "R").Put("ecc", b.Ecc, "R").Put("inc", b.IncDeg, "R").Put("lan", b.LanDeg, "R").Put("argpe", b.ArgPeDeg, "R")
                            .Put("mna", b.MeanAnomalyAtEpoch, "R").Put("epoch", b.Epoch, "R");
                    to.WriteLine(line.End());
                }
            begun = true;
            to.WriteLine(new GhostSampleLog.Line("meta").Put("v", GhostSampleLog.FormatVersion).Put("ut", ut, "F6").Put("follow", flight.Tree.Id).Put("save", "dry").End());
            var tree = new GhostSampleLog.Line("tree").Put("id", flight.Tree.Id);
            if (mission != null)
                tree.Put(flight.Route != null ? "route" : "mission", mission);
            to.WriteLine(tree.Put("ut", ut, "F6").End());
        }

        // The moments worth a look: both sides of every start and end of a recording, a section and an orbit, and a grid.
        private IEnumerable<double> Moments(double from, double until, IEnumerable<double> joints)
        {
            var at = new SortedSet<double>(Enumerable.Range(0, Grid + 1).Select(k => from + 0.02 + (until - from - 0.04) * k / Grid));
            foreach (double j in joints)
                for (double d = -BesideJoint; d <= BesideJoint; d += Step)
                    if (j + d > from && j + d < until)
                        at.Add(j + d);
            double last = double.NegativeInfinity;
            foreach (double ut in at)
                if (ut - last > 0.02)
                    yield return last = Math.Round(ut, 6); // as the file holds it
        }

        private void Frame(double ut, double before, bool rewatch)
        {
            frame++;
            real += Step;
            double warp = double.IsNaN(before) ? 1.0 : Math.Max(1.0, (ut - before) / Step);
            to.WriteLine(new GhostSampleLog.Line("f").Put("n", frame).Put("rt", real, "F3").Put("dt", 0.02, "F3").Put("ut", ut, "F6").Put("warp", warp, "F2")
                .Put("rails", warp > 4.0 ? 1 : 0).Put("all", 1).Put("map", 0).Put("far", "Off").Put("rewatch", rewatch ? 1 : 0).Put("watch", null).End());
        }

        private void Ghost(Recording row, long cycle, double ut, double drawn, string body, Vector3d ground, uint beside = 0, double meters = double.NaN)
        {
            int parts = GhostExpectations.PartsLeft(row, drawn) ?? 5;
            to.WriteLine(GhostSampleLog.GhostLine(new DrawnGhostSample
            {
                Frame = frame, LiveUT = ut, RowId = row.RecordingId, RecordingId = ShipRowId.Recorded(row.RecordingId), TreeId = row.TreeId, Cycle = cycle, DrawnUT = drawn,
                Body = body, Latitude = ground.x, Longitude = ground.y, Altitude = ground.z, Built = true, Active = true, VisibleParts = parts, AttachedParts = parts, Renderers = 5,
                InView = true, NearPid = beside, NearMeters = meters, IconMeters = double.NaN,
            }, "step"));
        }

        /// <summary>The mission's own rewatch: every recording where the product replays it.</summary>
        internal DryGhostSamples Replay()
        {
            double from = own.Min(r => r.StartUT), until = own.Max(r => r.EndUT), before = double.NaN;
            Begin(null, from);
            ReplayProbe probe = ReplayProbe.OfRecordings(world, flight.Committed);
            foreach (double ut in Moments(from, until, own.SelectMany(GhostExpectations.Joints)))
            {
                Frame(ut, before, rewatch: true);
                before = ut;
                foreach (Recording rec in own.Where(r => ut >= r.StartUT && ut <= r.EndUT))
                    if (probe.Recorded(flight.Committed.IndexOf(rec), ut, out ProbeGhost g))
                        Ghost(rec, -1, ut, ut, g.Body, GhostExpectations.Ground(world, g.Body, g.Pos - world.BodyPos(g.Body, ut), ut));
            }
            return this;
        }

        /// <summary>The first <paramref name="launches"/> launches of the loop or route.</summary>
        internal DryGhostSamples Loop(int launches)
        {
            var node = new ConfigNode(flight.Route != null ? "ROUTE" : "MISSION");
            if (flight.Route != null)
                RouteCodec.SerializeInto(flight.Route, node);
            else
                flight.Mission.Save(node);
            Begin(node.ToString(), flight.NowUT);
            var probe = new ReplayProbe(flight);
            List<double> joints = flight.Members.SelectMany(i => GhostExpectations.Joints(flight.Committed[i])).Distinct().ToList();
            // Where laps are left out or a wait is added the joints come at other times: those the check found.
            LoopCheckReport check = LoopCheck.Run(flight, launches);
            List<double> events = check.Events.SelectMany(e => new[] { e.LiveUT, e.LastLiveUT }).Where(ut => !double.IsNaN(ut)).ToList();
            foreach (LaunchTable.Launch l in LaunchTable.First(flight.Unit, launches))
            {
                double ends = check.Launches.Where(c => c.ShipOfFlight == 0 && c.Cycle == l.Cycle).Select(c => c.EndUT).DefaultIfEmpty(l.EndUT).Last(), before = double.NaN;
                IEnumerable<double> at = joints.Select(j => l.UT + j - flight.Unit.SpanStartUT).Concat(events);
                foreach (double ut in Moments(l.UT, ends, at))
                {
                    Frame(ut, before, rewatch: false);
                    before = ut;
                    foreach (ProbeGhost g in GhostExpectations.Shown(flight, probe, ut).Where(g => g.Placed))
                        Ghost(flight.Committed[g.Member], g.Cycle, ut, g.ReplayUT, g.Body, GhostExpectations.Ground(world, g.Body, g.Pos - world.BodyPos(g.Body, ut), ut),
                            g.Beside, g.Beside == 0 ? double.NaN : (g.Pos - world.StationPos(g.Beside, ut)).magnitude);
                }
            }
            return this;
        }
    }
}
