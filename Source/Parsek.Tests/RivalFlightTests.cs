using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="RivalFlight"/> (multiplayer R3W-02): the value a rival's flight is, the coast holes
    /// it bridges or leaves undrawn, and the ways it is kept from passing as an own recording.
    /// </summary>
    [Collection("Sequential")]
    public class RivalFlightTests : IDisposable
    {
        private const double MunRadius = 200000.0;
        private const double MunMu = 6.5138398e10;
        private const double T0 = 3399200.0;

        private readonly List<string> logLines = new List<string>();

        public RivalFlightTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
        }

        private static readonly Func<string, UnrecordedCoastBridge.BridgeBody?> Bodies = name => name != "Mun"
            ? (UnrecordedCoastBridge.BridgeBody?)null
            : new UnrecordedCoastBridge.BridgeBody
            {
                Rotation = UnrecordedCoastBridgeTests.MunRotation(),
                InverseRotThresholdAltitude = 60000.0,
            };

        private static RivalFlightHeader Header(double startUT = 100.0, double endUT = 200.0)
            => new RivalFlightHeader
            {
                PlayerId = "ana",
                RecordingId = "rec1",
                TreeId = "tree1",
                VesselName = "Kerbal X",
                RecordingFormatVersion = 2,
                StartUT = startUT,
                EndUT = endUT,
                Playable = true,
                TerrainHeightAtEnd = double.NaN,
            };

        private static TrajectoryPoint At(double ut, double lat = 0.0, double lon = 0.0, double alt = 0.0,
            string body = "Mun")
            => new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = body,
                rotation = new Quaternion(0f, 0f, 0f, 1f), velocity = Vector3.zero,
                recordedGroundClearance = double.NaN,
            };

        private static TrackSection SectionOf(SegmentEnvironment env, params TrajectoryPoint[] frames)
            => new TrackSection
            {
                environment = env,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = frames[0].ut,
                endUT = frames[frames.Length - 1].ut,
                frames = frames.ToList(),
            };

        private static RivalFlight FlightOf(RivalFlightPayload payload)
        {
            var flight = new RivalFlight(Header(payload.Points[0].ut, payload.Points[payload.Points.Count - 1].ut));
            Assert.True(flight.AttachPayload(payload, Bodies, out string reason), reason);
            return flight;
        }

        private static RivalFlightPayload PayloadOf(params TrackSection[] sections)
            => new RivalFlightPayload
            {
                Points = sections.SelectMany(s => s.frames).ToList(),
                OrbitSegments = new List<OrbitSegment>(),
                TrackSections = sections.ToList(),
                PartEvents = new List<PartEvent>(),
            };

        // ----- the value -----

        [Fact]
        public void BeforeThePayload_EveryListIsEmptyAndNeverNull()
        {
            IPlaybackTrajectory f = new RivalFlight(Header());
            Assert.Empty(f.Points);
            Assert.Empty(f.OrbitSegments);
            Assert.Empty(f.TrackSections);
            Assert.Empty(f.PartEvents);
            Assert.Empty(f.FlagEvents);
            Assert.False(f.HasOrbitSegments);
            Assert.Null(f.GhostVisualSnapshot);
            Assert.Equal(100.0, f.StartUT);
            Assert.Equal(200.0, f.EndUT);
            Assert.False(((RivalFlight)f).HasPayload);
        }

        [Fact]
        public void EveryInterfaceMember_IsAHeaderFieldAPayloadFieldOrAFixedAnswer()
        {
            // A new member of the interface has to be decided for a rival, not defaulted.
            var fromHeader = new HashSet<string>
            {
                "StartUT", "EndUT", "RecordingFormatVersion", "VesselName", "TerminalStateValue",
                "QuietDestroyedEnd", "SurfacePos", "TerrainHeightAtEnd", "IsDebris", "TerminalOrbitBody",
                "TerminalOrbitSemiMajorAxis", "TerminalOrbitEccentricity", "TerminalOrbitInclination",
                "TerminalOrbitLAN", "TerminalOrbitArgumentOfPeriapsis", "TerminalOrbitMeanAnomalyAtEpoch",
                "TerminalOrbitEpoch", "EndpointPhase", "EndpointBodyName",
            };
            var fromPayload = new HashSet<string>
                { "Points", "OrbitSegments", "HasOrbitSegments", "TrackSections", "PartEvents", "GhostVisualSnapshot" };
            var fixedAnswers = new Dictionary<string, object>
            {
                { "RecordingId", "rec1/ana" },
                { "RecordedVesselGuid", null },
                { "VesselSnapshot", null },
                { "PlaybackEnabled", true },
                { "ParentAnchorRecordingId", null },
                { "LoopPlayback", false },
                { "LoopIntervalSeconds", 0.0 },
                { "LoopTimeUnit", LoopTimeUnit.Sec },
                { "LoopAnchorVesselId", 0u },
                { "LoopStartUT", 0.0 },
                { "LoopEndUT", 0.0 },
                { "StartSituation", null },
                { "LoopSyncParentIdx", -1 },
            };

            // Every header field set, so a member that forgot its field reads as a default.
            object boxed = Header();
            foreach (FieldInfo field in typeof(RivalFlightHeader).GetFields())
            {
                Type type = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
                if (type == typeof(double)) field.SetValue(boxed, 1000.0 + field.MetadataToken % 997);
                else if (type == typeof(bool)) field.SetValue(boxed, true);
                else if (type == typeof(string) && field.GetValue(boxed) == null) field.SetValue(boxed, field.Name);
                else if (type == typeof(SurfacePosition)) field.SetValue(boxed, new SurfacePosition { body = field.Name });
            }
            var header = (RivalFlightHeader)boxed;
            header.TerminalStateValue = TerminalState.Destroyed;
            header.EndpointPhase = RecordingEndpointPhase.SurfacePosition;
            // They move the end (RivalLeftoverTests, RivalPausesTests).
            header.LeftoverUntilUT = null;
            header.GoesOnUT = null;
            // It takes the ending away (RivalFlightLoaderHeaderTests).
            header.CaughtUT = null;
            IPlaybackTrajectory f = new RivalFlight(header);

            foreach (PropertyInfo member in typeof(IPlaybackTrajectory).GetProperties())
            {
                object value = member.GetValue(f, null);
                if (fixedAnswers.TryGetValue(member.Name, out object expected))
                    Assert.True(Equals(expected, value), member.Name + " = " + value);
                else if (fromHeader.Contains(member.Name))
                    Assert.True(Equals(typeof(RivalFlightHeader).GetField(member.Name).GetValue(header), value),
                        member.Name + " = " + value);
                else
                    Assert.True(fromPayload.Contains(member.Name) || member.Name == "FlagEvents",
                        "IPlaybackTrajectory." + member.Name + " has no decided answer for a rival");
            }
            Assert.Empty(f.FlagEvents);
        }

        [Theory]
        [InlineData(TerminalState.Destroyed, true, true)]
        [InlineData(TerminalState.Destroyed, false, false)]
        [InlineData(TerminalState.Landed, true, false)]
        public void QuietEnding_IsCarriedOver_AndOnlyForADestroyedFlight(TerminalState end, bool quiet, bool expected)
        {
            RivalFlightHeader h = Header();
            h.TerminalStateValue = end;
            h.QuietDestroyedEnd = quiet;
            Assert.Equal(expected, GhostPlaybackLogic.IsQuietDestroyedEnd(new RivalFlight(h)));
        }

        [Fact]
        public void AHeaderWithoutItsTwoIds_IsRefused()
        {
            RivalFlightHeader noPlayer = Header();
            noPlayer.PlayerId = "";
            RivalFlightHeader noRecording = Header();
            noRecording.RecordingId = null;
            Assert.Throws<ArgumentException>(() => new RivalFlight(noPlayer));
            Assert.Throws<ArgumentException>(() => new RivalFlight(noRecording));
        }

        [Fact]
        public void ASecondPayload_IsRefusedAndLogged_AndChangesNothing()
        {
            RivalFlight f = FlightOf(PayloadOf(SectionOf(SegmentEnvironment.ExoBallistic, At(100.0), At(200.0))));
            List<TrajectoryPoint> first = f.Points;

            Assert.False(f.AttachPayload(PayloadOf(SectionOf(SegmentEnvironment.ExoBallistic, At(1.0), At(2.0), At(3.0))),
                Bodies, out string reason));

            Assert.Equal(RivalFlight.RefusedAlreadyAttached, reason);
            Assert.Same(first, f.Points);
            Assert.Equal(100.0, f.StartUT);
            Assert.Contains(logLines, l => l.Contains("[RivalLane]") && l.Contains("Payload refused")
                && l.Contains("player=ana rec=rec1 reason=already-attached"));
        }

        [Fact]
        public void APayloadThatCannotBePlaced_IsRefused()
        {
            RivalFlightHeader unplayable = Header();
            unplayable.Playable = false;
            TrackSection relative = SectionOf(SegmentEnvironment.ExoBallistic, At(100.0), At(200.0));
            relative.referenceFrame = ReferenceFrame.Relative;

            Assert.False(new RivalFlight(Header()).AttachPayload(null, Bodies, out string reason));
            Assert.Equal(RivalFlight.RefusedNoPayload, reason);
            Assert.False(new RivalFlight(unplayable).AttachPayload(new RivalFlightPayload(), Bodies, out reason));
            Assert.Equal(RivalFlight.RefusedUnplayable, reason);
            var f = new RivalFlight(Header());
            Assert.False(f.AttachPayload(PayloadOf(relative), Bodies, out reason));
            Assert.Equal(RivalFlight.RefusedRelativeSection, reason);
            Assert.False(f.HasPayload);
            Assert.Empty(f.Points);
        }

        [Fact]
        public void StartAndEnd_EncloseThePayload()
        {
            // The header claims less than the trajectory holds.
            var f = new RivalFlight(Header(120.0, 150.0));
            Assert.True(f.AttachPayload(
                PayloadOf(SectionOf(SegmentEnvironment.ExoBallistic, At(100.0), At(200.0))), Bodies, out _));
            Assert.Equal(100.0, f.StartUT);
            Assert.Equal(200.0, f.EndUT);
            // And more: an end after the last sample stays.
            var wider = new RivalFlight(Header(50.0, 900.0));
            Assert.True(wider.AttachPayload(
                PayloadOf(SectionOf(SegmentEnvironment.ExoBallistic, At(100.0), At(200.0))), Bodies, out _));
            Assert.Equal(50.0, wider.StartUT);
            Assert.Equal(900.0, wider.EndUT);
        }

        // ----- coast holes -----

        private static TwoBodyOrbit MunOrbit(double altitude)
        {
            double r = MunRadius + altitude;
            double v = Math.Sqrt(MunMu / r);
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(r, 0.0, 0.0), new Vector3d(0.0, v, 0.0), MunMu, T0,
                out TwoBodyOrbit orbit));
            return orbit;
        }

        private static TrajectoryPoint OnOrbit(TwoBodyOrbit orbit, double ut)
        {
            orbit.GetStateAtUT(ut, out Vector3d pos, out Vector3d vel);
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                pos, UnrecordedCoastBridgeTests.MunRotation(), ut, out double lat, out double lon, out double alt));
            TrajectoryPoint p = At(ut, lat, lon, alt);
            Vector3d yup = vel.xzy;
            p.velocity = new Vector3((float)yup.x, (float)yup.y, (float)yup.z);
            return p;
        }

        // Two 60 s pieces of a low orbit with half an orbit unrecorded between them: the straight
        // line across it runs through the Mun's centre.
        private static RivalFlightPayload HalfOrbitHole(out double holeStart, out double holeEnd,
            double altitudeAfter = 30000.0)
        {
            TwoBodyOrbit orbit = MunOrbit(30000.0);
            holeStart = T0 + 60.0;
            holeEnd = holeStart + orbit.Period * 0.5;
            double end = holeEnd;
            TwoBodyOrbit after = MunOrbit(altitudeAfter);
            Func<TwoBodyOrbit, double, TrackSection> piece = (o, from) => SectionOf(SegmentEnvironment.ExoBallistic,
                Enumerable.Range(0, 241).Select(k => OnOrbit(o, from + k * 0.25)).ToArray());
            return PayloadOf(piece(orbit, T0), piece(after, end));
        }

        [Fact]
        public void AnUnrecordedCoast_IsBridgedInTheFlightsOwnSegments()
        {
            RivalFlight f = FlightOf(HalfOrbitHole(out double holeStart, out double holeEnd));
            double middle = 0.5 * (holeStart + holeEnd);

            // What the positioner reads: no section and no surface there, a segment that covers it.
            Assert.True(f.HasOrbitSegments);
            Assert.Equal(-1, TrajectoryMath.FindTrackSectionForUT(f.TrackSections, middle));
            Assert.False(TrajectoryMath.IsSurfaceAtUT(f.TrackSections, middle));
            OrbitSegment? bridge = TrajectoryMath.FindOrbitSegment(f.OrbitSegments, middle);
            Assert.True(bridge.HasValue);
            Assert.Equal(holeStart, bridge.Value.startUT);
            Assert.Equal(holeEnd, bridge.Value.endUT);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(bridge.Value, MunMu, out TwoBodyOrbit conic));
            Assert.InRange(conic.GetPositionAtUT(middle).magnitude, MunRadius + 29000.0, MunRadius + 31000.0);

            Assert.False(f.IsNotDrawnAt(middle));
            // The map readers get the bridge from the same list, and no other bridge on top of it.
            Assert.Same(f.OrbitSegments, CoastBridgePlayback.PlaybackOrbitSegments(f, Bodies));
            Assert.Null(CoastBridgePlayback.Bridges(f, Bodies));
            // A bridge is between two sections: never the flight's tail or its end.
            Assert.False(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(f, f.EndUT));
            Assert.False(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(f, middle));
            Assert.Contains(logLines, l => l.Contains("[RivalLane]") && l.Contains("Payload attached")
                && l.Contains("coastHoles=1 bridged=1 notDrawn=0"));
        }

        [Fact]
        public void ACoastNoConicFits_IsNotDrawnThroughTheBody()
        {
            // The craft changed orbit inside the hole.
            RivalFlight f = FlightOf(HalfOrbitHole(out double holeStart, out double holeEnd, altitudeAfter: 90000.0));

            Assert.False(f.HasOrbitSegments);
            Assert.True(f.IsNotDrawnAt(holeStart + 1.0));
            Assert.True(f.IsNotDrawnAt(0.5 * (holeStart + holeEnd)));
            Assert.True(f.IsNotDrawnAt(holeEnd - 1.0));
            // The recorded samples on both sides are drawn.
            Assert.False(f.IsNotDrawnAt(holeStart));
            Assert.False(f.IsNotDrawnAt(holeEnd));
            Assert.False(f.IsNotDrawnAt(T0 + 30.0));
            Assert.False(f.IsNotDrawnAt(holeEnd + 30.0));
        }

        [Fact]
        public void WithoutTheBodysConstants_AnUnprovenLineIsNotDrawn()
        {
            RivalFlightPayload payload = HalfOrbitHole(out double holeStart, out double holeEnd);
            var f = new RivalFlight(Header(T0, holeEnd + 60.0));
            Assert.True(f.AttachPayload(payload, null, out _));
            Assert.True(f.IsNotDrawnAt(0.5 * (holeStart + holeEnd)));
        }

        [Fact]
        public void ARecordedSegmentInTheHole_StaysDrawn_AndOnlyTheRestIsLeftOut()
        {
            RivalFlightPayload payload = HalfOrbitHole(out double holeStart, out double holeEnd);
            double third = (holeEnd - holeStart) / 3.0;
            payload.OrbitSegments.Add(new OrbitSegment
                { bodyName = "Mun", startUT = holeStart, endUT = holeStart + third, semiMajorAxis = 230000.0 });
            RivalFlight f = FlightOf(payload);

            Assert.Single(f.OrbitSegments);
            Assert.False(f.IsNotDrawnAt(holeStart + 0.5 * third));
            Assert.True(f.IsNotDrawnAt(holeStart + 2.0 * third));
        }

        [Fact]
        public void ACraftStandingOnTheGround_StaysDrawnAcrossAHole()
        {
            // Below the datum too, and after a drive of about 3.5 km.
            RivalFlight f = FlightOf(PayloadOf(
                SectionOf(SegmentEnvironment.SurfaceStationary, At(0.0, 10.0, 20.0, -40.0), At(10.0, 10.0, 20.0, -40.0)),
                SectionOf(SegmentEnvironment.SurfaceStationary, At(9000.0, 10.0, 21.0, 300.0), At(9010.0, 10.0, 21.0, 300.0))));
            Assert.False(f.IsNotDrawnAt(4000.0));
            Assert.False(f.HasOrbitSegments);
        }

        [Fact]
        public void AHoleBetweenTwoBodies_IsNotDrawn()
        {
            RivalFlight f = FlightOf(PayloadOf(
                SectionOf(SegmentEnvironment.ExoBallistic, At(0.0, alt: 9e5, body: "Kerbin"), At(10.0, alt: 9e5, body: "Kerbin")),
                SectionOf(SegmentEnvironment.ExoBallistic, At(500.0, alt: 9e5), At(510.0, alt: 9e5))));
            Assert.True(f.IsNotDrawnAt(250.0));
        }

        [Fact]
        public void TheLoadersOwnUndrawnWindows_AreKept()
        {
            RivalFlightPayload payload = PayloadOf(SectionOf(SegmentEnvironment.ExoBallistic, At(100.0), At(200.0)));
            payload.NotDrawnWindows = new List<RivalUtWindow> { new RivalUtWindow { StartUT = 120.0, EndUT = 130.0 } };
            RivalFlight f = FlightOf(payload);
            Assert.True(f.IsNotDrawnAt(125.0));
            Assert.False(f.IsNotDrawnAt(135.0));
        }

        // Handed over in no order, overlapping, touching and repeated, as sections out of order leave them.
        [Fact]
        public void TheUndrawnWindows_AnswerAsAWalkOverEachOfThem()
        {
            var random = new System.Random(4);
            int inside = 0;
            for (int round = 0; round < 200; round++)
            {
                var windows = new List<RivalUtWindow>();
                for (int i = random.Next(9); i > 0; i--)
                {
                    double start = 100.0 + random.Next(20);
                    windows.Add(new RivalUtWindow { StartUT = start, EndUT = start + random.Next(5) });
                }
                RivalFlightPayload payload = PayloadOf(SectionOf(SegmentEnvironment.ExoBallistic, At(100.0), At(200.0)));
                payload.NotDrawnWindows = windows.ToList();
                RivalFlight f = FlightOf(payload);
                for (double ut = 99.0; ut < 126.0; ut += 0.5)
                {
                    bool expected = windows.Exists(w => ut > w.StartUT && ut < w.EndUT);
                    Assert.Equal(expected, f.IsNotDrawnAt(ut));
                    inside += expected ? 1 : 0;
                }
            }
            Assert.InRange(inside, 1000, 9000);
        }

        // Half a million of them fit in a file of 29 KB, and every frame asks.
        [Fact]
        public void AskingAFlightWithManyUndrawnWindows_DoesNotWalkThem()
        {
            RivalFlightPayload payload = PayloadOf(SectionOf(SegmentEnvironment.ExoBallistic, At(100.0), At(200.0)));
            payload.NotDrawnWindows = Enumerable.Range(0, 300000)
                .Select(i => new RivalUtWindow { StartUT = 1000.0 + i, EndUT = 1000.5 + i }).ToList();
            RivalFlight f = FlightOf(payload);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 20000; i++)
                Assert.Equal(i % 2 == 1, f.IsNotDrawnAt(300900.0 + i % 2 * 0.25));
            Assert.InRange(clock.Elapsed.TotalSeconds, 0.0, 2.0);
        }

        // ----- never an own recording -----

        [Fact]
        public void TheType_IsNotARecordingAndHoldsNone()
        {
            Assert.True(typeof(RivalFlight).IsSealed);
            Assert.False(typeof(Recording).IsAssignableFrom(typeof(RivalFlight)));
            foreach (Type t in new[] { typeof(RivalFlight), typeof(RivalFlightHeader), typeof(RivalFlightPayload) })
            {
                foreach (FieldInfo field in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Instance | BindingFlags.Static))
                    Assert.False(field.FieldType == typeof(Recording) || field.FieldType == typeof(RecordingTree)
                        || field.FieldType == typeof(IPlaybackTrajectory), t.Name + "." + field.Name);
                // No implicit or explicit conversion either.
                Assert.Empty(t.GetMethods().Where(m => m.IsSpecialName && m.Name.StartsWith("op_", StringComparison.Ordinal)));
            }
        }

        // The code that commits, books, relays, spawns or reserves. None of it may accept a value a
        // rival flight converts to, so the compiler refuses the call.
        private static readonly Type[] OwnModelTypes =
        {
            typeof(RecordingStore), typeof(TreeCommitService), typeof(TreeDiscardService), typeof(PendingTreeSlot),
            typeof(Ledger), typeof(LedgerOrchestrator), typeof(GameStateStore), typeof(GameStateRecorder),
            typeof(GhostCommNetManager), typeof(VesselSpawner), typeof(ParsekFlightSpawnHost),
            typeof(CrewReservationManager), typeof(RemovedReplayFlags),
        };

        [Fact]
        public void NoMethodOfTheOwnModel_AcceptsARivalFlight()
        {
            Type[] rivalFaces = { typeof(RivalFlight), typeof(IPlaybackTrajectory) };
            var offenders = new List<string>();
            int methods = 0;
            foreach (Type t in OwnModelTypes)
            {
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    methods++;
                    if (m.GetParameters().Any(p => Mentions(p.ParameterType, rivalFaces)))
                        offenders.Add(t.Name + "." + m.Name);
                }
            }
            Assert.True(methods > 300, "scan broken: " + methods);
            // The scan does see one: the engine's own entry points take a trajectory list.
            Assert.Contains(typeof(GhostPlaybackEngine).GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Instance),
                m => m.Name == "UpdatePlayback" && m.GetParameters().Any(p => Mentions(p.ParameterType, rivalFaces)));
            Assert.True(offenders.Count == 0, string.Join("\n", offenders));
        }

        private static bool Mentions(Type type, Type[] wanted)
        {
            if (type.HasElementType)
                return Mentions(type.GetElementType(), wanted);
            return wanted.Contains(type) || type.IsGenericType && type.GetGenericArguments().Any(a => Mentions(a, wanted));
        }

        [Fact]
        public void ARivalWithTheSameRecordingId_NeverResolvesToTheOwnRecording()
        {
            // The rival plays a copy of this save, so the bare ids are equal.
            var own = new Recording { RecordingId = "rec1", VesselName = "Mine" };
            own.Points.Add(At(100.0));
            own.Points.Add(At(200.0));
            RecordingStore.AddRecordingWithTreeForTesting(own);
            IPlaybackTrajectory rival = new RivalFlight(Header());

            foreach (CatalogRecordingScope scope in Enum.GetValues(typeof(CatalogRecordingScope)))
                Assert.False(RecordingPlaybackCatalog.Own.TryFindRecording(rival.RecordingId, scope, out _));
            foreach (CatalogTreeOrder order in Enum.GetValues(typeof(CatalogTreeOrder)))
                Assert.False(RecordingPlaybackCatalog.Own.TryFindTreeHolding(rival.RecordingId, order, out _));
            // With no catalog handed in, the relative resolver searches the own timeline.
            Assert.False(RecordedRelativeAnchorPoseResolver.TryFindFocusRecording(rival, out _));
            // The bare id would have found it.
            Assert.True(RecordingPlaybackCatalog.Own.TryFindRecording(
                "rec1", CatalogRecordingScope.TreesThenPendingThenList, out Recording found));
            Assert.Same(own, found);
            Assert.False(RecordingPaths.ValidateRecordingId(rival.RecordingId));
        }

        [Fact]
        public void PlaybackSideEffects_FindNothingInARivalFlight()
        {
            RivalFlight f = FlightOf(PayloadOf(SectionOf(SegmentEnvironment.ExoBallistic, At(100.0), At(200.0))));

            // Flags are real, saved vessels; pick-ups remove them.
            Assert.Equal(0, GhostPlaybackLogic.ApplyFlagPickUps(f, 1e9));
            Assert.Equal(150.0, GhostPlaybackLogic.ResolveTimelineEndFlagWalkUT(f, 150.0));
            // A loop would anchor to a live vessel of this game.
            Assert.False(GhostPlaybackEngine.ShouldLoopPlayback(f));
            Assert.Null(GhostPlaybackLogic.ResolveNozzleGlowHistoryRecording(f));
        }
    }
}
