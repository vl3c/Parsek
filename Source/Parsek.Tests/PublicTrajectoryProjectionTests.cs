using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The trajectory file as rivals get it (multiplayer R3E-26; design 4.3, 6.1): the whole flight, no
    /// money and no kerbal's name, one file however often the game was saved.
    /// </summary>
    [Collection("Sequential")]
    public class PublicTrajectoryProjectionTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string temp = Path.Combine(Path.GetTempPath(), "parsek-public-prec-" + Guid.NewGuid().ToString("N"));

        public PublicTrajectoryProjectionTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
            Directory.CreateDirectory(Path.Combine(temp, "Parsek", "Recordings"));
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = false;
            RecordingPaths.SaveRootOverrideForTesting = null;
            Directory.Delete(temp, true);
        }

        private static TrajectoryPoint Point(double ut, double funds = 25000)
        {
            return new TrajectoryPoint
            {
                ut = ut, latitude = 1, longitude = 2, altitude = 70000 + ut, rotation = Quaternion.identity,
                velocity = new Vector3(1, 2, 3), bodyName = "Kerbin", funds = funds, science = 12.5f, reputation = 33,
                recordedGroundClearance = double.NaN,
            };
        }

        private static Recording Flight(params TrajectoryPoint[] points)
        {
            return new Recording { RecordingId = "a", Points = points.ToList() };
        }

        private string Head(string id)
        {
            return Path.Combine(temp, "Parsek", "Recordings", id + ".prec");
        }

        private PublicTrajectoryJob Share(Recording rec, int epoch = 1)
        {
            TrajectorySidecarV2.Write(Head("a"), rec, epoch);
            return ShareFile("a", temp);
        }

        private static PublicTrajectoryJob ShareFile(string id, string save)
        {
            var job = new PublicTrajectoryJob(id,
                SidecarContentHash.ComputeFile(Path.Combine(save, "Parsek", "Recordings", id + ".prec")));
            PublicPayloadFixtures.Run(job, save);
            return job;
        }

        private RecordingTrajectoryPayload Decode(byte[] file, out TrajectorySidecarProbe probe)
        {
            string path = Path.Combine(temp, "shared.prec");
            File.WriteAllBytes(path, file);
            return DecodeFile(path, out probe);
        }

        private static RecordingTrajectoryPayload DecodeFile(string path, out TrajectorySidecarProbe probe)
        {
            Assert.True(TrajectorySidecarBinary.TryProbe(path, out probe) && probe.Supported, path + ": " + probe.FailureReason);
            var into = new RecordingTrajectoryPayload();
            TrajectorySidecarBinary.Decode(path, probe, into);
            return into;
        }

        private static IEnumerable<TrajectoryPoint> AllPoints(RecordingTrajectoryPayload flight)
        {
            return flight.Points.Concat(flight.TrackSections.SelectMany(s =>
                (s.frames ?? new List<TrajectoryPoint>()).Concat(s.bodyFixedFrames ?? new List<TrajectoryPoint>())));
        }

        // ------------------------------------------------------------------ one flight

        [Fact]
        public void TheMoneyOfEveryPoint_StaysHome_AndTheFlightIsWhole()
        {
            Recording rec = Flight(Point(10), Point(11, 24000), Point(12));
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative, anchorRecordingId = "b", startUT = 10, endUT = 12,
                minAltitude = float.NaN, maxAltitude = float.NaN,
                frames = new List<TrajectoryPoint> { Point(10), Point(12) },
                bodyFixedFrames = new List<TrajectoryPoint> { Point(10), Point(12) }, checkpoints = new List<OrbitSegment>(),
            });
            TrajectorySidecarV2.Write(Head("a"), rec, 5);
            byte[] own = File.ReadAllBytes(Head("a"));
            PublicTrajectoryJob job = ShareFile("a", temp);
            Assert.Null(job.Reason);
            Assert.Equal(own, File.ReadAllBytes(Head("a")));
            Assert.Equal(".prec", job.Suffix);

            TrajectorySidecarProbe probe;
            RecordingTrajectoryPayload shared = Decode(job.Bytes, out probe);
            Assert.Equal("a 2 0 4", probe.RecordingId + " " + probe.FormatVersion + " " + probe.SidecarEpoch + " " + probe.SchemaGeneration);
            TrajectoryPoint[] points = AllPoints(shared).ToArray();
            Assert.True(points.Length >= 6);
            Assert.All(points, p => Assert.Equal("0 0 0", p.funds + " " + p.science + " " + p.reputation));
            Assert.Equal("b", shared.TrackSections[0].anchorRecordingId);
            Assert.Equal(new Vector3(1, 2, 3), shared.Points[0].velocity);
        }

        [Fact]
        public void AnotherSave_AndAnotherPurse_AreTheSameFile()
        {
            PublicTrajectoryJob first = Share(Flight(Point(10), Point(11)), 3), second = null;
            PublicStateDigestTests.UnderOddCulture(() => second = Share(Flight(Point(10, 1), Point(11, 2)), 9));
            Assert.NotEqual(first.SourceHash, second.SourceHash);
            Assert.Equal(first.Name, second.Name);
            Assert.Equal(first.Bytes, second.Bytes);
            Assert.Equal(RaceHash.Name64(first.Bytes), first.Name);
            Assert.NotEqual(first.Name, Share(Flight(Point(10), Point(11.5)), 3).Name);
        }

        [Fact]
        public void AnEventsText_StaysHome_UnlessAReplayReadsIt()
        {
            Recording rec = Flight(Point(10), Point(20));
            foreach (SegmentEventType type in Enum.GetValues(typeof(SegmentEventType)))
                rec.SegmentEvents.Add(new SegmentEvent { ut = 10 + (int)type, type = type, details = "Bob Kerman" });
            rec.SegmentEvents.Add(new SegmentEvent { ut = 30, type = (SegmentEventType)99, details = "Bob Kerman" });
            rec.FlagEvents.Add(new FlagEvent { ut = 12, flagSiteName = "Here", placedBy = "Bob Kerman", plaqueText = "", flagURL = "", bodyName = "Mun" });
            rec.PartEvents.Add(new PartEvent { ut = 13, eventType = PartEventType.LightOn, partName = "spotLight1" });
            TrajectorySidecarProbe probe;
            RecordingTrajectoryPayload shared = Decode(Share(rec).Bytes, out probe);
            Assert.Equal(rec.SegmentEvents.Select(e => e.ut), shared.SegmentEvents.Select(e => e.ut));
            Assert.Equal("TimeJump FlagPickedUp CrossBodyTeleport HeldPartPose HeldPartReleased",
                string.Join(" ", shared.SegmentEvents.Where(e => e.details != null).Select(e => e.type)));
            // A flag's plaque names who planted it, for everyone (design 7.6).
            Assert.Equal("Bob Kerman", shared.FlagEvents[0].placedBy);
            Assert.Equal("spotLight1", shared.PartEvents[0].partName);
        }

        [Fact]
        public void AFlightARivalWouldNotTake_IsNotShared()
        {
            Assert.Equal("trajectory-empty", Share(Flight()).Reason);
            TrajectoryPoint lost = Point(11);
            lost.longitude = double.NaN;
            Assert.Equal("trajectory-bad-number", Share(Flight(Point(10), lost)).Reason);
            Recording far = Flight(Point(10));
            far.PartEvents.Add(new PartEvent { ut = 11, value = float.PositiveInfinity, partName = "x" });
            Assert.Equal("trajectory-bad-number", Share(far).Reason);
            Recording many = Flight(Point(10));
            for (int i = 0; i <= RacePayloadLimits.MaxSpans; i++)
                many.OrbitSegments.Add(new OrbitSegment { startUT = i, endUT = i + 1, semiMajorAxis = 700000, bodyName = "Kerbin" });
            Assert.Equal("too-large", new[] { many }.Select(m => Share(m).Reason).Single());

            // A file under another flight's name, and one that is no trajectory.
            File.Copy(Head("a"), Head("other"));
            Assert.Equal("trajectory-unreadable", ShareFile("other", temp).Reason);
            File.WriteAllText(Head("text"), "no trajectory");
            Assert.Equal("trajectory-unreadable", ShareFile("text", temp).Reason);
            Assert.All(logLines.Where(l => l.Contains("payload not derived")), l => Assert.Contains("[WARN][RaceExport]", l));
        }

        [Fact]
        public void TheSharedLayout_IsTheOneThisWrites()
        {
            Assert.Equal(RaceFormat.RecordingLayout, TrajectorySidecarV2.FormatVersion);
        }

        // ------------------------------------------------------------------ every committed flight

        private static void AssertSamePoints(List<TrajectoryPoint> own, List<TrajectoryPoint> shared, string flight)
        {
            Assert.True((own == null ? 0 : own.Count) == (shared == null ? 0 : shared.Count), flight + ": count");
            for (int i = 0; own != null && i < own.Count; i++)
            {
                TrajectoryPoint p = own[i];
                p.funds = 0;
                p.science = 0;
                p.reputation = 0;
                Assert.True(TrajectorySidecarV2.PointBitsEqual(p, shared[i]), flight + ": point " + i);
            }
        }

        private static void AssertSame(RecordingTrajectoryPayload own, RecordingTrajectoryPayload shared, string flight)
        {
            AssertSamePoints(own.Points, shared.Points, flight);
            Assert.True(own.OrbitSegments.SequenceEqual(shared.OrbitSegments), flight + ": orbit segments");
            Assert.True(own.PartEvents.SequenceEqual(shared.PartEvents), flight + ": part events");
            Assert.True(own.FlagEvents.SequenceEqual(shared.FlagEvents), flight + ": flag events");
            Assert.True(own.SegmentEvents.Select(e => e.ut + " " + e.type).SequenceEqual(
                shared.SegmentEvents.Select(e => e.ut + " " + e.type)), flight + ": segment events");
            Assert.Equal(own.TrackSections.Count, shared.TrackSections.Count);
            for (int i = 0; i < own.TrackSections.Count; i++)
            {
                TrackSection a = own.TrackSections[i], b = shared.TrackSections[i];
                AssertSamePoints(a.frames, b.frames, flight + " section " + i);
                AssertSamePoints(a.bodyFixedFrames, b.bodyFixedFrames, flight + " section " + i);
                Assert.True((a.checkpoints ?? new List<OrbitSegment>()).SequenceEqual(b.checkpoints ?? new List<OrbitSegment>()),
                    flight + ": checkpoints");
                a.frames = b.frames = a.bodyFixedFrames = b.bodyFixedFrames = null;
                a.checkpoints = b.checkpoints = null;
                Assert.True(a.Equals(b), flight + ": section " + i);
            }
        }

        private const int Shares = 4;

        /// <summary>
        /// What comes out also passes the rules of the rival's loader (R3W-04,
        /// <c>RivalFlightLoader.CheckTrajectory</c>), which is not on this branch: they are
        /// <see cref="PublicTrajectoryProjection.ReasonNotShared"/> here. Once it is, call it as well.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void EveryCommittedFlight_ReadsBackAsItself_WithoutMoney(int share)
        {
            List<PublicPayloadFixtures.Flight> flights = PublicPayloadFixtures.Trajectories();
            var kerbals = new Dictionary<string, string[]>();
            int old = 0, current = 0;
            long before = 0, after = 0;
            double longest = 0;
            for (int i = share; i < flights.Count; i += Shares)
            {
                PublicPayloadFixtures.Flight flight = flights[i];
                TrajectorySidecarProbe probe;
                RecordingTrajectoryPayload own = DecodeFile(flight.Path, out probe);
                if (probe.FormatVersion == 2) current++; else old++;
                var job = new PublicTrajectoryJob(flight.Id, flight.Hash);
                longest = Math.Max(longest, PublicPayloadFixtures.Run(job, flight.Save));
                if (own.Points.Count + own.OrbitSegments.Count + own.TrackSections.Count == 0)
                {
                    Assert.Equal("trajectory-empty", job.Reason);
                    continue;
                }
                Assert.True(job.Reason == null, flight + ": " + job.Reason);
                RecordingTrajectoryPayload shared = Decode(job.Bytes, out probe);
                Assert.Equal("2 0 " + flight.Id, probe.FormatVersion + " " + probe.SidecarEpoch + " " + probe.RecordingId);
                AssertSame(own, shared, flight.ToString());
                Assert.Null(PublicTrajectoryProjection.ReasonNotShared(shared));
                Assert.All(shared.TrackSections, s =>
                    Assert.InRange(s.referenceFrame, ReferenceFrame.Absolute, ReferenceFrame.OrbitalCheckpoint));

                if (!kerbals.ContainsKey(flight.Save))
                    kerbals.Add(flight.Save, PublicPayloadFixtures.Kerbals(flight.Save));
                IEnumerable<string> texts = shared.SegmentEvents.Select(e => e.details).Concat(shared.PartEvents.Select(e => e.partName))
                    .Concat(shared.TrackSections.Select(s => s.anchorRecordingId)).Concat(AllPoints(shared).Select(p => p.bodyName))
                    .Where(t => t != null).Distinct();
                foreach (string text in texts)
                    Assert.DoesNotContain(kerbals[flight.Save], k => text.Contains(k));
                before += new FileInfo(flight.Path).Length;
                after += job.Bytes.Length;
            }
            Console.WriteLine("public trajectories " + share + ": layout 1 " + old + ", layout 2 " + current + ", " + before + " -> "
                + after + " bytes, longest step " + longest.ToString("F1") + " ms");
            Assert.True(old > 20 && current > 5, old + " of layout 1, " + current + " of layout 2");
        }

        [Fact]
        public void TheLargestFlights_AreDerivedInSmallSteps()
        {
            foreach (PublicPayloadFixtures.Flight flight in PublicPayloadFixtures.Trajectories()
                .OrderByDescending(f => new FileInfo(f.Path).Length).Take(3)
                .Concat(PublicPayloadFixtures.Ghosts().OrderByDescending(f => new FileInfo(f.Path).Length).Take(3)))
            {
                double longest = 0, total = 0;
                int steps = 0;
                PublicPayloadJob job = null;
                // The first run pays for the compiler, the others for the work.
                for (int round = 0; round < 4; round++)
                {
                    bool ghost = !flight.Path.EndsWith(".prec", StringComparison.Ordinal);
                    job = ghost ? new PublicGhostJob(flight.Id, flight.FromVessel, flight.Hash)
                        : (PublicPayloadJob)new PublicTrajectoryJob(flight.Id, flight.Hash);
                    RecordingPaths.SaveRootOverrideForTesting = flight.Save;
                    var times = new List<double>();
                    bool done;
                    do
                    {
                        var watch = Stopwatch.StartNew();
                        done = job.Step();
                        times.Add(watch.Elapsed.TotalMilliseconds);
                    }
                    while (!done);
                    if (round == 0 || times.Max() < longest)
                        longest = times.Max();
                    total = times.Sum();
                    steps = times.Count;
                    if (round == 3)
                        Console.WriteLine("  steps ms: " + string.Join(" ", times.Select(t => t.ToString("F1"))));
                }
                Assert.Null(job.Reason);
                Console.WriteLine("public " + job.Source + " " + flight + ": " + new FileInfo(flight.Path).Length + " -> " + job.Bytes.Length
                    + " bytes, " + steps + " steps, " + total.ToString("F1") + " ms, longest " + longest.ToString("F1") + " ms");
                Assert.True(steps > 5 && longest < 200, longest.ToString("F1") + " ms in one of " + steps + " steps");
            }
        }
    }
}
