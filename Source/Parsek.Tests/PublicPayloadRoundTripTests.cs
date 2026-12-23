using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What one player's Parsek writes, another player's takes (multiplayer R3E-03 and R3E-26 against
    /// R3W-04): the real loader over the real files.
    /// </summary>
    [Collection("Sequential")]
    public class PublicPayloadRoundTripTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string temp = Path.Combine(Path.GetTempPath(), "parsek-public-trip-" + Guid.NewGuid().ToString("N"));

        public PublicPayloadRoundTripTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            Directory.CreateDirectory(Path.Combine(temp, "Parsek", "Recordings"));
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            RecordingPaths.SaveRootOverrideForTesting = null;
            Directory.Delete(temp, true);
        }

        internal static RivalFlightHeader HeaderOf(Recording rec)
        {
            RivalFlightHeader header = RivalFlightFlattenTests.HeaderOf(rec);
            header.TerminalOrbitBody = rec.TerminalOrbitBody;
            header.TerminalOrbitSemiMajorAxis = rec.TerminalOrbitSemiMajorAxis;
            header.TerminalOrbitEccentricity = rec.TerminalOrbitEccentricity;
            header.TerminalOrbitInclination = rec.TerminalOrbitInclination;
            header.TerminalOrbitLAN = rec.TerminalOrbitLAN;
            header.TerminalOrbitArgumentOfPeriapsis = rec.TerminalOrbitArgumentOfPeriapsis;
            header.TerminalOrbitMeanAnomalyAtEpoch = rec.TerminalOrbitMeanAnomalyAtEpoch;
            header.TerminalOrbitEpoch = rec.TerminalOrbitEpoch;
            return header;
        }

        internal static string Load(RivalFlight flight, RivalPayloadPaths paths)
        {
            string reason;
            return RivalFlightLoader.TryLoadPayload(flight, paths, RivalFlightFlattenTests.Body, name => true, out reason)
                ? null : reason;
        }

        private RivalPayloadPaths Shared(string id, byte[] trajectory, byte[] ghost)
        {
            var paths = new RivalPayloadPaths
            {
                TrajectoryPath = Path.Combine(temp, id + ".prec"), GhostPath = Path.Combine(temp, id + "_ghost.craft"),
            };
            File.WriteAllBytes(paths.TrajectoryPath, trajectory);
            File.WriteAllBytes(paths.GhostPath, ghost);
            return paths;
        }

        // ------------------------------------------------------------------ every committed flight

        private static bool Same(List<TrajectoryPoint> own, List<TrajectoryPoint> shared)
        {
            if ((own?.Count ?? 0) != (shared?.Count ?? 0))
                return false;
            for (int i = 0; own != null && i < own.Count; i++)
            {
                TrajectoryPoint p = own[i];
                p.funds = 0;
                p.science = 0;
                p.reputation = 0;
                if (!TrajectorySidecarV2.PointBitsEqual(p, shared[i]))
                    return false;
            }
            return true;
        }

        /// <summary>The first thing that a rival would see otherwise than the owner's own files show it, or null.</summary>
        private static string Difference(RivalFlight own, RivalFlight shared)
        {
            if (own.StartUT != shared.StartUT || own.EndUT != shared.EndUT)
                return "time";
            if (!Same(own.Points, shared.Points))
                return "points";
            if (!own.OrbitSegments.SequenceEqual(shared.OrbitSegments))
                return "orbit segments";
            if (!own.PartEvents.SequenceEqual(shared.PartEvents))
                return "part events";
            if (own.TrackSections.Count != shared.TrackSections.Count)
                return "sections";
            for (int i = 0; i < own.TrackSections.Count; i++)
            {
                TrackSection a = own.TrackSections[i], b = shared.TrackSections[i];
                if (a.startUT != b.startUT || a.endUT != b.endUT || a.referenceFrame != b.referenceFrame
                    || !Same(a.frames, b.frames))
                    return "section " + i;
            }
            for (int i = 1; i < own.Points.Count; i++)
            {
                double between = (own.Points[i - 1].ut + own.Points[i].ut) / 2;
                if (own.IsNotDrawnAt(between) != shared.IsNotDrawnAt(between))
                    return "drawn at " + between.ToString("R", CultureInfo.InvariantCulture);
            }
            ConfigNode[] ownParts = ((IPlaybackTrajectory)own).GhostVisualSnapshot.GetNodes("PART");
            ConfigNode[] sharedParts = ((IPlaybackTrajectory)shared).GhostVisualSnapshot.GetNodes("PART");
            string[] place = { "name", "persistentId", "parent", "position", "rotation" };
            Func<ConfigNode, string> partOf = p => string.Join("|", place.Select(k => p.GetValue(k)));
            return ownParts.Select(partOf).SequenceEqual(sharedParts.Select(partOf)) ? null : "parts";
        }

        private const int Shares = 6;

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        public void EveryCommittedFlight_IsTaken_AndPlaysAsItsOwnFilesWould(int share)
        {
            Dictionary<string, PublicPayloadFixtures.Flight> looks = new Dictionary<string, PublicPayloadFixtures.Flight>();
            foreach (PublicPayloadFixtures.Flight look in PublicPayloadFixtures.Ghosts(distinct: false))
                looks[look.Save + "/" + look.Id] = look;
            List<PublicPayloadFixtures.Flight> flights = PublicPayloadFixtures.Trajectories();
            var trees = new Dictionary<string, Dictionary<string, Recording>>();
            var held = new List<string>();
            int taken = 0, anchored = 0, withoutLook = 0, alias = 0;
            double nearest = double.MaxValue;
            for (int i = share; i < flights.Count; i += Shares)
            {
                PublicPayloadFixtures.Flight flight = flights[i];
                PublicPayloadFixtures.Flight look;
                if (!looks.TryGetValue(flight.Save + "/" + flight.Id, out look))
                {
                    withoutLook++;
                    continue;
                }
                if (!trees.ContainsKey(flight.Save))
                    trees.Add(flight.Save, FixtureCorpus.ScenarioNodes(flight.Save)
                        .SelectMany(s => s.GetNodes("RECORDING_TREE")).SelectMany(n => RecordingTree.Load(n).Recordings.Values)
                        .GroupBy(r => r.RecordingId).ToDictionary(g => g.Key, g => g.First()));
                Recording rec;
                if (!trees[flight.Save].TryGetValue(flight.Id, out rec))
                    rec = new Recording { RecordingId = flight.Id };
                bool parentAnchored = rec.ParentAnchorRecordingId != null;

                PublicTrajectoryJob job = PublicPayloadFixtures.Trajectory(flight.Id, flight.Hash, parentAnchored);
                PublicPayloadFixtures.Run(job, flight.Save);
                if (job.Reason != null)
                {
                    held.Add(flight + " " + job.Reason);
                    continue;
                }
                byte[] ghost = PublicPayloadFixtures.Ghost(look).Bytes;
                RivalFlight shared = new RivalFlight(HeaderOf(rec)), own = new RivalFlight(HeaderOf(rec));
                string reason = Load(shared, Shared(flight.Id, job.Bytes, ghost));
                Assert.True(reason == null, flight + ": " + reason + " " + logLines.LastOrDefault());
                Match cost = Regex.Match(logLines.Last(l => l.Contains("Payload loaded:")), "parts=(\\d+) .*work=(\\d+)");
                RecordingTrajectoryPayload source = Decoded(flight.Path);
                long most = PublicTrajectoryProjection.LoadWork(source, !source.SectionAuthoritative, parentAnchored);
                long spent = long.Parse(cost.Groups[2].Value) - RivalFlightLoader.PartFoundUnits
                    * ((IPlaybackTrajectory)shared).GhostVisualSnapshot.GetNodes("PART").Select(p => p.GetValue("name")).Distinct().Count();
                Assert.True(spent <= most, flight + ": the loader spent " + spent + " of " + most);
                nearest = Math.Min(nearest, most / (double)Math.Max(1, spent));

                Assert.Null(Load(own, new RivalPayloadPaths { TrajectoryPath = flight.Path, GhostPath = look.Path }));
                Assert.True(Difference(own, shared) == null, flight + ": " + Difference(own, shared));
                taken++;
                anchored += parentAnchored ? 1 : 0;
                alias += look.FromVessel ? 1 : 0;
                logLines.Clear();
            }
            Console.WriteLine("round trip " + share + ": " + taken + " taken, " + anchored + " anchored, " + alias + " alias, "
                + withoutLook + " without a snapshot file, estimate at least " + nearest.ToString("F1") + " times the work; held: "
                + string.Join(", ", held));
            Assert.All(held, h => Assert.EndsWith(" trajectory-empty", h));
            Assert.True(taken > 60 && anchored > 0, taken + " taken, " + anchored + " anchored");
        }

        private static RecordingTrajectoryPayload Decoded(string path)
        {
            TrajectorySidecarProbe probe;
            Assert.True(TrajectorySidecarBinary.TryProbe(path, out probe) && probe.Supported, path);
            var into = new RecordingTrajectoryPayload();
            TrajectorySidecarBinary.Decode(path, probe, into);
            return into;
        }

        // ------------------------------------------------------------------ what neither takes

        private static Recording Flight()
        {
            Func<double, TrajectoryPoint> at = ut => new TrajectoryPoint
            {
                ut = ut, latitude = 1, longitude = ut * 0.001, altitude = 80000, rotation = Quaternion.identity,
                bodyName = "Kerbin", recordedGroundClearance = double.NaN,
            };
            Func<double, double, OrbitSegment> orbit = (from, to) => new OrbitSegment
            {
                startUT = from, endUT = to, semiMajorAxis = 700000, eccentricity = 0.01, bodyName = "Kerbin",
            };
            return new Recording
            {
                RecordingId = "a", Points = { at(10), at(11), at(30), at(31) }, OrbitSegments = { orbit(12, 20) },
                PartEvents = { new PartEvent { ut = 10.5, partPersistentId = 7, partName = "x", eventType = PartEventType.LightOn } },
                TrackSections =
                {
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.Absolute, startUT = 10, endUT = 11, sampleRateHz = 1,
                        frames = new List<TrajectoryPoint> { at(10), at(11) }, checkpoints = new List<OrbitSegment>(),
                        bodyFixedFrames = new List<TrajectoryPoint>(), minAltitude = float.NaN, maxAltitude = float.NaN,
                    },
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = 12, endUT = 20,
                        frames = new List<TrajectoryPoint>(), bodyFixedFrames = new List<TrajectoryPoint>(),
                        checkpoints = new List<OrbitSegment> { orbit(12, 20) }, minAltitude = float.NaN, maxAltitude = float.NaN,
                    },
                },
            };
        }

        /// <summary>
        /// The writer's verdict and the loader's on the same flight, "taken" or the reason. The loader is
        /// asked for the shared file where there is one, and else for the save's own.
        /// </summary>
        private string[] Verdicts(Recording rec, bool parentAnchored = false)
        {
            string own = Path.Combine(temp, "Parsek", "Recordings", "a.prec");
            TrajectorySidecarV2.Write(own, rec, 1);
            PublicTrajectoryJob job = PublicPayloadFixtures.Trajectory("a", SidecarContentHash.ComputeFile(own), parentAnchored);
            PublicPayloadFixtures.Run(job, temp);
            string craft = Path.Combine(temp, "own_ghost.craft");
            SnapshotSidecarCodec.Write(craft, VesselSnapshotBuilder.ProbeShip("Probe", 7).Build());
            var flight = new RivalFlight(new RivalFlightHeader
                { PlayerId = "ana", RecordingId = "a", StartUT = 10, EndUT = 31, Playable = true, ParentAnchored = parentAnchored });
            RivalPayloadPaths paths = Shared("a", job.Bytes ?? File.ReadAllBytes(own), File.ReadAllBytes(craft));
            return new[] { job.Reason ?? "taken", Load(flight, paths) ?? "taken" };
        }

        private static IEnumerable<FieldInfo> Numbers(Type type)
        {
            return type.GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Where(f => f.FieldType == typeof(double) || f.FieldType == typeof(float));
        }

        private static T With<T>(T of, FieldInfo field, double value)
        {
            object boxed = of;
            field.SetValue(boxed, field.FieldType == typeof(float) ? (object)(float)value : value);
            return (T)boxed;
        }

        /// <summary>Whatever number of whatever row is no place, both sides say the same about the flight.</summary>
        [Fact]
        public void EveryNumberOfAFlight_IsJudgedAlikeByBothSides()
        {
            Assert.Equal("taken taken", string.Join(" ", Verdicts(Flight())));
            var cases = new List<KeyValuePair<string, Action<Recording, double>>>();
            Action<string, Action<Recording, double>> add = (name, set) =>
                cases.Add(new KeyValuePair<string, Action<Recording, double>>(name, set));
            foreach (FieldInfo field in Numbers(typeof(TrajectoryPoint)))
            {
                FieldInfo f = field;
                add("point " + f.Name, (r, v) => r.Points[2] = With(r.Points[2], f, v));
                add("frame " + f.Name, (r, v) => r.TrackSections[0].frames[1] = With(r.TrackSections[0].frames[1], f, v));
            }
            foreach (FieldInfo field in Numbers(typeof(OrbitSegment)))
            {
                FieldInfo f = field;
                add("segment " + f.Name, (r, v) => r.OrbitSegments[0] = With(r.OrbitSegments[0], f, v));
                add("checkpoint " + f.Name, (r, v) => r.TrackSections[1].checkpoints[0] = With(r.TrackSections[1].checkpoints[0], f, v));
            }
            foreach (FieldInfo field in Numbers(typeof(PartEvent)))
            {
                FieldInfo f = field;
                add("event " + f.Name, (r, v) => r.PartEvents[0] = With(r.PartEvents[0], f, v));
            }
            foreach (FieldInfo field in Numbers(typeof(TrackSection)))
            {
                FieldInfo f = field;
                add("section " + f.Name, (r, v) => r.TrackSections[0] = With(r.TrackSections[0], f, v));
            }
            add("rotation", (r, v) =>
            {
                TrajectoryPoint p = r.Points[2];
                p.rotation.z = (float)v;
                r.Points[2] = p;
            });
            add("velocity", (r, v) =>
            {
                TrajectoryPoint p = r.Points[2];
                p.velocity.y = (float)v;
                r.Points[2] = p;
            });
            int refused = 0;
            foreach (KeyValuePair<string, Action<Recording, double>> one in cases)
                foreach (double value in new[] { double.NaN, double.PositiveInfinity, 1e19, -1e19, 2e6, -1 })
                {
                    Recording rec = Flight();
                    one.Value(rec, value);
                    string[] said = Verdicts(rec);
                    Assert.True(said[0] == "taken" == (said[1] == "taken"),
                        one.Key + " = " + value.ToString("R", CultureInfo.InvariantCulture) + ": " + string.Join(" ", said));
                    refused += said[0] == "taken" ? 0 : 1;
                }
            Assert.True(cases.Count > 30 && refused > 100 && refused < cases.Count * 6, refused + " of " + cases.Count + " x 6");
        }

        [Fact]
        public void AFlightOfNoBody_AndOneOfTooManyPieces_AreRefusedByBothSides()
        {
            Recording rec = Flight();
            TrajectoryPoint p = rec.Points[1];
            p.bodyName = "";
            rec.Points[1] = p;
            Assert.Equal("trajectory-no-body missing-body", string.Join(" ", Verdicts(rec)));

            rec = Flight();
            rec.TrackSections.Clear();
            for (int i = 0; i <= RacePayloadLimits.MaxSpans; i++)
                rec.OrbitSegments.Add(new OrbitSegment
                    { startUT = 40 + i, endUT = 41 + i, semiMajorAxis = 700000, bodyName = "Kerbin" });
            Assert.Equal("too-large too-large", string.Join(" ", Verdicts(rec)));
        }

        /// <summary>The writer stops short of the loader's budget, wherever the cost comes from.</summary>
        [Fact]
        public void AFlightTooDearToLoad_IsNotShared_AndOneThatIsShared_IsTaken()
        {
            int kept = 0, held = 0;
            foreach (int pieces in new[] { 200, 800, 1100, 1500, 2200, 4000 })
                foreach (bool relative in new[] { false, true })
                {
                    Recording rec = Flight();
                    TrackSection one = rec.TrackSections[0];
                    rec.TrackSections.Clear();
                    rec.OrbitSegments.Clear();
                    rec.Points.Clear();
                    for (int i = 0; i < pieces; i++)
                    {
                        TrackSection piece = one;
                        piece.startUT = 10 + i * 2;
                        piece.endUT = piece.startUT + 1;
                        piece.frames = one.frames.Select((f, k) => { f.ut = piece.startUT + k; return f; }).ToList();
                        // A flat list that the sections do not give, so the file stores it.
                        rec.Points.AddRange(piece.frames);
                        if (relative)
                        {
                            piece.referenceFrame = ReferenceFrame.Relative;
                            piece.anchorRecordingId = "b";
                            piece.bodyFixedFrames = piece.frames.ToList();
                        }
                        rec.TrackSections.Add(piece);
                    }
                    rec.Points.RemoveAt(0);
                    string[] said = Verdicts(rec, true);
                    Console.WriteLine("work " + pieces + " " + relative + ": " + string.Join(" ", said));
                    if (said[0] == "taken")
                    {
                        Assert.Equal("taken", said[1]);
                        kept++;
                    }
                    else
                        held++;
                }
            Assert.True(kept > 1 && held > 1, kept + " kept, " + held + " held");
        }

        private static TrackSection Section(double from, double to, double step, ReferenceFrame frame, Func<double, TrajectoryPoint> at)
        {
            TrackSection s = Flight().TrackSections[0];
            s.startUT = from;
            s.endUT = to;
            s.referenceFrame = frame;
            s.frames = new List<TrajectoryPoint>();
            for (int i = 0; from + i * step <= to + step * 0.5; i++)
                s.frames.Add(at(Math.Min(to, from + i * step)));
            if (frame == ReferenceFrame.Relative)
            {
                s.anchorRecordingId = "b";
                s.bodyFixedFrames = s.frames.ToList();
            }
            return s;
        }

        private static TrajectoryPoint At(double ut)
        {
            TrajectoryPoint p = Flight().Points[0];
            p.ut = ut;
            return p;
        }

        /// <summary>Within 250 m of another craft the recorder samples up to twenty times a second.</summary>
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void AnHourAndAHalfBesideAStation_IsShared(bool relative, bool flatStored)
        {
            Recording rec = Flight();
            rec.TrackSections.Clear();
            rec.OrbitSegments.Clear();
            rec.Points.Clear();
            TrajectoryPoint p = At(0);
            Func<double, TrajectoryPoint> at = ut => { p.ut = ut; return p; };
            for (int i = 0; i < 18; i++)
            {
                rec.TrackSections.Add(Section(10 + i * 300, 310 + i * 300, 0.05, relative ? ReferenceFrame.Relative : ReferenceFrame.Absolute, at));
                rec.Points.AddRange(rec.TrackSections[i].frames.Skip(i == 0 ? 0 : 1));
                // Metres beside the station, where the flat list has the place on the body.
                for (int k = 0; flatStored && k < rec.TrackSections[i].frames.Count; k++)
                {
                    TrajectoryPoint beside = rec.TrackSections[i].frames[k];
                    beside.latitude = 40;
                    rec.TrackSections[i].frames[k] = beside;
                }
            }
            Assert.Equal(!flatStored, TrajectorySidecarV2.PlanWrite(rec).SectionAuthoritative);
            Assert.True(rec.Points.Count > 100000);
            Assert.Equal("taken taken", string.Join(" ", Verdicts(rec, relative)));
        }

        /// <summary>
        /// Whatever shape a flight has, the writer never counts less than the loader spends. Sections here
        /// also overlap, run backwards, leave holes and lack one of their lists, as damaged ones can.
        /// </summary>
        [Fact]
        public void TheWritersEstimate_IsNeverBelowWhatTheLoaderSpends()
        {
            var random = new System.Random(20261223);
            int loaded = 0;
            double nearest = double.MaxValue;
            for (int n = 0; n < 400; n++)
            {
                Recording rec = Flight();
                rec.TrackSections.Clear();
                rec.OrbitSegments.Clear();
                rec.Points.Clear();
                double ut = 10;
                for (int k = random.Next(1, 12); k > 0; k--)
                {
                    double length = random.Next(0, 5) * 2.5;
                    TrackSection s = Section(ut, ut + length, random.Next(1, 4) * 0.5,
                        random.Next(3) == 0 ? ReferenceFrame.Absolute : ReferenceFrame.Relative, At);
                    int lack = random.Next(8);
                    if (lack == 0)
                        s.frames = new List<TrajectoryPoint>();
                    else if (lack == 1 && s.referenceFrame == ReferenceFrame.Relative)
                        s.bodyFixedFrames = new List<TrajectoryPoint>();
                    rec.TrackSections.Add(s);
                    rec.Points.AddRange(Section(ut, ut + length, 0.5, ReferenceFrame.Absolute, At).frames);
                    if (random.Next(3) == 0)
                        rec.OrbitSegments.Add(new OrbitSegment
                            { startUT = ut, endUT = ut + 5, semiMajorAxis = 700000, eccentricity = 0.01, bodyName = "Kerbin" });
                    ut += length + (random.Next(3) == 0 ? random.Next(-6, 12) : 0);
                }
                // Points that no section holds.
                for (int k = random.Next(0, 20); k > 0; k--)
                    rec.Points.Add(At(10 + random.NextDouble() * 60));
                rec.Points.Sort((a, b) => a.ut.CompareTo(b.ut));
                bool anchored = random.Next(2) == 0;
                logLines.Clear();
                if (Verdicts(rec, anchored)[1] != "taken")
                    continue;
                loaded++;
                long spent = long.Parse(Regex.Match(logLines.Last(l => l.Contains("Payload loaded:")), " work=(\\d+)").Groups[1].Value)
                    - RivalFlightLoader.PartFoundUnits;
                string own = Path.Combine(temp, "Parsek", "Recordings", "a.prec");
                RecordingTrajectoryPayload decoded = Decoded(own);
                long most = PublicTrajectoryProjection.LoadWork(decoded, !decoded.SectionAuthoritative, anchored);
                Assert.True(spent <= most, "flight " + n + ": the loader spent " + spent + " of " + most);
                nearest = Math.Min(nearest, most / (double)spent);
            }
            Console.WriteLine("random flights: " + loaded + " loaded, estimate at least " + nearest.ToString("F2") + " times the work");
            Assert.True(loaded > 200, loaded + " loaded");
        }

        /// <summary>A kerbal outside is drawn in every install, whatever suit the owner had (design 7.4).</summary>
        [Fact]
        public void TheKerbalsOfTheFixtures_KeepTheNameTheLoaderKnowsThemBy()
        {
            int kerbals = 0;
            foreach (PublicPayloadFixtures.Flight look in PublicPayloadFixtures.Ghosts())
            {
                // A kerbal alone is the smallest snapshot there is.
                if (new FileInfo(look.Path).Length > 6000)
                    continue;
                string path = Path.Combine(temp, "look_ghost.craft");
                File.WriteAllBytes(path, PublicPayloadFixtures.Ghost(look).Bytes);
                ConfigNode craft;
                SnapshotSidecarProbe probe;
                Assert.True(SnapshotSidecarCodec.TryLoadUntrusted(path, out craft, out probe), look + ": " + probe.FailureReason);
                string first = craft.GetNodes("PART")[0].GetValue("name");
                if (!first.StartsWith("kerbalEVA", StringComparison.Ordinal))
                    continue;
                Assert.Equal(1, RivalFlightLoader.StripMissingParts(craft, name => false, new List<string>(), new RivalWorkBudget()));
                kerbals++;
            }
            Assert.True(kerbals > 3, kerbals + " kerbals");
        }

        [Fact]
        public void ACraftOfMorePartsThanTheLoaderLooksUp_IsNotShared()
        {
            Func<int, string> craft = count =>
            {
                ConfigNode ship = VesselSnapshotBuilder.ProbeShip("Probe", 7).Build();
                ship.RemoveNodes("PART");
                for (int i = 0; i < count; i++)
                    ship.AddNode("PART").AddValue("name", "part" + i);
                string path = Path.Combine(temp, "Parsek", "Recordings", "a_ghost.craft");
                SnapshotSidecarCodec.Write(path, ship);
                var job = new PublicGhostJob("a", false, SidecarContentHash.ComputeFile(path));
                PublicPayloadFixtures.Run(job, temp);
                return job.Reason;
            };
            Assert.Null(craft(RacePayloadLimits.MaxPartNames));
            Assert.Equal("too-large", craft(RacePayloadLimits.MaxPartNames + 1));
        }
    }
}
