using Parsek.MapRender;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Unit coverage for the ENCOUNTER-GEOMETRY instrument's pure core
    /// (<see cref="SeamEndpointOracle"/>): at a recorded SOI handoff, is the arc the pipeline is
    /// actually rendering inside the destination body's sphere of influence, or does it dead-end
    /// outside it?
    ///
    /// <para>The two measured populations the tolerance is calibrated between are pinned here as
    /// LITERAL numbers, so the calibration is a test rather than a comment:</para>
    /// <list type="bullet">
    ///   <item><b>DEFECT (2026-06-15 looped re-aim forensics):</b> Sun-&gt;Duna 49.19 Mm against a
    ///     47,921,949 m sphere (ratio 1.027) and Kerbin-&gt;Sun 87.76 Mm against an 84,159,286 m
    ///     sphere (ratio 1.043). Both must raise <em>through <c>Evaluate</c></em> - which is an
    ///     arithmetic claim, NOT a coverage claim. The Kerbin figure is a quantity the field capture
    ///     can never construct (it is an inter-segment jump over the ORIGIN sphere, and its departure
    ///     seam's destination is the Sun, so a live sample there returns no measurement at all), so
    ///     the departure half of that defect is uncovered by the lens by construction. Only the Duna
    ///     figure is a reachable field population, and it is the one the 1.005 sizing binds on. See
    ///     the M-06 entry in todo-and-known-bugs.md.</item>
    ///   <item><b>HEALTHY (S1.8 <c>S1.8-soi-crossing-playback</c>, live-proven on the committed
    ///     duna-direct fixture):</b> the two flown seams read 10,146.3 m and 7,284.0 m against its
    ///     former 25 km pin (1 s of heliocentric travel, an upper bound: at the seam UT the sides agree to
    ///     under a metre, SoiSeamWorldGapTests). None of those may raise - that is the whole
    ///     justification for the 0.005 slack over the ideal 1.0 boundary.</item>
    /// </list>
    ///
    /// <para>Pure math: no Unity, no shared static state, so this class does NOT need the Sequential
    /// collection.</para>
    /// </summary>
    public class SeamEndpointOracleTests
    {
        // The two spheres the measured numbers were taken against (stock KSP 1.12).
        private const double KerbinSoi = 84159286.0;
        private const double DunaSoi = 47921949.0;

        [Fact]
        public void TheMeasuredDunaDefectRaises()
        {
            // 2026-06-15: Sun->Duna jump 49.19 Mm = 1.027x Duna's SOI.
            var r = SeamEndpointOracle.Evaluate(49190000.0, DunaSoi);

            Assert.True(r.HasMeasurement);
            Assert.True(r.OutsideSoi);
            Assert.InRange(r.Ratio, 1.026, 1.028);
            Assert.Equal(SeamEndpointOracle.DefaultRatioTolerance, r.RatioTolerance);
            Assert.Equal(49190000.0, r.EndpointDistanceMeters);
            Assert.Equal(DunaSoi, r.SoiRadiusMeters);
        }

        [Fact]
        public void TheMeasuredKerbinDefectRaises()
        {
            // 2026-06-15: Kerbin->Sun jump 87.76 Mm = 1.043x Kerbin's SOI.
            var r = SeamEndpointOracle.Evaluate(87760000.0, KerbinSoi);

            Assert.True(r.HasMeasurement);
            Assert.True(r.OutsideSoi);
            Assert.InRange(r.Ratio, 1.042, 1.044);
        }

        [Fact]
        public void AFaithfulLoopMissingTheDestinationEntirelyRaises()
        {
            // The far end of the defect family: an arc replayed at a loop shift the destination has
            // moved on from misses by interplanetary distances, not by a fraction of a sphere.
            var r = SeamEndpointOracle.Evaluate(2.0e11, DunaSoi);

            Assert.True(r.HasMeasurement);
            Assert.True(r.OutsideSoi);
            Assert.True(r.Ratio > 1000.0);
        }

        [Theory]
        // Deep inside the sphere (a captured arc well past entry).
        [InlineData(1.0e6, DunaSoi)]
        // Just inside.
        [InlineData(DunaSoi * 0.999, DunaSoi)]
        // EXACTLY on the sphere - the textbook correct encounter, ratio 1.0.
        [InlineData(DunaSoi, DunaSoi)]
        public void AnArcThatReachesTheSphereDoesNotRaise(double dist, double soi)
        {
            var r = SeamEndpointOracle.Evaluate(dist, soi);

            Assert.True(r.HasMeasurement);
            Assert.False(r.OutsideSoi);
            Assert.True(r.Ratio <= 1.0);
        }

        [Theory]
        // S1.8's healthy seam readings, an upper bound (1 s of heliocentric travel):
        // 10,146.3 m (Kerbin->Sun) and 7,284.0 m (Sun->Duna).
        [InlineData(KerbinSoi + 10146.3, KerbinSoi)]
        [InlineData(DunaSoi + 7284.0, DunaSoi)]
        // ...and the former 25 km pin those readings were gated against, on the tighter sphere.
        [InlineData(DunaSoi + 25000.0, DunaSoi)]
        public void TheMeasuredHealthySeamContinuityDoesNotRaise(double dist, double soi)
        {
            var r = SeamEndpointOracle.Evaluate(dist, soi);

            Assert.True(r.HasMeasurement);
            Assert.False(
                r.OutsideSoi,
                "a MEASURED healthy seam must not raise - this is the entire justification for the "
                + "0.005 slack over the ideal 1.0 boundary");
            // ...and it must clear by a real margin, not by a hair: the healthy band is ~10x below
            // the tolerance, which is ~5x below the smallest measured defect.
            Assert.True(r.Ratio < 1.001);
        }

        [Fact]
        public void TheIdealBoundaryIsExactlyOneWhenTheCallerPinsIt()
        {
            // The brief's ideal threshold, available to any caller that wants it: a correct encounter
            // is <= 1.0 BY DEFINITION, so with tolerance 1.0 exactly-on-the-sphere passes and the
            // smallest overshoot fails.
            var onSphere = SeamEndpointOracle.Evaluate(DunaSoi, DunaSoi, ratioTolerance: 1.0);
            Assert.True(onSphere.HasMeasurement);
            Assert.False(onSphere.OutsideSoi);
            Assert.Equal(1.0, onSphere.Ratio);
            Assert.Equal(1.0, onSphere.RatioTolerance);

            var justOutside = SeamEndpointOracle.Evaluate(DunaSoi + 1000.0, DunaSoi, ratioTolerance: 1.0);
            Assert.True(justOutside.HasMeasurement);
            Assert.True(justOutside.OutsideSoi);
        }

        [Fact]
        public void TheDefaultToleranceBoundaryIsInclusive()
        {
            // Exactly AT the default tolerance is not outside; a clear step beyond it is.
            double atTolerance = DunaSoi * SeamEndpointOracle.DefaultRatioTolerance;
            var at = SeamEndpointOracle.Evaluate(atTolerance, DunaSoi);
            Assert.True(at.HasMeasurement);
            Assert.False(at.OutsideSoi);

            var beyond = SeamEndpointOracle.Evaluate(DunaSoi * 1.01, DunaSoi);
            Assert.True(beyond.HasMeasurement);
            Assert.True(beyond.OutsideSoi);
        }

        [Theory]
        [InlineData(double.NaN, DunaSoi)]
        [InlineData(double.PositiveInfinity, DunaSoi)]
        [InlineData(double.NegativeInfinity, DunaSoi)]
        // A negative distance is impossible from a magnitude; treat it as a broken input, not a pass.
        [InlineData(-1.0, DunaSoi)]
        [InlineData(1.0e9, double.NaN)]
        [InlineData(1.0e9, double.PositiveInfinity)]
        // A zero / negative sphere is an unresolved or missing body, not "everything is outside".
        [InlineData(1.0e9, 0.0)]
        [InlineData(1.0e9, -1.0)]
        public void DegenerateInputsProduceNoMeasurementAndNeverRaise(double dist, double soi)
        {
            var r = SeamEndpointOracle.Evaluate(dist, soi);

            Assert.False(r.HasMeasurement);
            Assert.False(r.OutsideSoi);
            Assert.Equal(0.0, r.Ratio);
            Assert.Equal(0.0, r.EndpointDistanceMeters);
            Assert.Equal(0.0, r.SoiRadiusMeters);
            // The tolerance is still reported so a caller can log what it would have compared against.
            Assert.Equal(SeamEndpointOracle.DefaultRatioTolerance, r.RatioTolerance);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        // Below 1.0 would call a REAL encounter (inside the sphere) a defect - reject it.
        [InlineData(0.5)]
        [InlineData(0.0)]
        [InlineData(-1.0)]
        public void AnUnusableToleranceFallsBackToTheDefault(double tolerance)
        {
            var r = SeamEndpointOracle.Evaluate(DunaSoi * 0.5, DunaSoi, tolerance);

            Assert.True(r.HasMeasurement);
            Assert.Equal(SeamEndpointOracle.DefaultRatioTolerance, r.RatioTolerance);
            Assert.False(r.OutsideSoi);
        }

        [Fact]
        public void TheToleranceSeparatesTheTwoMeasuredPopulations()
        {
            // The calibration claim itself, as an assertion rather than prose: the tolerance sits
            // strictly above every measured healthy reading and strictly below every measured defect.
            double worstHealthy = (DunaSoi + 25000.0) / DunaSoi;      // the former S1.8 25 km pin
            double smallestDefect = 49190000.0 / DunaSoi;             // the 2026-06-15 Duna reading

            Assert.True(worstHealthy < SeamEndpointOracle.DefaultRatioTolerance);
            Assert.True(SeamEndpointOracle.DefaultRatioTolerance < smallestDefect);
            // ...with real margin on both sides, not a knife edge.
            Assert.True(SeamEndpointOracle.DefaultRatioTolerance - 1.0 > (worstHealthy - 1.0) * 5.0);
            Assert.True(smallestDefect - 1.0 > (SeamEndpointOracle.DefaultRatioTolerance - 1.0) * 4.0);
        }

        // --- PASS ACCOUNTING: the anti-vacuity half ---
        //
        // The instrument shipped with the raise above and no accounting, and five re-flights then
        // produced zero raises that nobody could interpret: sound geometry, or a lens that never
        // evaluated a seam? (It was the second - the drive clock sat in each recording's LAST
        // OrbitSegment, so every frame bailed on `no-cross-body-successor`.) These cells pin the two
        // pure pieces of the fix: the emit GUARD, whose whole job is to keep the first emit off a
        // ghostless frame, and the summary GRAMMAR, which has to read like the faithful-parity sibling.

        [Fact]
        public void AGhostlessPassEmitsNoSummary()
        {
            // THE load-bearing case. A pass where the lens was handed nothing has zero evaluated and
            // zero skip reasons, and MUST NOT emit: the summary rides a shared 5 s rate-limit key whose
            // window opens on the first CALL, so a ghostless emit at scene entry would swallow every
            // real reading for the following five seconds - the measured probe-frame-summary failure
            // mode on the V4 / V6M / V6T / V7M / V7T lanes, which quit 2.2-3.8 s after entry.
            Assert.False(SeamEndpointOracle.ShouldEmitPassSummary(0, 0));
        }

        [Theory]
        // Measured clean: ghosts reached the lens and every one produced a check.
        [InlineData(3, 0)]
        // The five-re-flight shape: nothing evaluated, but the lens WAS offered ghosts and skipped
        // them. This is the reading that was missing, so it must emit.
        [InlineData(0, 1)]
        [InlineData(2, 4)]
        public void APassThatTouchedTheLensEmits(int evaluated, int distinctSkipReasons)
        {
            Assert.True(SeamEndpointOracle.ShouldEmitPassSummary(evaluated, distinctSkipReasons));
        }

        [Fact]
        public void TheSummaryMirrorsTheFaithfulParityFieldGrammar()
        {
            string line = SeamEndpointOracle.FormatPassSummary(
                4, 1,
                new[]
                {
                    new System.Collections.Generic.KeyValuePair<string, int>(
                        "no-cross-body-successor", 7),
                    new System.Collections.Generic.KeyValuePair<string, int>("body-mismatch", 2),
                });

            // `<lens> summary <counter>=<n> ...` then zero-or-more ` skip.<reason>=<n>`, exactly the
            // shape of `faithful-parity summary sampled=.. overTolerance=.. skip.<reason>=<n>`.
            Assert.Equal(
                "seam-endpoint summary evaluated=4 outsideSoi=1 "
                + "skip.no-cross-body-successor=7 skip.body-mismatch=2",
                line);
        }

        [Fact]
        public void TheAllSkippedPassRendersItsReasonsAndAZeroEvaluated()
        {
            // The measured five-re-flight reading, rendered: this exact line is what would have made
            // the offline .prec reconstruction unnecessary.
            string line = SeamEndpointOracle.FormatPassSummary(
                0, 0,
                new[]
                {
                    new System.Collections.Generic.KeyValuePair<string, int>(
                        "no-cross-body-successor", 2),
                });

            Assert.Equal(
                "seam-endpoint summary evaluated=0 outsideSoi=0 skip.no-cross-body-successor=2",
                line);
        }

        [Fact]
        public void APassWithNoSkipsRendersJustTheTwoCounters()
        {
            Assert.Equal(
                "seam-endpoint summary evaluated=2 outsideSoi=0",
                SeamEndpointOracle.FormatPassSummary(
                    2, 0, new System.Collections.Generic.KeyValuePair<string, int>[0]));
            // A null tally is the same line, not a throw: the emitter must never be the thing that
            // takes the probe down.
            Assert.Equal(
                "seam-endpoint summary evaluated=2 outsideSoi=0",
                SeamEndpointOracle.FormatPassSummary(2, 0, null));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void AnUnnamedSkipReasonIsBucketedNotDropped(string reason)
        {
            // Counts must add up to the ghost-frames offered, so an unnamed bucket is still rendered.
            string line = SeamEndpointOracle.FormatPassSummary(
                0, 0,
                new[] { new System.Collections.Generic.KeyValuePair<string, int>(reason, 3) });

            Assert.Equal(
                "seam-endpoint summary evaluated=0 outsideSoi=0 skip."
                + SeamEndpointOracle.PassSummaryUnknownSkipReason + "=3",
                line);
        }

        /// <summary>
        /// Every string literal loaded by <paramref name="method"/>'s IL, in first-seen order. Read
        /// from the compiled method body rather than the source text so a reason mentioned only in a
        /// comment cannot satisfy the set (the same shape as
        /// <c>OnContractOfferedStoreTests.OnContractOffered_NoStoreAddEvent_ForAnyContract</c>).
        /// </summary>
        private static System.Collections.Generic.List<string> LoadedStringLiterals(
            System.Reflection.MethodBase method)
        {
            var found = new System.Collections.Generic.List<string>();
            System.Reflection.MethodBody body = method.GetMethodBody();
            Assert.NotNull(body);
            byte[] il = body.GetILAsByteArray();
            Assert.NotNull(il);
            System.Reflection.Module module = method.Module;
            int i = 0;
            while (i < il.Length)
            {
                // ldstr with a user-string token: the same byte inside an operand is stepped over.
                if (il[i] == 0x72 && i + 4 < il.Length && il[i + 4] == 0x70)
                {
                    int token = System.BitConverter.ToInt32(il, i + 1);
                    string literal = null;
                    try { literal = module.ResolveString(token); }
                    catch { /* not a string token after all: the coarse scan hit operand bytes */ }
                    if (literal != null && !found.Contains(literal))
                        found.Add(literal);
                    i += 5;
                }
                else
                {
                    // Coarse scan, as in the OnContractOffered IL guard: ldstr is an unambiguous
                    // single-byte opcode, so advancing one byte on everything else cannot miss one.
                    i += 1;
                }
            }
            return found;
        }

        [Fact]
        public void EveryCaptureSkipReasonRendersAsItsOwnBucket()
        {
            // The reason set is DERIVED from the capture: every string literal
            // ComputeSeamEndpointGeometry and its ResolveSeamInstants load is a skip reason (they
            // carry no other literals than the ones named below), so a reason added there without a bucket reds here.
            // The old body hard-coded a test-local array, which is exactly what let the stated
            // purpose go unmet.
            //
            // `no-usable-ratio` is the ORACLE's own bucket, not the capture's - a non-finite endpoint
            // distance OR a non-finite / non-positive SOI radius, decided at the
            // TrySampleAndEmitSeamEndpoint call site - so it is appended here by name.
            System.Reflection.MethodInfo capture = typeof(MapRenderProbe).GetMethod(
                "ComputeSeamEndpointGeometry",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(capture);

            System.Collections.Generic.List<string> literals = LoadedStringLiterals(capture);
            // The clock half of the capture, pure, hands its skip reasons back to it.
            System.Reflection.MethodInfo instants = typeof(MapRenderProbe).GetMethod(
                "ResolveSeamInstants",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(instants);
            literals.AddRange(LoadedStringLiterals(instants));
            // The two also inline the raw clock name (the destination-instant gate) and the three
            // seed kinds (the burn-ahead and raw-clock gates), which are emit-line vocabulary rather than
            // skip reasons; they are excluded BY THE PRODUCTION CONSTANTS, so a renamed constant does
            // not quietly turn into a phantom reason.
            var seedKinds = new System.Collections.Generic.List<string>
            {
                MapRenderProbe.SeamClockRaw,
                MapRenderProbe.SeamSeedKindFaithful,
                MapRenderProbe.SeamSeedKindAdjusted,
                MapRenderProbe.SeamSeedKindReaimed,
            };
            var reasons = new System.Collections.Generic.List<string>();
            foreach (string literal in literals)
                if (!seedKinds.Contains(literal))
                    reasons.Add(literal);
            foreach (string seedKind in seedKinds)
                Assert.Contains(seedKind, literals);
            Assert.Equal(14, reasons.Count);
            Assert.Contains(MapRenderProbe.SkipOrbitChangesBeforeSeam, reasons);
            Assert.Contains("no-rendered-orbit", reasons);
            Assert.Contains("propagation-threw", reasons);
            reasons.Add("no-usable-ratio");
            // A leg with no later body change in its recording is answered by the next recording.
            reasons.AddRange(LoadedStringLiterals(typeof(MapRenderProbe).GetMethod(
                "ResolveNextRecordingSeam",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)));
            Assert.Equal(19, reasons.Count);

            var tally = new System.Collections.Generic.List<
                System.Collections.Generic.KeyValuePair<string, int>>();
            foreach (string r in reasons)
                tally.Add(new System.Collections.Generic.KeyValuePair<string, int>(r, 1));

            string line = SeamEndpointOracle.FormatPassSummary(0, 0, tally);

            Assert.True(SeamEndpointOracle.ShouldEmitPassSummary(0, tally.Count));
            foreach (string r in reasons)
                Assert.Contains(" skip." + r + "=1", line);
        }

        // --- THE CAPTURE'S OWN DECISIONS (extracted pure helpers on MapRenderProbe) ---
        //
        // The Unity capture used to keep all four of its decisions inline, so the only thing any test
        // could reach was the oracle's arithmetic - "green but blind" in the sense the codebase names
        // at MapRenderProbe.OrbitRelativePositionYup. Three of the four are list/clock logic with no
        // Unity in them and are now factored out and driven here; the fourth (the getTruePositionAtUT
        // pair) still needs a live Orbit / CelestialBody and remains uncovered, stated as such in
        // ComputeSeamEndpointGeometry's doc and filed in the M-06 entry.

        private static OrbitSegment Seg(string body, double startUT, double endUT, double epoch = 0.0)
        {
            return new OrbitSegment
            {
                bodyName = body,
                startUT = startUT,
                endUT = endUT,
                epoch = epoch,
            };
        }

        [Theory]
        // Inside the first segment.
        [InlineData(5.0, 0)]
        // Exactly ON an interior boundary: half-open [start, end), so it belongs to the LATER segment.
        [InlineData(10.0, 1)]
        [InlineData(20.0, 2)]
        // The LAST segment is closed, so its endUT resolves rather than falling off the end. This is
        // the half of the rule that differs from a naive scan, and losing it would make every parked
        // end-of-recording drive clock read `no-covering-segment`.
        [InlineData(30.0, 2)]
        // Outside the chain in both directions.
        [InlineData(-1.0, -1)]
        [InlineData(30.001, -1)]
        public void TheCoveringScanUsesTheHalfOpenRuleWithAClosedLastSegment(double lookupUT, int expected)
        {
            var segs = new System.Collections.Generic.List<OrbitSegment>
            {
                Seg("Kerbin", 0.0, 10.0), Seg("Sun", 10.0, 20.0), Seg("Duna", 20.0, 30.0),
            };

            Assert.Equal(expected, Parsek.MapRenderProbe.FindCoveringOrbitSegmentIndex(segs, lookupUT));
        }

        [Fact]
        public void TheCoveringScanHandlesAnEmptyOrNullChain()
        {
            Assert.Equal(-1, Parsek.MapRenderProbe.FindCoveringOrbitSegmentIndex(null, 5.0));
            Assert.Equal(-1, Parsek.MapRenderProbe.FindCoveringOrbitSegmentIndex(
                new System.Collections.Generic.List<OrbitSegment>(), 5.0));
        }

        [Theory]
        [InlineData(true, false, "icon-lift-frame")]
        [InlineData(true, true, "icon-hidden")]
        [InlineData(false, true, "no-orbit")]
        public void AGhostTheLensIsNotAskedAbout_IsCountedWithItsReason(
            bool hasOrbit, bool hidden, string expected)
        {
            Assert.Equal(expected, SeamEndpointOracle.ResolveNotOfferedReason(hasOrbit, hidden));
        }

        [Theory]
        // measured, skipped in all, turned away before the lens
        [InlineData(1, 16, 16, SeamEndpointOracle.PassSummaryRateKeyMeasured)]
        [InlineData(0, 17, 16, SeamEndpointOracle.PassSummaryRateKeySkipOnly)]
        [InlineData(0, 16, 16, SeamEndpointOracle.PassSummaryRateKeyNotOffered)]
        [InlineData(0, 1, 0, SeamEndpointOracle.PassSummaryRateKeySkipOnly)]
        public void APassOfHiddenGhosts_DoesNotShadowTheFirstPassTheLensLookedAt(
            int evaluated, int skipped, int notOffered, string expected)
        {
            Assert.Equal(expected, SeamEndpointOracle.ResolvePassSummaryRateKey(evaluated, skipped, notOffered));
        }

        [Fact]
        public void OnlyAReaimedUnitsSeedIsCalledReaimed()
        {
            var segs = new System.Collections.Generic.List<OrbitSegment>
            {
                Seg("Sun", 0.0, 10.0, epoch: 0.0), Seg("Sun", 10.0, 20.0, epoch: 10.0), Seg("Duna", 20.0, 30.0),
            };
            OrbitSegment turned = segs[1];
            turned.longitudeOfAscendingNode = 40.0;
            string Kind(OrbitSegment? seed, bool reaimed) =>
                MapRenderProbe.ResolveSeamSeedKind(seed, segs[1], segs, reaimed);

            Assert.Equal(MapRenderProbe.SeamSeedKindNone, Kind(null, true));
            Assert.Equal(MapRenderProbe.SeamSeedKindFaithful, Kind(segs[1], false));
            Assert.Equal(MapRenderProbe.SeamSeedKindReaimed, Kind(turned, true));
            Assert.Equal(MapRenderProbe.SeamSeedKindAdjusted, Kind(turned, false));
            // Another recorded leg is a late orbit, not an arc to measure.
            Assert.Null(Kind(segs[0], false));
            // Neither is refused for a re-timed arrival, which only a re-aimed arc has.
            Assert.True(MapRenderProbe.IsRecordedSeamInstantUsable(
                MapRenderProbe.SeamSeedKindAdjusted, 999.0, 20.0));
        }

        [Theory]
        [InlineData("Sun", 21.0, null)]
        [InlineData("Kerbin", 21.0, "next-recording-same-body")]
        [InlineData("Sun", 5000.0, "next-recording-gap")]
        [InlineData(null, 0.0, "next-recording-no-orbit")]
        public void ALegThatEndsItsRecording_LooksAtTheVesselsNextOne(
            string nextBody, double nextStart, string expected)
        {
            var rec = new Recording
            {
                RecordingId = "a", ChainId = "c", ChainIndex = 0, ExplicitStartUT = 0.0, ExplicitEndUT = 20.0,
                OrbitSegments = new System.Collections.Generic.List<OrbitSegment> { Seg("Kerbin", 0.0, 20.0) },
            };
            var next = new Recording
            {
                RecordingId = "b", ChainId = "c", ChainIndex = 1,
                ExplicitStartUT = nextStart, ExplicitEndUT = 9000.0,
                OrbitSegments = new System.Collections.Generic.List<OrbitSegment>(),
            };
            if (nextBody != null)
                next.OrbitSegments.Add(Seg(nextBody, nextStart, 9000.0));

            Assert.True(GhostMapPresence.TryResolveStructuralSuccessor(
                rec, new[] { rec, next }, out Recording found, out double _));
            Assert.Equal(expected, MapRenderProbe.ResolveNextRecordingSeam(
                rec, "Kerbin", found, out OrbitSegment seg));
            if (expected == null)
                Assert.Equal(nextStart, seg.startUT);
            Assert.Equal("no-cross-body-successor",
                MapRenderProbe.ResolveNextRecordingSeam(rec, "Kerbin", null, out _));
        }

        // catches: V18T's ship, which docks at a station of the body it orbits: the docked stack's
        // recording has no orbit, and no change of body is waiting at its start.
        [Theory]
        [InlineData("Kerbin", "next-recording-same-body")]
        [InlineData("Mun", "next-recording-no-orbit")]
        [InlineData(null, "next-recording-no-orbit")]
        public void ANextRecordingWithNoOrbit_IsAroundTheBodyOfItsFirstPoint(string body, string expected)
        {
            var rec = new Recording
            {
                OrbitSegments = new System.Collections.Generic.List<OrbitSegment> { Seg("Kerbin", 0.0, 20.0) },
            };
            var next = new Recording { OrbitSegments = new System.Collections.Generic.List<OrbitSegment>() };
            next.Points.Add(new TrajectoryPoint { ut = 21.0, bodyName = body });
            Assert.Equal(expected, MapRenderProbe.ResolveNextRecordingSeam(rec, "Kerbin", next, out _));
        }

        [Fact]
        public void TheSuccessorWalkSkipsSameBodyCutsAndStopsAtTheBodyChange()
        {
            // An in-SOI segment cut (index 1) is NOT a seam; the seam is the BODY change at index 2.
            var segs = new System.Collections.Generic.List<OrbitSegment>
            {
                Seg("Sun", 0.0, 10.0), Seg("Sun", 10.0, 20.0), Seg("Duna", 20.0, 30.0),
            };

            Assert.Equal(2, Parsek.MapRenderProbe.FindCrossBodySuccessorIndex(segs, 0, "Sun"));
            Assert.Equal(2, Parsek.MapRenderProbe.FindCrossBodySuccessorIndex(segs, 1, "Sun"));
        }

        [Fact]
        public void AnOrbitChangesBeforeTheSeamOnlyWhenALegInBetweenIsAnotherOrbit()
        {
            OrbitSegment On(string body, double startUT, double endUT, double sma)
            {
                OrbitSegment s = Seg(body, startUT, endUT, startUT);
                s.semiMajorAxis = sma;
                return s;
            }
            var legs = new System.Collections.Generic.List<OrbitSegment>
            {
                On("Jool", 0.0, 10.0, 5.9e8), On("Jool", 12.0, 20.0, 3.1e8), On(null, 20.0, 21.0, 1.0),
                On("Jool", 22.0, 30.0, 3.1e8), On("Laythe", 30.0, 40.0, -2.1e6), On("Laythe", 40.0, 50.0, 6.0e5),
            };

            Assert.True(MapRenderProbe.OrbitChangesBefore(legs, 0, 4));
            // The same coast stored in two pieces, whatever their epochs.
            Assert.False(MapRenderProbe.OrbitChangesBefore(legs, 1, 4));
            Assert.False(MapRenderProbe.OrbitChangesBefore(legs, 3, 4));
            // The seam is in the vessel's next recording: every leg left counts.
            Assert.True(MapRenderProbe.OrbitChangesBefore(legs, 4, -1));
            Assert.False(MapRenderProbe.OrbitChangesBefore(legs, 5, -1));
        }

        [Fact]
        public void TheSuccessorWalkReportsNoneOnASameBodyRemainder()
        {
            // The ordinary in-SOI case, and the one the whole 2026-08-09 census turned out to be:
            // a drive clock parked in the chain's last leg has no cross-body successor at all.
            var segs = new System.Collections.Generic.List<OrbitSegment>
            {
                Seg("Kerbin", 0.0, 10.0), Seg("Kerbin", 10.0, 20.0),
            };

            Assert.Equal(-1, Parsek.MapRenderProbe.FindCrossBodySuccessorIndex(segs, 0, "Kerbin"));
            Assert.Equal(-1, Parsek.MapRenderProbe.FindCrossBodySuccessorIndex(segs, 1, "Kerbin"));
        }

        [Fact]
        public void TheSuccessorWalkIgnoresUnnamedSegmentsRatherThanCallingThemAChange()
        {
            var segs = new System.Collections.Generic.List<OrbitSegment>
            {
                Seg("Sun", 0.0, 10.0), Seg(null, 10.0, 20.0), Seg("", 20.0, 30.0),
                Seg("Duna", 30.0, 40.0),
            };

            Assert.Equal(3, Parsek.MapRenderProbe.FindCrossBodySuccessorIndex(segs, 0, "Sun"));
            Assert.Equal(-1, Parsek.MapRenderProbe.FindCrossBodySuccessorIndex(segs, 0, null));
        }

        [Fact]
        public void TheSeamClockMapsBakedAndRawToDifferentInstants()
        {
            const double coveringEpoch = 1000.0;
            const double shift = 500.0;
            const double recordedSeamUT = 2000.0;

            // BAKED (production): the rendered epoch carries seg.epoch + loopShift, so the recorded
            // seam instant maps forward onto the live clock.
            double baked = Parsek.MapRenderProbe.ResolveSeamUTOnRenderedClock(
                coveringEpoch + shift, coveringEpoch, shift, recordedSeamUT, out string bakedName);
            Assert.Equal("baked", bakedName);
            Assert.Equal(recordedSeamUT + shift, baked);

            // RAW (legacy): the rendered epoch IS the recorded epoch, so the recorded clock is read
            // directly. Flipping these two arms is the regression this cell exists to catch - it moves
            // the sample by the whole loop shift and nothing else would notice.
            double raw = Parsek.MapRenderProbe.ResolveSeamUTOnRenderedClock(
                coveringEpoch, coveringEpoch, shift, recordedSeamUT, out string rawName);
            Assert.Equal("raw", rawName);
            Assert.Equal(recordedSeamUT, raw);
        }

        [Fact]
        public void ANeitherConventionConicIsLabelledAssumedLiveAndStillMapped()
        {
            // The load-bearing fallback: a re-aimed conic matches NEITHER convention, and the director
            // still drives it at the live clock. It must take the baked mapping under an honest label,
            // never be skipped here - gating on the epoch convention would blind the instrument to the
            // exact population the defect lives in.
            double seamUT = Parsek.MapRenderProbe.ResolveSeamUTOnRenderedClock(
                987654.0, 1000.0, 500.0, 2000.0, out string name);

            Assert.Equal("assumed-live", name);
            Assert.Equal(2500.0, seamUT);
        }

        [Fact]
        public void AFaithfulOrUnknownSeedKeepsTheRecordedSeamInstant()
        {
            // Nothing about a faithful (or absent) seed says the recorded chain is not what is being
            // drawn, so the recorded seam stands even when the numbers happen to differ.
            Assert.True(Parsek.MapRenderProbe.IsRecordedSeamInstantUsable(
                Parsek.MapRenderProbe.SeamSeedKindFaithful, 1000.0, 9.0e6));
            Assert.True(Parsek.MapRenderProbe.IsRecordedSeamInstantUsable(
                Parsek.MapRenderProbe.SeamSeedKindNone, 1000.0, 9.0e6));
        }

        [Fact]
        public void ANonRetimedReaimedSeedStillMeasures()
        {
            // The DIRECT re-aim path: candidate step 0 is the recorded tof and the render span falls
            // back to the recorded arrival, so the seed's own end IS the recorded seam. This is the
            // population V4's census reading sits in, and the guard must not take it away.
            Assert.True(Parsek.MapRenderProbe.IsRecordedSeamInstantUsable(
                Parsek.MapRenderProbe.SeamSeedKindReaimed, 9.0e6, 9.0e6));
            // Sub-second bookkeeping noise is not a re-timing.
            Assert.True(Parsek.MapRenderProbe.IsRecordedSeamInstantUsable(
                Parsek.MapRenderProbe.SeamSeedKindReaimed,
                9.0e6 + Parsek.MapRenderProbe.SeamRetimeToleranceSeconds, 9.0e6));
        }

        [Fact]
        public void ARetimedReaimedSeedRefusesTheRecordedSeamInstant()
        {
            // The F2 parking-departure path: the tof search is centred on the geometric Hohmann time,
            // so the arc arrives DAYS before the recorded arrival. Measuring it at the recorded seam is
            // wrong, not merely uncalibrated - the destination has moved on by orders of magnitude more
            // than the 1.005 tolerance, so the sample must be refused rather than reported.
            const double recordedSeam = 9.0e6;
            Assert.False(Parsek.MapRenderProbe.IsRecordedSeamInstantUsable(
                Parsek.MapRenderProbe.SeamSeedKindReaimed, recordedSeam - 2.9e6, recordedSeam));
            // Direction-agnostic: the clamp makes a forward re-time degrade to full-span, but the
            // predicate should not depend on that holding.
            Assert.False(Parsek.MapRenderProbe.IsRecordedSeamInstantUsable(
                Parsek.MapRenderProbe.SeamSeedKindReaimed, recordedSeam + 2.9e6, recordedSeam));
        }

        [Fact]
        public void ANonFiniteSeedEndKeepsTheSampleRatherThanInventingASkip()
        {
            // Fail-open on the comparison itself: with nothing to disagree with, the guard can only
            // ever narrow the measured set on a finite, materially different seed end.
            const double recordedSeam = 9.0e6;
            Assert.True(Parsek.MapRenderProbe.IsRecordedSeamInstantUsable(
                Parsek.MapRenderProbe.SeamSeedKindReaimed, double.NaN, recordedSeam));
            Assert.True(Parsek.MapRenderProbe.IsRecordedSeamInstantUsable(
                Parsek.MapRenderProbe.SeamSeedKindReaimed, double.PositiveInfinity, recordedSeam));
            Assert.True(Parsek.MapRenderProbe.IsRecordedSeamInstantUsable(
                Parsek.MapRenderProbe.SeamSeedKindReaimed, 1000.0, double.NaN));
        }
        // ---------------------------------------------------------------------------------
        // Pass-summary RATE-LIMIT KEY: the census must be readable at the seam on a short lane
        // ---------------------------------------------------------------------------------

        [Fact]
        public void AMeasuringPassAndASkipOnlyPassRideDIFFERENTRateLimitKeys()
        {
            // THE FIX for V12A-eeloo-loop-arrival's measured blocker. Jump 1 of that lane emitted
            // `evaluated=0 outsideSoi=0 skip.no-usable-ratio=1` at currentUT=53970043.597 and, on the
            // old SINGLE shared key, primed the 5.0 s limiter for the whole remaining ~55 s lane -
            // arrival bracket included. Two classes, two budgets: a pass that measured NOTHING can no
            // longer shadow the first pass that measured something.
            string skipOnly = SeamEndpointOracle.ResolvePassSummaryRateKey(0);
            string measured = SeamEndpointOracle.ResolvePassSummaryRateKey(1);
            Assert.NotEqual(skipOnly, measured);
            Assert.Equal(SeamEndpointOracle.PassSummaryRateKeySkipOnly, skipOnly);
            Assert.Equal(SeamEndpointOracle.PassSummaryRateKeyMeasured, measured);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(37)]
        public void EveryMeasuringPassSharesTheOneMeasuredKey(int evaluated)
        {
            // The split is by CLASS, not per-pass: within a class the 5.0 s limiter is untouched, so
            // the change cannot raise steady-state log volume beyond one extra line per 5 s.
            Assert.Equal(
                SeamEndpointOracle.PassSummaryRateKeyMeasured,
                SeamEndpointOracle.ResolvePassSummaryRateKey(evaluated));
        }

        [Fact]
        public void TheGhostlessFrameGuardIsUNCHANGEDByTheKeySplit()
        {
            // The key split is additive: ShouldEmitPassSummary still refuses a pass that never reached
            // the lens, so neither key can be primed at scene entry (the probe-frame-summary failure
            // mode the guard was written for).
            Assert.False(SeamEndpointOracle.ShouldEmitPassSummary(0, 0));
            Assert.True(SeamEndpointOracle.ShouldEmitPassSummary(0, 1));
            Assert.True(SeamEndpointOracle.ShouldEmitPassSummary(1, 0));
        }
    
        // --- Faithful phase-locked seeds (todo SEAM-ENDPOINT-LENS-FORBID-ON-PHASE-LOCKED-MOON-LOOPS) ---

        // Stock Mun, the values FlightGlobalsBodyInfo derives (OrbitalVelocity = 2 pi a / T).
        private const double MunSma = 12000000.0;
        private const double MunPeriod = 138984.376;
        private const double MunSoi = 2429559.1;
        private static readonly double MunSpeed = 2.0 * System.Math.PI * MunSma / MunPeriod;

        // GS-13's first flight (run 2026-11-22_0456): the faithful Mun replay's loop shift and ratio.
        private const double Gs13LoopShift = 280142.5;
        private const double Gs13Ratio = 1.0526;

        private sealed class MunBodyInfo : IBodyInfo
        {
            public double RotationPeriod(string b) => double.NaN;
            public double OrbitPeriod(string b) => b == "Mun" ? MunPeriod : double.NaN;
            public string ReferenceBodyName(string b) => b == "Mun" ? "Kerbin" : null;
            public double SoiRadius(string b) => b == "Mun" ? MunSoi : double.NaN;
            public double OrbitalVelocity(string b) => b == "Mun" ? MunSpeed : double.NaN;
            public double GravParameter(string b) => double.NaN;
            public double Radius(string b) => double.NaN;
            public bool TryGetVesselOrbit(uint pid, string guid, out double p, out string ob)
            { p = double.NaN; ob = null; return false; }
        }

        [Fact]
        public void FaithfulSeed_Gs13Numbers_PassUnderThePhaseLockAllowance()
        {
            var d = MapRenderProbe.ResolveSeamRatioTolerance(true, true, Gs13LoopShift, "Mun", new MunBodyInfo());

            Assert.Equal(SeamEndpointOracle.ToleranceSourcePhaseLock, d.Source);
            // 280142.5 - 2 x 138984.376 = 2173.748 s, inside the band SOI / speed = ~4478.5 s.
            Assert.InRange(d.PhaseResidualSeconds, 2173.7, 2173.8);
            Assert.InRange(d.PhaseLockBoundSeconds, 4478.0, 4479.0);
            // 1.005 + 2173.748 x 542.49 / 2429559.1 = ~1.4904.
            Assert.InRange(d.Tolerance, 1.489, 1.492);

            var r = SeamEndpointOracle.Evaluate(Gs13Ratio * MunSoi, MunSoi, d.Tolerance);
            Assert.True(r.HasMeasurement);
            Assert.False(r.OutsideSoi);
            Assert.Equal(d.Tolerance, r.RatioTolerance);

            // The same reading against the re-aim default is the raise GS-13 read.
            Assert.True(SeamEndpointOracle.Evaluate(Gs13Ratio * MunSoi, MunSoi).OutsideSoi);
        }

        [Fact]
        public void FaithfulSeed_FarOutsideTheResidualBound_StillRaises()
        {
            var d = MapRenderProbe.ResolveSeamRatioTolerance(true, true, Gs13LoopShift, "Mun", new MunBodyInfo());

            // The destination cannot have moved more than residual x speed: an arc 1.6 SOI out is a
            // real dead-end, not the residual.
            var r = SeamEndpointOracle.Evaluate(1.6 * MunSoi, MunSoi, d.Tolerance);
            Assert.True(r.OutsideSoi);
        }

        [Fact]
        public void FaithfulSeed_NotPhaseLockedAtThisShift_KeepsTheDefault()
        {
            // A quarter Mun period of residual (~34746 s) is far outside the ~4478 s band.
            double shift = 2.0 * MunPeriod + 0.25 * MunPeriod;
            var d = MapRenderProbe.ResolveSeamRatioTolerance(true, true, shift, "Mun", new MunBodyInfo());

            Assert.Equal(SeamEndpointOracle.ToleranceSourceFaithfulUnlocked, d.Source);
            Assert.Equal(SeamEndpointOracle.DefaultRatioTolerance, d.Tolerance);
            Assert.True(SeamEndpointOracle.Evaluate(Gs13Ratio * MunSoi, MunSoi, d.Tolerance).OutsideSoi);
        }

        [Fact]
        public void FaithfulSeed_ResidualAtTheBandEdge_AllowsOneSoiRadius()
        {
            var info = new MunBodyInfo();
            double bound = MunSoi / MunSpeed;
            var d = MapRenderProbe.ResolveSeamRatioTolerance(true, true, 2.0 * MunPeriod + bound * (1.0 - 1e-9), "Mun", info);

            Assert.Equal(SeamEndpointOracle.ToleranceSourcePhaseLock, d.Source);
            Assert.InRange(d.Tolerance, SeamEndpointOracle.DefaultRatioTolerance + 1.0 - 1e-6,
                SeamEndpointOracle.DefaultRatioTolerance + 1.0 + 1e-6);

            // Just past the band edge the destination is not phase-locked.
            var past = MapRenderProbe.ResolveSeamRatioTolerance(true, true, 2.0 * MunPeriod + bound * 1.001, "Mun", info);
            Assert.Equal(SeamEndpointOracle.ToleranceSourceFaithfulUnlocked, past.Source);
        }

        [Fact]
        public void FaithfulSeed_NegativeShift_UsesTheCircularResidual()
        {
            var d = MapRenderProbe.ResolveSeamRatioTolerance(true, true, -Gs13LoopShift, "Mun", new MunBodyInfo());

            Assert.Equal(SeamEndpointOracle.ToleranceSourcePhaseLock, d.Source);
            Assert.InRange(d.PhaseResidualSeconds, 2173.7, 2173.8);
        }

        [Theory]
        [InlineData(280142.5, 138984.376)]
        [InlineData(-280142.5, 138984.376)]
        [InlineData(1000.0, 138984.376)]
        [InlineData(277968.752, 138984.376)]
        [InlineData(5.0, 0.0)]
        public void CircularPhaseError_MatchesMissionPeriodicity(double delta, double period)
        {
            Assert.Equal(MissionPeriodicity.CircularPhaseError(delta, period),
                SeamEndpointOracle.CircularPhaseErrorSeconds(delta, period));
        }

        [Fact]
        public void FaithfulSeed_BandIsMissionPeriodicitysOrbitalTolerance()
        {
            var info = new MunBodyInfo();
            var d = MapRenderProbe.ResolveSeamRatioTolerance(true, true, Gs13LoopShift, "Mun", info);
            double expected = MissionPeriodicity.ToleranceSecondsFor(new PhaseConstraint
            {
                Kind = ConstraintKind.Orbital, BodyName = "Mun", PeriodSeconds = MunPeriod,
            }, info);
            Assert.Equal(expected, d.PhaseLockBoundSeconds);
        }

        [Fact]
        public void FaithfulSeed_OnAnUnshiftedClock_KeepsTheDefault()
        {
            // raw / assumed-live frames: the conic was not moved by the shift, so there is no
            // residual to allow (the creation-frame raw readings stay visible).
            var d = MapRenderProbe.ResolveSeamRatioTolerance(true, false, Gs13LoopShift, "Mun", new MunBodyInfo());

            Assert.Equal(SeamEndpointOracle.ToleranceSourceFaithfulUnshiftedClock, d.Source);
            Assert.Equal(SeamEndpointOracle.DefaultRatioTolerance, d.Tolerance);
            Assert.True(SeamEndpointOracle.Evaluate(Gs13Ratio * MunSoi, MunSoi, d.Tolerance).OutsideSoi);
        }

        [Theory]
        // A leg cut or turned for display flies the recorded trajectory at the loop's shift too.
        [InlineData(MapRenderProbe.SeamSeedKindFaithful, MapRenderProbe.SeamClockBaked, SeamEndpointOracle.ToleranceSourcePhaseLock)]
        [InlineData(MapRenderProbe.SeamSeedKindAdjusted, MapRenderProbe.SeamClockBaked, SeamEndpointOracle.ToleranceSourcePhaseLock)]
        [InlineData(MapRenderProbe.SeamSeedKindAdjusted, MapRenderProbe.SeamClockRaw, SeamEndpointOracle.ToleranceSourceFaithfulUnshiftedClock)]
        [InlineData(MapRenderProbe.SeamSeedKindReaimed, MapRenderProbe.SeamClockBaked, SeamEndpointOracle.ToleranceSourceDefault)]
        [InlineData(MapRenderProbe.SeamSeedKindNone, MapRenderProbe.SeamClockBaked, SeamEndpointOracle.ToleranceSourceDefault)]
        public void ThePhaseLockAllowance_GoesToEverySeedThatReplaysTheRecordedLeg(
            string seedKind, string clock, string expectedSource)
        {
            var d = MapRenderProbe.ResolveSeamRatioTolerance(
                seedKind, clock, Gs13LoopShift, "Mun", new MunBodyInfo());

            Assert.Equal(expectedSource, d.Source);
            Assert.Equal(expectedSource != SeamEndpointOracle.ToleranceSourcePhaseLock,
                SeamEndpointOracle.Evaluate(Gs13Ratio * MunSoi, MunSoi, d.Tolerance).OutsideSoi);
        }

        [Fact]
        public void ReaimedSeed_KeepsTheDefaultUnchanged()
        {
            var d = MapRenderProbe.ResolveSeamRatioTolerance(false, true, Gs13LoopShift, "Mun", new MunBodyInfo());

            Assert.Equal(SeamEndpointOracle.ToleranceSourceDefault, d.Source);
            Assert.Equal(SeamEndpointOracle.DefaultRatioTolerance, d.Tolerance);
            Assert.True(SeamEndpointOracle.Evaluate(Gs13Ratio * MunSoi, MunSoi, d.Tolerance).OutsideSoi);
            // The measured re-aim defect still raises at the default.
            Assert.True(SeamEndpointOracle.Evaluate(49190000.0, DunaSoi, d.Tolerance).OutsideSoi);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        public void FaithfulSeed_NoUsableLoopShift_KeepsTheDefault(double shift)
        {
            var d = MapRenderProbe.ResolveSeamRatioTolerance(true, true, shift, "Mun", new MunBodyInfo());

            Assert.Equal(SeamEndpointOracle.ToleranceSourceDefault, d.Source);
            Assert.Equal(SeamEndpointOracle.DefaultRatioTolerance, d.Tolerance);
        }

        [Fact]
        public void FaithfulSeed_ExactWholePeriodShift_IsTheDefault()
        {
            var d = MapRenderProbe.ResolveSeamRatioTolerance(true, true, 2.0 * MunPeriod, "Mun", new MunBodyInfo());

            Assert.Equal(SeamEndpointOracle.ToleranceSourcePhaseLock, d.Source);
            Assert.InRange(d.Tolerance, SeamEndpointOracle.DefaultRatioTolerance,
                SeamEndpointOracle.DefaultRatioTolerance + 1e-9);
        }

        [Fact]
        public void FaithfulSeed_NoBodyData_KeepsTheDefault()
        {
            var info = new MunBodyInfo();
            var unknown = MapRenderProbe.ResolveSeamRatioTolerance(true, true, Gs13LoopShift, "Duna", info);
            var noInfo = MapRenderProbe.ResolveSeamRatioTolerance(true, true, Gs13LoopShift, "Mun", null);
            var noName = MapRenderProbe.ResolveSeamRatioTolerance(true, true, Gs13LoopShift, null, info);

            foreach (var d in new[] { unknown, noInfo, noName })
            {
                Assert.Equal(SeamEndpointOracle.ToleranceSourceFaithfulNoBodyData, d.Source);
                Assert.Equal(SeamEndpointOracle.DefaultRatioTolerance, d.Tolerance);
            }
        }
    }
}
