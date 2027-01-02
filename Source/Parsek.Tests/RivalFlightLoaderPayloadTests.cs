using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="RivalFlightLoader.TryLoadPayload"/> (multiplayer R3W-04) over files this test writes:
    /// what a relative stretch becomes, what is left undrawn, and that no file, however broken or
    /// hostile, does more than make its own flight unplayable.
    /// </summary>
    [Collection("Sequential")]
    public class RivalFlightLoaderPayloadTests : IDisposable
    {
        private const string RecId = "0123456789abcdef0123456789abcdef";
        private const double T0 = 3399200.0;

        private readonly List<string> logLines = new List<string>();
        private readonly string folder;

        public RivalFlightLoaderPayloadTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            folder = Path.Combine(Path.GetTempPath(), "parsek-rival-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            Directory.Delete(folder, true);
        }

        // ----- files -----

        private RivalPayloadPaths Paths => new RivalPayloadPaths
        {
            TrajectoryPath = Path.Combine(folder, RecId + ".prec"),
            GhostPath = Path.Combine(folder, RecId + "_ghost.craft"),
        };

        // A low, slow path: 0.001 degrees east per second, 0.25 s apart.
        private static TrajectoryPoint At(double ut, double altitude = 30000.0, string body = "Mun")
            => new TrajectoryPoint
            {
                ut = ut, latitude = 1.0, longitude = (ut - T0) * 0.001, altitude = altitude, bodyName = body,
                rotation = new Quaternion(0f, 0f, 0f, 1f), recordedGroundClearance = double.NaN,
            };

        private static List<TrajectoryPoint> Run(double startUT, double endUT)
            => Enumerable.Range(0, (int)Math.Round((endUT - startUT) / 0.25) + 1)
                .Select(i => At(startUT + i * 0.25)).ToList();

        private static TrackSection Flown(double startUT, double endUT,
            SegmentEnvironment environment = SegmentEnvironment.ExoPropulsive)
            => new TrackSection
            {
                environment = environment, referenceFrame = ReferenceFrame.Absolute,
                startUT = startUT, endUT = endUT, frames = Run(startUT, endUT),
                bodyFixedFrames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>(),
                minAltitude = float.NaN, maxAltitude = float.NaN,
            };

        // The same path beside an anchor: metres in the frames, the path in the copy.
        private static TrackSection Beside(double startUT, double endUT, int copies = int.MaxValue,
            SegmentEnvironment environment = SegmentEnvironment.ExoPropulsive)
        {
            TrackSection section = Flown(startUT, endUT, environment);
            section.referenceFrame = ReferenceFrame.Relative;
            section.anchorRecordingId = "anchor";
            section.bodyFixedFrames = section.frames.Take(copies).ToList();
            section.frames = section.frames.Select(p =>
            {
                p.latitude = -3.0;
                p.longitude = 40.0 - (p.ut - startUT);
                p.altitude = 0.5;
                return p;
            }).ToList();
            return section;
        }

        private static Recording Recorded(int format, params TrackSection[] sections)
        {
            var rec = new Recording
            {
                RecordingId = RecId, RecordingFormatVersion = format, VesselName = "Kerbal X",
                TrackSections = sections.ToList(),
            };
            TrajectoryTextSidecarCodec.RebuildPointsFromTrackSections(rec.TrackSections, rec.Points);
            return rec;
        }

        private static ConfigNode Craft(params string[] parts)
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("name", "Kerbal X");
            node.AddValue("root", "0");
            foreach (string part in parts)
            {
                ConfigNode p = node.AddNode("PART");
                p.AddValue("name", part);
                p.AddValue("persistentId", (100000 + node.GetNodes("PART").Length).ToString());
                p.AddValue("parent", "0");
                p.AddValue("position", "0,1.5,0");
                p.AddValue("rotation", "0,0,0,1");
                p.AddNode("MODULE").AddValue("name", "ModuleTest");
            }
            node.AddNode("DISCOVERY").AddValue("lifetime", "Infinity");
            return node;
        }

        private void Write(Recording rec, ConfigNode craft = null)
        {
            TrajectorySidecarBinary.Write(Paths.TrajectoryPath, rec, 1);
            SnapshotSidecarCodec.Write(Paths.GhostPath, craft ?? Craft("mk1pod.v2"));
        }

        private static RivalFlight FlightFor(Recording rec, bool parentAnchored = false)
        {
            RivalFlightHeader header = RivalFlightFlattenTests.HeaderOf(rec);
            header.ParentAnchored = parentAnchored;
            return new RivalFlight(header);
        }

        private bool Load(RivalFlight flight, out string reason, Func<string, bool> hasPart = null)
            => RivalFlightLoader.TryLoadPayload(
                flight, Paths, RivalFlightFlattenTests.Body, hasPart ?? (name => true), out reason);

        private RivalFlight Loaded(Recording rec, bool parentAnchored = false)
        {
            Write(rec);
            RivalFlight flight = FlightFor(rec, parentAnchored);
            Assert.True(Load(flight, out string reason), reason);
            Assert.True(flight.HasPayload);
            return flight;
        }

        private static string Verdict(RivalFlight flight, double ut)
        {
            var flags = new TrajectoryPlaybackFlags[1];
            var verdicts = new RivalLaneVerdict[1];
            RivalLaneFrame.ComputeFlags(new[] { flight }, ut, 0.0, p => true, flags, verdicts);
            return verdicts[0].ToString();
        }

        // ----- the relative stretches -----

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void ARelativeStretchWithAFullCopy_BecomesTheCopy(int format)
        {
            Recording rec = Recorded(format, Flown(T0, T0 + 10), Beside(T0 + 10, T0 + 20), Flown(T0 + 20, T0 + 30));
            var flags = new FlagEvent { ut = T0 + 5, flagSiteName = "Flag", placedBy = "Ana",
                plaqueText = "", flagURL = "", bodyName = "Mun" };
            rec.FlagEvents.Add(flags);
            rec.PartEvents.Add(new PartEvent { ut = T0 + 3, partPersistentId = 100001u, partName = "mk1pod.v2" });
            RivalFlight flight = Loaded(rec);

            Assert.Equal(3, flight.TrackSections.Count);
            TrackSection flat = flight.TrackSections[1];
            Assert.Equal(ReferenceFrame.Absolute, flat.referenceFrame);
            Assert.Null(flat.anchorRecordingId);
            Assert.Equal(0u, flat.anchorVesselId);
            Assert.Equal(rec.TrackSections[1].bodyFixedFrames, flat.frames);
            Assert.True(flat.bodyFixedFrames == null || flat.bodyFixedFrames.Count == 0);
            // The whole flight is one path, with no metres left in it.
            Assert.Equal(Run(T0, T0 + 30), flight.Points);
            Assert.Empty(flight.FlagEvents);
            Assert.Single(flight.PartEvents);
            Assert.False(flight.IsNotDrawnAt(T0 + 15));
            Assert.Contains(logLines, l => l.Contains("[RivalLane]") && l.Contains("Payload loaded: player=ana")
                && l.Contains("sections=3 flattened=1 unplaced=0") && l.Contains("points=121"));
        }

        [Theory]
        [InlineData("jool-tour-recorded")]
        [InlineData("station-phasing-recorded")]
        [InlineData("mun-landing-recorded")]
        public void TheFlatPoints_AreTheOnesMainLoads(string save)
        {
            string saveDir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), save);
            int compared = 0;
            foreach (RecordingTree tree in RivalFlightFlattenTests.LoadTrees(saveDir))
                foreach (Recording own in tree.Recordings.Values.Where(r => r.Points.Count > 0))
                {
                    var flight = new RivalFlight(RivalFlightFlattenTests.HeaderOf(own));
                    Assert.True(RivalFlightLoader.TryLoadPayload(flight, RivalFlightFlattenTests.PathsOf(saveDir, own),
                        RivalFlightFlattenTests.Body, name => true, out string reason),
                        reason + "\n" + string.Join("\n", logLines.Where(l => l.Contains("detail="))));
                    bool relative = own.TrackSections.Exists(s => s.referenceFrame == ReferenceFrame.Relative);
                    // A seam sample stored in both forms is one sample once both are body-fixed.
                    Assert.Equal(own.Points.Select(p => p.ut).Distinct(), flight.Points.Select(p => p.ut).Distinct());
                    if (!relative)
                        Assert.Equal(own.Points, flight.Points);
                    Assert.Equal(own.PartEvents.Count, flight.PartEvents.Count);
                    Assert.True(flight.OrbitSegments.Count >= own.OrbitSegments.Count);
                    compared++;
                }
            Assert.True(compared > 0);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void AStretchWithNoUsableCopy_IsNotDrawn_AndNothingIsLaidOverIt(int copies)
        {
            Recording rec = Recorded(1, Flown(T0, T0 + 10, SegmentEnvironment.ExoBallistic),
                Beside(T0 + 10, T0 + 40, copies, SegmentEnvironment.ExoBallistic),
                Flown(T0 + 40, T0 + 50, SegmentEnvironment.ExoBallistic));
            RivalFlight flight = Loaded(rec);
            Assert.False(flight.IsNotDrawnAt(T0 + 10));
            Assert.True(flight.IsNotDrawnAt(T0 + 10.1));
            Assert.True(flight.IsNotDrawnAt(T0 + 39.9));
            Assert.False(flight.IsNotDrawnAt(T0 + 40));
            Assert.Empty(flight.OrbitSegments);
            Assert.All(flight.Points, p => Assert.Equal(1.0, p.latitude, 6));
            Assert.Equal("NotDrawn", Verdict(flight, T0 + 25));
        }

        [Fact]
        public void ADecoupledPiece_IsNotDrawnWhereItsOwnSamplesEnd()
        {
            // A 20 s hole after the first stretch, and nothing at all after the second.
            Recording rec = Recorded(1, Beside(T0, T0 + 10), Beside(T0 + 30, T0 + 40));
            RivalFlight piece = Loaded(rec, parentAnchored: true);
            Assert.False(piece.IsNotDrawnAt(T0 + 5));
            Assert.True(piece.IsNotDrawnAt(T0 + 20));
            Assert.False(piece.IsNotDrawnAt(T0 + 35));

            RivalFlight other = Loaded(rec);
            Assert.False(other.IsNotDrawnAt(T0 + 20));
        }

        [Fact]
        public void ADecoupledPiece_ThatStillStands_IsDrawnAfterItsLastSample()
        {
            Recording rec = Recorded(1, Beside(T0, T0 + 10), Beside(T0 + 30, T0 + 40));
            RivalFlight flown = Loaded(rec, parentAnchored: true);
            RivalFlightHeader header = flown.Header;
            TrajectoryPoint last = flown.Points[flown.Points.Count - 1];
            header.TerminalStateValue = TerminalState.Landed;
            header.TerminalPosition = new SurfacePosition
            {
                body = last.bodyName, latitude = last.latitude, longitude = last.longitude, altitude = last.altitude,
            };
            header.LeftoverUntilUT = T0 + 10000;
            var piece = new RivalFlight(header);
            Assert.True(Load(piece, out string reason), reason);
            Assert.True(piece.IsNotDrawnAt(T0 + 20));
            Assert.False(piece.IsNotDrawnAt(T0 + 5000));
        }

        // A real orbit, because a bridge is laid only where the recorded state coasts across.
        [Fact]
        public void AHoleBesideAFlattenedStretch_IsBridgedAsTheSameHoleOfAnOwnFlight()
        {
            const double mu = 6.5138398e10, radius = 200000.0;
            double r = radius + 30000.0, v = Math.Sqrt(mu / r);
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(new Vector3d(r, 0, 0), new Vector3d(0, v, 0),
                RivalFlightFlattenTests.Body("Mun").Value.Rotation.GravParameter, T0,
                out BallisticExtrapolator.TwoBodyOrbit orbit));
            Func<double, TrackSection> piece = from =>
            {
                TrackSection s = Flown(from, from + 60.0, SegmentEnvironment.ExoBallistic);
                for (int i = 0; i < s.frames.Count; i++)
                {
                    TrajectoryPoint p = s.frames[i];
                    orbit.GetStateAtUT(p.ut, out Vector3d pos, out Vector3d vel);
                    Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(pos,
                        RivalFlightFlattenTests.Body("Mun").Value.Rotation, p.ut,
                        out p.latitude, out p.longitude, out p.altitude));
                    p.velocity = (Vector3)vel.xzy;
                    s.frames[i] = p;
                }
                return s;
            };
            double holeEnd = T0 + 60.0 + orbit.Period * 0.5;
            TrackSection after = piece(holeEnd);
            Recording own = Recorded(1, piece(T0), after);
            List<OrbitSegment> ownBridges = CoastBridgePlayback.Bridges(own, RivalFlightFlattenTests.Body);
            Assert.Single(ownBridges);

            TrackSection beside = Beside(T0, T0 + 60.0, int.MaxValue, SegmentEnvironment.ExoBallistic);
            beside.bodyFixedFrames = own.TrackSections[0].frames.ToList();
            RivalFlight flight = Loaded(Recorded(1, beside, after));
            Assert.Equal(ownBridges, flight.OrbitSegments);
            Assert.False(flight.IsNotDrawnAt((T0 + holeEnd) * 0.5));
            // A decoupled piece: the hole its samples leave is covered by the same bridge.
            RivalFlight child = Loaded(Recorded(1, beside, after), parentAnchored: true);
            Assert.False(child.IsNotDrawnAt((T0 + holeEnd) * 0.5));
        }

        // ----- the ends of a stretch -----

        private static List<TrajectoryPoint> LowOrbit(double from, double to, double step)
        {
            var points = new List<TrajectoryPoint>();
            for (double at = from; at <= to + 1e-9; at += step)
            {
                TrajectoryPoint p = At(T0 + at);
                p.latitude = 0.0;
                p.longitude = 179.95 + at * 0.13;
                points.Add(p);
            }
            return points;
        }

        private static RivalRelativeSections.Result FlattenOne(
            List<TrajectoryPoint> copy, double endUT, TrackSection? next = null)
        {
            TrackSection section = Beside(copy[0].ut, endUT);
            section.bodyFixedFrames = copy;
            var sections = new List<TrackSection> { section };
            if (next.HasValue)
                sections.Add(next.Value);
            RivalRelativeSections.Result flat = RivalRelativeSections.Flatten(sections);
            RivalRelativeSections.RepairStaleEnds(ref flat, RivalFlightFlattenTests.Body);
            RivalRelativeSections.CloseEnds(flat);
            return flat;
        }

        [Fact]
        public void AShortEndIsComputed_ALongOneTakesTheNextSectionsSample_OrIsNotDrawn()
        {
            double lastUT = T0 + 2.0;
            RivalRelativeSections.Result shortEnd = FlattenOne(LowOrbit(0.0, 2.0, 0.25), lastUT + 0.16);
            TrajectoryPoint end = shortEnd.Sections[0].frames.Last();
            Assert.Equal(lastUT + 0.16, end.ut);
            Assert.Equal(179.95 + 2.16 * 0.13, end.longitude, 9);
            Assert.Empty(shortEnd.NotDrawn);

            TrackSection next = Flown(lastUT + 5.0, lastUT + 6.0);
            RivalRelativeSections.Result joined = FlattenOne(LowOrbit(0.0, 2.0, 0.25), lastUT + 5.0, next);
            Assert.Equal(next.frames[0], joined.Sections[0].frames.Last());
            Assert.Empty(joined.NotDrawn);

            RivalRelativeSections.Result open = FlattenOne(LowOrbit(0.0, 2.0, 0.25), lastUT + 5.0);
            RivalUtWindow window = Assert.Single(open.NotDrawn);
            Assert.Equal(lastUT, window.StartUT);
            Assert.Equal(lastUT + 5.0, window.EndUT);
        }

        [Fact]
        public void AnEndSampleOnePhysicsFrameBehind_IsPutBack_AndAFlownOneIsKept()
        {
            // 0.13 degrees a second at 230 km from the centre, plus the ground's own turn.
            double frame = 0.02 * (0.13 + 360.0 / 138984.38);
            List<TrajectoryPoint> path = LowOrbit(0.0, 2.0, 0.25);
            Func<int, double, List<TrajectoryPoint>> moved = (index, degrees) =>
            {
                List<TrajectoryPoint> copy = path.ToList();
                TrajectoryPoint p = copy[index];
                p.longitude += degrees;
                copy[index] = p;
                return copy;
            };
            foreach (int index in new[] { 0, path.Count - 1 })
            {
                RivalRelativeSections.Result back = FlattenOne(moved(index, -frame), T0 + 2.0);
                Assert.Equal(1, back.RepairedCount);
                Assert.Equal(path[index].longitude, back.Sections[0].frames[index].longitude, 5);
                Assert.Equal(path[index].altitude, back.Sections[0].frames[index].altitude, 1);
                foreach (double frames in new[] { -0.5, -2.0, 1.0 })
                    Assert.Equal(0, FlattenOne(moved(index, frames * frame), T0 + 2.0).RepairedCount);
            }
            Assert.Equal(0, FlattenOne(moved(4, -frame), T0 + 2.0).RepairedCount);
        }

        // ----- broken and hostile files -----

        private string RefusalOf(Recording rec, Func<string, bool> hasPart = null)
        {
            RivalFlight flight = FlightFor(rec);
            Assert.Equal("Pending", Verdict(flight, T0 + 1));
            bool loaded = Load(flight, out string reason, hasPart);
            Assert.False(loaded);
            Assert.False(flight.HasPayload);
            Assert.False(flight.Playable);
            Assert.Equal(reason, flight.UnplayableReason);
            Assert.Equal("Unplayable", Verdict(flight, T0 + 1));
            Assert.Contains(logLines, l => l.Contains("[RivalLane]") && l.Contains("Flight unplayable: player=ana rec=" + RecId)
                && l.EndsWith("reason=" + reason, StringComparison.Ordinal));
            // It is not asked for again, and asking changes nothing.
            Assert.False(Load(flight, out string again));
            Assert.Equal(RivalFlight.RefusedUnplayable, again);
            Assert.Equal(reason, flight.UnplayableReason);
            return reason;
        }

        [Fact]
        public void ALoadInSteps_AttachesNothingBeforeItsLast_AndParsesABigGhostInSeveral()
        {
            Recording rec = Recorded(2, Flown(T0, T0 + 10));
            var craft = new ConfigNode("VESSEL");
            for (int i = 0; i < 40; i++)
            {
                ConfigNode part = craft.AddNode("PART");
                part.AddValue("name", "part" + i);
                for (int k = 0; k < 200; k++)
                    part.AddNode("MODULE").AddValue("name", "some module that is written at some length");
            }
            Write(rec, craft);
            RivalFlight flight = FlightFor(rec);
            var load = new RivalFlightLoader.PayloadLoad(flight, Paths, RivalFlightFlattenTests.Body, name => true);
            int steps = 1;
            for (; load.Step(); steps++)
                Assert.False(flight.HasPayload);

            Assert.Null(load.Reason);
            Assert.True(flight.HasPayload);
            Assert.True(steps > 10, "steps=" + steps);
            Assert.Equal(craft.GetNodes("PART").Select(p => p.ToString()), flight.GhostVisualSnapshot.GetNodes("PART").Select(p => p.ToString()));
            Assert.Contains(logLines, l => l.Contains("Payload loaded: player=ana") && l.Contains(" steps=" + steps + " longestStepMs="));
            Assert.False(load.Step());
        }

        [Fact]
        public void AFailedLoad_LeavesTheOpenQueueToTheOthers()
        {
            Recording rec = Recorded(1, Flown(T0, T0 + 10));
            RivalFlight broken = FlightFor(rec);
            RivalFlightHeader header = RivalFlightFlattenTests.HeaderOf(rec);
            header.PlayerId = "bob";
            header.StartUT = T0 + 0.5;
            var good = new RivalFlight(header);
            var flights = new List<RivalFlight> { broken, good };
            var opens = new List<RivalFlight>();
            RivalLaneFrame.SelectOpens(flights, T0, 60.0, p => true, 1, opens);
            Assert.Same(broken, Assert.Single(opens));

            Assert.False(Load(broken, out string reason));
            Assert.Equal(RivalFlightLoader.ReasonMissingFile, reason);
            RivalLaneFrame.SelectOpens(flights, T0, 60.0, p => true, 1, opens);
            Assert.Same(good, Assert.Single(opens));
            Write(rec);
            Assert.True(Load(good, out reason), reason);
            RivalLaneFrame.SelectOpens(flights, T0, 60.0, p => true, 1, opens);
            Assert.Empty(opens);
            // A flight that has its payload keeps it whatever a later load says.
            Assert.False(Load(good, out reason));
            Assert.Equal(RivalFlight.RefusedAlreadyAttached, reason);
            good.MarkUnplayable("late");
            Assert.True(good.Playable);
        }

        public static IEnumerable<object[]> BadNumbers()
        {
            foreach (int format in new[] { 1, 2 })
                foreach (string where in new[] { "altitude", "frame", "copy", "rotation", "velocity", "time", "infinite",
                    "huge", "segment", "event", "section" })
                    yield return new object[] { format, where };
        }

        [Theory]
        [MemberData(nameof(BadNumbers))]
        public void ANumberThatIsNoPlace_IsRefused(int format, string where)
        {
            Recording rec = Recorded(format, Flown(T0, T0 + 10), Beside(T0 + 10, T0 + 20));
            List<TrajectoryPoint> frames = rec.TrackSections[where == "copy" ? 1 : 0].frames;
            if (where == "copy")
                frames = rec.TrackSections[1].bodyFixedFrames;
            TrajectoryPoint p = frames[7];
            switch (where)
            {
                case "altitude": case "copy": p.altitude = double.NaN; break;
                case "frame": p.latitude = double.PositiveInfinity; break;
                case "rotation": p.rotation = new Quaternion(0f, float.NaN, 0f, 1f); break;
                case "velocity": p.velocity = new Vector3(0f, float.PositiveInfinity, 0f); break;
                case "time": p.ut = double.NaN; break;
                case "infinite": p.longitude = double.NegativeInfinity; break;
                case "huge": p.altitude = 1e300; break;
                case "event":
                    rec.PartEvents.Add(new PartEvent { ut = double.NaN, partPersistentId = 1u, partName = "x" });
                    break;
                case "segment":
                    rec.TrackSections.Add(new TrackSection
                    {
                        referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = T0 + 20, endUT = T0 + 30,
                        frames = new List<TrajectoryPoint>(), bodyFixedFrames = new List<TrajectoryPoint>(),
                        checkpoints = new List<OrbitSegment>
                        {
                            new OrbitSegment { startUT = T0 + 20, endUT = T0 + 30, bodyName = "Mun",
                                semiMajorAxis = 230000.0, eccentricity = double.NaN },
                        },
                    });
                    break;
                case "section":
                    TrackSection s = rec.TrackSections[1];
                    s.endUT = double.PositiveInfinity;
                    rec.TrackSections[1] = s;
                    break;
            }
            frames[7] = p;
            Write(rec);
            Assert.Equal(RivalFlightLoader.ReasonBadNumber, RefusalOf(rec));
        }

        [Fact]
        public void AMissingBody_AnotherRecordingsFile_AndAnEmptyOne_AreRefused()
        {
            Recording rec = Recorded(2, Flown(T0, T0 + 10));
            TrajectoryPoint p = rec.TrackSections[0].frames[3];
            p.bodyName = "Gael";
            rec.TrackSections[0].frames[3] = p;
            Write(rec);
            Assert.Equal(RivalFlightLoader.ReasonMissingBody, RefusalOf(rec));
            p.bodyName = "Gael\n[Parsek][ERROR][Fake] " + new string('x', 5000);
            rec.TrackSections[0].frames[3] = p;
            Write(rec);
            logLines.Clear();
            Assert.Equal(RivalFlightLoader.ReasonMissingBody, RefusalOf(rec));
            Assert.All(logLines, l => Assert.False(l.Length > 500 || l.Contains("\n"), "a name spilled into the log"));

            Recording other = Recorded(2, Flown(T0, T0 + 10));
            other.RecordingId = "another";
            Write(other);
            Assert.Equal(RivalFlightLoader.ReasonWrongRecording, RefusalOf(rec));

            var empty = new Recording { RecordingId = RecId, RecordingFormatVersion = 1 };
            Write(empty);
            RivalFlightHeader header = RivalFlightFlattenTests.HeaderOf(rec);
            var flight = new RivalFlight(header);
            Assert.False(Load(flight, out string reason));
            Assert.Equal(RivalFlightLoader.ReasonEmpty, reason);
        }

        [Fact]
        public void ANewerFormat_IsRefusedAsNewer()
        {
            Recording rec = Recorded(1, Flown(T0, T0 + 10));
            Write(rec);
            byte[] file = File.ReadAllBytes(Paths.TrajectoryPath);
            // Magic, format, schema generation (WriteHeaderPrefix).
            BitConverter.GetBytes(RecordingSchema.CurrentRecordingFormatVersion + 1).CopyTo(file, 4);
            File.WriteAllBytes(Paths.TrajectoryPath, file);
            Assert.Equal(RivalFlightLoader.ReasonNewerFormat, RefusalOf(rec));
            BitConverter.GetBytes(1).CopyTo(file, 4);
            BitConverter.GetBytes(RecordingSchema.CurrentRecordingSchemaGeneration + 1).CopyTo(file, 8);
            File.WriteAllBytes(Paths.TrajectoryPath, file);
            Assert.Equal(RivalFlightLoader.ReasonNewerFormat, RefusalOf(rec));
        }

        [Fact]
        public void AFileOverItsLimit_IsRefusedUnread()
        {
            Recording rec = Recorded(1, Flown(T0, T0 + 10));
            Write(rec);
            using (var file = new FileStream(Paths.TrajectoryPath, FileMode.Open))
                file.SetLength(TrajectorySidecarV2.MaxBodyBytes + 1L);
            Assert.Equal(RivalFlightLoader.ReasonTooLarge, RefusalOf(rec));

            Write(rec);
            using (var file = new FileStream(Paths.GhostPath, FileMode.Open))
                file.SetLength(SnapshotSidecarCodec.MaxPayloadBytes + 1L);
            Assert.Equal(RivalFlightLoader.ReasonTooLarge, RefusalOf(rec));
        }

        [Fact]
        public void MoreSpansThanTheScansCanTake_IsRefused()
        {
            Recording rec = Recorded(2, Enumerable.Range(0, RivalFlightLoader.MaxSpans + 1)
                .Select(i => Flown(T0 + i, T0 + i + 0.25)).ToArray());
            Write(rec);
            Assert.Equal(RivalFlightLoader.ReasonTooLarge, RefusalOf(rec));
        }

        // ----- the work a file can ask for -----

        // Every line of its flat points runs through the body, so nothing is settled early.
        private static List<TrajectoryPoint> ThroughTheBody(double from, double step, int count)
            => Enumerable.Range(0, count).Select(i =>
            {
                TrajectoryPoint p = At(from + i * step);
                p.longitude = i % 2 * 180.0;
                return p;
            }).ToList();

        // Sections that alternate between two far times: every second gap is the same hole again.
        private static Recording RepeatedHoles(int sections, int points)
        {
            Recording rec = Recorded(1, Enumerable.Range(0, sections)
                .Select(i => Flown(T0 + i * 1e-3 + i % 2 * 1e7, T0 + i * 1e-3 + i % 2 * 1e7)).ToArray());
            rec.Points = ThroughTheBody(T0 + sections, 9e6 / points, points);
            return rec;
        }

        // As many different holes as there may be sections.
        private static Recording ManyHoles(int sections)
        {
            TrackSection[] flown = Enumerable.Range(0, sections).Select(i => Flown(T0 + i * 20, T0 + i * 20)).ToArray();
            for (int i = 0; i < sections; i++)
            {
                flown[i].endUT += 5.0;
                flown[i].frames = ThroughTheBody(flown[i].startUT, 5.0 / 7, 8);
            }
            return Recorded(1, flown);
        }

        private long WorkOf(Recording rec, bool parentAnchored = false)
        {
            logLines.Clear();
            Loaded(rec, parentAnchored);
            return long.Parse(Regex.Match(string.Join("\n", logLines), @"Payload loaded:.* work=(\d+) ").Groups[1].Value);
        }

        [Fact]
        public void TwiceTheHolesAndSamples_IsTwiceTheWork()
        {
            long repeated = WorkOf(RepeatedHoles(200, 2000));
            Assert.InRange(WorkOf(RepeatedHoles(400, 4000)), repeated, repeated * 2.2);
            Assert.InRange(repeated, 2000, 50000);
            long many = WorkOf(ManyHoles(500));
            Assert.InRange(WorkOf(ManyHoles(1000)), many, many * 2.2);
            Assert.InRange(many, 4000, 50000);
        }

        [Fact]
        public void AFileThatCostsMoreThanItsBudget_IsRefusedByName()
        {
            // The rule for a decoupled piece is asked about every section, once per sample run.
            Recording rec = ManyHoles(RivalFlightLoader.MaxSpans);
            Write(rec);
            RivalFlight piece = FlightFor(rec, parentAnchored: true);
            Assert.False(Load(piece, out string reason));
            Assert.Equal(RivalFlightLoader.ReasonTooMuchWork, reason);
            Assert.Equal(reason, piece.UnplayableReason);
            Assert.False(piece.HasPayload);
            Assert.Empty(piece.Points);
            Assert.Contains(logLines, l => l.Contains("reason=too-much-work detail=work="));
            Assert.True(Load(FlightFor(rec), out reason), reason);

            // A craft of parts nobody has.
            Recording small = Recorded(1, Flown(T0, T0 + 10));
            Write(small, Craft(Enumerable.Range(0, 1100).Select(i => "part." + (char)('a' + i % 26) + i + "x").ToArray()));
            Assert.Equal(RivalFlightLoader.ReasonTooMuchWork, RefusalOf(small, name => false));
        }

        // Sections that all hold every point, whose samples no point is: each search runs to its end.
        [Theory]
        [InlineData(1000, 3000, 40)]
        [InlineData(4900, 4000, 1)]
        public void OverlappingRelativeSections_AreRefusedBeforeTheTimeIsSpent(int sections, int points, int frames)
        {
            const double Span = 1000.0;
            TrackSection[] beside = Enumerable.Range(0, sections).Select(i => Beside(T0, T0)).ToArray();
            for (int i = 0; i < sections; i++)
            {
                beside[i].endUT = T0 + Span;
                beside[i].frames = Enumerable.Range(0, frames).Select(k => At(T0 + k * Span / frames, 1.0)).ToList();
                beside[i].bodyFixedFrames = new List<TrajectoryPoint>();
            }
            Recording rec = Recorded(2, beside);
            rec.Points = Enumerable.Range(0, points).Select(i => At(T0 + i * Span / points)).ToList();
            Write(rec);
            Assert.Equal(RivalFlightLoader.ReasonTooMuchWork, RefusalOf(rec));
        }

        // The coverage rule looks for the samples of a section that has none in the flat list: asked about
        // each of these, it would copy the list of 100,000 points 1,400 times.
        [Fact]
        public void SectionsWithoutSamples_DoNotSendTheRuleThroughTheFlatList()
        {
            TrackSection[] sections = Enumerable.Range(0, 700).Select(i => Flown(T0, T0)).ToArray();
            for (int i = 0; i < sections.Length; i++)
            {
                sections[i].referenceFrame = ReferenceFrame.OrbitalCheckpoint;
                sections[i].startUT = i == 0 ? T0 : T0 + i * 20;
                sections[i].endUT = i == 0 ? T0 + 25000 : T0 + i * 20 + 5;
                sections[i].frames = new List<TrajectoryPoint>();
            }
            Recording rec = Recorded(2, sections);
            rec.Points = Enumerable.Range(0, 100000).Select(i => At(T0 + i * 0.25)).ToList();
            Write(rec);
            RivalFlight piece = FlightFor(rec, parentAnchored: true);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Assert.True(Load(piece, out string reason), reason);
            Assert.InRange(clock.Elapsed.TotalSeconds, 0.0, 5.0);
            Assert.False(piece.IsNotDrawnAt(T0 + 12.0));

            for (int i = 0; i < sections.Length; i++)
                sections[i].referenceFrame = ReferenceFrame.Relative;
            // Few enough that only the walks through the flat list pass the budget.
            rec.TrackSections = sections.Take(100).ToList();
            Write(rec);
            Assert.False(Load(FlightFor(rec, parentAnchored: true), out reason));
            Assert.Equal(RivalFlightLoader.ReasonTooMuchWork, reason);
        }

        // The end of a stretch is computed from the last samples, and these two lie 4 microseconds apart.
        [Fact]
        public void AComputedEndNothingCanBePlacedAt_IsNotDrawnInstead()
        {
            TrackSection beside = Beside(T0, T0 + 1.5, 2);
            beside.bodyFixedFrames = new List<TrajectoryPoint> { At(T0), At(T0 + 1), At(T0 + 1 + 4e-6, 9e17) };
            RivalFlight flight = Loaded(Recorded(2, beside));
            Assert.All(flight.TrackSections.SelectMany(s => s.frames).Concat(flight.Points),
                p => Assert.InRange(Math.Abs(p.altitude), 0.0, RacePayloadLimits.MaxAbsNumber));
            Assert.True(flight.IsNotDrawnAt(T0 + 1.25));
        }

        // Sections that overlap, share edges, end before they start, or hold two samples of one time.
        [Fact]
        public void ThePlacedPoints_AreWhatTheDispatchAnswersOverAllSections()
        {
            var random = new System.Random(6);
            var seen = new Dictionary<FlatPointFrame, int>();
            for (int round = 0; round < 300; round++)
            {
                var relative = new List<TrackSection>();
                for (int i = random.Next(5); i > 0; i--)
                {
                    double start = T0 + random.Next(12) * 0.25;
                    TrackSection s = Beside(start, start + random.Next(5) * 0.25, random.Next(5));
                    if (random.Next(3) == 0)
                        s.frames.Add(s.frames[s.frames.Count - 1]);
                    if (random.Next(5) == 0)
                        s.endUT = s.startUT - 1.0;
                    relative.Add(s);
                }
                List<TrajectoryPoint> flat = relative.SelectMany(s => s.frames).Concat(Run(T0, T0 + 5)).ToList();
                var expected = new List<TrajectoryPoint>();
                foreach (TrajectoryPoint p in flat)
                {
                    FlatPointFrame frame = FlatPointFrameDispatch.Classify(relative, p, out TrajectoryPoint placed);
                    seen[frame] = seen.TryGetValue(frame, out int n) ? n + 1 : 1;
                    if (frame != FlatPointFrame.RelativeNoShadow)
                        expected.Add(placed);
                }
                var points = new List<TrajectoryPoint>();
                RivalFlightLoader.AddPlacedPoints(relative, flat, points, new RivalWorkBudget());
                Assert.Equal(expected, points);
            }
            Assert.Equal(3, seen.Count);
            Assert.All(seen.Values, n => Assert.InRange(n, 100, int.MaxValue));
        }

        // The decoder repairs a flat list that holds more than the sections do. Both repairs once walked
        // the rest of the file for every point: minutes for these, before any limit on spans is asked.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ALongFlatListBesideTheSections_IsDecodedInOnePass(bool manySections)
        {
            Recording rec;
            if (manySections)
            {
                rec = Recorded(1, Enumerable.Range(0, 4 * RivalFlightLoader.MaxSpans)
                    .Select(i => Beside(T0 + i, T0 + i)).ToArray());
                rec.Points = Enumerable.Range(0, 100000).Select(i => At(T0 + 0.5 + i * 0.1)).ToList();
            }
            else
            {
                rec = Recorded(1, Flown(T0, T0 + 1));
                for (int i = 0; i < 300000; i++)
                    rec.Points.Add(At(T0 + 2 + i));
                rec.Points.Add(At(T0 + 3));
            }
            Write(rec);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            bool loaded = Load(FlightFor(rec), out string reason);
            Assert.InRange(clock.Elapsed.TotalSeconds, 0.0, 8.0);
            Assert.Equal(manySections ? RivalFlightLoader.ReasonTooLarge : null, reason);
            Assert.Equal(!manySections, loaded);
        }

        // What the two repairs answered when they walked every section and every rest.
        [Fact]
        public void TheFlatListRepairs_AnswerAsTheNestedWalksDid()
        {
            var random = new System.Random(9);
            int healed = 0;
            for (int round = 0; round < 400; round++)
            {
                var sections = new List<TrackSection>();
                bool relative = round % 2 == 0;
                double at = T0;
                for (int i = 0; i < 6; i++)
                {
                    double end = at + random.Next(4) * 0.25;
                    TrackSection s = relative && random.Next(2) == 0 ? Beside(at, end) : Flown(at, end);
                    s.endUT += random.Next(-2, 3) * 0.25;
                    if (random.Next(6) == 0)
                        s = new TrackSection { startUT = at, endUT = end + 3 };
                    sections.Add(s);
                    at = end + random.Next(3) * 0.5;
                }
                var flat = new List<TrajectoryPoint>();
                TrajectoryTextSidecarCodec.RebuildPointsFromTrackSections(sections, flat);
                double tail = at - 3;
                for (int i = 0; i < 12; i++)
                    flat.Add(At(tail += random.Next(8) == 0 ? -1.0 : random.Next(3) * 0.25));
                var points = flat.ToList();
                var orbits = new List<OrbitSegment>();
                TrajectoryTextSidecarCodec.TryHealMalformedFlatFallbackListsFromTrackSections(
                    sections, ref points, ref orbits, allowRelativeSections: true);
                List<TrajectoryPoint> expected = HealedByNestedWalks(sections, flat);
                Assert.Equal(expected, points);
                if (!expected.SequenceEqual(flat))
                    healed++;
            }
            Assert.InRange(healed, 50, 390);
        }

        private static List<TrajectoryPoint> HealedByNestedWalks(List<TrackSection> sections, List<TrajectoryPoint> flat)
        {
            Func<List<TrajectoryPoint>, int, bool> ordered = (list, from) =>
                Enumerable.Range(from, Math.Max(0, list.Count - from - 1)).All(i => !(list[i + 1].ut < list[i].ut));
            Action<List<TrajectoryPoint>, TrajectoryPoint> add = (list, p) =>
            {
                if (list.Count == 0 || !list[list.Count - 1].Equals(p))
                    list.Add(p);
            };
            List<TrackSection> filled = sections.Where(s => !TrajectoryTextSidecarCodec.IsPayloadFreeTrackSection(s)).ToList();
            if (filled.Count == 0)
                return flat;
            if (filled.Exists(s => s.referenceFrame == ReferenceFrame.Relative))
            {
                var safe = new List<TrajectoryPoint>();
                foreach (TrackSection s in filled)
                    foreach (TrajectoryPoint p in s.referenceFrame == ReferenceFrame.Relative ? s.bodyFixedFrames : s.frames)
                        add(safe, p);
                foreach (TrajectoryPoint p in flat)
                    if (!filled.Exists(s => p.ut >= s.startUT - 1e-6 && p.ut <= s.endUT + 1e-6)
                        && p.ut > safe[safe.Count - 1].ut)
                        safe.Add(p);
                if (ordered(safe, 0))
                    return safe;
            }
            var rebuilt = new List<TrajectoryPoint>();
            foreach (TrackSection s in filled)
                foreach (TrajectoryPoint p in s.frames)
                    add(rebuilt, p);
            TrajectoryPoint last = rebuilt[rebuilt.Count - 1];
            int start = rebuilt.Count;
            while (start < flat.Count
                && !(flat[start].ut >= last.ut && (flat[start].ut > last.ut || flat[start].Equals(last)) && ordered(flat, start)))
                start++;
            if (start == flat.Count)
                return flat;
            for (int i = start; i < flat.Count; i++)
                add(rebuilt, flat[i]);
            return ordered(rebuilt, 0) ? rebuilt : flat;
        }

        // The nested scans the sweep replaced, kept as what it must answer.
        private static List<RivalUtWindow> NotDrawnByNestedScans(
            List<TrackSection> sections, List<OrbitSegment> segments, List<TrajectoryPoint> points, List<OrbitSegment> bridges)
        {
            var notDrawn = new List<RivalUtWindow>();
            foreach (UnrecordedCoastBridge.HoleResult hole in
                UnrecordedCoastBridge.Scan(sections, segments, RivalFlightFlattenTests.Body))
            {
                if (hole.Built)
                {
                    bridges.Add(hole.Segment);
                    continue;
                }
                for (int i = 0; i + 1 < points.Count; i++)
                {
                    TrajectoryPoint a = points[i], b = points[i + 1];
                    if (!(b.ut > hole.StartUT) || !(a.ut < hole.EndUT)
                        || RivalCoastHoles.LineStaysOutOfBody(a, b, RivalFlightFlattenTests.Body))
                        continue;
                    var open = new List<RivalUtWindow> { new RivalUtWindow
                        { StartUT = Math.Max(a.ut, hole.StartUT), EndUT = Math.Min(b.ut, hole.EndUT) } };
                    foreach (OrbitSegment s in segments)
                        open = Without(open, s.startUT, s.endUT);
                    foreach (TrackSection s in sections)
                        open = Without(open, s.startUT, s.endUT);
                    notDrawn.AddRange(open.Where(w => w.EndUT > w.StartUT));
                }
            }
            return notDrawn;
        }

        private static List<RivalUtWindow> Without(List<RivalUtWindow> windows, double startUT, double endUT)
            => windows.SelectMany(w => !(startUT < w.EndUT) || !(endUT > w.StartUT)
                ? new[] { w }
                : new[]
                {
                    new RivalUtWindow { StartUT = w.StartUT, EndUT = startUT },
                    new RivalUtWindow { StartUT = endUT, EndUT = w.EndUT },
                }.Where(left => left.EndUT > left.StartUT)).ToList();

        [Theory]
        [InlineData("jool-tour-recorded")]
        [InlineData("interbody-route-recorded")]
        [InlineData("duna-park-recorded")]
        public void TheSweep_FindsWhatTheNestedScansFound(string save)
        {
            foreach (RecordingTree tree in RivalFlightFlattenTests.LoadTrees(Path.Combine(FixtureCorpus.HarnessSavesRoot(), save)))
                foreach (Recording own in tree.Recordings.Values)
                    CompareWithNestedScans(RivalRelativeSections.Flatten(own.TrackSections).Sections, own.OrbitSegments, own.Points);
        }

        [Fact]
        public void TheSweep_FindsWhatTheNestedScansFound_InSectionsInOrder()
        {
            var random = new System.Random(5);
            int windows = 0;
            for (int round = 0; round < 200; round++)
            {
                var sections = new List<TrackSection>();
                var segments = new List<OrbitSegment>();
                double at = T0;
                for (int i = 0; i < 12; i++)
                {
                    TrackSection s = Flown(at, at);
                    s.endUT = at + random.Next(3) * 5;
                    sections.Add(s);
                    if (random.Next(3) == 0)
                        segments.Add(new OrbitSegment { bodyName = "Mun", startUT = at + random.Next(30), endUT = at + 30 + random.Next(10) });
                    at = s.endUT + random.Next(4) * 10;
                }
                windows += CompareWithNestedScans(sections, segments, ThroughTheBody(T0 - 7, 3.7, 120));
            }
            Assert.True(windows > 1000, "windows=" + windows);
        }

        private static int CompareWithNestedScans(
            List<TrackSection> sections, List<OrbitSegment> segments, List<TrajectoryPoint> points)
        {
            var bridges = new List<OrbitSegment>();
            List<RivalUtWindow> expected = NotDrawnByNestedScans(sections, segments, points, bridges);
            RivalCoastHoles.Result found = RivalCoastHoles.Resolve(sections, segments, points, RivalFlightFlattenTests.Body);
            Assert.Equal(expected, found.NotDrawn);
            Assert.Equal(bridges, found.Bridges);
            return expected.Count;
        }

        // ----- orbits stock cannot solve -----

        [Theory]
        [InlineData(-1.0, 230000.0, false)]
        [InlineData(0.1, -230000.0, false)]
        [InlineData(1.0, -230000.0, false)]
        [InlineData(0.1, 0.0, false)]
        [InlineData(0.1, 230000.0, true)]
        public void AnOrbitStockCannotSolve_IsRefusedWhereverItIsStored(double eccentricity, double axis, bool loads)
        {
            var segment = new OrbitSegment { startUT = T0 + 10, endUT = T0 + 20, bodyName = "Mun",
                semiMajorAxis = axis, eccentricity = eccentricity, epoch = T0 };
            Recording flat = Recorded(1, Flown(T0, T0 + 10));
            flat.OrbitSegments.Add(segment);
            Recording checkpoint = Recorded(2, Flown(T0, T0 + 10), new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = T0 + 10, endUT = T0 + 20,
                frames = new List<TrajectoryPoint>(), bodyFixedFrames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment> { segment },
            });
            foreach (Recording rec in new[] { flat, checkpoint })
            {
                Write(rec);
                if (loads)
                    Loaded(rec);
                else
                    Assert.Equal(RivalFlightLoader.ReasonBadNumber, RefusalOf(rec));
            }

            Recording plain = Recorded(1, Flown(T0, T0 + 10));
            Write(plain);
            RivalFlightHeader header = RivalFlightFlattenTests.HeaderOf(plain);
            header.TerminalOrbitBody = "Mun";
            header.TerminalOrbitSemiMajorAxis = axis;
            header.TerminalOrbitEccentricity = eccentricity;
            Assert.Equal(loads, Load(new RivalFlight(header), out _));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void AFileCutOrChangedAnywhere_NeverThrows(int format)
        {
            Recording rec = Recorded(format, Flown(T0, T0 + 5), Beside(T0 + 5, T0 + 10));
            Write(rec);
            foreach (string path in new[] { Paths.TrajectoryPath, Paths.GhostPath })
            {
                byte[] good = File.ReadAllBytes(path);
                var random = new System.Random(3);
                int step = Math.Max(1, good.Length / 150);
                for (int at = 0; at < good.Length; at += step)
                {
                    File.WriteAllBytes(path, good.Take(at).ToArray());
                    LoadHostile(rec, false);
                    byte[] changed = (byte[])good.Clone();
                    changed[at] = (byte)random.Next(256);
                    if (at + 4 <= changed.Length)
                        BitConverter.GetBytes(random.Next(2) == 0 ? int.MaxValue : -1).CopyTo(changed, at);
                    File.WriteAllBytes(path, changed);
                    LoadHostile(rec, true);
                }
                File.WriteAllBytes(path, good);
            }
        }

        // Ends in a flight that plays or in one that is given up, and in nothing else.
        private void LoadHostile(Recording rec, bool mayLoad)
        {
            RivalFlight flight = FlightFor(rec);
            bool loaded = Load(flight, out string reason);
            Assert.True(mayLoad || !loaded, "a cut file loaded");
            Assert.Equal(loaded, flight.HasPayload);
            Assert.Equal(loaded, flight.Playable);
            Assert.Equal(loaded, reason == null);
            if (loaded)
                Assert.All(flight.Points, p => Assert.False(double.IsNaN(p.altitude) || double.IsInfinity(p.altitude)));
        }

        [Fact]
        public void AStringLongerThanTheFile_IsNotReservedFor()
        {
            var bytes = new MemoryStream();
            var writer = new BinaryWriter(bytes);
            // 7-bit length prefix for 1,073,741,823 bytes, then one byte.
            writer.Write(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x03, 0x41 });
            bytes.Position = 0;
            var ex = Assert.Throws<EndOfStreamException>(
                () => TrajectorySidecarBinary.ReadBoundedString(new BinaryReader(bytes, Encoding.UTF8)));
            Assert.Contains("1073741823", ex.Message);

            foreach (string text in new[] { "", "a", "Kerbal \u00e9", new string('x', 20000) })
            {
                var good = new MemoryStream();
                new BinaryWriter(good, Encoding.UTF8).Write(text);
                good.Position = 0;
                Assert.Equal(text, TrajectorySidecarBinary.ReadBoundedString(new BinaryReader(good, Encoding.UTF8)));
                Assert.Equal(good.Length, good.Position);
            }
        }

        // ----- the ghost file -----

        [Fact]
        public void AGhostNestedDeepEnoughToOverflowTheParser_IsRefusedUnparsed()
        {
            Recording rec = Recorded(1, Flown(T0, T0 + 10));
            var deep = new ConfigNode("VESSEL");
            ConfigNode at = deep;
            for (int i = 0; i < SnapshotSidecarCodec.MaxUntrustedDepth + 1; i++)
                at = at.AddNode("N");
            Write(rec, deep);
            Assert.Equal(RivalFlightLoader.ReasonUnreadable, RefusalOf(rec));
            Assert.Contains(logLines, l => l.Contains("detail=nested deeper than"));
            Assert.True(SnapshotSidecarCodec.TryLoad(Paths.GhostPath, out ConfigNode own, out _));
            Assert.NotNull(own);
        }

        [Theory]
        [InlineData("A { B { } } C\n{\n}\n", null)]
        [InlineData("a = 1 // note\nb = c/d\n\n", null)]
        public void OrdinaryText_IsSafeForTheParser(string text, string expected)
            => Assert.Equal(expected, SnapshotSidecarCodec.DescribeUnsafeText(Encoding.UTF8.GetBytes(text)));

        [Theory]
        [InlineData("N\n{\n", SnapshotSidecarCodec.MaxUntrustedDepth + 1, "nested deeper")]
        [InlineData("N { // }\n", 1, "a brace after a slash")]
        [InlineData("a = 1\n", SnapshotSidecarCodec.MaxUntrustedValuesPerNode + 1, "values in a node")]
        [InlineData("\r\n", SnapshotSidecarCodec.MaxUntrustedReshapedLines, "blank lines")]
        [InlineData("// note\n", SnapshotSidecarCodec.MaxUntrustedReshapedLines + 1, "blank lines")]
        [InlineData("N{a=1}\n", SnapshotSidecarCodec.MaxUntrustedReshapedLines, "shared brace lines")]
        [InlineData("{}", SnapshotSidecarCodec.MaxUntrustedReshapedLines, "shared brace lines")]
        [InlineData("N\n{\n}\n", SnapshotSidecarCodec.MaxUntrustedNodes + 1, " nodes")]
        [InlineData("a\n", SnapshotSidecarCodec.MaxUntrustedLines + 1, " lines")]
        [InlineData("a", SnapshotSidecarCodec.MaxUntrustedLineBytes + 1, "a line over")]
        public void TextThatWouldFreezeTheParser_IsRefusedUnparsed(string piece, int count, string expected)
        {
            byte[] text = Encoding.UTF8.GetBytes(new StringBuilder().Insert(0, piece, count).ToString());
            Assert.Contains(expected, SnapshotSidecarCodec.DescribeUnsafeText(text));
        }

        /// <summary>A ghost file read as the loader reads it, in pieces of at least that size.</summary>
        internal static ConfigNode GhostInPieces(string path, int pieceBytes)
        {
            Assert.True(SnapshotSidecarCodec.TryReadUntrusted(path, out byte[] text, out SnapshotSidecarProbe probe),
                path + ": " + probe.FailureReason);
            return Parsed(SnapshotPieces.Cut(text, pieceBytes));
        }

        // Null when the craft is refused.
        private static ConfigNode Parsed(List<string> pieces)
        {
            var probe = default(SnapshotSidecarProbe);
            if (!SnapshotSidecarCodec.TryParseUntrusted(pieces[0], out ConfigNode craft, ref probe))
                return null;
            foreach (string piece in pieces.Skip(1))
                SnapshotSidecarCodec.AddPiece(craft, piece);
            return craft;
        }

        [Fact]
        public void AGhostParsedInPieces_IsTheGhostParsedWhole_WhateverTheText()
        {
            var lines = new List<string>
            {
                "", "{", "\tVESSEL", "\t{", "\t\tname = Ana's ship", "\t\tCoM = 0,1,0",
                "\t\tPART", "\t\t{", "\t\t\tname = mk1pod.v2", "\t\t\tMODULE", "\t\t\t{", "\t\t\t\turl = http://a/b", "\t\t\t}", "\t\t}",
                "\t\tPART", "\t\t{", "\t\t\tname = fuelTank", "\t\t}",
                "\t\tACTIONGROUPS", "\t\t{", "\t\t}", "\t}", "}", "",
            };
            // The wrapper's name is the codec's own business: take it from what it writes.
            string file = Path.Combine(folder, "wrapper.craft");
            File.WriteAllBytes(file, SnapshotSidecarCodec.Encode(new ConfigNode("VESSEL")));
            Assert.True(SnapshotSidecarCodec.TryReadUntrusted(file, out byte[] written, out _));
            lines[0] = Encoding.UTF8.GetString(written).Split('\r', '\n')[0];
            string[] odd =
            {
                "", " ", "x", "{", "}", "PART", "a = b", "= b", "PART = {", "// note", "PART // note", "PART {", "} PART", "{ }",
                "\u00a0", "\u00a0PART", "\ufeff", "\u00e9t\u00e9", "\v", "PART\r", "{ // }", "a = b // c", "/", "PART (x)", "MODULE(y) z", "a (b) = c", "a =", "a = b\tc", "PA\tRT", "\t \t",
            };
            var random = new System.Random(20261223);
            int cut = 0;
            int refused = 0;
            for (int n = 0; n < 6000; n++)
            {
                var changed = new List<string>(lines);
                for (int edits = random.Next(4); edits > 0; edits--)
                {
                    int at = random.Next(changed.Count);
                    switch (random.Next(4))
                    {
                        case 0: changed.RemoveAt(at); break;
                        case 1: changed.Insert(at, odd[random.Next(odd.Length)]); break;
                        case 2: changed[at] = odd[random.Next(odd.Length)]; break;
                        default: changed.Insert(random.Next(changed.Count), changed[at]); break;
                    }
                }
                byte[] text = Encoding.UTF8.GetBytes(string.Join(random.Next(2) == 0 ? "\n" : "\r\n", changed));
                if (SnapshotSidecarCodec.DescribeUnsafeText(text) != null)
                    continue;
                List<string> pieces = SnapshotPieces.Cut(text, random.Next(2) == 0 ? 1 : 60);
                string whole = Parsed(new List<string> { Encoding.UTF8.GetString(text) })?.ToString();
                Assert.True(whole == Parsed(pieces)?.ToString(), "differs for:\n" + Encoding.UTF8.GetString(text)
                    + "\nwhole:\n" + whole + "\npieces:\n" + Parsed(pieces));
                cut += pieces.Count > 1 ? 1 : 0;
                refused += whole == null ? 1 : 0;
            }
            Assert.True(cut > 1500 && refused > 500, "cut=" + cut + " refused=" + refused);
        }

        /// <summary>The mod limits most of a hull by itself, but by numbers that stock would take from the file too,
        /// and it asks nobody whether a number is one (Sunk Works Maritime 1.4.4).</summary>
        [Fact]
        public void ABoatHull_TakesItsSavedSizesAlone()
        {
            const string good = "hullLength = 10|beam = 4|hullDepth = 2|sideFlare = 45|longitudinalSections = 24|roundedBow = True|railingHeight = 0.3";
            const string bad = "beam = 5000|hullDepth = NaN|bowRake = Infinity|longitudinalSections = 100000|maximumHullLength = 1e9"
                + "|lengthSegments = 12|roundedBow = 7|sternRailings = |adjustedBuoyancy = 0.5|isEnabled = True";
            var ship = new ConfigNode("VESSEL");
            ConfigNode module = ship.AddNode("PART").AddNode("MODULE");
            module.AddValue("name", RacePayloadLimits.HullModuleName);
            foreach (string line in (good + "|" + bad).Split('|'))
                module.AddValue(line.Substring(0, line.IndexOf(" = ", StringComparison.Ordinal)), line.Substring(line.IndexOf(" = ", StringComparison.Ordinal) + 3));
            Assert.True(RivalFlightLoader.DropBadPlaces(ship));
            Assert.Equal("name = " + RacePayloadLimits.HullModuleName + "|" + good,
                string.Join("|", module.values.Cast<ConfigNode.Value>().Select(v => v.name + " = " + v.value)));
        }

        [Fact]
        public void EveryCommittedGhost_PassesTheLimitsOfAnUntrustedOne()
        {
            int read = 0;
            foreach (string save in new[] { "bdock-relative-recorded", "station-phasing-recorded", "cs-career-mun4" })
                foreach (string path in Directory.GetFiles(
                    Path.Combine(FixtureCorpus.HarnessSavesRoot(), save, "Parsek", "Recordings"), "*_ghost.craft"))
                {
                    ConfigNode node = GhostInPieces(path, 1);
                    Assert.Equal(GhostInPieces(path, int.MaxValue).ToString(), node.ToString());
                    Assert.True(SnapshotSidecarCodec.TryLoad(path, out ConfigNode own, out _), path);
                    Assert.Equal(own.ToString(), node.ToString());
                    Assert.True(RivalFlightLoader.DropBadPlaces(node), path);
                    read++;
                }
            Assert.True(read > 20, "read " + read);
        }

        [Fact]
        public void PartsThisInstallLacks_AreBlanked_AndAnEvaKerbalStays()
        {
            Recording rec = Recorded(1, Flown(T0, T0 + 10));
            Write(rec, Craft("mk1pod.v2", "modded.tank", "kerbalEVAFuture", "modded.tank_4294967295", "liquidEngine"));
            RivalFlight flight = FlightFor(rec);
            Assert.True(Load(flight, out string reason, name => name == "mk1pod.v2" || name == "liquidEngine"), reason);
            ConfigNode[] parts = flight.GhostVisualSnapshot.GetNodes("PART");
            // The places in the list are what the parts' parent numbers mean.
            Assert.Equal(new[] { "mk1pod.v2", null, "kerbalEVAFuture", null, "liquidEngine" },
                parts.Select(p => p.GetValue("name")).ToArray());
            Assert.Equal("100002", parts[1].GetValue("persistentId"));
            Assert.Equal("0,1.5,0", parts[1].GetValue("position"));
            Assert.Empty(parts[1].GetNodes());
            Assert.Single(parts[2].GetNodes());
            Assert.Equal("Infinity", flight.GhostVisualSnapshot.GetNode("DISCOVERY").GetValue("lifetime"));
            string line = Assert.Single(logLines, l => l.Contains("Payload loaded:"));
            Assert.Contains("parts=3 missingParts=1", line);
            Assert.Equal(new[] { "modded.tank" }, flight.MissingParts);
            line = Assert.Single(logLines, l => l.Contains("[RivalLane]") && l.Contains("Missing parts:"));
            Assert.EndsWith("rec=" + RecId + " count=1 names=modded.tank", line);

            // A craft this install has every part of has no such line.
            logLines.Clear();
            flight = FlightFor(rec);
            Assert.True(Load(flight, out reason), reason);
            Assert.Empty(flight.MissingParts);
            Assert.DoesNotContain(logLines, l => l.Contains("Missing parts:"));

            Write(rec, Craft("modded.tank"));
            Assert.Equal(RivalFlightLoader.ReasonNoParts, RefusalOf(rec, name => false));
        }

        [Theory]
        [InlineData("position", "0,NaN,0", false)]
        [InlineData("rotation", "0,0,Infinity,1", false)]
        [InlineData("position", "0,1e999,0", false)]
        [InlineData("position", "0,1e30,0", false)]
        [InlineData("title", "Nan's Engine, Inc", true)]
        [InlineData("title", "1e", true)]
        public void APartPlacedNowhere_MakesTheFlightUnplayable(string key, string value, bool loads)
        {
            Recording rec = Recorded(1, Flown(T0, T0 + 10));
            ConfigNode craft = Craft("mk1pod.v2");
            craft.GetNode("PART").SetValue(key, value, true);
            Write(rec, craft);
            if (!loads)
            {
                Assert.Equal(RivalFlightLoader.ReasonBadNumber, RefusalOf(rec));
                return;
            }
            RivalFlight flight = FlightFor(rec);
            Assert.True(Load(flight, out string reason), reason);
            Assert.Equal(value, flight.GhostVisualSnapshot.GetNode("PART").GetValue(key));
        }

        [Theory]
        [InlineData("Infinity")]
        [InlineData("NaN")]
        [InlineData("1e20")]
        [InlineData("-1e999")]
        public void AShipNamedLikeANumber_Plays(string name)
        {
            Recording rec = Recorded(1, Flown(T0, T0 + 10));
            ConfigNode craft = Craft("mk1pod.v2");
            craft.SetValue("name", name);
            ConfigNode part = craft.GetNode("PART");
            part.AddValue("title", name);
            part.GetNode("MODULE").AddValue("vesselName", name);
            Write(rec, craft);
            RivalFlight flight = FlightFor(rec);
            Assert.True(Load(flight, out string reason), reason);
            Assert.Equal(name, flight.GhostVisualSnapshot.GetValue("name"));
            part = flight.GhostVisualSnapshot.GetNode("PART");
            Assert.Equal(name, part.GetValue("title"));
            Assert.Equal(name, part.GetNode("MODULE").GetValue("vesselName"));
        }

        [Theory]
        [InlineData("ProceduralShapeCylinder", "diameter", "NaN", false)]
        [InlineData("WingProcedural", "sharedBaseLength", "1e20", false)]
        [InlineData("ProceduralFairingSide", "curve", "0,1e999,0,0,0", false)]
        [InlineData("ProceduralFairingSide", "numSegs", "10000000", false)]
        [InlineData("ProceduralFairingSide", "numSegs", "0", false)]
        [InlineData("ProceduralFairingSide", "numSideParts", "101", false)]
        [InlineData("ProceduralFairingSide", "baseConeSegments", "1e9", false)]
        [InlineData("ProceduralFairingSide", "noseConeSegments", "10000000", false)]
        [InlineData("ProceduralShapePolygon", "cornerCount", "1000000", false)]
        [InlineData("ProceduralShapeHollowTruss", "nbRods", "1000000", false)]
        [InlineData("ProceduralShapeHollowCylinder", "outerDiameter", "1e17", false)]
        [InlineData("ProceduralShapeHollowCylinder", "outerDiameter", "-1e17", false)]
        [InlineData(ProceduralPartShape.ShroudModuleName, "segments", "10000000", false)]
        [InlineData(ProceduralPartShape.ShroudModuleName, "segments", "0", false)]
        [InlineData(ProceduralPartShape.ShroudModuleName, "nSides", "10000000", false)]
        [InlineData(ProceduralPartShape.ShroudModuleName, "nSides", "0", false)]
        [InlineData(ProceduralPartShape.ShroudModuleName, "collPerSegment", "10000000", false)]
        [InlineData(ProceduralPartShape.ShroudModuleName, "outerEdgeLoops", "10000000", false)]
        [InlineData(ProceduralPartShape.ShroudModuleName, "topEdgeLoops", "10000000", false)]
        [InlineData(ProceduralPartShape.ShroudModuleName, "topWidth", "1e17", false)]
        [InlineData(ProceduralPartShape.DecouplerSizeModuleName, "diameter", "1e17", false)]
        [InlineData(ProceduralPartShape.DecouplerSizeModuleName, "modelSize", "0", false)]
        [InlineData(ProceduralPartShape.ShroudModuleName, "segments", "6", true)]
        [InlineData(ProceduralPartShape.ShroudModuleName, "nSides", "24", true)]
        [InlineData(ProceduralPartShape.ShroudModuleName, "vertOffset", "-0.1", true)]
        [InlineData(ProceduralPartShape.DecouplerSizeModuleName, "diameter", "7.5", true)]
        [InlineData(GhostTestWeightSize.ModuleName, GhostTestWeightSize.DiameterKey, "1e30", false)]
        [InlineData(GhostTestWeightSize.ModuleName, GhostTestWeightSize.DiameterKey, "1e17", false)]
        [InlineData(GhostTestWeightSize.ModuleName, GhostTestWeightSize.HeightKey, "1e17", false)]
        [InlineData(KerBalloonModule.ModuleName, KerBalloonModule.MinScaleField, "1e17", false)]
        [InlineData(KerBalloonModule.ModuleName, KerBalloonModule.MaxScaleField, "1e17", false)]
        [InlineData(KerBalloonModule.ModuleName, KerBalloonModule.MaxPressureField, "1e-30", false)]
        [InlineData(GhostTestWeightSize.ModuleName, GhostTestWeightSize.DiameterKey, "10", true)]
        [InlineData(KerBalloonModule.ModuleName, KerBalloonModule.MaxScaleField, "5", true)]
        [InlineData(KerBalloonModule.ModuleName, KerBalloonModule.MaxPressureField, "7.3", true)]
        [InlineData(KonstructionServo.ServoModuleName, KonstructionServo.DeltasField, "MastPivot,1e400,0,0", false)]
        [InlineData(KonstructionServo.ServoModuleName, KonstructionServo.DeltasField, "MastPivot,12.5,0,0,Nose,0,1,0", true)]
        [InlineData("ProceduralFairingSide", "numSegs", "12", true)]
        [InlineData("ProceduralShapePolygon", "cornerCount", "24", true)]
        [InlineData("ProceduralSRB", "thrust", "25000", true)]
        [InlineData("ProceduralShapeCylinder", "diameter", "2.5", true)]
        [InlineData("ModuleTest", "diameter", "NaN", true)]
        public void ABadSizeOfAPart_IsLeftOut(string module, string key, string value, bool stays)
        {
            Recording rec = Recorded(1, Flown(T0, T0 + 10));
            ConfigNode craft = Craft("proceduralTank");
            ConfigNode saved = craft.GetNode("PART").GetNode("MODULE");
            saved.SetValue("name", module);
            saved.AddValue(key, value);
            saved.AddValue("length", "4");
            Write(rec, craft);
            RivalFlight flight = FlightFor(rec);
            Assert.True(Load(flight, out string reason), reason);
            saved = flight.GhostVisualSnapshot.GetNode("PART").GetNode("MODULE");
            Assert.Equal(module, saved.GetValue("name"));
            Assert.Equal(stays ? value : null, saved.GetValue(key));
            Assert.Equal("4", saved.GetValue("length"));
        }

        [Fact]
        public void ABadCentreOfMass_IsRefused_AndABadPieceOfAPartFallsBack()
        {
            Recording rec = Recorded(1, Flown(T0, T0 + 10));
            ConfigNode craft = Craft("fuelLine");
            craft.AddValue("CoM", "0,Infinity,0");
            Write(rec, craft);
            Assert.Equal(RivalFlightLoader.ReasonBadNumber, RefusalOf(rec));

            craft = Craft("fuelLine");
            ConfigNode line = craft.GetNode("PART").AddNode("PARTDATA");
            line.AddValue("pos", "0,NaN,0");
            line.AddValue("rot", "0,0,0,1");
            Write(rec, craft);
            RivalFlight flight = FlightFor(rec);
            Assert.True(Load(flight, out string reason), reason);
            line = flight.GhostVisualSnapshot.GetNode("PART").GetNode("PARTDATA");
            Assert.Null(line.GetValue("pos"));
            Assert.Equal("0,0,0,1", line.GetValue("rot"));
        }

        // ----- the source -----

        [Fact]
        public void TheLoader_NeverWritesAFile_AndNeverMarksOneForWriting()
        {
            string world = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", "RaceWorld");
            string[] loaders = Directory.GetFiles(world, "RivalFlightLoader*.cs");
            Assert.NotEmpty(loaders);
            foreach (string path in loaders.Concat(new[] { Path.Combine(world, "RivalRelativeSections.cs") }))
            {
                string code = Regex.Replace(SourceTextCache.ReadAllText(path), @"//.*", "");
                foreach (string banned in new[] { "TryHealMalformedFlatFallbackTrajectory", "markDirty", ".Write(",
                    "WriteAll", "FileIOUtils", "FileMode", "StreamWriter", "File.Delete", "File.Move", "File.Copy",
                    ".Save(", "CreateDirectory", "MarkFilesDirty" })
                    Assert.False(code.Contains(banned), Path.GetFileName(path) + " names " + banned);
            }
        }
    }
}
