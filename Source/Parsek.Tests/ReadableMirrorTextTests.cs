using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The readable <c>.txt</c> copies of a recording (todo SAVE-FREEZE-MANY-RECORDINGS): byte for
    /// byte what <c>ConfigNode.Save</c> writes, whatever text was kept from the copy before, and
    /// left alone only while they are what this process wrote from the same snapshot.
    /// </summary>
    [Collection("Sequential")]
    public class ReadableMirrorTextTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string root;
        private readonly System.Random random = new System.Random(20261226);

        public ReadableMirrorTextTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = true;
            SnapshotHeadMemo.Clear();
            TrajectoryPointTextCache.Clear();
            root = Path.Combine(Path.GetTempPath(), "parsek-mirror-text-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        public void Dispose()
        {
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = null;
            RecordingStore.ResetForTesting();
            SnapshotHeadMemo.Clear();
            TrajectoryPointTextCache.Clear();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            try { Directory.Delete(root, true); } catch { }
        }

        private string At(string name) => Path.Combine(root, name);

        // ---- a recording with every kind of node ----

        private float F(float scale = 1f) => (float)((random.NextDouble() - 0.5) * scale);
        private double D(double scale = 1) => (random.NextDouble() - 0.5) * scale;

        private TrajectoryPoint Point(double ut)
        {
            return new TrajectoryPoint
            {
                ut = ut, latitude = D(180), longitude = D(360), altitude = D(1e6),
                rotation = new Quaternion(F(), F(), F(), F()), velocity = new Vector3(F(5000), F(5000), F(5000)),
                bodyName = random.Next(4) == 0 ? "Mun" : "Kerbin",
                funds = D(1e9), science = F(1e4f), reputation = F(1000),
                recordedGroundClearance = random.Next(2) == 0 ? double.NaN : D(100),
                flags = (byte)(random.Next(3) == 0 ? 1 : 0),
            };
        }

        private List<TrajectoryPoint> PointsFrom(double ut, int count)
        {
            var points = new List<TrajectoryPoint>();
            for (int i = 0; i < count; i++)
                points.Add(Point(ut + i));
            return points;
        }

        private OrbitSegment Segment(double ut, bool spinning)
        {
            return new OrbitSegment
            {
                startUT = ut, endUT = ut + 50, inclination = D(90), eccentricity = 0.1, semiMajorAxis = 7e5,
                longitudeOfAscendingNode = D(360), argumentOfPeriapsis = D(360), meanAnomalyAtEpoch = D(6),
                epoch = ut, bodyName = "Kerbin", isPredicted = spinning,
                orbitalFrameRotation = spinning ? new Quaternion(0.1f, 0.2f, 0.3f, 0.9f) : default(Quaternion),
                angularVelocity = spinning ? new Vector3(0.5f, -0.25f, 0.125f) : Vector3.zero,
            };
        }

        private Recording FullRecording(bool sectionsMatch)
        {
            var rec = new Recording
            {
                RecordingId = "full", RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration, SidecarEpoch = 3,
            };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric, referenceFrame = ReferenceFrame.Absolute,
                startUT = 100, endUT = 110, sampleRateHz = 9.97f, minAltitude = 70.5f, maxAltitude = 12000.25f,
                frames = PointsFrom(100, 8),
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Relative,
                startUT = 110, endUT = 120, sampleRateHz = 4f, minAltitude = float.NaN, maxAltitude = float.NaN,
                anchorRecordingId = "anchor", anchorVesselId = 42, isBoundarySeam = true,
                boundaryDiscontinuityMeters = 1.5f, source = TrackSectionSource.Background,
                frames = PointsFrom(110, 5), bodyFixedFrames = PointsFrom(110, 5),
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = 120, endUT = 220, minAltitude = float.NaN, maxAltitude = float.NaN,
                frames = PointsFrom(120, 3),
                checkpoints = new List<OrbitSegment> { Segment(120, false), Segment(170, true) },
            });
            TrajectoryTextSidecarCodec.RebuildPointsFromTrackSections(rec.TrackSections, rec.Points);
            TrajectoryTextSidecarCodec.RebuildOrbitSegmentsFromTrackSections(rec.TrackSections, rec.OrbitSegments);
            if (!sectionsMatch)
                rec.Points.Add(Point(230));
            rec.PartEvents.Add(new PartEvent
            {
                ut = 101.5, partPersistentId = 7, eventType = PartEventType.EngineIgnited,
                partName = "liquidEngine", value = 0.75f, moduleIndex = 1,
            });
            rec.FlagEvents.Add(new FlagEvent
            {
                ut = 105, flagSiteName = "Site\tone", placedBy = "Valentina", plaqueText = "First\r\nline \u00e9\u4e16 // {a} = b",
                flagURL = "Squad/Flags/default", latitude = 1.5, rotW = 1f, bodyName = "Mun",
            });
            rec.SegmentEvents.Add(new SegmentEvent
            {
                ut = 106, type = SegmentEventType.PartDestroyed, details = "wing=1",
            });
            rec.SegmentEvents.Add(new SegmentEvent { ut = 107, type = SegmentEventType.CrewLost });
            return rec;
        }

        // The copy as it was written before: a node per point, and stock's own Save.
        private byte[] StockCopy(Recording rec)
        {
            var node = new ConfigNode("PARSEK_RECORDING");
            node.AddValue("version", rec.RecordingFormatVersion);
            node.AddValue("recordingSchemaGeneration", rec.RecordingSchemaGeneration.ToString(CultureInfo.InvariantCulture));
            node.AddValue("recordingId", rec.RecordingId);
            node.AddValue("sidecarEpoch", rec.SidecarEpoch.ToString(CultureInfo.InvariantCulture));
            TrajectoryTextSidecarCodec.SerializeTrajectoryInto(node, rec);
            Assert.True(node.Save(At("stock.txt")));
            return File.ReadAllBytes(At("stock.txt"));
        }

        private void AssertCopyIsStocks(Recording rec, bool keep)
        {
            RecordingSidecarStore.WriteReadableTrajectoryMirror(At("ours.txt"), rec, rec.SidecarEpoch, keep);
            Assert.Equal(StockCopy(rec), File.ReadAllBytes(At("ours.txt")));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TrajectoryCopy_IsStocksBytes(bool sectionsMatch)
        {
            Recording rec = FullRecording(sectionsMatch);
            Assert.Equal(sectionsMatch, TrajectoryTextSidecarCodec.ShouldWriteSectionAuthoritativeTrajectory(rec));
            AssertCopyIsStocks(rec, keep: false);
            string text = File.ReadAllText(At("ours.txt"));
            foreach (string expected in new[]
                { "BODY_FIXED_POINT", "ORBIT_SEGMENT", "PART_EVENT", "FLAG_EVENT", "SEGMENT_EVENT", "avX", "ofrW", "clearance", "flags" })
                Assert.Contains(expected, text);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void KeptPointText_GivesStocksBytes_AfterEveryKindOfChange(bool sectionsMatch)
        {
            Recording rec = FullRecording(sectionsMatch);
            AssertCopyIsStocks(rec, keep: true);

            void ChangeAndCheck(Action change)
            {
                change();
                rec.SidecarEpoch++;
                AssertCopyIsStocks(rec, keep: true);
                AssertCopyIsStocks(rec, keep: true);
            }

            List<TrajectoryPoint> first = rec.TrackSections[0].frames;
            ChangeAndCheck(() => { });
            ChangeAndCheck(() => { first.Add(Point(109)); rec.Points.Insert(8, first[8]); });
            ChangeAndCheck(() => { first[3] = Point(103); rec.Points[3] = first[3]; });
            ChangeAndCheck(() =>
            {
                TrajectoryPoint zero = first[2];
                zero.latitude = 0.0;
                first[2] = rec.Points[2] = zero;
            });
            ChangeAndCheck(() =>
            {
                TrajectoryPoint zero = first[2];
                zero.latitude = -0.0;
                first[2] = rec.Points[2] = zero;
            });
            ChangeAndCheck(() => { first.RemoveRange(5, 4); rec.Points.RemoveRange(5, 4); });
            ChangeAndCheck(() => rec.TrackSections[1].bodyFixedFrames.RemoveAt(0));
            ChangeAndCheck(() => rec.TrackSections.RemoveAt(1));
            ChangeAndCheck(() => rec.Points.Clear());
            ChangeAndCheck(() => rec.TrackSections.Clear());
            ChangeAndCheck(() => rec.Points.AddRange(PointsFrom(300, 4)));
        }

        [Fact]
        public void OnlyNewPoints_AreTurnedIntoText()
        {
            Recording rec = FullRecording(sectionsMatch: true);
            AssertCopyIsStocks(rec, keep: true);
            long before = TrajectoryPointTextCache.PointsFormatted;
            TrajectoryPoint next = Point(125);
            rec.TrackSections[2].frames.Add(next);
            rec.Points.Add(next);
            AssertCopyIsStocks(rec, keep: true);
            Assert.Equal(1, TrajectoryPointTextCache.PointsFormatted - before);
        }

        [Fact]
        public void EveryFieldOfAPoint_CountsAsAChange()
        {
            // A new field that TrajectoryNodeSink.Point writes and SameText forgets would leave old text in a copy.
            foreach (FieldInfo field in typeof(TrajectoryPoint).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                TrajectoryPoint point = Point(1);
                object[] changes;
                if (field.FieldType == typeof(double)) changes = new object[] { 12345.5 };
                else if (field.FieldType == typeof(float)) changes = new object[] { 12345.5f };
                else if (field.FieldType == typeof(string)) changes = new object[] { "Eve" };
                else if (field.FieldType == typeof(byte)) changes = new object[] { (byte)9 };
                else if (field.FieldType == typeof(Vector3))
                    changes = new object[]
                    {
                        new Vector3(9, point.velocity.y, point.velocity.z), new Vector3(point.velocity.x, 9, point.velocity.z),
                        new Vector3(point.velocity.x, point.velocity.y, 9),
                    };
                else if (field.FieldType == typeof(Quaternion))
                {
                    Quaternion q = point.rotation;
                    changes = new object[]
                    {
                        new Quaternion(9, q.y, q.z, q.w), new Quaternion(q.x, 9, q.z, q.w),
                        new Quaternion(q.x, q.y, 9, q.w), new Quaternion(q.x, q.y, q.z, 9),
                    };
                }
                else throw new InvalidOperationException("no change known for field " + field.Name);

                foreach (object change in changes)
                {
                    object boxed = point;
                    field.SetValue(boxed, change);
                    Assert.True(TrajectoryPointTextCache.SameText(point, point));
                    Assert.False(TrajectoryPointTextCache.SameText(point, (TrajectoryPoint)boxed), field.Name);
                }
            }
        }

        [Fact]
        public void Trim_DropsTheLongestUnusedEntry()
        {
            var ic = CultureInfo.InvariantCulture;
            List<TrajectoryPoint> points = PointsFrom(0, 50);
            TrajectoryPointTextCache.For("old").TextOf(0, "POINT", 0, points, ic);
            TrajectoryPointTextCache.For("new").TextOf(0, "POINT", 0, points, ic);
            Assert.Equal(2, TrajectoryPointTextCache.Trim());

            Assert.Equal(1, TrajectoryPointTextCache.Trim(TrajectoryPointTextCache.For("new").Bytes));
            long before = TrajectoryPointTextCache.PointsFormatted;
            TrajectoryPointTextCache.For("new").TextOf(0, "POINT", 0, points, ic);
            Assert.Equal(before, TrajectoryPointTextCache.PointsFormatted);
            Assert.Equal(0, TrajectoryPointTextCache.Trim(0));
        }

        [Fact]
        public void SnapshotCopy_IsStocksBytes()
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("name", "Ship \u00e9\u4e16");
            node.AddValue("commented", "1", "why");
            node.AddValue("empty", "");
            ConfigNode part = node.AddNode("PART", "a part");
            part.AddValue("name", "mk1pod.v2");
            part.AddNode("EMPTY");
            part.AddNode("MODULE").AddValue("x", "\ud83d\ude80");
            Assert.True(node.Save(At("stock.txt")));
            ReadableMirrorWriter.Write(At("ours.txt"), text => text.ContentsOf(node));
            Assert.Equal(File.ReadAllBytes(At("stock.txt")), File.ReadAllBytes(At("ours.txt")));
        }

        [Fact]
        public void NullValue_IsTheEmptyText()
        {
            var text = new ConfigNodeFileText();
            text.Value("body", null);
            Assert.Equal("body = " + Environment.NewLine, System.Text.Encoding.UTF8.GetString(text.Bytes, 0, text.Length));
        }

        // ---- the save path ----

        private Recording Saved()
        {
            Recording rec = FullRecording(sectionsMatch: true);
            rec.VesselSnapshot = new VesselSnapshotBuilder().WithName("Ship").AddPart("mk1pod.v2").Build();
            rec.GhostVisualSnapshot = new VesselSnapshotBuilder().WithName("Ghost").AddPart("mk1pod.v2").Build();
            rec.GhostSnapshotMode = GhostSnapshotMode.Separate;
            Save(rec);
            return rec;
        }

        private void Save(Recording rec)
        {
            logLines.Clear();
            Assert.True(RecordingSidecarStore.SaveRecordingFilesToPathsForTesting(
                rec, At("a.prec"), At("a_vessel.craft"), At("a_ghost.craft")));
        }

        private bool Logged(string text) => logLines.Any(l => l.Contains(text));

        private void AssertCopiesAreCurrent(Recording rec)
        {
            Assert.Equal(StockCopy(rec), File.ReadAllBytes(At("a.prec.txt")));
            Assert.True(rec.VesselSnapshot.Save(At("stock.txt")));
            Assert.Equal(File.ReadAllBytes(At("stock.txt")), File.ReadAllBytes(At("a_vessel.craft.txt")));
            Assert.True(rec.GhostVisualSnapshot.Save(At("stock.txt")));
            Assert.Equal(File.ReadAllBytes(At("stock.txt")), File.ReadAllBytes(At("a_ghost.craft.txt")));
        }

        [Fact]
        public void UnchangedSnapshots_LeaveTheirCopiesAlone_TheTrajectoryCopyIsWritten()
        {
            Recording rec = Saved();
            Assert.True(Logged("wroteReadableVessel=True") && Logged("wroteReadableGhost=True"));
            AssertCopiesAreCurrent(rec);

            Save(rec);
            Assert.True(Logged("wroteReadableTrajectory=True"));
            Assert.True(Logged("wroteReadableVessel=False") && Logged("unchangedReadableVessel=True"));
            Assert.True(Logged("wroteReadableGhost=False") && Logged("unchangedReadableGhost=True"));
            AssertCopiesAreCurrent(rec);
        }

        [Fact]
        public void ChangedSnapshot_AndACopyChangedOrGone_AreWrittenAgain()
        {
            Recording rec = Saved();
            rec.VesselSnapshot.AddValue("changed", "1");
            Save(rec);
            Assert.True(Logged("wroteReadableVessel=True") && Logged("wroteReadableGhost=False"));
            AssertCopiesAreCurrent(rec);

            File.WriteAllText(At("a_vessel.craft.txt"), "edited");
            File.Delete(At("a_ghost.craft.txt"));
            Save(rec);
            Assert.True(Logged("wroteReadableVessel=True") && Logged("wroteReadableGhost=True"));
            AssertCopiesAreCurrent(rec);
        }

        [Fact]
        public void SnapshotOnlyOnDisk_ItsCopyFollowsTheFile()
        {
            Recording rec = Saved();
            ConfigNode snapshot = rec.VesselSnapshot;
            rec.VesselSnapshot = null;
            Save(rec);
            Assert.True(Logged("wroteReadableVessel=True") && Logged("readableVesselSource=AuthoritativeSidecar"));
            Save(rec);
            Assert.True(Logged("unchangedReadableVessel=True") && Logged("readableVesselSource=AuthoritativeSidecar"));
            rec.VesselSnapshot = snapshot;
            AssertCopiesAreCurrent(rec);

            snapshot.AddValue("changed", "1");
            SnapshotSidecarCodec.Write(At("a_vessel.craft"), snapshot);
            rec.VesselSnapshot = null;
            Save(rec);
            Assert.True(Logged("wroteReadableVessel=True") && Logged("readableVesselSource=AuthoritativeSidecar"));
            rec.VesselSnapshot = snapshot;
            AssertCopiesAreCurrent(rec);
        }

        [Fact]
        public void CopiesTurnedOff_AndOnAgain_AreAllWrittenAgain()
        {
            Recording rec = Saved();
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = false;
            Save(rec);
            Assert.False(File.Exists(At("a.prec.txt")) || File.Exists(At("a_vessel.craft.txt")) || File.Exists(At("a_ghost.craft.txt")));
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = true;
            Save(rec);
            AssertCopiesAreCurrent(rec);
        }

        // ---- the check that no longer rebuilds the point list ----

        [Fact]
        public void SectionPointsEqual_AnswersAsTheRebuiltListDoes()
        {
            var pool = new List<TrajectoryPoint> { Point(1), Point(2), Point(3) };
            int equal = 0;
            for (int round = 0; round < 3000; round++)
            {
                var tracks = new List<TrackSection>();
                for (int t = random.Next(4); t > 0; t--)
                {
                    List<TrajectoryPoint> frames = random.Next(6) == 0 ? null : new List<TrajectoryPoint>();
                    for (int i = frames == null ? 0 : random.Next(4); i > 0; i--)
                        frames.Add(pool[random.Next(pool.Count)]);
                    tracks.Add(new TrackSection { frames = frames });
                }
                var rebuilt = new List<TrajectoryPoint>();
                TrajectoryTextSidecarCodec.RebuildPointsFromTrackSections(tracks, rebuilt);
                Assert.True(TrajectoryTextSidecarCodec.SectionPointsEqual(tracks, rebuilt));

                var other = new List<TrajectoryPoint>(rebuilt);
                if (other.Count > 0 && random.Next(2) == 0) other.RemoveAt(random.Next(other.Count));
                if (random.Next(2) == 0) other.Insert(random.Next(other.Count + 1), pool[random.Next(pool.Count)]);
                bool same = other.Count == rebuilt.Count
                    && !other.Where((p, i) => !TrajectoryPointTextCache.SameText(p, rebuilt[i])).Any();
                if (same) equal++;
                Assert.Equal(same, TrajectoryTextSidecarCodec.SectionPointsEqual(tracks, other));
            }
            Assert.InRange(equal, 100, 2900);
            Assert.False(TrajectoryTextSidecarCodec.SectionPointsEqual(new List<TrackSection>(), null));
        }
    }
}
