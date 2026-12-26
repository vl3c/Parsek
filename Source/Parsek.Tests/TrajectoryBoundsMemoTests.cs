using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo FRAME-COST-MANY-RECORDINGS: a recording keeps its sampled bounds, its playable bounds
    /// and its predicted section's start between two reads. Every cell compares the kept answer
    /// with the walk it replaces, bit for bit, after every way the data can change, and pins that
    /// a read of unchanged data allocates nothing.
    /// </summary>
    [Collection("Sequential")]
    public class TrajectoryBoundsMemoTests : IDisposable
    {
        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly Func<long> AllocatedBytes = AllocatedBytesMethod == null
            ? null
            : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), AllocatedBytesMethod);

        public TrajectoryBoundsMemoTests()
        {
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.ResetForTesting();
            ParsekLog.SuppressLogging = true;
        }

        private static TrajectoryPoint Point(double ut) => new TrajectoryPoint { ut = ut, bodyName = "Kerbin" };

        private static OrbitSegment Segment(double start, double end) =>
            new OrbitSegment { startUT = start, endUT = end, bodyName = "Kerbin" };

        private static TrackSection Section(ReferenceFrame frame, double start, double end)
        {
            var section = new TrackSection { referenceFrame = frame, startUT = start, endUT = end };
            if (frame == ReferenceFrame.OrbitalCheckpoint)
                section.checkpoints = new List<OrbitSegment> { Segment(start, end) };
            else
                section.frames = new List<TrajectoryPoint> { Point(start), Point(end) };
            return section;
        }

        private static string Text(bool found, double a, double b) =>
            found + " " + BitConverter.DoubleToInt64Bits(a).ToString("x", CultureInfo.InvariantCulture)
            + " " + BitConverter.DoubleToInt64Bits(b).ToString("x", CultureInfo.InvariantCulture);

        /// <summary>Asserts the three kept answers of <paramref name="rec"/> are the walks'.</summary>
        private static string AssertIsTheWalk(Recording rec, string context)
        {
            bool found = rec.TryGetActualTrajectoryBounds(out double start, out double end);
            string actual = Text(found, start, end);
            found = rec.TryGetActualTrajectoryBoundsWalk(out start, out end);
            Assert.True(Text(found, start, end) == actual, "sampled bounds: " + context);

            found = PlaybackTrajectoryBoundsResolver.TryGetGhostPlayablePayloadBounds(rec, out start, out end);
            string playable = Text(found, start, end);
            found = PlaybackTrajectoryBoundsResolver.TryGetGhostPlayablePayloadBoundsWalk(rec, out start, out end);
            Assert.True(Text(found, start, end) == playable, "playable bounds: " + context);

            found = RecordingFinalizationCacheApplier.TryGetPredictedSectionStartUT(rec, out start);
            string predicted = Text(found, start, 0.0);
            found = PlaybackTrajectoryBoundsResolver.TryGetPredictedSectionStartUT(rec.TrackSections, out start);
            Assert.True(Text(found, start, 0.0) == predicted, "predicted section: " + context);
            return actual + "|" + playable + "|" + predicted;
        }

        [Fact]
        public void TheListCounter_IsThereOnThisRuntimeAndMovesOnEveryChange()
        {
            Assert.NotNull(ListVersion.Bind<TrajectoryPoint>());
            Assert.NotNull(ListVersion.Bind<OrbitSegment>());
            Assert.NotNull(ListVersion.Bind<TrackSection>());
            Assert.True(TrajectoryBoundsMemo.Usable);
        }

        [Fact]
        public void EveryChangeOfTheData_IsReadAgain()
        {
            var rec = new Recording { Points = new List<TrajectoryPoint> { Point(10), Point(20), Point(30) } };
            var changes = new List<KeyValuePair<string, Action>>();
            void Add(string name, Action change) => changes.Add(new KeyValuePair<string, Action>(name, change));
            TrackSection SectionAt(int i) => rec.TrackSections[i];

            Add("point added", () => rec.Points.Add(Point(40)));
            Add("point set", () => rec.Points[3] = Point(45));
            Add("point inserted", () => rec.Points.Insert(0, Point(5)));
            Add("point removed", () => rec.Points.RemoveAt(0));
            Add("tail range removed", () => rec.Points.RemoveRange(2, 2));
            Add("points sorted backwards", () => rec.Points.SortCounted((a, b) => b.ut.CompareTo(a.ut)));
            Add("points reversed", () => rec.Points.Reverse());
            Add("points list swapped for one of the same count", () =>
                rec.Points = new List<TrajectoryPoint> { Point(11), Point(22) });
            Add("relative section added", () => rec.TrackSections.Add(Section(ReferenceFrame.Relative, 22, 50)));
            Add("its frame set", () => SectionAt(0).frames[1] = Point(55));
            Add("its frame added", () => SectionAt(0).frames.Add(Point(60)));
            Add("its first frame removed", () => SectionAt(0).frames.RemoveAt(0));
            Add("its frames swapped", () =>
            {
                TrackSection s = SectionAt(0);
                s.frames = new List<TrajectoryPoint> { Point(1), Point(61) };
                rec.TrackSections[0] = s;
            });
            Add("checkpoint section added", () => rec.TrackSections.Add(Section(ReferenceFrame.OrbitalCheckpoint, 61, 90)));
            Add("its checkpoint set", () => SectionAt(1).checkpoints[0] = Segment(61, 95));
            Add("its checkpoint added", () => SectionAt(1).checkpoints.Add(Segment(95, 99)));
            Add("its checkpoints cleared", () => SectionAt(1).checkpoints.Clear());
            Add("it becomes predicted", () =>
            {
                TrackSection s = Section(ReferenceFrame.Absolute, 99, 130);
                s.source = TrackSectionSource.Predicted;
                rec.TrackSections[1] = s;
            });
            Add("its start moves", () =>
            {
                TrackSection s = SectionAt(1);
                s.startUT = 98;
                rec.TrackSections[1] = s;
            });
            Add("section frames null", () =>
            {
                TrackSection s = SectionAt(0);
                s.frames = null;
                rec.TrackSections[0] = s;
            });
            Add("sections sorted", () => rec.TrackSections.SortCounted((a, b) => b.startUT.CompareTo(a.startUT)));
            Add("section list swapped", () => rec.TrackSections = new List<TrackSection>
            {
                Section(ReferenceFrame.Absolute, 7, 8), Section(ReferenceFrame.Absolute, 200, 210),
            });
            Add("segment added", () => rec.OrbitSegments.Add(Segment(210, 400)));
            Add("segment set", () => rec.OrbitSegments[0] = Segment(210, 500));
            Add("segments swapped", () => rec.OrbitSegments = new List<OrbitSegment> { Segment(0, 501) });
            Add("points cleared", () => rec.Points.Clear());
            Add("points null", () => rec.Points = null);
            Add("segments null", () => rec.OrbitSegments = null);
            Add("sections null", () => rec.TrackSections = null);

            string before = AssertIsTheWalk(rec, "start");
            int changed = 0;
            foreach (KeyValuePair<string, Action> change in changes)
            {
                change.Value();
                string now = AssertIsTheWalk(rec, change.Key);
                AssertIsTheWalk(rec, change.Key + ", read again");
                if (now != before)
                    changed++;
                before = now;
            }
            Assert.True(changed >= 20, changed.ToString(CultureInfo.InvariantCulture));
        }

        [Fact]
        public void ExplicitEnds_AreReadLive()
        {
            var rec = new Recording { Points = new List<TrajectoryPoint> { Point(10), Point(20) } };
            Assert.Equal(20.0, rec.EndUT);
            rec.ExplicitEndUT = 99.0;
            Assert.Equal(99.0, rec.EndUT);
            rec.ExplicitStartUT = 3.0;
            Assert.Equal(3.0, rec.StartUT);
            rec.ExplicitStartUT = rec.ExplicitEndUT = double.NaN;
            Assert.Equal(10.0, rec.StartUT);
            Assert.Equal(20.0, rec.EndUT);
        }

        /// <summary>A member-wise copy that shares the original's kept facts: each still answers for its own data.</summary>
        [Fact]
        public void AMemberwiseCopy_KeepsItsOwnFacts()
        {
            var rec = new Recording { Points = new List<TrajectoryPoint> { Point(10), Point(20) } };
            Assert.Equal(20.0, rec.EndUT);
            var copy = (Recording)typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(rec, null);
            copy.Points = new List<TrajectoryPoint> { Point(100), Point(200) };
            Assert.Equal(200.0, copy.EndUT);
            Assert.Equal(20.0, rec.EndUT);
            Assert.Equal(200.0, copy.EndUT);
            AssertIsTheWalk(rec, "original");
            AssertIsTheWalk(copy, "copy");
        }

        [Fact]
        public void ACareer_ReadsAsTheWalkAndAllocatesNothingWhileItStands()
        {
            RealCareerShape.Install(2);
            List<Recording> rows = RecordingStore.CommittedRecordings.ToList();
            for (int i = 0; i < rows.Count; i++)
                AssertIsTheWalk(rows[i], rows[i].RecordingId);

            var random = new Random(1912);
            for (int n = 0; n < 400; n++)
            {
                Recording rec = rows[random.Next(rows.Count)];
                double ut = random.Next(0, 3000000);
                switch (random.Next(5))
                {
                    case 0: rec.Points.Add(Point(ut)); break;
                    case 1: if (rec.Points.Count > 0) rec.Points[random.Next(rec.Points.Count)] = Point(ut); break;
                    case 2: rec.TrackSections.Insert(0, Section(ReferenceFrame.Absolute, ut, ut + 10)); break;
                    case 3:
                        TrackSection last = rec.TrackSections[rec.TrackSections.Count - 1];
                        if (last.frames != null) last.frames.Add(Point(ut));
                        break;
                    default: rec.OrbitSegments.Add(Segment(ut, ut + 100)); break;
                }
                AssertIsTheWalk(rec, "change " + n.ToString(CultureInfo.InvariantCulture));
            }

            if (AllocatedBytes == null)
                return;
            double sum = 0.0;
            void ReadAll()
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    sum += rows[i].StartUT + rows[i].EndUT;
                    PlaybackTrajectoryBoundsResolver.TryGetGhostPlayablePayloadBounds(rows[i], out double a, out double b);
                    RecordingFinalizationCacheApplier.TryGetPredictedSectionStartUT(rows[i], out double p);
                }
            }
            ReadAll();
            AllocatedBytes();
            long before = AllocatedBytes();
            ReadAll();
            Assert.Equal(0L, AllocatedBytes() - before);
        }
    }
}
