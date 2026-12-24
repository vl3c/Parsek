using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// PSK0 format 2 (design-recorder-format-step.md 5, 10.2): the lossless contract against the
    /// v1 writer and reader over generator and committed recordings, the two flat-list rules,
    /// every integrity reason of 5.3 from a crafted file, the body cap, the dispatch, the frozen
    /// rebuild source gate (R-5) and a report-only performance cell.
    /// </summary>
    [Collection("Sequential")]
    public class TrajectorySidecarV2Tests : IDisposable
    {
        internal const string PlaytestDirEnvVar = "PARSEK_RECORDER_FORMAT_PREC_DIR";

        private readonly string tempDir;
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();

        public TrajectorySidecarV2Tests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            SaveFormat.ResetForTesting();

            tempDir = Path.Combine(Path.GetTempPath(), "parsek-trajectory-v2-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            SaveFormat.ResetForTesting();
            try
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
            }
        }

        // ------------------------------------------------------------------ fixtures

        public static IEnumerable<object[]> GeneratorCaseNames()
        {
            foreach (string name in new[]
            {
                "storage-atmospheric", "storage-orbital-checkpoint", "storage-mixed-background",
                "storage-optimizer-seed", "looped-interplanetary", "moho-direct-landing", "relative-loop-anchor",
                "relative-loop-anchor-track", "debris-parent", "debris-child", "debris-loop-parent",
                "synthetic-flat-events", "synthetic-relative-rule-b", "synthetic-relative-with-tail",
                "synthetic-section-authoritative", "synthetic-special-values",
            })
            {
                yield return new object[] { name };
            }
        }

        internal static Recording BuildCase(string name)
        {
            switch (name)
            {
                case "storage-atmospheric":
                    return RecordingStorageFixtures.MaterializeTrajectory(RecordingStorageFixtures.AtmosphericActiveMultiSection().Builder);
                case "storage-orbital-checkpoint":
                    return RecordingStorageFixtures.MaterializeTrajectory(RecordingStorageFixtures.OrbitalCheckpointTransition().Builder);
                case "storage-mixed-background":
                    return RecordingStorageFixtures.MaterializeTrajectory(RecordingStorageFixtures.MixedActiveBackground().Builder);
                case "storage-optimizer-seed":
                    return RecordingStorageFixtures.MaterializeTrajectory(RecordingStorageFixtures.OptimizerBoundarySeed().Builder);
                case "looped-interplanetary":
                    return RecordingStorageFixtures.MaterializeTrajectory(LoopedInterplanetaryFixture.BuildRecording());
                case "moho-direct-landing":
                    return RecordingStorageFixtures.MaterializeTrajectory(MohoDirectLandingFixture.BuildRecording());
                case "relative-loop-anchor":
                    return RecordingStorageFixtures.MaterializeTrajectory(RelativeLoopAnchorFixture.BuildRecording(50000.0));
                case "relative-loop-anchor-track":
                    return RecordingStorageFixtures.MaterializeTrajectory(RelativeLoopAnchorFixture.BuildAnchorTrackRecording(50000.0));
                case "debris-parent":
                    return DebrisFrameContractRecordingFixture.Create().Parent;
                case "debris-child":
                    return DebrisFrameContractRecordingFixture.Create().Debris;
                case "debris-loop-parent":
                    return DebrisFrameContractRecordingFixture.Create(loopAnchoredParent: true).Parent;
                case "synthetic-flat-events":
                    return BuildFlatWithEvents();
                case "synthetic-relative-rule-b":
                    return BuildRelativeRuleB(withTail: false);
                case "synthetic-relative-with-tail":
                    return BuildRelativeRuleB(withTail: true);
                case "synthetic-section-authoritative":
                    return BuildSectionAuthoritative();
                case "synthetic-special-values":
                    return BuildSpecialValues();
                default:
                    throw new ArgumentException(name);
            }
        }

        private static TrajectoryPoint Pt(double ut, double lat, double lon, double alt, string body = "Kerbin")
        {
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = lat,
                longitude = lon,
                altitude = alt,
                rotation = new Quaternion(0.1f, 0.2f, 0.3f, 0.9f),
                velocity = new Vector3(1f, (float)(alt / 10.0), 3f),
                bodyName = body,
                funds = 5000.0,
                science = 2f,
                reputation = 3f,
                recordedGroundClearance = double.NaN,
                flags = 0
            };
        }

        private static OrbitSegment Seg(double start, double end, bool predicted)
        {
            return new OrbitSegment
            {
                startUT = start,
                endUT = end,
                inclination = 28.5,
                eccentricity = 0.01,
                semiMajorAxis = 700000,
                longitudeOfAscendingNode = 90,
                argumentOfPeriapsis = 45,
                meanAnomalyAtEpoch = 0.2,
                epoch = start,
                bodyName = "Kerbin",
                isPredicted = predicted,
                orbitalFrameRotation = new Quaternion(0.1f, 0.2f, 0.3f, 0.9f),
                angularVelocity = new Vector3(0.4f, 0.5f, 0.6f)
            };
        }

        private static Recording NewRecording(string id)
        {
            return new Recording
            {
                RecordingId = id,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration
            };
        }

        private static Recording BuildFlatWithEvents()
        {
            Recording rec = NewRecording("c0de0000000000000000000000000001");
            for (int i = 0; i < 60; i++)
            {
                var p = Pt(100 + i * 0.5, -0.1 + i * 1e-4, -74.5 + i * 2e-4, 100 + i * i);
                p.funds = 1000 + (i / 10);
                p.science = i < 30 ? 1.5f : 2.5f;
                p.reputation = 0.25f * (i % 3);
                p.recordedGroundClearance = i < 5 ? 1.25 * i : double.NaN;
                p.flags = (byte)(i == 17 ? 1 : 0);
                p.bodyName = i < 50 ? "Kerbin" : "Mun";
                rec.Points.Add(p);
            }
            rec.OrbitSegments.Add(Seg(130, 400, predicted: false));
            rec.OrbitSegments.Add(Seg(400, 900, predicted: true));
            rec.PartEvents.Add(new PartEvent { ut = 101, partPersistentId = 100000, eventType = (PartEventType)3, partName = "liquidEngine", value = 0.5f, moduleIndex = 1 });
            rec.PartEvents.Add(new PartEvent { ut = 102, partPersistentId = 101111, eventType = (PartEventType)1, partName = "decoupler", value = 0f, moduleIndex = 0 });
            rec.FlagEvents.Add(new FlagEvent
            {
                ut = 110, flagSiteName = "Site", placedBy = "Jeb", plaqueText = "hello", flagURL = "Squad/Flags/default",
                latitude = -0.1, longitude = -74.5, altitude = 70, rotX = 0f, rotY = 0.5f, rotZ = 0f, rotW = 0.86f, bodyName = "Kerbin"
            });
            rec.SegmentEvents.Add(new SegmentEvent { ut = 105, type = (SegmentEventType)1, details = "stage" });
            rec.SegmentEvents.Add(new SegmentEvent { ut = 106, type = (SegmentEventType)2, details = null });
            return rec;
        }

        private static Recording BuildRelativeRuleB(bool withTail)
        {
            Recording rec = NewRecording(withTail ? "c0de0000000000000000000000000003" : "c0de0000000000000000000000000002");
            var absA = new List<TrajectoryPoint> { Pt(0, 1, 2, 100), Pt(1, 1.1, 2.1, 110), Pt(2, 1.2, 2.2, 120) };
            var relFrames = new List<TrajectoryPoint> { Pt(2, 5, 6, 7), Pt(3, 6, 7, 8), Pt(4, 7, 8, 9) };
            var relBodyFixed = new List<TrajectoryPoint> { Pt(2, 1.2, 2.2, 120), Pt(3, 1.3, 2.3, 130), Pt(4, 1.4, 2.4, 140) };
            var absB = new List<TrajectoryPoint> { Pt(4, 1.4, 2.4, 140), Pt(5, 1.5, 2.5, 150) };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric, referenceFrame = ReferenceFrame.Absolute,
                startUT = 0, endUT = 2, frames = absA, bodyFixedFrames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment>(), sampleRateHz = 50f, minAltitude = float.NaN, maxAltitude = float.NaN
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric, referenceFrame = ReferenceFrame.Relative,
                startUT = 2, endUT = 4, anchorVesselId = 777, anchorRecordingId = "c0de00000000000000000000000000aa",
                frames = relFrames, bodyFixedFrames = relBodyFixed, checkpoints = new List<OrbitSegment>(),
                sampleRateHz = 50f, source = TrackSectionSource.Background, boundaryDiscontinuityMeters = 0.5f
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric, referenceFrame = ReferenceFrame.Absolute,
                startUT = 4, endUT = 5, frames = absB, bodyFixedFrames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment>(), isBoundarySeam = true
            });
            // The flat list is the body-fixed view (boundary copies once), so it differs from
            // the frames rebuild (anchor-local metres for the Relative span) and the recording
            // is not section-authoritative.
            rec.Points.AddRange(absA);
            rec.Points.Add(relBodyFixed[1]);
            rec.Points.Add(relBodyFixed[2]);
            rec.Points.Add(absB[1]);
            if (withTail)
            {
                rec.Points.Add(Pt(8, 1.8, 2.8, 180));
                rec.Points.Add(Pt(9, 1.9, 2.9, 190));
                rec.OrbitSegments.Add(Seg(9, 500, predicted: true));
            }
            return rec;
        }

        private static Recording BuildSectionAuthoritative()
        {
            Recording rec = NewRecording("c0de0000000000000000000000000004");
            var absA = new List<TrajectoryPoint> { Pt(0, 1, 2, 100), Pt(1, 1.1, 2.1, 110) };
            var absB = new List<TrajectoryPoint> { Pt(1, 1.1, 2.1, 110), Pt(2, 1.2, 2.2, 120) };
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, startUT = 0, endUT = 1, frames = absA,
                bodyFixedFrames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>()
            });
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, startUT = 1, endUT = 2, frames = absB,
                bodyFixedFrames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>()
            });
            rec.Points.Add(absA[0]);
            rec.Points.Add(absA[1]);
            rec.Points.Add(absB[1]);
            return rec;
        }

        private static Recording BuildSpecialValues()
        {
            Recording rec = NewRecording("c0de0000000000000000000000000005");
            double[] specials = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -0.0, double.Epsilon, BitConverter.Int64BitsToDouble(0x7FF0000000000077L) };
            for (int i = 0; i < 12; i++)
            {
                var p = Pt(10 + i, specials[i % specials.Length], -0.0, specials[(i + 1) % specials.Length]);
                p.rotation = new Quaternion(-0f, float.NaN, float.Epsilon, float.NegativeInfinity);
                p.velocity = new Vector3(float.PositiveInfinity, -0f, 1e-45f);
                p.recordedGroundClearance = specials[(i + 2) % specials.Length];
                p.flags = (byte)(255 - i);
                rec.Points.Add(p);
            }
            return rec;
        }

        // ------------------------------------------------------------------ write / read helpers

        private string WriteAt(Recording rec, int formatVersion, string suffix)
        {
            string path = Path.Combine(tempDir, (rec.RecordingId ?? "rec") + suffix + ".prec");
            rec.RecordingFormatVersion = formatVersion;
            TrajectorySidecarBinary.Write(path, rec, sidecarEpoch: 3);
            return path;
        }

        private static Recording ReadV1(string path)
        {
            Assert.True(TrajectorySidecarBinary.TryProbe(path, out TrajectorySidecarProbe probe));
            Assert.True(probe.Supported, probe.FailureReason);
            Assert.Equal(1, probe.FormatVersion);
            var rec = new Recording();
            TrajectorySidecarBinary.Read(path, rec, probe);
            return rec;
        }

        private static Recording ReadV2(string path)
        {
            Assert.True(TrajectorySidecarBinary.TryProbe(path, out TrajectorySidecarProbe probe));
            Assert.Equal(TrajectorySidecarV2.FormatVersion, probe.FormatVersion);
            var rec = new Recording();
            TrajectorySidecarBinary.Read(path, rec, probe);
            return rec;
        }

        private static byte ReadV1FlagByte(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream, Encoding.UTF8))
            {
                TrajectorySidecarBinary.SkipHeader(reader);
                return reader.ReadByte();
            }
        }

        private static TrajectorySidecarV2.V2Header ReadV2Header(string path)
        {
            return TrajectorySidecarV2.ParseHeader(File.ReadAllBytes(path), TrajectorySidecarV2.MaxBodyBytes);
        }

        private static int ReadStoredFlatPointCount(string path)
        {
            byte[] file = File.ReadAllBytes(path);
            var header = TrajectorySidecarV2.ParseHeader(file, TrajectorySidecarV2.MaxBodyBytes);
            byte[] body = TrajectorySidecarV2.InflateAndVerify(file, header);
            using (var reader = new BinaryReader(new MemoryStream(body), Encoding.UTF8))
            {
                TrajectorySidecarBinary.ReadStringTable(reader);
                return reader.ReadInt32();
            }
        }

        // ------------------------------------------------------------------ equality

        internal static void AssertPointListsBitEqual(List<TrajectoryPoint> expected, List<TrajectoryPoint> actual, string what)
        {
            Assert.True(expected.Count == actual.Count, what + " count " + expected.Count + " != " + actual.Count);
            for (int i = 0; i < expected.Count; i++)
                Assert.True(TrajectorySidecarV2.PointBitsEqual(expected[i], actual[i]), what + " point " + i + " differs");
        }

        private static ulong Bits(double d) => TrajectoryColumnCodec.DoubleToBits(d);
        private static uint Bits(float f) => TrajectoryColumnCodec.SingleToBits(f);

        internal static bool OrbitBitsEqual(OrbitSegment a, OrbitSegment b)
        {
            return Bits(a.startUT) == Bits(b.startUT) && Bits(a.endUT) == Bits(b.endUT)
                && Bits(a.inclination) == Bits(b.inclination) && Bits(a.eccentricity) == Bits(b.eccentricity)
                && Bits(a.semiMajorAxis) == Bits(b.semiMajorAxis)
                && Bits(a.longitudeOfAscendingNode) == Bits(b.longitudeOfAscendingNode)
                && Bits(a.argumentOfPeriapsis) == Bits(b.argumentOfPeriapsis)
                && Bits(a.meanAnomalyAtEpoch) == Bits(b.meanAnomalyAtEpoch) && Bits(a.epoch) == Bits(b.epoch)
                && string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal) && a.isPredicted == b.isPredicted
                && Bits(a.orbitalFrameRotation.x) == Bits(b.orbitalFrameRotation.x)
                && Bits(a.orbitalFrameRotation.y) == Bits(b.orbitalFrameRotation.y)
                && Bits(a.orbitalFrameRotation.z) == Bits(b.orbitalFrameRotation.z)
                && Bits(a.orbitalFrameRotation.w) == Bits(b.orbitalFrameRotation.w)
                && Bits(a.angularVelocity.x) == Bits(b.angularVelocity.x)
                && Bits(a.angularVelocity.y) == Bits(b.angularVelocity.y)
                && Bits(a.angularVelocity.z) == Bits(b.angularVelocity.z);
        }

        private static void AssertOrbitListsBitEqual(List<OrbitSegment> expected, List<OrbitSegment> actual, string what)
        {
            Assert.True(expected.Count == actual.Count, what + " count " + expected.Count + " != " + actual.Count);
            for (int i = 0; i < expected.Count; i++)
                Assert.True(OrbitBitsEqual(expected[i], actual[i]), what + " row " + i + " differs");
        }

        /// <summary>Every list a trajectory sidecar carries, compared bit for bit.</summary>
        internal static void AssertSameTrajectory(Recording expected, Recording actual)
        {
            AssertPointListsBitEqual(expected.Points, actual.Points, "flat points");
            AssertOrbitListsBitEqual(expected.OrbitSegments, actual.OrbitSegments, "flat orbits");

            Assert.Equal(expected.PartEvents.Count, actual.PartEvents.Count);
            for (int i = 0; i < expected.PartEvents.Count; i++)
            {
                PartEvent a = expected.PartEvents[i], b = actual.PartEvents[i];
                Assert.True(Bits(a.ut) == Bits(b.ut) && a.partPersistentId == b.partPersistentId && a.eventType == b.eventType
                    && a.partName == b.partName && Bits(a.value) == Bits(b.value) && a.moduleIndex == b.moduleIndex,
                    "part event " + i + " differs");
            }

            Assert.Equal(expected.FlagEvents.Count, actual.FlagEvents.Count);
            for (int i = 0; i < expected.FlagEvents.Count; i++)
            {
                FlagEvent a = expected.FlagEvents[i], b = actual.FlagEvents[i];
                Assert.True(Bits(a.ut) == Bits(b.ut) && a.flagSiteName == b.flagSiteName && a.placedBy == b.placedBy
                    && a.plaqueText == b.plaqueText && a.flagURL == b.flagURL && Bits(a.latitude) == Bits(b.latitude)
                    && Bits(a.longitude) == Bits(b.longitude) && Bits(a.altitude) == Bits(b.altitude)
                    && Bits(a.rotX) == Bits(b.rotX) && Bits(a.rotY) == Bits(b.rotY) && Bits(a.rotZ) == Bits(b.rotZ)
                    && Bits(a.rotW) == Bits(b.rotW) && a.bodyName == b.bodyName, "flag event " + i + " differs");
            }

            Assert.Equal(expected.SegmentEvents.Count, actual.SegmentEvents.Count);
            for (int i = 0; i < expected.SegmentEvents.Count; i++)
            {
                SegmentEvent a = expected.SegmentEvents[i], b = actual.SegmentEvents[i];
                Assert.True(Bits(a.ut) == Bits(b.ut) && a.type == b.type && a.details == b.details, "segment event " + i + " differs");
            }

            Assert.Equal(expected.TrackSections.Count, actual.TrackSections.Count);
            for (int i = 0; i < expected.TrackSections.Count; i++)
            {
                TrackSection a = expected.TrackSections[i], b = actual.TrackSections[i];
                Assert.True(a.environment == b.environment && a.referenceFrame == b.referenceFrame
                    && Bits(a.startUT) == Bits(b.startUT) && Bits(a.endUT) == Bits(b.endUT)
                    && a.anchorVesselId == b.anchorVesselId && a.anchorRecordingId == b.anchorRecordingId
                    && Bits(a.sampleRateHz) == Bits(b.sampleRateHz) && a.source == b.source
                    && Bits(a.boundaryDiscontinuityMeters) == Bits(b.boundaryDiscontinuityMeters)
                    && Bits(a.minAltitude) == Bits(b.minAltitude) && Bits(a.maxAltitude) == Bits(b.maxAltitude)
                    && a.isBoundarySeam == b.isBoundarySeam, "section header " + i + " differs");
                AssertPointListsBitEqual(a.frames, b.frames, "section " + i + " frames");
                AssertPointListsBitEqual(a.bodyFixedFrames, b.bodyFixedFrames, "section " + i + " bodyFixedFrames");
                AssertOrbitListsBitEqual(a.checkpoints, b.checkpoints, "section " + i + " checkpoints");
            }
        }

        // ------------------------------------------------------------------ the lossless contract

        [Theory]
        [MemberData(nameof(GeneratorCaseNames))]
        public void LosslessContract_GeneratorRecording_V2ReadsAsV1Reads(string caseName)
        {
            Recording rec = BuildCase(caseName);
            string v1 = WriteAt(rec, 1, "-v1");
            string v2 = WriteAt(rec, TrajectorySidecarV2.FormatVersion, "-v2");

            Recording fromV1 = ReadV1(v1);
            Recording fromV2 = ReadV2(v2);
            AssertSameTrajectory(fromV1, fromV2);
            Assert.Equal(TrajectorySidecarV2.FormatVersion, fromV2.RecordingFormatVersion);

            // Rule A: bit 0 exactly when v1 sets its section-authoritative flag.
            byte v1Flag = ReadV1FlagByte(v1);
            var header = ReadV2Header(v2);
            Assert.Equal(v1Flag & 1, header.Flags & TrajectorySidecarV2.HeaderFlagSectionAuthoritative);
        }

        [Fact]
        public void RuleA_SectionAuthoritative_IsCarriedAndElidesBothFlatLists()
        {
            Recording rec = BuildSectionAuthoritative();
            Assert.True(TrajectoryTextSidecarCodec.ShouldWriteSectionAuthoritativeTrajectory(rec));
            string v2 = WriteAt(rec, TrajectorySidecarV2.FormatVersion, "");
            var header = ReadV2Header(v2);
            Assert.Equal(TrajectorySidecarV2.HeaderFlagSectionAuthoritative, header.Flags);
            Assert.Equal(0, ReadStoredFlatPointCount(v2));
            Recording back = ReadV2(v2);
            Assert.Equal(3, back.Points.Count); // the boundary duplicate is deduped by the rebuild
        }

        [Fact]
        public void RuleB_SetOnlyWhenTheBodyFixedRebuildIsExact()
        {
            Recording exact = BuildRelativeRuleB(withTail: false);
            string path = WriteAt(exact, TrajectorySidecarV2.FormatVersion, "");
            Assert.Equal(TrajectorySidecarV2.HeaderFlagFlatFromBodyFixedPrimary, ReadV2Header(path).Flags);
            Assert.Equal(0, ReadStoredFlatPointCount(path));

            // A flat tail past the sections makes the v1 list longer than the rebuild.
            Recording tail = BuildRelativeRuleB(withTail: true);
            string tailPath = WriteAt(tail, TrajectorySidecarV2.FormatVersion, "");
            Assert.Equal(0, ReadV2Header(tailPath).Flags);
            Assert.Equal(TrajectoryTextSidecarCodec.GetFlatFallbackPointsForWrite(tail).Count, ReadStoredFlatPointCount(tailPath));

            // No Relative section: never rule B, even when the flat list equals the frames.
            Recording flat = BuildFlatWithEvents();
            Assert.Equal(0, ReadV2Header(WriteAt(flat, TrajectorySidecarV2.FormatVersion, "")).Flags);
        }

        [Fact]
        public void RuleB_OneClearanceBitDifference_KeepsTheList()
        {
            Recording rec = BuildRelativeRuleB(withTail: false);
            List<TrajectoryPoint> flat = TrajectoryTextSidecarCodec.GetFlatFallbackPointsForWrite(rec);
            Assert.True(TrajectorySidecarV2.FlatListMatchesBodyFixedPrimaryRebuild(rec.TrackSections, flat));

            // The v1 dedupe (==) ignores clearance and flags; rule B must not.
            var differing = new List<TrajectoryPoint>(flat);
            TrajectoryPoint p = differing[3];
            p.recordedGroundClearance = TrajectoryColumnCodec.BitsToDouble(TrajectoryColumnCodec.DoubleToBits(p.recordedGroundClearance) ^ 1UL);
            differing[3] = p;
            Assert.False(TrajectorySidecarV2.FlatListMatchesBodyFixedPrimaryRebuild(rec.TrackSections, differing));

            var differingFlags = new List<TrajectoryPoint>(flat);
            TrajectoryPoint q = differingFlags[0];
            q.flags = 1;
            differingFlags[0] = q;
            Assert.False(TrajectorySidecarV2.FlatListMatchesBodyFixedPrimaryRebuild(rec.TrackSections, differingFlags));
        }

        [Fact]
        public void PointBitsEqual_ComparesEveryFieldByBitPattern()
        {
            TrajectoryPoint a = Pt(1, 2, 3, 4);
            Assert.True(TrajectorySidecarV2.PointBitsEqual(a, a));

            var mutations = new List<Func<TrajectoryPoint, TrajectoryPoint>>
            {
                p => { p.ut = -0.0; return p; },
                p => { p.latitude = 2.0000000000000004; return p; },
                p => { p.longitude = 4; return p; },
                p => { p.altitude = 5; return p; },
                p => { p.rotation.x = 0.5f; return p; },
                p => { p.rotation.y = 0.5f; return p; },
                p => { p.rotation.z = 0.5f; return p; },
                p => { p.rotation.w = 0.5f; return p; },
                p => { p.velocity.x = 9f; return p; },
                p => { p.velocity.y = 9f; return p; },
                p => { p.velocity.z = 9f; return p; },
                p => { p.bodyName = "Mun"; return p; },
                p => { p.funds = 5001; return p; },
                p => { p.science = 2.5f; return p; },
                p => { p.reputation = 3.5f; return p; },
                p => { p.recordedGroundClearance = TrajectoryColumnCodec.BitsToDouble(0x7FF8000000000001UL); return p; },
                p => { p.flags = 4; return p; },
            };
            foreach (var mutate in mutations)
                Assert.False(TrajectorySidecarV2.PointBitsEqual(a, mutate(a)));

            TrajectoryPoint zero = Pt(0, 0, 0, 0);
            TrajectoryPoint negZero = zero;
            negZero.latitude = -0.0;
            Assert.False(TrajectorySidecarV2.PointBitsEqual(zero, negZero));
            Assert.True(TrajectorySidecarV2.PointBitsEqual(zero, zero)); // NaN clearance equals itself
        }

        // ------------------------------------------------------------------ committed real files

        internal static IEnumerable<string> CommittedPrecFiles()
        {
            string root = OptimizerRepeatPassSweepTests.RepoRoot();
            foreach (string dir in new[]
            {
                Path.Combine(root, "Source", "Parsek.Tests", "Fixtures"),
                Path.Combine(root, "harness", "fixtures", "saves"),
            })
            {
                if (!Directory.Exists(dir))
                    continue;
                foreach (string f in Directory.GetFiles(dir, "*.prec", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
                    yield return f;
            }
        }

        internal sealed class LosslessTally
        {
            public int Files;
            public int Unsupported;
            public long OriginalBytes;
            public long V1RewriteBytes;
            public long V2Bytes;
            public int RuleA;
            public int RuleB;
            public readonly List<string> Failures = new List<string>();
        }

        /// <summary>Reads a real v1 file, writes it as v1 and as v2 from memory, and checks that
        /// both read back to the same lists, and to what the original file read as.</summary>
        private LosslessTally RunLosslessOverFiles(IEnumerable<string> files)
        {
            string scratch = MemoryDiskScratch() ?? tempDir;
            try { return RunLosslessOverFiles(files, scratch); }
            finally { if (scratch != tempDir) Directory.Delete(scratch, true); }
        }

        /// <summary>A scratch folder on Linux's memory disk, or null. Production flushes every write
        /// to the device, which is 960 waits for the disk here: 12 to 19 s on a PC whose disk
        /// is busy, 3 s without them. Each file is deleted before the next is written.</summary>
        private static string MemoryDiskScratch()
        {
            if (!Directory.Exists("/dev/shm")) return null;
            string dir = "/dev/shm/parsek-trajectory-v2-tests-" + Guid.NewGuid().ToString("N");
            try { return Directory.CreateDirectory(dir).FullName; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        private static LosslessTally RunLosslessOverFiles(IEnumerable<string> files, string scratch)
        {
            var tally = new LosslessTally();
            foreach (string file in files)
            {
                if (!TrajectorySidecarBinary.TryProbe(file, out TrajectorySidecarProbe probe) || !probe.Supported)
                {
                    tally.Unsupported++;
                    continue;
                }

                tally.Files++;
                var original = new Recording();
                TrajectorySidecarBinary.Read(file, original, probe);
                string name = Path.GetFileNameWithoutExtension(file) + "-" + tally.Files;
                string v1 = Path.Combine(scratch, name + "-v1.prec");
                string v2 = Path.Combine(scratch, name + "-v2.prec");
                original.RecordingFormatVersion = 1;
                TrajectorySidecarBinary.Write(v1, original, 1);
                original.RecordingFormatVersion = TrajectorySidecarV2.FormatVersion;
                TrajectorySidecarBinary.Write(v2, original, 1);

                tally.OriginalBytes += new FileInfo(file).Length;
                tally.V1RewriteBytes += new FileInfo(v1).Length;
                tally.V2Bytes += new FileInfo(v2).Length;
                byte flags = ReadV2Header(v2).Flags;
                if ((flags & TrajectorySidecarV2.HeaderFlagSectionAuthoritative) != 0) tally.RuleA++;
                if ((flags & TrajectorySidecarV2.HeaderFlagFlatFromBodyFixedPrimary) != 0) tally.RuleB++;

                try
                {
                    Recording fromV1 = ReadV1(v1);
                    Recording fromV2 = ReadV2(v2);
                    AssertSameTrajectory(fromV1, fromV2);
                    var reread = new Recording();
                    TrajectorySidecarBinary.Read(file, reread, probe);
                    AssertSameTrajectory(reread, fromV2);
                    Assert.Equal(ReadV1FlagByte(v1) & 1, flags & TrajectorySidecarV2.HeaderFlagSectionAuthoritative);
                }
                catch (Exception ex)
                {
                    tally.Failures.Add(file + ": " + ex.Message);
                }
                File.Delete(v1);
                File.Delete(v2);
            }
            return tally;
        }

        private void Report(string label, LosslessTally t)
        {
            string line = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[TrajectorySidecarV2Tests] {0}: files={1} unsupported={2} originalBytes={3} v1RewriteBytes={4} " +
                "v2Bytes={5} v2/original={6:F1}% ruleA={7} ruleB={8} failures={9}",
                label, t.Files, t.Unsupported, t.OriginalBytes, t.V1RewriteBytes, t.V2Bytes,
                t.OriginalBytes > 0 ? 100.0 * t.V2Bytes / t.OriginalBytes : 0.0, t.RuleA, t.RuleB, t.Failures.Count);
            output.WriteLine(line);
            Console.WriteLine(line);
        }

        [Fact]
        public void LosslessContract_EveryCommittedFixturePrec_V2ReadsAsV1Reads()
        {
            LosslessTally tally = RunLosslessOverFiles(FixtureCorpus.DistinctByContent(CommittedPrecFiles()));
            Report("committed fixtures (distinct files)", tally);
            Assert.True(tally.Files > 100, "expected the committed fixture .prec files, found " + tally.Files);
            Assert.True(tally.Failures.Count == 0, string.Join("\n", tally.Failures.Take(10)));
        }

        internal sealed class PlaytestDirFactAttribute : FactAttribute
        {
            public PlaytestDirFactAttribute()
            {
                string dir = Environment.GetEnvironmentVariable(PlaytestDirEnvVar);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                    Skip = "set " + PlaytestDirEnvVar + " to a directory of real .prec files (never committed)";
            }
        }

        [PlaytestDirFact]
        public void LosslessContract_PlaytestDirectory_V2ReadsAsV1Reads()
        {
            string dir = Environment.GetEnvironmentVariable(PlaytestDirEnvVar);
            LosslessTally tally = RunLosslessOverFiles(
                Directory.GetFiles(dir, "*.prec", SearchOption.TopDirectoryOnly).OrderBy(x => x, StringComparer.Ordinal));
            Report("playtest " + dir, tally);
            Assert.True(tally.Files > 0);
            Assert.True(tally.Failures.Count == 0, string.Join("\n", tally.Failures.Take(10)));
        }

        // ------------------------------------------------------------------ integrity

        private sealed class Crafted
        {
            public Recording Rec;
            public TrajectorySidecarV2.WritePlan Plan;
            public byte[] Body;
            public byte[] File;
            public int BodyOffset;
        }

        private Crafted CraftValid()
        {
            Recording rec = BuildFlatWithEvents();
            RecordingStore.EnsureCheckpointSectionsForTopLevelOrbitSegments(rec, markDirty: false, context: "test");
            var plan = TrajectorySidecarV2.PlanWrite(rec);
            byte[] body = TrajectorySidecarV2.EncodeBody(rec, plan);
            byte[] file = TrajectorySidecarV2.AssembleFile(3, rec.RecordingId, plan.HeaderFlags, body);
            return new Crafted
            {
                Rec = rec, Plan = plan, Body = body, File = file,
                BodyOffset = TrajectorySidecarV2.ParseHeader(file, TrajectorySidecarV2.MaxBodyBytes).BodyOffset
            };
        }

        private string ReadCraftedExpectingFailure(byte[] file, string expectedReason)
        {
            string path = Path.Combine(tempDir, "crafted-" + Guid.NewGuid().ToString("N") + ".prec");
            File.WriteAllBytes(path, file);
            var ex = Assert.Throws<InvalidDataException>(() => ReadV2(path));
            Assert.StartsWith(expectedReason + ":", ex.Message);
            return path;
        }

        private static void PutInt(byte[] file, int offset, int value) =>
            Array.Copy(BitConverter.GetBytes(value), 0, file, offset, 4);

        [Fact]
        public void Integrity_ValidCraftedFile_Reads()
        {
            Crafted c = CraftValid();
            string path = Path.Combine(tempDir, "valid.prec");
            File.WriteAllBytes(path, c.File);
            AssertSameTrajectory(ReadV1(WriteAt(BuildFlatWithEvents(), 1, "-ref")), ReadV2(path));
        }

        [Fact]
        public void Integrity_HeaderFlagsUnknown()
        {
            Crafted c = CraftValid();
            c.File[c.BodyOffset - 14] |= 0x04;
            ReadCraftedExpectingFailure(c.File, TrajectorySidecarV2.ReasonHeaderFlagsUnknown);
        }

        [Fact]
        public void Integrity_CodecUnsupported()
        {
            Crafted c = CraftValid();
            c.File[c.BodyOffset - 13] = 2;
            ReadCraftedExpectingFailure(c.File, TrajectorySidecarV2.ReasonCodecUnsupported);
        }

        [Fact]
        public void Integrity_LengthMismatch_ExtraByteMissingByteAndNonPositiveLengths()
        {
            Crafted c = CraftValid();
            ReadCraftedExpectingFailure(c.File.Concat(new byte[] { 0 }).ToArray(), TrajectorySidecarV2.ReasonLengthMismatch);
            ReadCraftedExpectingFailure(c.File.Take(c.File.Length - 1).ToArray(), TrajectorySidecarV2.ReasonLengthMismatch);

            byte[] zeroRaw = (byte[])c.File.Clone();
            PutInt(zeroRaw, c.BodyOffset - 12, 0);
            ReadCraftedExpectingFailure(zeroRaw, TrajectorySidecarV2.ReasonLengthMismatch);

            ReadCraftedExpectingFailure(c.File.Take(c.BodyOffset - 6).ToArray(), TrajectorySidecarV2.ReasonLengthMismatch);
        }

        [Fact]
        public void Integrity_BodyTooLarge_ReaderRejectsWithoutInflating()
        {
            Crafted c = CraftValid();
            PutInt(c.File, c.BodyOffset - 12, TrajectorySidecarV2.MaxBodyBytes + 1);
            ReadCraftedExpectingFailure(c.File, TrajectorySidecarV2.ReasonBodyTooLarge);

            Crafted atCap = CraftValid();
            PutInt(atCap.File, atCap.BodyOffset - 12, TrajectorySidecarV2.MaxBodyBytes);
            // At the cap the header passes; the stream then inflates short of it.
            ReadCraftedExpectingFailure(atCap.File, TrajectorySidecarV2.ReasonInflatedLengthMismatch);
        }

        [Fact]
        public void Integrity_InflateFailed()
        {
            Crafted c = CraftValid();
            for (int i = c.BodyOffset; i < c.File.Length; i++)
                c.File[i] = 0xFF;
            ReadCraftedExpectingFailure(c.File, TrajectorySidecarV2.ReasonInflateFailed);
        }

        [Fact]
        public void Integrity_InflatedLengthMismatch_ShortAndLong()
        {
            Crafted shortDecl = CraftValid();
            PutInt(shortDecl.File, shortDecl.BodyOffset - 12, shortDecl.Body.Length - 1);
            ReadCraftedExpectingFailure(shortDecl.File, TrajectorySidecarV2.ReasonInflatedLengthMismatch);

            Crafted longDecl = CraftValid();
            PutInt(longDecl.File, longDecl.BodyOffset - 12, longDecl.Body.Length + 1);
            ReadCraftedExpectingFailure(longDecl.File, TrajectorySidecarV2.ReasonInflatedLengthMismatch);
        }

        [Fact]
        public void Integrity_CrcMismatch_StoredCrcFlipped()
        {
            Crafted c = CraftValid();
            c.File[c.BodyOffset - 4] ^= 0x01;
            ReadCraftedExpectingFailure(c.File, TrajectorySidecarV2.ReasonCrcMismatch);
        }

        [Fact]
        public void Integrity_BitFlipThatStillParses_IsCaughtByTheCrc()
        {
            Crafted c = CraftValid();
            byte[] flipped = (byte[])c.Body.Clone();
            // Byte 5 is the first character of the first string-table entry ("Kerbin" ->
            // "Jerbin"): a changed value in a structure that still parses.
            Assert.Equal((byte)'K', flipped[5]);
            flipped[5] ^= 0x01;
            var probeBody = new RecordingTrajectoryPayload();
            TrajectorySidecarV2.ParseBody(flipped, probeBody); // still parses
            byte[] file = TrajectorySidecarV2.AssembleFile(3, c.Rec.RecordingId, c.Plan.HeaderFlags, flipped);
            int crcOffset = TrajectorySidecarV2.ParseHeader(file, TrajectorySidecarV2.MaxBodyBytes).BodyOffset - 4;
            Array.Copy(BitConverter.GetBytes(TrajectorySidecarV2.ComputeChecksum(c.Plan.HeaderFlags, c.Body)), 0, file, crcOffset, 4);
            ReadCraftedExpectingFailure(file, TrajectorySidecarV2.ReasonCrcMismatch);
        }

        [Fact]
        public void Integrity_HeaderFlagFlip_IsCaughtByTheCrc()
        {
            // The flags byte sits outside the body, so the CRC must cover it: a flipped
            // bit 0 or bit 1 on an otherwise valid file must not decode.
            foreach (byte bit in new byte[] { 0x01, 0x02 })
            {
                Crafted c = CraftValid();
                int flagsOffset = FindHeaderFlagsOffset(c);
                c.File[flagsOffset] ^= bit;
                ReadCraftedExpectingFailure(c.File, TrajectorySidecarV2.ReasonCrcMismatch);
            }
        }

        private static int FindHeaderFlagsOffset(Crafted c)
        {
            // flags, codec (1), raw length (4), stored length (4), crc (4), then the body.
            int offset = c.BodyOffset - 14;
            Assert.Equal(c.Plan.HeaderFlags, c.File[offset]);
            Assert.Equal(TrajectorySidecarV2.CodecDeflate, c.File[offset + 1]);
            return offset;
        }

        [Fact]
        public void Integrity_TruncatedBody_And_TrailingBytes()
        {
            Crafted c = CraftValid();
            byte[] truncated = c.Body.Take(c.Body.Length - 3).ToArray();
            ReadCraftedExpectingFailure(
                TrajectorySidecarV2.AssembleFile(3, c.Rec.RecordingId, c.Plan.HeaderFlags, truncated),
                TrajectorySidecarV2.ReasonTruncatedBody);

            byte[] trailing = c.Body.Concat(new byte[] { 0 }).ToArray();
            ReadCraftedExpectingFailure(
                TrajectorySidecarV2.AssembleFile(3, c.Rec.RecordingId, c.Plan.HeaderFlags, trailing),
                TrajectorySidecarV2.ReasonTrailingBytes);
        }

        [Fact]
        public void Integrity_BoundedCount_StringTableCountOverBody()
        {
            Crafted c = CraftValid();
            byte[] body = (byte[])c.Body.Clone();
            PutInt(body, 0, 1_000_000);
            string path = Path.Combine(tempDir, "bounded.prec");
            File.WriteAllBytes(path, TrajectorySidecarV2.AssembleFile(3, c.Rec.RecordingId, c.Plan.HeaderFlags, body));
            var ex = Assert.Throws<InvalidDataException>(() => ReadV2(path));
            Assert.Contains("string-table count", ex.Message);
        }

        [Fact]
        public void Integrity_HeaderFlagsInvalid_EveryWriterImpossibleCombination()
        {
            // Both rules.
            Recording rule = BuildRelativeRuleB(withTail: false);
            var plan = TrajectorySidecarV2.PlanWrite(rule);
            Assert.True(plan.FlatFromBodyFixedPrimary);
            byte[] ruleBody = TrajectorySidecarV2.EncodeBody(rule, plan);
            ReadCraftedExpectingFailure(
                TrajectorySidecarV2.AssembleFile(3, rule.RecordingId, 0x03, ruleBody),
                TrajectorySidecarV2.ReasonHeaderFlagsInvalid);

            // Rule B with no Relative section (rebuild unavailable): the flat list is empty
            // because the body was written for a section-authoritative recording.
            Recording sa = BuildSectionAuthoritative();
            var saPlan = TrajectorySidecarV2.PlanWrite(sa);
            byte[] saBody = TrajectorySidecarV2.EncodeBody(sa, saPlan);
            ReadCraftedExpectingFailure(
                TrajectorySidecarV2.AssembleFile(3, sa.RecordingId, TrajectorySidecarV2.HeaderFlagFlatFromBodyFixedPrimary, saBody),
                TrajectorySidecarV2.ReasonHeaderFlagsInvalid);

            // A rebuild rule over a body that stores the flat list.
            Crafted c = CraftValid();
            ReadCraftedExpectingFailure(
                TrajectorySidecarV2.AssembleFile(3, c.Rec.RecordingId, TrajectorySidecarV2.HeaderFlagSectionAuthoritative, c.Body),
                TrajectorySidecarV2.ReasonHeaderFlagsInvalid);
            ReadCraftedExpectingFailure(
                TrajectorySidecarV2.AssembleFile(3, c.Rec.RecordingId, TrajectorySidecarV2.HeaderFlagFlatFromBodyFixedPrimary, c.Body),
                TrajectorySidecarV2.ReasonHeaderFlagsInvalid);
        }

        [Fact]
        public void Integrity_ReasonsReachTheSaveTimePayloadValidation()
        {
            Crafted c = CraftValid();
            c.File[c.BodyOffset - 4] ^= 0x10;
            string path = Path.Combine(tempDir, "validate.prec");
            File.WriteAllBytes(path, c.File);
            Assert.True(TrajectorySidecarBinary.TryProbe(path, out TrajectorySidecarProbe probe));
            probe.Supported = true; // the build that reads format 2
            Assert.False(TrajectorySidecarBinary.TryValidatePayload(path, probe, out string reason));
            Assert.Contains(TrajectorySidecarV2.ReasonCrcMismatch, reason);
        }

        // ------------------------------------------------------------------ the cap

        [Fact]
        public void Writer_BodyOverTheCap_IsRefusedAndThePreviousFileKept()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            Recording rec = BuildFlatWithEvents();
            string path = WriteAt(rec, 1, "");
            byte[] before = File.ReadAllBytes(path);

            Assert.Throws<InvalidOperationException>(() => TrajectorySidecarV2.Write(path, rec, 4, maxBodyBytes: 64));
            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.Contains(logLines, l => l.Contains("[ERROR]") && l.Contains("[RecordingStore]") && l.Contains("refused body="));
            Assert.Equal(32 * 1024 * 1024, TrajectorySidecarV2.MaxBodyBytes);
        }

        // ------------------------------------------------------------------ dispatch

        [Fact]
        public void Dispatch_WriterFollowsTheRecordingsOwnFormatNumber()
        {
            Recording rec = BuildFlatWithEvents();
            string v1 = WriteAt(rec, 1, "-v1");
            string v2 = WriteAt(rec, 2, "-v2");
            Assert.True(TrajectorySidecarBinary.TryProbe(v1, out TrajectorySidecarProbe p1));
            Assert.Equal(1, p1.FormatVersion);
            Assert.True(TrajectorySidecarBinary.TryProbe(v2, out TrajectorySidecarProbe p2));
            Assert.Equal(2, p2.FormatVersion);
            Assert.True(new FileInfo(v2).Length < new FileInfo(v1).Length);
        }

        [Fact]
        public void Dispatch_ThisBuildReadsFormat2_AndRejectsAFormat3FileAsNewer()
        {
            // Current is 2 since build step 3 (the bump): a header-2 file reads; a header-3 file is
            // the newer format the gates refuse before any byte of its body is read.
            Assert.Equal(2, RecordingStore.CurrentRecordingFormatVersion);
            Assert.Equal(2, SaveFormat.TrajectoryBinary.Current);
            Recording rec = BuildFlatWithEvents();
            string v2 = WriteAt(rec, 2, "");
            Assert.True(TrajectorySidecarBinary.TryProbe(v2, out TrajectorySidecarProbe current));
            Assert.True(current.Supported, current.FailureReason);
            Assert.Equal(SaveFormatClass.Current, SaveFormat.TrajectoryBinary.Classify(2));
            Assert.True(RecordingSidecarStore.LoadTrajectorySidecarForTesting(v2, new Recording { RecordingFormatVersion = 2 }));

            // The same file stamped 3 in its header (the int after the 4-byte magic).
            byte[] bytes = File.ReadAllBytes(v2);
            byte[] three = BitConverter.GetBytes(3);
            Array.Copy(three, 0, bytes, 4, 4);
            string v3 = v2 + ".v3";
            File.WriteAllBytes(v3, bytes);
            Assert.True(TrajectorySidecarBinary.TryProbe(v3, out TrajectorySidecarProbe probe));
            Assert.True(probe.Success);
            Assert.Equal(3, probe.FormatVersion);
            Assert.False(probe.Supported);
            Assert.Equal(TrajectorySidecarEncoding.UnknownBinary, probe.Encoding);
            Assert.Equal("format-version-mismatch", probe.FailureReason);
            Assert.Equal(SaveFormatClass.Newer, SaveFormat.TrajectoryBinary.Classify(3));
            Assert.False(RecordingSidecarStore.LoadTrajectorySidecarForTesting(v3, new Recording()));
            Assert.Throws<InvalidOperationException>(() => TrajectorySidecarBinary.Read(v3, new Recording(), probe));
        }

        [Fact]
        public void Dispatch_AFormat2File_ReadsThroughTheSharedEntryPoints()
        {
            Recording rec = BuildRelativeRuleB(withTail: true);
            string v2 = WriteAt(rec, 2, "");
            Assert.True(TrajectorySidecarBinary.TryProbe(v2, out TrajectorySidecarProbe probe));
            Assert.True(probe.Supported, probe.FailureReason);
            var loaded = new Recording();
            Assert.True(RecordingSidecarStore.LoadTrajectorySidecarForTesting(v2, loaded));
            Assert.Equal(2, loaded.RecordingFormatVersion);
            Assert.True(TrajectorySidecarBinary.TryValidatePayload(v2, probe, out string reason), reason);

            Recording reference = ReadV1(WriteAt(BuildRelativeRuleB(withTail: true), 1, "-ref"));
            AssertSameTrajectory(reference, loaded);
        }

        // ------------------------------------------------------------------ logging

        [Fact]
        public void Logging_WriteAndReadEachLogTheRuleAndSizes()
        {
            RecordingStore.SuppressLogging = false;
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            Recording rec = BuildRelativeRuleB(withTail: false);
            string path = WriteAt(rec, 2, "");
            ReadV2(path);

            Assert.Contains(logLines, l => l.Contains("[RecordingStore]") && l.Contains("WriteBinaryTrajectoryFile:")
                && l.Contains("version=2") && l.Contains("flatRule=body-fixed-primary") && l.Contains("rawBytes=")
                && l.Contains("storedBytes="));
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]") && l.Contains("ReadBinaryTrajectoryFile:")
                && l.Contains("version=2") && l.Contains("flatRule=body-fixed-primary") && l.Contains("rawBytes=")
                && l.Contains("storedBytes="));
        }

        // ------------------------------------------------------------------ R-5 source gate

        // SHA-256 of the FROZEN-REBUILDS region of TrajectorySidecarV2.cs (CRLF folded to LF,
        // trailing spaces trimmed). A change to it changes what existing format-2 files decode
        // to: a different rebuild is a new format number, never an edit of this region.
        private const string FrozenRebuildsSha256 = "b021ce926caed6558a53fdddcde626806df0df9c0e0bfec8712ed90448e95b47";

        internal static string FrozenRegionText()
        {
            string path = Path.Combine(OptimizerRepeatPassSweepTests.RepoRoot(),
                "Source", "Parsek", "Recording", "TrajectorySidecarV2.cs");
            string text = File.ReadAllText(path).Replace("\r\n", "\n");
            const string begin = "// FROZEN-REBUILDS-BEGIN";
            const string end = "// FROZEN-REBUILDS-END";
            int b = text.IndexOf(begin, StringComparison.Ordinal);
            int e = text.IndexOf(end, StringComparison.Ordinal);
            Assert.True(b >= 0 && e > b, "frozen region markers missing");
            Assert.Equal(b, text.LastIndexOf(begin, StringComparison.Ordinal));
            string region = text.Substring(b + begin.Length, e - b - begin.Length);
            var lines = region.Split('\n').Select(l => l.TrimEnd());
            return string.Join("\n", lines).Trim('\n');
        }

        [Fact]
        public void FrozenRebuilds_SourceGate_BodiesArePinned()
        {
            string region = FrozenRegionText();
            Assert.DoesNotContain("TrajectoryTextSidecarCodec", region);
            Assert.DoesNotContain("TrajectorySidecarBinary", region);
            string hash;
            using (var sha = SHA256.Create())
                hash = string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(region)).Select(x => x.ToString("x2")));
            Assert.True(hash == FrozenRebuildsSha256,
                "The frozen flat-list rebuilds of PSK0 format 2 changed (sha256 " + hash + "). Existing format-2 " +
                "files would decode differently; revert the edit (a new rebuild is a new format number).");
        }

        [Fact]
        public void FrozenRebuilds_MatchTodaysSharedHelpers_OnGeneratorRecordings()
        {
            // Not a pin (the shared helpers may change later); today the copies agree.
            foreach (object[] row in GeneratorCaseNames())
            {
                Recording rec = BuildCase((string)row[0]);
                var shared = new List<TrajectoryPoint>();
                var frozen = new List<TrajectoryPoint>();
                Assert.Equal(TrajectoryTextSidecarCodec.RebuildPointsFromTrackSections(rec.TrackSections, shared),
                    TrajectorySidecarV2.FrozenFlatRebuilds.RebuildPointsFromTrackSections(rec.TrackSections, frozen));
                AssertPointListsBitEqual(shared, frozen, (string)row[0]);
                var sharedOrbits = new List<OrbitSegment>();
                var frozenOrbits = new List<OrbitSegment>();
                TrajectoryTextSidecarCodec.RebuildOrbitSegmentsFromTrackSections(rec.TrackSections, sharedOrbits);
                TrajectorySidecarV2.FrozenFlatRebuilds.RebuildOrbitSegmentsFromTrackSections(rec.TrackSections, frozenOrbits);
                AssertOrbitListsBitEqual(sharedOrbits, frozenOrbits, (string)row[0]);
            }
        }

        // ------------------------------------------------------------------ performance (report only)

        private static long AllocatedBytes()
        {
            MethodInfo m = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", BindingFlags.Public | BindingFlags.Static);
            if (m != null)
                return (long)m.Invoke(null, null);
            return GC.GetTotalMemory(false);
        }

        [Fact]
        public void Performance_100kPointRecording_ReportOnly()
        {
            Recording rec = NewRecording("c0de00000000000000000000000000ff");
            var sectionFrames = new List<TrajectoryPoint>();
            var noise = new System.Random(1);
            for (int i = 0; i < 100000; i++)
            {
                // A smooth path with sensor-like noise in the low bits, so the predictors see
                // realistic residuals rather than an exactly polynomial track.
                double t = i * 0.02;
                double n = noise.NextDouble() - 0.5;
                var p = Pt(20000 + t, -0.1 + 1e-6 * t + 1e-9 * n, -74.5 + 2e-6 * t + 1e-9 * n, 80 + 30 * t + 1e-3 * n);
                p.rotation = new Quaternion(0.1f + 1e-4f * (float)n, 0.2f + 1e-5f * i, 0.3f, 0.9f);
                p.velocity = new Vector3(0.5f + 1e-3f * (float)n, 30f + 1e-3f * i, 0.1f);
                rec.Points.Add(p);
                sectionFrames.Add(p);
            }
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, startUT = rec.Points[0].ut, endUT = rec.Points[rec.Points.Count - 1].ut,
                frames = sectionFrames, bodyFixedFrames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>()
            });

            string v1 = Path.Combine(tempDir, "perf-v1.prec");
            string v2 = Path.Combine(tempDir, "perf-v2.prec");
            rec.RecordingFormatVersion = 1;
            var sw = Stopwatch.StartNew();
            TrajectorySidecarBinary.Write(v1, rec, 1);
            long v1WriteMs = sw.ElapsedMilliseconds;

            rec.RecordingFormatVersion = 2;
            long alloc0 = AllocatedBytes();
            sw.Restart();
            TrajectorySidecarBinary.Write(v2, rec, 1);
            long v2WriteMs = sw.ElapsedMilliseconds;
            long v2WriteAlloc = AllocatedBytes() - alloc0;

            sw.Restart();
            Recording fromV1 = ReadV1(v1);
            long v1ReadMs = sw.ElapsedMilliseconds;

            alloc0 = AllocatedBytes();
            sw.Restart();
            Recording fromV2 = ReadV2(v2);
            long v2ReadMs = sw.ElapsedMilliseconds;
            long v2ReadAlloc = AllocatedBytes() - alloc0;

            AssertSameTrajectory(fromV1, fromV2);
            string line = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[TrajectorySidecarV2Tests] perf 100k points (sections={0}): v1 write={1}ms read={2}ms bytes={3}; " +
                "v2 write={4}ms read={5}ms bytes={6} writeAlloc={7} readAlloc={8} (alloc counter: {9})",
                rec.TrackSections.Count, v1WriteMs, v1ReadMs, new FileInfo(v1).Length, v2WriteMs, v2ReadMs,
                new FileInfo(v2).Length, v2WriteAlloc, v2ReadAlloc,
                typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread") != null ? "per-thread" : "total-memory delta");
            output.WriteLine(line);
            Console.WriteLine(line);
        }
    }
}
