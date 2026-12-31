using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A coasting ghost follows its orbit's curve between recorded positions (CoastArc, todo
    /// GHOST-COAST-CHORD-BOB): the Mun orbit numbers, the gate, and every reader of the drawn
    /// position giving the same one.
    /// </summary>
    [Collection("Sequential")]
    public class CoastArcTests : IDisposable
    {
        private const double MunRadius = 200000.0;
        private const double MunMu = 6.5138398e10;
        private const double MunPeriod = 138984.38;
        private const double OrbitRadius = 230000.0;
        private const double Step = 3.0;
        private const double Start = 1000.0;

        private readonly List<string> logLines = new List<string>();

        public CoastArcTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekFlight.PlaybackBodiesForTesting = null;
            RecordedRelativeAnchorPoseResolver.ResetForTesting();
            TestBodyRegistry.Reset();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static ParsekFlightGhostPositioner OwnCatalogPositioner() =>
            new ParsekFlightGhostPositioner(null,
                new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own));

        // --- the orbit ---

        private static readonly CoastArcBody Mun = new CoastArcBody(
            Vector3d.zero, MunMu, new Vector3d(0.0, -2.0 * Math.PI / MunPeriod, 0.0));

        private static bool MunOnly(string name, out CoastArcBody body)
        {
            body = Mun;
            return name == "Mun";
        }

        // Radius, gravitational parameter and rotation period of the bodies the fixture burns fly at.
        private static readonly Dictionary<string, double[]> StockBodies = new Dictionary<string, double[]>
        {
            { "Sun", new[] { 261600000.0, 1.1723328e18, 432000.0 } }, { "Kerbin", new[] { 600000.0, 3.5316e12, 21549.425 } },
            { "Mun", new[] { MunRadius, MunMu, MunPeriod } }, { "Minmus", new[] { 60000.0, 1.7658e9, 40400.0 } },
            { "Duna", new[] { 320000.0, 3.0136321e11, 65517.859 } }, { "Ike", new[] { 130000.0, 1.8568369e10, 65517.862 } },
            { "Moho", new[] { 250000.0, 1.6860938e11, 1210000.0 } }, { "Eeloo", new[] { 210000.0, 7.4410815e10, 19460.0 } },
        };

        private static Vector3d World(TrajectoryPoint p) => World(p, MunRadius);

        private static Vector3d World(TrajectoryPoint p, double radius)
        {
            double lat = p.latitude * Math.PI / 180.0, lon = p.longitude * Math.PI / 180.0;
            double r = radius + p.altitude;
            return new Vector3d(r * Math.Cos(lat) * Math.Cos(lon), r * Math.Sin(lat),
                r * Math.Cos(lat) * Math.Sin(lon));
        }

        /// <summary>A circular 30 km Mun orbit, inclined 20 degrees, as a body-fixed sample.</summary>
        private static TrajectoryPoint OnOrbit(double ut, double lift = 0.0)
        {
            double theta = Math.Sqrt(MunMu / (OrbitRadius * OrbitRadius * OrbitRadius)) * (ut - Start);
            double inc = 20.0 * Math.PI / 180.0;
            double lat = Math.Asin(Math.Sin(theta) * Math.Sin(inc));
            double lon = Math.Atan2(Math.Sin(theta) * Math.Cos(inc), Math.Cos(theta))
                - 2.0 * Math.PI / MunPeriod * (ut - Start);
            return new TrajectoryPoint
            {
                ut = ut,
                bodyName = "Mun",
                latitude = lat * 180.0 / Math.PI,
                longitude = lon * 180.0 / Math.PI,
                altitude = OrbitRadius - MunRadius + lift,
                rotation = Quaternion.identity,
            };
        }

        private static List<TrajectoryPoint> Coast(int count = 8, double step = Step)
        {
            return Enumerable.Range(0, count).Select(i => OnOrbit(Start + i * step)).ToList();
        }

        private static TrackSection Section(List<TrajectoryPoint> frames,
            SegmentEnvironment environment = SegmentEnvironment.ExoBallistic)
        {
            return new TrackSection
            {
                environment = environment,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = frames[0].ut,
                endUT = frames[frames.Count - 1].ut,
                frames = frames,
                checkpoints = new List<OrbitSegment>(),
            };
        }

        private static bool Gate(List<TrajectoryPoint> frames, int i, CoastArcScope scope, out string reason)
        {
            return Gate(scope, i, frames[i], frames[i + 1], out reason);
        }

        private static bool Gate(CoastArcScope scope, int hint, TrajectoryPoint before, TrajectoryPoint after,
            out string reason)
        {
            return CoastArc.IsCurvedPair(scope, hint, before, after, World(before), World(after), Mun, World,
                out _, out reason);
        }

        private static Vector3d Arc(List<TrajectoryPoint> frames, int i, float t)
        {
            Assert.True(CoastArc.TryEvaluate(World(frames[i]), World(frames[i + 1]),
                frames[i + 1].ut - frames[i].ut, t, Mun, default(CoastArcKick), out Vector3d pos));
            return pos;
        }

        // --- the numbers ---

        [Fact]
        public void MunOrbit_ThreeSecondSamples_LineDipsOverAMetre_ArcStaysWithinMillimetres()
        {
            List<TrajectoryPoint> frames = Coast();
            double worstLine = 0.0, worstArc = 0.0;
            for (int i = 0; i < frames.Count - 1; i++)
            {
                Assert.True(Gate(frames, i, CoastArcScope.ForSection(Section(frames)), out string reason), reason);
                for (float t = 0f; t <= 1f; t += 0.125f)
                {
                    Vector3d truth = World(OnOrbit(frames[i].ut + t * Step));
                    worstLine = Math.Max(worstLine,
                        (Vector3d.Lerp(World(frames[i]), World(frames[i + 1]), t) - truth).magnitude);
                    worstArc = Math.Max(worstArc, (Arc(frames, i, t) - truth).magnitude);
                }
            }
            Assert.InRange(worstLine, 1.2, 1.5);
            Assert.InRange(worstArc, 0.0, 0.005);
        }

        [Fact]
        public void SamplePositions_DoNotMove()
        {
            List<TrajectoryPoint> frames = Coast();
            Assert.Equal(0.0, (Arc(frames, 2, 0f) - World(frames[2])).magnitude, 9);
            Assert.Equal(0.0, (Arc(frames, 2, 1f) - World(frames[3])).magnitude, 9);
        }

        [Fact]
        public void PairDrawnStraightBesideAPairOnItsArc_LeavesNoStep()
        {
            // The worst step the gate can make: one frame either side of a shared sample.
            List<TrajectoryPoint> frames = Coast();
            const float justBefore = 1f - 1e-4f;
            Vector3d arc = Arc(frames, 2, justBefore);
            Vector3d line = Vector3d.Lerp(World(frames[2]), World(frames[3]), justBefore);
            Assert.InRange((arc - line).magnitude, 0.0, 0.001);
        }

        [Fact]
        public void Evaluate_AgreesWithTheClosedForm()
        {
            List<TrajectoryPoint> frames = Coast();
            Vector3d a = World(frames[3]), b = World(frames[4]);
            Vector3d g = CoastArc.Acceleration(Mun, (a + b) * 0.5, (b - a) / Step);
            Vector3d closed = Vector3d.Lerp(a, b, 0.25f) - g * (0.5 * Step * Step * 0.25 * 0.75);
            Assert.InRange((Arc(frames, 3, 0.25f) - closed).magnitude, 0.0, 1e-4);
        }

        // --- the gate ---

        [Theory]
        [InlineData(SegmentEnvironment.Atmospheric)]
        [InlineData(SegmentEnvironment.ExoPropulsive)]
        [InlineData(SegmentEnvironment.SurfaceMobile)]
        [InlineData(SegmentEnvironment.SurfaceStationary)]
        [InlineData(SegmentEnvironment.Approach)]
        public void EveryOtherEnvironment_KeepsTheLine(SegmentEnvironment environment)
        {
            List<TrajectoryPoint> frames = Coast();
            Assert.False(Gate(frames, 3, CoastArcScope.ForSection(Section(frames, environment)), out string reason));
            Assert.Equal(environment == SegmentEnvironment.ExoPropulsive
                ? "dip-below-threshold" : "not-a-coast-section", reason);
        }

        [Fact]
        public void ThrustInsideACoastSection_KeepsTheLine()
        {
            // An RCS push of about a fifth of gravity (0.25 m/s2 for one step).
            List<TrajectoryPoint> frames = Coast();
            for (int i = 4; i < frames.Count; i++)
                frames[i] = OnOrbit(frames[i].ut, lift: 0.25 * Step * Step * (i - 3));
            CoastArcScope scope = CoastArcScope.ForSection(Section(frames));
            Assert.False(Gate(frames, 2, scope, out string before));
            Assert.Equal("acceleration-is-not-gravity", before);
            Assert.False(Gate(frames, 3, scope, out string after));
            Assert.Equal("acceleration-is-not-gravity", after);
            Assert.True(Gate(frames, 5, scope, out string clear), clear);
        }

        // --- under thrust ---

        private static readonly Vector3d BurnStart = new Vector3d(OrbitRadius * 0.8, OrbitRadius * 0.6, 0.0);
        private static readonly Vector3d BurnVelocity = new Vector3d(-80.0, 60.0, 520.0);
        private static readonly Vector3d BurnPush = new Vector3d(3.0, -6.0, 9.0);

        // The burn over the turning surface: position and velocity, the engine off after cutoff.
        private static Vector3d BurnAt(double seconds, double cutoff, out Vector3d velocity)
        {
            double lit = Math.Min(seconds, cutoff);
            velocity = BurnVelocity + BurnPush * lit;
            return BurnStart + BurnVelocity * seconds
                + BurnPush * (lit * lit * 0.5 + lit * (seconds - lit));
        }

        private static Vector3d Turned(Vector3d v, double degrees)
        {
            double a = degrees * Math.PI / 180.0;
            return new Vector3d(v.x * Math.Cos(a) - v.z * Math.Sin(a), v.y, v.x * Math.Sin(a) + v.z * Math.Cos(a));
        }

        /// <summary>A burning sample as the recorder stores it: the place over the surface, the velocity
        /// over the surface or an inertial one, in world axes that stood <paramref name="axes"/> degrees
        /// about the pole from today's.</summary>
        private static TrajectoryPoint BurnSample(double seconds, bool inertial, double axes, double cutoff = 1e9)
        {
            Vector3d pos = BurnAt(seconds, cutoff, out Vector3d v);
            if (inertial)
                v = Turned(v + Vector3d.Cross(Mun.AngularVelocity, pos), 360.0 / MunPeriod * seconds);
            v = Turned(v, axes);
            return new TrajectoryPoint
            {
                ut = Start + seconds, bodyName = "Mun",
                latitude = Math.Asin(pos.y / pos.magnitude) * 180.0 / Math.PI,
                longitude = Math.Atan2(pos.z, pos.x) * 180.0 / Math.PI,
                altitude = pos.magnitude - MunRadius,
                velocity = new Vector3((float)v.x, (float)v.y, (float)v.z), rotation = Quaternion.identity,
            };
        }

        [Theory]
        [InlineData(false, 0.0)]
        [InlineData(false, 131.0)]
        [InlineData(true, 0.0)]
        [InlineData(true, -77.0)]
        public void Burn_FollowsItsCurve_WhateverAxesItsVelocitiesWereRecordedIn(bool inertial, double axes)
        {
            var frames = new List<TrajectoryPoint> { BurnSample(0.0, inertial, axes), BurnSample(3.0, inertial, axes) };
            CoastArcScope scope = CoastArcScope.ForSection(Section(frames, SegmentEnvironment.ExoPropulsive));
            Vector3d a = World(frames[0]), b = World(frames[1]);
            Assert.True(CoastArc.IsCurvedPair(scope, 0, frames[0], frames[1], a, b, Mun, World,
                out CoastArcKick kick, out string reason), reason);
            double worstLine = 0.0;
            for (float t = 0f; t <= 1f; t += 0.125f)
            {
                Vector3d truth = BurnAt(t * 3.0, 1e9, out _);
                Assert.True(CoastArc.TryEvaluate(a, b, 3.0, t, Mun, kick, out Vector3d pos));
                Assert.InRange((pos - truth).magnitude, 0.0, 0.01);
                worstLine = Math.Max(worstLine, (Vector3d.Lerp(a, b, t) - truth).magnitude);
                // A loop turns the pair about the pole; its curve turns with it.
                Assert.True(CoastArc.TryEvaluate(Turned(a, 40.0), Turned(b, 40.0), 3.0, t, Mun, kick, out Vector3d turned));
                Assert.InRange((turned - Turned(pos, 40.0)).magnitude, 0.0, 1e-3);
            }
            Assert.InRange(worstLine, 12.0, 13.0);
        }

        [Fact]
        public void Burn_EngineCutInsideThePair_OrNoVelocities_KeepsTheLine()
        {
            var frames = new List<TrajectoryPoint> { BurnSample(0.0, false, 20.0, 0.6), BurnSample(1.6, false, 20.0, 0.6) };
            CoastArcScope scope = CoastArcScope.ForSection(Section(frames, SegmentEnvironment.ExoPropulsive));
            Assert.False(Gate(frames, 0, scope, out string reason));
            Assert.Equal("velocities-do-not-fit-the-positions", reason);

            List<TrajectoryPoint> bare = Coast();
            Assert.False(Gate(bare, 3, CoastArcScope.ForSection(Section(bare, SegmentEnvironment.ExoPropulsive)), out reason));
            Assert.Equal("dip-below-threshold", reason);
        }

        // Every third sample of the burns in the committed flights left out and read back from its two
        // neighbours. Two of the 10744 end up further off than the line: one by 0.3 mm, one a sample that
        // does not fit its own recorded speed.
        [Fact]
        public void Burn_HeldOutSamplesOfTheFixtureFlights_LieOnTheCurve()
        {
            ParsekLog.SuppressLogging = true;
            var line = new List<double>();
            var curve = new List<double>();
            int worse = 0;
            foreach (string file in FixtureCorpus.DistinctByContent(Directory.GetFiles(
                FixtureCorpus.HarnessSavesRoot(), "*.prec", SearchOption.AllDirectories)))
            {
                var rec = new Recording();
                if (!RecordingSidecarStore.TryProbeTrajectorySidecar(file, out TrajectorySidecarProbe probe) || !probe.Supported)
                    continue;
                RecordingSidecarStore.DeserializeTrajectorySidecar(file, probe, rec);
                foreach (TrackSection section in rec.TrackSections)
                {
                    List<TrajectoryPoint> p = CoastArcScope.ForSection(section).Samples;
                    if (p == null || section.environment != SegmentEnvironment.ExoPropulsive) continue;
                    for (int i = 0; i + 2 < p.Count; i++)
                    {
                        double dt = p[i + 2].ut - p[i].ut;
                        if (!StockBodies.TryGetValue(p[i].bodyName, out double[] b) || !(dt > 0.05)
                            || p[i + 1].bodyName != p[i].bodyName || p[i + 2].bodyName != p[i].bodyName) continue;
                        var body = new CoastArcBody(Vector3d.zero, b[1], new Vector3d(0.0, -2.0 * Math.PI / b[2], 0.0));
                        Vector3d before = World(p[i], b[0]), held = World(p[i + 1], b[0]), after = World(p[i + 2], b[0]);
                        if (!CoastArc.TryReadBurnKick(p[i].velocity, p[i + 2].velocity, before, after, dt, body,
                                out CoastArcKick kick, out _)) continue;
                        float t = (float)((p[i + 1].ut - p[i].ut) / dt);
                        Assert.True(CoastArc.TryEvaluate(before, after, dt, t, body, kick, out Vector3d drawn));
                        double onLine = (Vector3d.Lerp(before, after, t) - held).magnitude;
                        double onCurve = (drawn - held).magnitude;
                        line.Add(onLine);
                        curve.Add(onCurve);
                        if (onCurve > onLine) worse++;
                    }
                }
            }
            double At(List<double> v, double share) => v.OrderBy(x => x).ElementAt((int)((v.Count - 1) * share));
            Assert.InRange(line.Count, 9000, int.MaxValue);
            Assert.InRange(At(line, 0.5), 5.0, double.MaxValue);
            Assert.InRange(At(curve, 0.5), 0.0, 0.02);
            Assert.InRange(At(curve, 0.95), 0.0, 1.0);
            Assert.InRange(worse, 0, 10);
        }

        // Near a hover the speed across the pole no longer says how the axes stood.
        [Fact]
        public void Burn_TooSlowToReadTheTurn_KeepsTheLine()
        {
            Vector3d a = BurnStart, b = BurnStart + new Vector3d(-30.0, -20.0, 1.0);
            Assert.False(CoastArc.TryReadBurnKick(new Vector3(-20f, -10f, 0f), new Vector3(0f, -3f, 1f),
                a, b, 3.0, Mun, out _, out string reason));
            Assert.Equal("too-slow-to-read-the-turn", reason);
        }

        [Fact]
        public void PairAcrossASectionSeam_KeepsTheLine_AndReadsNoSampleBeyondIt()
        {
            List<TrajectoryPoint> frames = Coast();
            CoastArcScope scope = CoastArcScope.ForSection(Section(frames.GetRange(0, 5)));
            Assert.False(Gate(frames, 4, scope, out string reason));
            Assert.Equal("not-a-coast-section", reason);

            // The neighbour past the seam belongs to another section (a burn, say): a wild one
            // there does not decide this pair.
            frames[5] = OnOrbit(frames[5].ut, lift: 500.0);
            Assert.True(Gate(frames, 3, scope, out reason), reason);
        }

        [Fact]
        public void BodyChange_KeepsTheLine()
        {
            List<TrajectoryPoint> frames = Coast();
            TrajectoryPoint other = frames[4];
            other.bodyName = "Kerbin";
            frames[4] = other;
            Assert.False(Gate(frames, 3, CoastArcScope.ForSection(Section(frames)), out string reason));
            Assert.Equal("pair-invalid", reason);
        }

        [Fact]
        public void NoNeighbourToProveTheCoast_KeepsTheLine()
        {
            List<TrajectoryPoint> frames = Coast();
            TrajectoryPoint a = frames[2], d = frames[5];
            a.bodyName = d.bodyName = "Kerbin";
            frames[2] = a;
            frames[5] = d;
            Assert.False(Gate(frames, 3, CoastArcScope.ForSection(Section(frames)), out string reason));
            Assert.Equal("no-neighbour-sample", reason);
            Assert.False(CoastArcScope.ForSection(Section(Coast(2))).HasCurve);
        }

        [Fact]
        public void DenseSamples_KeepTheLine()
        {
            List<TrajectoryPoint> frames = Coast(8, 0.2);
            Assert.False(Gate(frames, 3, CoastArcScope.ForSection(Section(frames)), out string reason));
            Assert.Equal("dip-below-threshold", reason);
        }

        [Fact]
        public void Gate_FindsThePairWhateverIndexTheCallerHolds()
        {
            List<TrajectoryPoint> frames = Coast();
            CoastArcScope scope = CoastArcScope.ForSection(Section(frames));
            foreach (int hint in new[] { -1, 0, 3, 7, 99 })
                Assert.True(Gate(scope, hint, frames[3], frames[4], out string reason), reason);
            TrajectoryPoint replaced = frames[3];
            replaced.ut += 0.5;
            Assert.False(Gate(scope, 3, replaced, frames[4], out string miss));
            Assert.Equal("pair-not-in-section", miss);
            Assert.False(Gate(scope, 3, frames[3], frames[5], out miss));
            Assert.Equal("pair-not-in-section", miss);
        }

        [Fact]
        public void AnchorLocalOffsetAtTheSectionsFirstUT_IsRefusedByItsFrame()
        {
            // A flat point list can hold the previous Relative section's last offset in place of this
            // section's first sample. Its metres are made to read as a place a nanodegree off the
            // sample, so every measured test would accept it.
            List<TrajectoryPoint> own = Coast();
            CoastArcScope scope = CoastArcScope.ForFlatPoints(
                new List<TrackSection> { Section(own) }, own[0].ut + 1.0);
            TrajectoryPoint offset = own[0];
            offset.latitude += 1e-9;
            Assert.False(Gate(scope, 0, offset, own[1], out string reason));
            Assert.Equal("pair-not-in-section", reason);

            // The next pair's earlier neighbour is the section's own first sample, whatever the flat
            // list holds there.
            own[0] = OnOrbit(own[0].ut, lift: 500.0);
            Assert.False(Gate(scope, 1, own[1], own[2], out reason));
            Assert.Equal("acceleration-is-not-gravity", reason);
        }

        [Fact]
        public void Scope_RelativeSectionUsesItsShadow_FlatPointsOnlyAnAbsoluteSection()
        {
            List<TrajectoryPoint> frames = Coast();
            TrackSection relative = Section(frames);
            relative.referenceFrame = ReferenceFrame.Relative;
            Assert.False(CoastArcScope.ForSection(relative).HasCurve);
            relative.bodyFixedFrames = frames;
            Assert.True(CoastArcScope.ForSection(relative).HasCurve);
            TrackSection checkpoint = Section(frames);
            checkpoint.referenceFrame = ReferenceFrame.OrbitalCheckpoint;
            Assert.False(CoastArcScope.ForSection(checkpoint).HasCurve);

            double mid = Start + 10.0;
            Assert.True(CoastArcScope.ForFlatPoints(new List<TrackSection> { Section(frames) }, mid).HasCurve);
            Assert.False(CoastArcScope.ForFlatPoints(new List<TrackSection> { relative }, mid).HasCurve);
            Assert.False(CoastArcScope.ForFlatPoints(null, mid).HasCurve);
            Assert.False(default(CoastArcScope).HasCurve);
        }

        // --- the readers ---

        private static CelestialBody InstallMun()
        {
            TestBodyRegistry.Install(("Mun", MunRadius, MunMu));
            TestBodyRegistry.ResolveBodyByName("Mun", out CelestialBody mun);
            object frame = new Planetarium.CelestialFrame
            {
                X = new Vector3d(1, 0, 0), Y = new Vector3d(0, 1, 0), Z = new Vector3d(0, 0, 1),
            };
            typeof(CelestialBody).GetField("BodyFrame").SetValue(mun, frame);
            mun.angularVelocity = Mun.AngularVelocity;
            // Unity's null test reads an object with no native half as destroyed.
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(mun, new IntPtr(1));
            ParsekFlight.PlaybackBodiesForTesting = new List<CelestialBody> { mun };
            RecordedRelativeAnchorPoseResolver.BodyPoseSourceForTesting = new MunPoseSource { Body = mun };
            return mun;
        }

        private sealed class MunPoseSource : IAnchorBodyPoseSource
        {
            internal CelestialBody Body;

            public bool TryGetSurfaceWorldPosition(string bodyName, double latitude, double longitude,
                double altitude, out Vector3d worldPos)
            {
                worldPos = Body.GetWorldSurfacePosition(latitude, longitude, altitude);
                return bodyName == "Mun";
            }

            public bool TryGetBodyWorldRotation(string bodyName, out Quaternion rotation)
            {
                rotation = Quaternion.identity;
                return bodyName == "Mun";
            }

            public bool TryGetCoastArcBody(string bodyName, out CoastArcBody body)
            {
                return MunOnly(bodyName, out body);
            }
        }

        private static ParsekFlightPlaybackLane.GhostPosEntry Entry(CelestialBody body, TrajectoryPoint before,
            TrajectoryPoint after, float t)
        {
            return new ParsekFlightPlaybackLane.GhostPosEntry
            {
                bodyBefore = body,
                bodyAfter = body,
                latBefore = before.latitude, lonBefore = before.longitude, altBefore = before.altitude,
                latAfter = after.latitude, lonAfter = after.longitude, altAfter = after.altitude,
                t = t,
                pointDeltaTimeSeconds = after.ut - before.ut,
            };
        }

        [Fact]
        public void LateUpdate_DrawsTheEntryWhereUpdatePutIt()
        {
            CelestialBody mun = InstallMun();
            List<TrajectoryPoint> frames = Coast();
            CoastArcScope scope = CoastArcScope.ForSection(Section(frames));
            var positioner = OwnCatalogPositioner();
            for (float t = 0.125f; t < 1f; t += 0.125f)
            {
                ParsekFlightPlaybackLane.GhostPosEntry entry = Entry(mun, frames[3], frames[4], t);
                Vector3d line = Vector3d.Lerp(World(frames[3]), World(frames[4]), t);
                Assert.False(positioner.TryPlaceOnCoastArc(ref entry, default(CoastArcScope), 3,
                    frames[3], frames[4], out _));
                Assert.InRange((ParsekFlightGhostPositioner.ResolvePointPairPosition(entry) - line).magnitude,
                    0.0, 1e-6);

                Assert.True(positioner.TryPlaceOnCoastArc(ref entry, scope, 3, frames[3], frames[4],
                    out Vector3d update));
                Vector3d late = ParsekFlightGhostPositioner.ResolvePointPairPosition(entry);
                Assert.True(late == update, "t=" + t);
                Assert.InRange((late - Arc(frames, 3, t)).magnitude, 0.0, 1e-4);
                Assert.InRange((late - line).magnitude, 0.5, 1.5);
            }
        }

        [Fact]
        public void WorldPositionResolver_IsOnTheArcTheGhostIsDrawnOn()
        {
            // The far watch, the distance LOD and the explosion anchor read this one.
            InstallMun();
            List<TrajectoryPoint> frames = Coast();
            var positioner = OwnCatalogPositioner();
            double ut = frames[3].ut + 0.5 * Step;
            int cachedIndex = 0;
            Assert.True(positioner.TryResolvePointWorldPosition(frames, ref cachedIndex, ut, out Vector3d drawn,
                coastScope: CoastArcScope.ForSection(Section(frames))));
            Assert.InRange((drawn - Arc(frames, 3, 0.5f)).magnitude, 0.0, 1e-4);
            Assert.True(positioner.TryResolvePointWorldPosition(frames, ref cachedIndex, ut, out drawn));
            Assert.InRange((drawn - Vector3d.Lerp(World(frames[3]), World(frames[4]), 0.5f)).magnitude, 0.0, 1e-6);
        }

        // Todo GHOST-BLINKS-IN-RELATIVE-SECTION-TAIL: a Relative section closes after its last
        // sample, its anchor has no pose, and the next section starts with that sample. The query
        // refusing here reads as an infinite distance, which hides the ghost before it is drawn.
        [Theory]
        [InlineData(ReferenceFrame.Relative)]
        [InlineData(ReferenceFrame.Absolute)]
        public void PastARelativeSectionsLastSample_TheReadIsOnTheNextSectionsArc(ReferenceFrame next)
        {
            InstallMun();
            List<TrajectoryPoint> frames = Coast();
            Recording rec = SeamRecording(frames, next, frames[3].ut + 0.75 * Step);
            ParsekFlightGhostPositioner positioner = OwnCatalogPositioner();
            foreach (float t in new[] { 0.25f, 0.5f, 0.74f })
            {
                Assert.True(positioner.TryResolvePlaybackWorldPosition(
                    0, rec, null, frames[3].ut + t * Step, out Vector3d drawn), "t=" + t);
                Assert.InRange((drawn - Arc(frames, 3, t)).magnitude, 0.0, 1e-3);
            }
            // No step where the next section takes over.
            double edge = rec.TrackSections[1].startUT;
            Assert.True(positioner.TryResolvePlaybackWorldPosition(0, rec, null, edge - 1e-6, out Vector3d last));
            Assert.True(positioner.TryResolvePlaybackWorldPosition(0, rec, null, edge + 1e-6, out Vector3d first));
            Assert.InRange((last - first).magnitude, 0.0, 0.01);

            // A part that came off a ship is read there too (todo REWATCH-ENDS-IN-SECTION-TAIL-HOLE):
            // a refusal hid a probe's ghost and ended its rewatch.
            rec.ParentAnchorRecordingId = "gone";
            Assert.True(positioner.TryResolvePlaybackWorldPosition(
                0, rec, null, frames[3].ut + 0.5 * Step, out Vector3d probe));
            Assert.InRange((probe - Arc(frames, 3, 0.5f)).magnitude, 0.0, 1e-3);
        }

        // Without a shared sample the samples are steps apart. A ship of its own is drawn on the straight line between them,
        // up to UnrecordedCoastBridge.MinHoleSeconds; a part that came off a ship retires there.
        [Fact]
        public void PastARelativeSectionsLastSample_AHoleIsCrossedOnALine_AndALongOneHasNoPosition()
        {
            InstallMun();
            List<TrajectoryPoint> frames = Coast();
            Recording rec = SeamRecording(frames, ReferenceFrame.Relative, frames[3].ut + 0.75 * Step);
            List<TrajectoryPoint> next = rec.TrackSections[1].bodyFixedFrames;
            double ut = frames[3].ut + 0.5 * Step;
            var positioner = OwnCatalogPositioner();
            next.RemoveAt(0);
            Assert.True(next[0].ut - frames[3].ut <= UnrecordedCoastBridge.MinHoleSeconds);
            Assert.True(positioner.TryResolvePlaybackWorldPosition(0, rec, null, ut, out Vector3d drawn));
            Assert.InRange((drawn - Vector3d.Lerp(World(frames[3]), World(frames[4]), 0.5f)).magnitude, 0.0, 1e-3);
            rec.ParentAnchorRecordingId = "gone";
            Assert.False(positioner.TryResolvePlaybackWorldPosition(0, rec, null, ut, out _));

            rec.ParentAnchorRecordingId = null;
            while (next[0].ut - frames[3].ut <= UnrecordedCoastBridge.MinHoleSeconds)
                next.RemoveAt(0);
            Assert.False(positioner.TryResolvePlaybackWorldPosition(0, rec, null, ut, out _));
        }

        // Section 0 holds samples 0 to 3 and ends at edgeUT, section 1 samples 3 on.
        private static Recording SeamRecording(List<TrajectoryPoint> frames, ReferenceFrame next, double edgeUT)
        {
            List<TrajectoryPoint> tail = frames.GetRange(3, frames.Count - 3);
            var rec = new Recording { RecordingId = "ship", ExplicitStartUT = frames[0].ut, ExplicitEndUT = tail[tail.Count - 1].ut };
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                environment = SegmentEnvironment.ExoBallistic,
                anchorRecordingId = "gone",
                startUT = frames[0].ut,
                endUT = edgeUT,
                frames = new List<TrajectoryPoint>(),
                bodyFixedFrames = frames.GetRange(0, 4),
            });
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = next,
                environment = SegmentEnvironment.ExoBallistic,
                anchorRecordingId = next == ReferenceFrame.Relative ? "gone" : null,
                startUT = edgeUT,
                endUT = tail[tail.Count - 1].ut,
                frames = next == ReferenceFrame.Relative ? new List<TrajectoryPoint>() : tail,
                bodyFixedFrames = next == ReferenceFrame.Relative ? tail : null,
            });
            return rec;
        }

        private static RecordingTree TreeOf(params Recording[] recordings)
        {
            var tree = new RecordingTree { Id = "tree" };
            foreach (Recording rec in recordings)
            {
                rec.TreeId = tree.Id;
                tree.Recordings[rec.RecordingId] = rec;
            }
            return tree;
        }

        private static Recording Mothership(List<TrajectoryPoint> frames)
        {
            return new Recording
            {
                RecordingId = "mothership",
                VesselName = "mothership",
                Points = new List<TrajectoryPoint>(frames),
                TrackSections = new List<TrackSection> { Section(frames) },
            };
        }

        private static RelativeAnchorResolverContext Context(RecordingTree tree, bool arc,
            Func<TrajectoryPoint, Vector3d> worldOf = null)
        {
            return new RelativeAnchorResolverContext(tree, focusRecordingId: "lander", focusTreeId: tree.Id,
                absoluteWorldPositionResolver: worldOf ?? World,
                bodyWorldRotationResolver: p => Quaternion.identity,
                coastArcBodies: arc ? MunOnly : (CoastArcBodyLookup)null);
        }

        private static Vector3d Anchor(RelativeAnchorResolverContext context, string id, double ut)
        {
            Assert.True(RelativeAnchorResolver.TryResolveAnchorPose(context, id, ut,
                new HashSet<string>(StringComparer.Ordinal), out AnchorPose pose, out _));
            return pose.WorldPos;
        }

        [Fact]
        public void AnchorPose_IsWhereTheAnchorsOwnGhostIsDrawn_AndOnTheLineForTheRecorder()
        {
            List<TrajectoryPoint> frames = Coast();
            RecordingTree tree = TreeOf(Mothership(frames));
            double ut = frames[3].ut + 0.5 * Step;
            Vector3d arc = Anchor(Context(tree, arc: true), "mothership", ut);
            Assert.InRange((arc - Arc(frames, 3, 0.5f)).magnitude, 0.0, 1e-9);
            Vector3d recorder = Anchor(Context(tree, arc: false), "mothership", ut);
            Assert.Equal(0.0, (recorder - Vector3d.Lerp(World(frames[3]), World(frames[4]), 0.5f)).magnitude, 12);
            Assert.Equal(0.0, (Anchor(Context(tree, arc: true), "mothership", frames[3].ut)
                - World(frames[3])).magnitude, 9);
        }

        /// <summary>
        /// A lander flying 20 m above the mothership, sampled every 0.5 s: offsets from the
        /// anchor where the recorder put it, beside its body-fixed shadow.
        /// </summary>
        private static Recording Lander(List<TrajectoryPoint> anchorFrames, bool anchorWasAGhostOnItsLine)
        {
            var offsets = new List<TrajectoryPoint>();
            var shadow = new List<TrajectoryPoint>();
            for (double ut = anchorFrames[1].ut; ut <= anchorFrames[6].ut + 1e-9; ut += 0.5)
            {
                TrajectoryPoint truth = OnOrbit(ut, lift: 20.0);
                int i = Math.Min((int)((ut - Start) / Step + 1e-9), anchorFrames.Count - 2);
                Vector3d anchor = anchorWasAGhostOnItsLine
                    ? Vector3d.Lerp(World(anchorFrames[i]), World(anchorFrames[i + 1]),
                        (float)((ut - anchorFrames[i].ut) / Step))
                    : World(OnOrbit(ut));
                Vector3d d = World(truth) - anchor;
                shadow.Add(truth);
                offsets.Add(new TrajectoryPoint
                {
                    ut = ut, bodyName = "Mun", latitude = d.x, longitude = d.y, altitude = d.z,
                    rotation = Quaternion.identity,
                });
            }
            return new Recording
            {
                RecordingId = "lander",
                VesselName = "lander",
                Points = new List<TrajectoryPoint>(offsets),
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        environment = SegmentEnvironment.ExoBallistic,
                        referenceFrame = ReferenceFrame.Relative,
                        anchorRecordingId = "mothership",
                        startUT = offsets[0].ut,
                        endUT = offsets[offsets.Count - 1].ut,
                        frames = offsets,
                        bodyFixedFrames = shadow,
                        checkpoints = new List<OrbitSegment>(),
                    },
                },
            };
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RelativeSection_LandsOnItsTruePath_WhicheverLineItsAnchorWasMeasuredFrom(bool ghostAnchor)
        {
            List<TrajectoryPoint> frames = Coast();
            Recording lander = Lander(frames, ghostAnchor);
            RecordingTree tree = TreeOf(Mothership(frames), lander);
            RelativeAnchorResolverContext context = Context(tree, arc: true);
            TrackSection section = lander.TrackSections[0];

            RelativeAnchorResolverContext used = RelativeAnchorCoastArc.ContextForSection(context, section);
            Assert.Equal(ghostAnchor, used.CoastArcBodies == null);

            double ut = frames[3].ut + 0.5 * Step;
            TrajectoryPoint offset = section.frames.Single(p => Math.Abs(p.ut - ut) < 1e-9);
            Vector3d truth = World(OnOrbit(ut, lift: 20.0));
            var d = new Vector3d(offset.latitude, offset.longitude, offset.altitude);
            Assert.InRange((Anchor(used, "mothership", ut) + d - truth).magnitude, 0.0, 0.005);
            // The other line is the bob.
            Vector3d wrong = Anchor(Context(tree, arc: ghostAnchor), "mothership", ut) + d;
            Assert.InRange((wrong - truth).magnitude, 1.2, 1.5);

            // A child hanging off the lander resolves through it and picks the same line.
            Assert.InRange((Anchor(context, "lander", ut) - truth).magnitude, 0.0, 0.005);
            Assert.Contains(logLines, l => l.Contains("[RelativeAnchorResolver]")
                && l.Contains("coast arc anchor line") && l.Contains("measuredFrom=" + (ghostAnchor ? "line" : "arc")));
        }

        [Fact]
        public void RelativeSection_IsMeasuredOnce_AndNotForTheRecorderOrInTheAtmosphere()
        {
            List<TrajectoryPoint> frames = Coast();
            Recording lander = Lander(frames, anchorWasAGhostOnItsLine: true);
            RecordingTree tree = TreeOf(Mothership(frames), lander);
            TrackSection section = lander.TrackSections[0];

            RelativeAnchorCoastArc.ContextForSection(Context(tree, arc: false), section);
            TrackSection low = section;
            low.environment = SegmentEnvironment.Atmospheric;
            Assert.NotNull(RelativeAnchorCoastArc.ContextForSection(Context(tree, arc: true), low).CoastArcBodies);
            Assert.DoesNotContain(logLines, l => l.Contains("coast arc anchor line"));

            for (int i = 0; i < 3; i++)
                RelativeAnchorCoastArc.ContextForSection(Context(tree, arc: true), section);
            Assert.Single(logLines, l => l.Contains("coast arc anchor line"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EveryPlaybackAnchorHost_DrawsTheLanderOnItsTruePath(bool ghostAnchor)
        {
            CelestialBody mun = InstallMun();
            List<TrajectoryPoint> frames = Coast();
            Recording lander = Lander(frames, ghostAnchor);
            // The absolute stretch a boundary is measured from; the Relative section follows it.
            TrackSection section = lander.TrackSections[0];
            lander.TrackSections.Insert(0, new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = Start,
                endUT = section.startUT,
                frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment>(),
            });
            RecordingStore.AddCommittedTreeForTesting(TreeOf(Mothership(frames), lander));

            double ut = frames[3].ut + 0.5 * Step;
            TrajectoryPoint offset = section.frames.Single(p => Math.Abs(p.ut - ut) < 1e-9);
            var d = new Vector3d(offset.latitude, offset.longitude, offset.altitude);
            Vector3d truth = World(OnOrbit(ut, lift: 20.0));

            // Flight: the drawn lander.
            Assert.True(OwnCatalogPositioner().TryResolveRecordedRelativeAnchorPose(
                "lander", "mothership", 1, ut, out ParsekFlight.RelativeAnchorPose flight));
            Assert.InRange((flight.worldPos + d - truth).magnitude, 0.0, 0.005);

            // Map, tracking station and KSC.
            Assert.True(RecordedRelativeAnchorPoseResolver.TryResolveSectionAnchorPose(
                lander, section, ut, out AnchorPose map));
            Assert.InRange((map.WorldPos + d - truth).magnitude, 0.0, 0.005);

            // The anchor correction at a section boundary.
            Assert.True(new Parsek.Rendering.ProductionAnchorWorldFrameResolver(
                    name => name == "Mun" ? mun : null, null, null).TryResolveRelativeBoundaryWorldPos(
                lander, 0, Parsek.Rendering.AnchorSide.End, ut, out Vector3d boundary));
            Assert.InRange((boundary - truth).magnitude, 0.0, 0.005);
        }

        [Fact]
        public void AnchorThatDoesNotResolveYet_LeavesTheQuestionOpen_AndIsNotAskedEveryFrame()
        {
            List<TrajectoryPoint> frames = Coast();
            Recording lander = Lander(frames, anchorWasAGhostOnItsLine: true);
            RecordingTree tree = TreeOf(lander);
            TrackSection section = lander.TrackSections[0];
            int Asked() => logLines.Count(l => l.Contains("coast arc anchor line not known yet"));

            for (int i = 0; i < 12000; i++)
                Assert.NotNull(RelativeAnchorCoastArc.ContextForSection(Context(tree, arc: true), section).CoastArcBodies);
            // Asked at call 1, then after 64, 128, 256 ... 4096 more.
            Assert.Equal(8, Asked());

            Recording mothership = Mothership(frames);
            mothership.TreeId = tree.Id;
            tree.Recordings[mothership.RecordingId] = mothership;
            int calls = 0;
            while (RelativeAnchorCoastArc.ContextForSection(Context(tree, arc: true), section).CoastArcBodies != null)
                Assert.InRange(++calls, 0, RelativeAnchorCoastArc.MaxRetryCalls);
            Assert.Equal(8, Asked());
            Assert.Single(logLines, l => l.Contains("coast arc anchor line:") && l.Contains("measuredFrom=line"));
        }

        [Theory]
        [InlineData("flight")]
        [InlineData("map")]
        [InlineData("child")]
        public void AnchorThatResolvesAfter500Misses_IsMeasuredAtOnce_AndTheFirstFrameIsOnTheRightLine(string first)
        {
            CelestialBody mun = InstallMun();
            List<TrajectoryPoint> frames = Coast();
            Recording lander = Lander(frames, anchorWasAGhostOnItsLine: true);
            TrackSection section = lander.TrackSections[0];
            RecordingTree tree = TreeOf(lander);
            RecordingStore.AddCommittedTreeForTesting(tree);
            var positioner = OwnCatalogPositioner();
            double ut = frames[3].ut + 0.5 * Step;
            TrajectoryPoint offset = section.frames.Single(p => Math.Abs(p.ut - ut) < 1e-9);
            var d = new Vector3d(offset.latitude, offset.longitude, offset.altitude);
            Vector3d truth = World(OnOrbit(ut, lift: 20.0));

            bool Resolve(string reader, out Vector3d at)
            {
                bool ok;
                if (reader == "flight")
                {
                    ok = positioner.TryResolveRecordedRelativeAnchorPose("lander", "mothership", 0, ut,
                        out ParsekFlight.RelativeAnchorPose flight);
                    at = flight.worldPos + d;
                }
                else if (reader == "map")
                {
                    ok = RecordedRelativeAnchorPoseResolver.TryResolveSectionAnchorPose(lander, section, ut,
                        out AnchorPose map);
                    at = map.WorldPos + d;
                }
                else
                {
                    ok = RelativeAnchorResolver.TryResolveAnchorPose(Context(tree, arc: true), "lander", ut,
                        new HashSet<string>(StringComparer.Ordinal), out AnchorPose child, out _);
                    at = child.WorldPos;
                }
                return ok;
            }

            for (int i = 0; i < 500; i++)
                Assert.False(Resolve(first, out _));
            Assert.DoesNotContain(logLines, l => l.Contains("measuredFrom="));

            Recording mothership = Mothership(frames);
            mothership.TreeId = tree.Id;
            tree.Recordings[mothership.RecordingId] = mothership;
            foreach (string reader in new[] { first, "flight", "map", "child" })
            {
                Assert.True(Resolve(reader, out Vector3d at), reader);
                Assert.InRange((at - truth).magnitude, 0.0, 0.005);
            }
            Assert.Single(logLines, l => l.Contains("measuredFrom=line"));
        }

        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        [Fact]
        public void AnchorResolveOnACoastPair_AllocatesNothing()
        {
            // Every ghost with a recorded anchor does this every frame. The body lookups alone used
            // to allocate 8 closures and 8 delegates.
            if (AllocatedBytesMethod == null)
                return;
            // A typed delegate, not MethodInfo.Invoke: Invoke boxes the result inside the measured span.
            var allocatedBytes = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), AllocatedBytesMethod);
            InstallMun();
            List<TrajectoryPoint> frames = Coast();
            Recording lander = Lander(frames, anchorWasAGhostOnItsLine: false);
            RecordingStore.AddCommittedTreeForTesting(TreeOf(Mothership(frames), lander));
            // The player's default is verbose logging on; nothing prints again inside its interval.
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => 1024.0;
            var positioner = OwnCatalogPositioner();
            double ut = frames[3].ut + 0.5 * Step;
            bool resolved = true;
            for (int i = 0; i < 10; i++)
                resolved &= positioner.TryResolveRecordedRelativeAnchorPose("lander", "mothership", 0, ut, out _);
            long before = allocatedBytes();
            for (int i = 0; i < 1000; i++)
                resolved &= positioner.TryResolveRecordedRelativeAnchorPose("lander", "mothership", 0, ut, out _);
            long bytes = allocatedBytes() - before;
            Assert.True(resolved);
            Assert.Equal(0L, bytes);
        }

        // --- wiring ---

        private static string Source(params string[] path)
        {
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(new[]
            {
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek",
            }.Concat(path).ToArray())));
        }

        private static int Count(string text, string token)
        {
            return text.Split(new[] { token }, StringSplitOptions.None).Length - 1;
        }

        [Theory]
        [InlineData("ParsekFlightGhostPositioner.cs", "coastScope: CoastArcScope.ForSection(", 1)]
        [InlineData("ParsekFlightGhostPositioner.Loop.cs", "coastScope: CoastArcScope.ForSection(", 1)]
        [InlineData("ParsekFlightGhostPositioner.RecordedRelative.cs", "coastScope: CoastArcScope.ForSection(", 1)]
        [InlineData("ParsekFlightGhostPositioner.RecordedRelative.cs", "coastScope: seamScope", 1)]
        [InlineData("ParsekFlightGhostPositioner.WorldPosition.cs", "coastScope: seamScope", 1)]
        [InlineData("ParsekFlightGhostPositioner.BodyFixedPrimary.cs", "coastScope: CoastArcScope.ForSection(", 1)]
        [InlineData("ParsekFlightGhostPositioner.WorldPosition.cs", "coastScope: CoastArcScope.ForSection(", 3)]
        [InlineData("ParsekFlightPlaybackHost.cs", "coastScope: CoastArcScope.ForFlatPoints(", 1)]
        // The drawn ghost's own methods need a GameObject, so their hand-offs are pinned here: the
        // segment-first overload passes the scope on, the arc is drawn, and the entry the arc was
        // marked on is the one LateUpdate draws from.
        [InlineData("ParsekFlightGhostPositioner.Orbit.cs", "flatPointSections, coastScope);", 1)]
        [InlineData("ParsekFlightGhostPositioner.Points.cs", "&& TryPlaceOnCoastArc(ref entry, coastScope,", 1)]
        [InlineData("ParsekFlightGhostPositioner.Points.cs", "interpolatedPos = arcPos;", 1)]
        [InlineData("ParsekFlightGhostPositioner.Points.cs", "coastArc = ", 1)]
        [InlineData("ParsekFlightGhostPositioner.Points.cs", "lane.AddOrReplaceGhostPosEntry(entry);", 1)]
        [InlineData("ParsekFlightPlaybackHost.cs", "pos = ParsekFlightGhostPositioner.ResolvePointPairPosition(e);", 1)]
        [InlineData("ParsekFlightPlaybackHost.cs", "oastArc = ", 0)]
        [InlineData("ParsekFlightPlaybackHost.cs", "drawCoastArc: false", 1)]
        public void EveryReaderOfADrawnSectionPosition_NamesItsSection(string file, string token, int count)
        {
            Assert.Equal(count, Count(Source("Controllers", file), token));
        }

        [Fact]
        public void TheRecordersNeverAskForTheArc()
        {
            string recording = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Recording");
            string[] files = Directory.GetFiles(recording, "*Recorder*.cs");
            Assert.True(files.Length > 10);
            Assert.All(files, f => Assert.DoesNotContain("oastArc", SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(f))));
        }
    }
}
