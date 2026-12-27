using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    [Collection("Sequential")]
    public class ScratchMinmus : IDisposable
    {
        public ScratchMinmus() => LoopFlight.ResetProduct();
        public void Dispose() => LoopFlight.ResetProduct();

        private static double N(string[] p, int i, double d = double.NaN) => p.Length > i && p[i] != "" ? double.Parse(p[i], CultureInfo.InvariantCulture) : d;

        private static Stop One(string s)
        {
            string[] p = s.Split(':');
            switch (p[0])
            {
                case "pad": return Stop.Ground("Kerbin", -0.0972, -74.5577);
                case "orbit": return Stop.Orbit(p[1], N(p, 2) * 1e3, N(p, 3, 1), N(p, 4), N(p, 5, 0));
                case "down": return Stop.Ground(p[1], waitSeconds: N(p, 2, 60.0));
                case "at": return Stop.Ground(p[1], N(p, 2), N(p, 3));
                case "fly": return Stop.FlyBy(p[1], N(p, 2) * 1e3);
                case "st": return Stop.Station(p[1], p[2], N(p, 3) * 1e3, N(p, 4), N(p, 5, 0));
                case "again": return Stop.Again(p[1]);
                case "brake": return Stop.AirBrake(p[1], N(p, 2) * 1e3, N(p, 3) * 1e3);
                case "burn": return Stop.BurnOnTheWay(p[1], N(p, 2), N(p, 3), N(p, 4, 0));
                case "probe": return Stop.Orbit(p[1], N(p, 2) * 1e3, N(p, 3, 1), N(p, 4), N(p, 5, 0)).LeavesAProbe();
                case "end": return Stop.End(N(p, 1));
            }
            if (p.Length < 0)
            {
            }
            throw new ArgumentException(s);
        }

        // ...@leave/arrive: the trip's days.
        private static Stop[] Stops(string[] w) => w.Skip(1).Where(x => !x.StartsWith("lander") && !x.StartsWith("drop") && !x.StartsWith("mode") && !x.StartsWith("later")).Select(x =>
        {
            string[] at = x.Split('@');
            Stop s = One(at[0]);
            if (at.Length > 1) { string[] d = at[1].Split('/'); s.On(double.Parse(d[0], CultureInfo.InvariantCulture), double.Parse(d[1], CultureInfo.InvariantCulture)); }
            return s;
        }).ToArray();

        [Fact]
        public void Dump()
        {
            string saves = Environment.GetEnvironmentVariable("SCRATCH_DUMP");
            if (saves == null) return;
            using (var o = new StreamWriter(Environment.GetEnvironmentVariable("SCRATCH_OUT")) { AutoFlush = true })
                foreach (string save in saves.Split(','))
                {
                    LoopFlight.ResetProduct();
                    OptimizerRepeatPassSweepTests.LoadFixture(FixtureCorpusRoot() + "/" + save);
                    foreach (Recording d in RecordingStore.CommittedRecordings.Where(r => r.IsDebris && !(r.StartBodyName == "Kerbin" && r.StartUT < 1500)))
                    {
                        o.WriteLine(save);
                        Row(o, d, d.StartUT - 1, d.EndUT + 1);
                        foreach (Recording s in RecordingStore.CommittedRecordings.Where(r => !r.IsDebris && r.TreeId == d.TreeId && r.StartUT <= d.EndUT + 30 && r.EndUT >= d.StartUT - 30))
                            Row(o, s, d.StartUT - 600, d.EndUT + 600);
                    }
                }
        }

        private static string FixtureCorpusRoot() => Environment.GetEnvironmentVariable("SCRATCH_SAVES");

        private static void Row(StreamWriter o, Recording r, double from, double to)
        {
            var ic = CultureInfo.InvariantCulture;
            o.WriteLine(string.Format(ic, "  {0} {1} pid={2} {3:F2}-{4:F2} end={5} debris={6} parentAnchor={7} points={8} sync={9}", r.RecordingId.Substring(0, 6), r.VesselName, r.VesselPersistentId, r.StartUT, r.EndUT, r.TerminalStateValue, r.IsDebris,
                r.ParentAnchorRecordingId?.Substring(0, 6), r.Points?.Count, r.LoopSyncParentIdx));
            foreach (TrackSection t in r.TrackSections.Where(t => t.endUT > from && t.startUT < to))
                o.WriteLine(string.Format(ic, "    sec {0:F2}-{1:F2} {2} {3} frames={4} bf={5} cp={6} seam={7} anchor={8}", t.startUT, t.endUT, t.environment, t.referenceFrame, t.frames?.Count, t.bodyFixedFrames?.Count, t.checkpoints?.Count, t.isBoundarySeam, t.anchorRecordingId));
            foreach (OrbitSegment g in r.OrbitSegments.Where(t => t.endUT > from && t.startUT < to))
                o.WriteLine(string.Format(ic, "    orb {0:F2}-{1:F2} {2} sma={3:F1} ecc={4:F6} inc={5:F5} ep={6:F2} m={7:F6} pred={8}", g.startUT, g.endUT, g.bodyName, g.semiMajorAxis, g.eccentricity, g.inclination, g.epoch, g.meanAnomalyAtEpoch, g.isPredicted));
        }

        [Fact]
        public void Run()
        {
            string file = Environment.GetEnvironmentVariable("SCRATCH_IN");
            if (file == null) return;
            bool full = Environment.GetEnvironmentVariable("SCRATCH_FULL") == "1", route = Environment.GetEnvironmentVariable("SCRATCH_ROUTE") == "1";
            using (var o = new StreamWriter(Environment.GetEnvironmentVariable("SCRATCH_OUT")) { AutoFlush = true })
                foreach (string line in File.ReadAllLines(file).Where(l => l.Length > 0 && l[0] != '#'))
                {
                    string[] w = line.Split(' ');
                    string log = "";
                    try
                    {
                        LoopFlight.ResetProduct();
                        using (LoopWorld world = LoopWorld.Stock())
                        {
                            ForgedFlight f = FlightForge.Forge(world, double.Parse(w[0], CultureInfo.InvariantCulture), false, Stops(w));
                            f.Name = "x";
                            string lander = w.FirstOrDefault(x => x.StartsWith("lander"));
                            if (lander != null) MotherShip.Part(f, Stops(w), int.Parse(lander.Split(':')[1]), N(lander.Split(':'), 2));
                            string mode = w.FirstOrDefault(x => x.StartsWith("mode"));
                            int nd = 0;
                            var drops = w.Where(x => x.StartsWith("drop")).Select(x => x.Split(':')).ToList();
                            if (drops.Count > 0) f.PutInStore();
                            foreach (string[] d in drops)
                            {
                                ForgedEvent edge = d[1] == "in" ? f.Itinerary.First(e => e.Kind == ForgedEventKind.SoiEntry && e.Body == "Minmus") : f.Itinerary.Last(e => e.Kind == ForgedEventKind.SoiExit);
                                double at = edge.UT + (d[1] == "in" ? -1 : 1) * N(d, 2);
                                ProbeLetGo.Add(world, f, at, N(d, 4, 60.0), ProbeLetGo.Faster(N(d, 5, 0.5)), N(d, 3), 0.0, "drop" + nd++);
                            }
                            var lines = new List<string>();
                            ParsekLog.TestSinkForTesting = l => lines.Add(l);
                            ParsekLog.SuppressLogging = MissionLoopUnitBuilder.SuppressLogging = false;
                            ParsekLog.VerboseOverrideForTesting = true;
                            LoopFlight l1;
                            string later = w.FirstOrDefault(x => x.StartsWith("later"));
                            if (drops.Count > 0)
                            {
                                l1 = LoopFlight.FromStore(world, f.Name);
                                if (later != null) l1.NowUT += N(later.Split(':'), 1) * Situations.YearSeconds;
                                l1.Loop();
                            }
                            else l1 = ForgedFlights.Play(world, f, route);
                            log = string.Join("\n      ", lines.Where(l => l.Contains("MissionLoopUnit") || l.Contains("oon")).Select(l => l.Substring(0, Math.Min(l.Length, 900))).Distinct());
                            ParsekLog.SuppressLogging = MissionLoopUnitBuilder.SuppressLogging = true;
                            if (l1.Refusal != null) { o.WriteLine(line + " REFUSED " + l1.Refusal + "\n      " + log); continue; }
                            AuditResult a = RuleAudit.Run(l1, 3);
                            string how = lines.Any(l => l.Contains(" turns to ")) ? "turned" : lines.Where(l => l.Contains("is not turned to a moon")).Select(l => l.Substring(l.IndexOf("to a moon:") + 10)).FirstOrDefault() ?? "?";
                            o.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} | edge={1:F4} corner={2:F1} jump={3:F0} dock={4:F1} land={5:F1} spacing={6:F1}d | {7}", line, a.WorstEdgeFraction, a.WorstCorner, a.WorstJump,
                                a.Worst(LoopEventKind.Dock), a.Worst(LoopEventKind.Landing), a.LongestSpacing / 21600.0, how));
                            if (full) { o.WriteLine("      " + log); foreach (ForgedEvent e in f.Itinerary) o.WriteLine("      EV " + e); o.WriteLine(a.Table()); }
                        }
                    }
                    catch (Exception e) when (!(e is OutOfMemoryException)) { o.WriteLine(line + " FAILED " + (full ? e.ToString() : e.Message)); }
                }
        }
    }
}
