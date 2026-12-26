using System;
using System.Collections.Generic;
using Parsek.Display;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The polyline head publish (map icons plan step 5, todo MAP-ICON-POLYLINE-HEAD-PUBLISH):
    /// the pure head math the decide pass applies to a leg's two bracket samples, the
    /// same-frame read, and the resolver's PolylineHead source. The native Unity rotations the
    /// draw uses (FromToRotation, Slerp) cannot run headless; the in-game cell
    /// <c>PolylineHeadPublish_MatchesTheDrawnHead</c> compares against them live.
    /// </summary>
    [Collection("Sequential")]
    public class PolylineHeadMathTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public PolylineHeadMathTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static readonly double[] Uts = { 100.0, 110.0, 120.0, 130.0, 140.0 };

        // ---- the drawn bracket ----

        [Fact]
        public void Bracket_InteriorHead_IsTheMarkerRidePair_WithAnExactFraction()
        {
            Assert.True(PolylineHeadMath.TryResolveDrawnHeadBracket(
                Uts, Uts.Length, 115.0, 0, 4, out int idx, out double frac, out bool moved));
            GhostTrajectoryPolylineRenderer.ResolveMarkerBracket(Uts, Uts.Length, 115.0, out int rideIdx, out _);
            Assert.Equal(rideIdx, idx);
            Assert.Equal(1, idx);
            Assert.Equal(0.5, frac, 12);
            Assert.False(moved);
        }

        [Fact]
        public void Bracket_HeadOutsideTheLeg_ClampsToTheEndSamples()
        {
            Assert.True(PolylineHeadMath.TryResolveDrawnHeadBracket(
                Uts, Uts.Length, 50.0, 0, 4, out int idx, out double frac, out _));
            Assert.Equal(0, idx);
            Assert.Equal(0.0, frac);
            Assert.True(PolylineHeadMath.TryResolveDrawnHeadBracket(
                Uts, Uts.Length, 999.0, 0, 4, out idx, out frac, out _));
            Assert.Equal(3, idx);
            Assert.Equal(1.0, frac);
        }

        [Fact]
        public void Bracket_HeadOnTheDrawnStartSample_MovesInsideTheDrawnRange_SamePoint()
        {
            // The head clip draws from the last sample at or before the head: a head exactly on
            // sample 2 draws from 2, while the ride's pair is [1,2] at fraction 1. The point is
            // the same sample; the published pair is the drawn one.
            GhostTrajectoryPolylineRenderer.ResolveLegDrawWindow(Uts, Uts.Length, 120.0, double.NaN,
                out int drawStart, out int drawEnd);
            Assert.Equal(2, drawStart);
            Assert.True(PolylineHeadMath.TryResolveDrawnHeadBracket(
                Uts, Uts.Length, 120.0, drawStart, drawEnd, out int idx, out double frac, out bool moved));
            Assert.True(moved);
            Assert.Equal(2, idx);
            Assert.Equal(0.0, frac);
        }

        [Fact]
        public void Bracket_HeadPastTheDrawnEnd_ReadsTheDrawnEndSample()
        {
            Assert.True(PolylineHeadMath.TryResolveDrawnHeadBracket(
                Uts, Uts.Length, 135.0, 0, 2, out int idx, out double frac, out bool moved));
            Assert.True(moved);
            Assert.Equal(1, idx);
            Assert.Equal(1.0, frac);
        }

        [Fact]
        public void Bracket_RefusesALegThatCannotBeBracketed()
        {
            Assert.False(PolylineHeadMath.TryResolveDrawnHeadBracket(null, 5, 115.0, 0, 4, out _, out _, out _));
            Assert.False(PolylineHeadMath.TryResolveDrawnHeadBracket(Uts, 4, 115.0, 0, 3, out _, out _, out _));
            Assert.False(PolylineHeadMath.TryResolveDrawnHeadBracket(new[] { 1.0 }, 1, 1.0, 0, 0, out _, out _, out _));
            Assert.False(PolylineHeadMath.TryResolveDrawnHeadBracket(Uts, 5, double.NaN, 0, 4, out _, out _, out _));
            Assert.False(PolylineHeadMath.TryResolveDrawnHeadBracket(Uts, 5, 115.0, 3, 3, out _, out _, out _));
        }

        /// <summary>
        /// For every head on a leg and every head clip the draw can get (From = head, To = the
        /// leg end or a stop ahead), the published point (pair + fraction) is the ride's point
        /// on the same samples, and it sits inside the drawn window the draw computes.
        /// </summary>
        [Fact]
        public void Bracket_Sweep_PublishedPointIsTheRidePoint_InsideTheDrawnWindow()
        {
            double[] uts = { 0.0, 3.0, 3.5, 9.0, 20.0, 21.0, 40.0 };
            int m = uts.Length;
            int checkedPoints = 0;
            for (double head = -1.0; head <= 41.0; head += 0.25)
            {
                foreach (double stop in new[] { double.NaN, head, head + 5.0 })
                {
                    GhostTrajectoryPolylineRenderer.ResolveLegDrawWindow(uts, m, head, stop,
                        out int drawStart, out int drawEnd);
                    Assert.True(PolylineHeadMath.TryResolveDrawnHeadBracket(
                        uts, m, head, drawStart, drawEnd, out int idx, out double frac, out _));
                    Assert.InRange(idx, drawStart, drawEnd - 1);
                    GhostTrajectoryPolylineRenderer.ResolveMarkerBracket(uts, m, head, out int rideIdx, out float rideFrac);
                    double published = PointUT(uts, idx, frac);
                    double ride = PointUT(uts, rideIdx, rideFrac);
                    Assert.True(Math.Abs(published - ride) < 1e-5,
                        "head=" + head + " stop=" + stop + " published=" + published + " ride=" + ride);
                    checkedPoints++;
                }
            }
            Assert.True(checkedPoints > 400);
        }

        private static double PointUT(double[] uts, int idx, double frac)
            => uts[idx] + (uts[idx + 1] - uts[idx]) * frac;

        // ---- the anchor's slerp fraction ----

        [Fact]
        public void SlerpFraction_IsTheRecordedUTShare_Clamped()
        {
            Assert.Equal(0.25, PolylineHeadMath.AnchorSlerpFraction(Uts, 5, 1, 100.0, 140.0), 12);
            Assert.Equal(0.0, PolylineHeadMath.AnchorSlerpFraction(Uts, 5, 0, 105.0, 140.0));
            Assert.Equal(1.0, PolylineHeadMath.AnchorSlerpFraction(Uts, 5, 4, 100.0, 130.0));
        }

        [Fact]
        public void SlerpFraction_WithoutUTsOrSpan_IsTheIndexShare()
        {
            Assert.Equal(0.5, PolylineHeadMath.AnchorSlerpFraction(null, 5, 2, 100.0, 140.0), 12);
            Assert.Equal(0.75, PolylineHeadMath.AnchorSlerpFraction(Uts, 5, 3, 100.0, 100.0), 12);
            Assert.Equal(0.0, PolylineHeadMath.AnchorSlerpFraction(null, 1, 0, 0.0, 0.0));
        }

        // ---- the anchor's radius guard ----

        [Fact]
        public void RadiusGuard_AcceptsASeamThatMeetsTheLeg()
        {
            Assert.True(PolylineHeadMath.AnchorAcceptsRadii(700000, 720000, 700010, 719990, 1.0 / 6000.0));
        }

        [Fact]
        public void RadiusGuard_RejectsAnAbsoluteOrRelativeResidual()
        {
            // 60 km at the start: over the 50 km floor.
            Assert.False(PolylineHeadMath.AnchorAcceptsRadii(700000, 720000, 760000, 720000, 1.0 / 6000.0));
            // 40 km is under the floor but over 5% of a 600 km radius.
            Assert.True(40.0 / 600.0 > GhostTrajectoryPolylineRenderer.AnchorMaxRelResidual);
            Assert.False(PolylineHeadMath.AnchorAcceptsRadii(600000, 600000, 600000, 640000, 1.0 / 6000.0));
            Assert.False(PolylineHeadMath.AnchorAcceptsRadii(200000, 200000, 200000, 220000, 1.0 / 6000.0));
        }

        [Fact]
        public void RadiusGuard_RejectsDegenerateRadii()
        {
            Assert.False(PolylineHeadMath.AnchorAcceptsRadii(0.0, 1e6, 1e6, 1e6, 1.0 / 6000.0));
            Assert.False(PolylineHeadMath.AnchorAcceptsRadii(double.NaN, 1e6, 1e6, 1e6, 1.0 / 6000.0));
            Assert.False(PolylineHeadMath.AnchorAcceptsRadii(1e6, 1e6, double.PositiveInfinity, 1e6, 1.0 / 6000.0));
            // 0.01 m at 1/6000 scale: below the draw's 1e-10 squared scaled guard.
            Assert.False(PolylineHeadMath.AnchorAcceptsRadii(0.01, 0.01, 0.01, 0.01, 1.0 / 6000.0));
        }

        // ---- the body-fixed and the anchored head ----

        [Fact]
        public void LerpHead_IsTheChordBetweenTheDrawnSamples()
        {
            var a = new Vector3d(1.0, 2.0, 3.0);
            var b = new Vector3d(5.0, -2.0, 7.0);
            AssertClose(a, PolylineHeadMath.LerpHead(a, b, 0.0), 0.0);
            AssertClose(b, PolylineHeadMath.LerpHead(a, b, 1.0), 0.0);
            AssertClose(new Vector3d(3.0, 0.0, 5.0), PolylineHeadMath.LerpHead(a, b, 0.5), 1e-12);
            AssertClose(a, PolylineHeadMath.LerpHead(a, b, -2.0), 0.0);
        }

        [Fact]
        public void FromToRotation_TurnsTheDirectionOntoTheTarget()
        {
            var from = new Vector3d(700000.0, 1000.0, -2000.0);
            var to = new Vector3d(-300000.0, 50000.0, 650000.0);
            HeadRotation q = PolylineHeadMath.FromToRotation(from, to);
            AssertUnit(q);
            Vector3d turned = PolylineHeadMath.Rotate(q, from);
            AssertClose(to.normalized * from.magnitude, turned, 1e-6);
        }

        [Fact]
        public void FromToRotation_ParallelIsIdentity_OppositeIsAHalfTurn()
        {
            var v = new Vector3d(0.0, 3.0, 4.0);
            HeadRotation same = PolylineHeadMath.FromToRotation(v, v * 2.0);
            AssertClose(v, PolylineHeadMath.Rotate(same, v), 1e-12);
            HeadRotation half = PolylineHeadMath.FromToRotation(v, -v);
            AssertUnit(half);
            AssertClose(-v, PolylineHeadMath.Rotate(half, v), 1e-9);
            HeadRotation zero = PolylineHeadMath.FromToRotation(Vector3d.zero, v);
            Assert.Equal(1.0, zero.W);
        }

        [Fact]
        public void Slerp_EndsAndSphericalMidpoint()
        {
            // 90 deg about +z: dot with identity is cos(45 deg) < 0.95, the spherical branch.
            HeadRotation a = HeadRotation.Identity;
            HeadRotation b = AboutZ(Math.PI / 2.0);
            var x = new Vector3d(1.0, 0.0, 0.0);
            AssertClose(x, PolylineHeadMath.Rotate(PolylineHeadMath.Slerp(a, b, 0.0), x), 1e-12);
            AssertClose(new Vector3d(0.0, 1.0, 0.0), PolylineHeadMath.Rotate(PolylineHeadMath.Slerp(a, b, 1.0), x), 1e-12);
            Vector3d mid = PolylineHeadMath.Rotate(PolylineHeadMath.Slerp(a, b, 0.5), x);
            AssertClose(new Vector3d(Math.Sqrt(0.5), Math.Sqrt(0.5), 0.0), mid, 1e-12);
        }

        [Fact]
        public void Slerp_TakesTheShortWay_WhateverTheSignOfEitherEnd()
        {
            HeadRotation a = AboutZ(0.2);
            HeadRotation b = AboutZ(1.4);
            HeadRotation negB = new HeadRotation { X = -b.X, Y = -b.Y, Z = -b.Z, W = -b.W };
            var x = new Vector3d(2.0, 0.0, 1.0);
            AssertClose(PolylineHeadMath.Rotate(PolylineHeadMath.Slerp(a, b, 0.3), x),
                PolylineHeadMath.Rotate(PolylineHeadMath.Slerp(a, negB, 0.3), x), 1e-12);
        }

        [Fact]
        public void Slerp_CloseRotations_TakeUnitysNormalizedLinearBlend()
        {
            // 20 deg apart: dot = cos(10 deg) >= 0.95, Unity's linear branch (not the arc).
            HeadRotation a = HeadRotation.Identity;
            HeadRotation b = AboutZ(20.0 * Math.PI / 180.0);
            HeadRotation q = PolylineHeadMath.Slerp(a, b, 0.25);
            AssertUnit(q);
            double lx = 0.0, ly = 0.0, lz = b.Z * 0.25, lw = 1.0 + (b.W - 1.0) * 0.25;
            double l = Math.Sqrt(lz * lz + lw * lw);
            Assert.Equal(lz / l, q.Z, 12);
            Assert.Equal(lw / l, q.W, 12);
            Assert.Equal(lx, q.X, 12);
            Assert.Equal(ly, q.Y, 12);
        }

        [Fact]
        public void Rotate_MatchesUnitysQuaternionTimesVector()
        {
            var rng = new System.Random(7);
            for (int i = 0; i < 50; i++)
            {
                HeadRotation q = Normalized(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5,
                    rng.NextDouble() - 0.5, rng.NextDouble() - 0.5);
                var v = new Vector3((float)(rng.NextDouble() * 200 - 100),
                    (float)(rng.NextDouble() * 200 - 100), (float)(rng.NextDouble() * 200 - 100));
                Vector3 unity = ToUnity(q) * v;
                Vector3d ours = PolylineHeadMath.Rotate(q, new Vector3d(v.x, v.y, v.z));
                Assert.True(Math.Abs(unity.x - ours.x) < 1e-3 && Math.Abs(unity.y - ours.y) < 1e-3
                    && Math.Abs(unity.z - ours.z) < 1e-3, "case " + i);
            }
        }

        [Fact]
        public void AnchoredHead_EndSamplesLandOnTheSeamPoints()
        {
            double r = 800000.0;
            var first = new Vector3d(r, 0.0, 0.0);
            var last = new Vector3d(0.0, 0.0, r);
            var seamStart = new Vector3d(r * Math.Cos(0.4), 0.0, r * Math.Sin(0.4));
            var seamEnd = new Vector3d(-r * Math.Sin(1.1), 0.0, r * Math.Cos(1.1));
            HeadRotation rotStart = PolylineHeadMath.FromToRotation(first, seamStart);
            HeadRotation rotEnd = PolylineHeadMath.FromToRotation(last, seamEnd);
            Vector3d atStart = PolylineHeadMath.AnchoredHead(first, 0.0, last, 1.0, rotStart, rotEnd, 0.0);
            Vector3d atEnd = PolylineHeadMath.AnchoredHead(first, 0.0, last, 1.0, rotStart, rotEnd, 1.0);
            AssertClose(seamStart, atStart, 1e-6);
            AssertClose(seamEnd, atEnd, 1e-6);
        }

        /// <summary>
        /// The draw's own composition, on its float scaled points: each bracket sample turned
        /// about the scaled body centre by its own slerped rotation, then the ride's
        /// <c>Vector3.Lerp</c> between the two. The published head (doubles, body-relative) is
        /// that point less the centre, scaled back, within the float grid.
        /// </summary>
        [Fact]
        public void AnchoredHead_MatchesTheDrawsPerPointRotationThenChord()
        {
            const double scale = 6000.0;
            double inv = 1.0 / scale;
            var center = new Vector3(123.25f, -40.5f, 77.0f);
            double r = 900000.0;
            double[] uts = { 0.0, 20.0, 45.0, 60.0, 100.0 };
            int m = uts.Length;
            var inertial = new Vector3d[m];
            for (int i = 0; i < m; i++)
            {
                double ang = 0.02 * uts[i];
                inertial[i] = new Vector3d(r * Math.Cos(ang), 1000.0 * i, r * Math.Sin(ang));
            }
            Vector3d seamStart = Rot(inertial[0], 0.3);
            Vector3d seamEnd = Rot(inertial[m - 1], 0.9);
            HeadRotation rotStart = PolylineHeadMath.FromToRotation(inertial[0], seamStart);
            HeadRotation rotEnd = PolylineHeadMath.FromToRotation(inertial[m - 1], seamEnd);

            foreach (double head in new[] { 5.0, 33.0, 59.0, 72.5 })
            {
                GhostTrajectoryPolylineRenderer.ResolveMarkerBracket(uts, m, head, out int idx, out float rideFrac);
                Assert.True(PolylineHeadMath.TryResolveDrawnHeadBracket(
                    uts, m, head, 0, m - 1, out int pIdx, out double pFrac, out _));
                Assert.Equal(idx, pIdx);

                // The draw: float scaled points, rotation per point, then the chord.
                Vector3 drawA = DrawPoint(center, inertial[idx], inv, uts, m, idx, rotStart, rotEnd);
                Vector3 drawB = DrawPoint(center, inertial[idx + 1], inv, uts, m, idx + 1, rotStart, rotEnd);
                Vector3 drawn = Vector3.Lerp(drawA, drawB, rideFrac);
                var drawnBodyRel = new Vector3d(
                    ((double)drawn.x - center.x) * scale,
                    ((double)drawn.y - center.y) * scale,
                    ((double)drawn.z - center.z) * scale);

                Vector3d published = PolylineHeadMath.AnchoredHead(
                    inertial[pIdx], PolylineHeadMath.AnchorSlerpFraction(uts, m, pIdx, uts[0], uts[m - 1]),
                    inertial[pIdx + 1], PolylineHeadMath.AnchorSlerpFraction(uts, m, pIdx + 1, uts[0], uts[m - 1]),
                    rotStart, rotEnd, pFrac);
                // Float grid of ~300 scaled units, times the scale: a few metres.
                AssertClose(drawnBodyRel, published, 10.0);
            }
        }

        private static Vector3 DrawPoint(Vector3 center, Vector3d inertialRel, double inv,
            double[] uts, int m, int i, HeadRotation rotStart, HeadRotation rotEnd)
        {
            Vector3 p = center + (Vector3)(inertialRel * inv);
            float frac = (float)PolylineHeadMath.AnchorSlerpFraction(uts, m, i, uts[0], uts[m - 1]);
            Quaternion rot = ToUnity(PolylineHeadMath.Slerp(rotStart, rotEnd, frac));
            return center + rot * (p - center);
        }

        // ---- the same-frame read ----

        [Fact]
        public void Read_OnlyASameFrameEntryIsHandedOut()
        {
            var entry = new PolylineHeadPoint { State = PolylineHeadState.OnLeg, Frame = 42, HeadUT = 7.0 };
            Assert.Equal(PolylineHeadRead.Point, PolylineHeadMath.ReadPublishedHead(true, entry, 42, out PolylineHeadPoint head));
            Assert.Equal(7.0, head.HeadUT);
            Assert.Equal(PolylineHeadRead.StaleFrame, PolylineHeadMath.ReadPublishedHead(true, entry, 43, out head));
            Assert.Equal(PolylineHeadState.None, head.State);
            Assert.Equal(PolylineHeadRead.NotPublished, PolylineHeadMath.ReadPublishedHead(false, entry, 42, out _));
            Assert.Equal(PolylineHeadRead.NotPublished,
                PolylineHeadMath.ReadPublishedHead(true, default(PolylineHeadPoint), 0, out _));
        }

        [Fact]
        public void Read_LeglessAndNoUTsEntriesSayWhy_AndGoStaleToo()
        {
            var noLeg = new PolylineHeadPoint { State = PolylineHeadState.NoLeg, Frame = 5 };
            var noUts = new PolylineHeadPoint { State = PolylineHeadState.NoSampleUTs, Frame = 5 };
            Assert.Equal(PolylineHeadRead.NoLeg, PolylineHeadMath.ReadPublishedHead(true, noLeg, 5, out _));
            Assert.Equal(PolylineHeadRead.NoSampleUTs, PolylineHeadMath.ReadPublishedHead(true, noUts, 5, out _));
            Assert.Equal(PolylineHeadRead.StaleFrame, PolylineHeadMath.ReadPublishedHead(true, noLeg, 6, out _));
            Assert.Equal("no-leg", PolylineHeadMath.DescribeRead(PolylineHeadRead.NoLeg));
            Assert.Equal("stale-frame", PolylineHeadMath.DescribeRead(PolylineHeadRead.StaleFrame));
            Assert.Equal("point", PolylineHeadMath.DescribeRead(PolylineHeadRead.Point));
            Assert.Equal("not-published", PolylineHeadMath.DescribeRead(PolylineHeadRead.NotPublished));
            Assert.Equal("no-sample-uts", PolylineHeadMath.DescribeRead(PolylineHeadRead.NoSampleUTs));
        }

        [Fact]
        public void TryGetPublishedHead_WithNoDriver_ReadsNotPublished()
        {
            Assert.Equal(PolylineHeadRead.NotPublished,
                GhostTrajectoryPolylineRenderer.TryGetPublishedHead("rec-a", 1, out PolylineHeadPoint head));
            Assert.Equal(PolylineHeadState.None, head.State);
            Assert.Equal(PolylineHeadRead.NotPublished,
                GhostTrajectoryPolylineRenderer.TryGetPublishedHead(null, 1, out _));
        }

        [Fact]
        public void PublishedHeadDraw_IsThePrimaryHeadClippedLegOnly()
        {
            Assert.True(GhostTrajectoryPolylineRenderer.IsPublishedHeadDraw(forward: false, headClipped: true));
            Assert.False(GhostTrajectoryPolylineRenderer.IsPublishedHeadDraw(forward: true, headClipped: true));
            // A deorbit-tail leg and the boundary-overlap secondary are not clipped at the head.
            Assert.False(GhostTrajectoryPolylineRenderer.IsPublishedHeadDraw(forward: false, headClipped: false));
            Assert.False(GhostTrajectoryPolylineRenderer.IsPublishedHeadDraw(forward: true, headClipped: false));
        }

        // catches: the icon standing at the end of a burn while the ship flies on (lane LCO-2, 1,522 km off over Dres). The
        // burn stays drawn through the gap after it.
        [Theory]
        [InlineData(200.0, true)]
        [InlineData(200.02, false)]
        [InlineData(15400.0, false)]
        public void PastTheEndOfItsLeg_TheShipHasNoHeadThere(double headUT, bool onLeg)
        {
            Assert.Equal(onLeg, GhostTrajectoryPolylineRenderer.IsHeadOnLeg(headUT, legEndUT: 200.0));
        }

        [Fact]
        public void ThePublish_AsksWhetherTheShipIsStillOnTheLeg()
        {
            string source = SourceTextCache.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.HeadPublish.cs"));
            int asked = source.IndexOf("|| !IsHeadOnLeg(p.clipHeadUT, set.legs[p.legIndex].endUT))", StringComparison.Ordinal);
            Assert.True(asked > 0 && asked < source.IndexOf("PolylineHeadPoint head = ComputeLegHead(", StringComparison.Ordinal));
        }

        [Fact]
        public void PublishSummaryLine_CarriesTheFrameCounts()
        {
            string line = GhostTrajectoryPolylineRenderer.FormatHeadPublishLine(
                new GhostTrajectoryPolylineRenderer.HeadPublishLogState
                {
                    Frame = 9, OnLeg = 3, Anchored = 1, NoLeg = 2, NoSampleUTs = 0,
                });
            Assert.Equal("Polyline heads published: frame=9 onLeg=3 anchored=1 noLeg=2 noSampleUTs=0", line);
        }

        // ---- the resolver's PolylineHead source ----

        [Fact]
        public void Placement_FromAPointRead_IsThePolylineHead()
        {
            var head = new PolylineHeadPoint
            {
                State = PolylineHeadState.OnLeg, Frame = 3, BodyRelative = new Vector3d(1.0, 2.0, 3.0),
            };
            GhostMapPlacementResolver.GhostMapPlacement p =
                GhostMapPlacementResolver.PlacementFromPublishedHead(PolylineHeadRead.Point, head);
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.PolylineHead, p.Source);
            AssertClose(head.BodyRelative, p.BodyRelative, 0.0);
        }

        [Fact]
        public void Placement_FromAnyOtherRead_PlacesNothing()
        {
            var head = new PolylineHeadPoint { State = PolylineHeadState.OnLeg, BodyRelative = new Vector3d(1, 1, 1) };
            foreach (PolylineHeadRead read in new[]
                { PolylineHeadRead.NotPublished, PolylineHeadRead.StaleFrame, PolylineHeadRead.NoLeg, PolylineHeadRead.NoSampleUTs })
            {
                Assert.Equal(GhostMapPlacementResolver.PlacementSource.None,
                    GhostMapPlacementResolver.PlacementFromPublishedHead(read, head).Source);
            }
            var noLeg = new PolylineHeadPoint { State = PolylineHeadState.NoLeg };
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.None,
                GhostMapPlacementResolver.PlacementFromPublishedHead(PolylineHeadRead.Point, noLeg).Source);
        }

        [Fact]
        public void ResolverShell_WithNothingPublished_RefusesAndLogsTheRead()
        {
            ParsekLog.VerboseOverrideForTesting = true;
            var resolver = new GhostMapPlacementResolver("GhostMap", "Map marker", "marker-", null);
            var rec = new Recording { RecordingId = "head-shell" };
            PolylineHeadRead read = GhostTrajectoryPolylineRenderer.TryGetPublishedHead(
                rec.RecordingId, 10, out PolylineHeadPoint head);
            Assert.Equal(PolylineHeadRead.NotPublished, read);
            Assert.False(resolver.TryResolvePolylineHead(rec, 4, 10, read, head,
                out GhostMapPlacementResolver.GhostMapPlacement placement));
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.None, placement.Source);
            Assert.Contains(logLines, l => l.Contains("[GhostMap]")
                && l.Contains("polyline head unavailable: rec=#4 id=head-shell frame=10 read=not-published"));
        }

        [Fact]
        public void ResolverShell_AStaleRead_RefusesAndLogsWhy()
        {
            ParsekLog.VerboseOverrideForTesting = true;
            var resolver = new GhostMapPlacementResolver("TrackingStation", "TS marker", "ts-marker-", null);
            var rec = new Recording { RecordingId = "head-stale" };
            var entry = new PolylineHeadPoint
            {
                State = PolylineHeadState.OnLeg, Frame = 7, BodyRelative = new Vector3d(1.0, 0.0, 0.0),
            };
            PolylineHeadRead read = PolylineHeadMath.ReadPublishedHead(true, entry, 8, out PolylineHeadPoint head);
            Assert.False(resolver.TryResolvePolylineHead(rec, 2, 8, read, head,
                out GhostMapPlacementResolver.GhostMapPlacement placement));
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.None, placement.Source);
            Assert.Contains(logLines, l => l.Contains("[TrackingStation]")
                && l.Contains("polyline head unavailable: rec=#2 id=head-stale frame=8 read=stale-frame"));
        }

        // ---- helpers ----

        private static HeadRotation AboutZ(double angle)
            => new HeadRotation { Z = Math.Sin(angle / 2.0), W = Math.Cos(angle / 2.0) };

        private static Vector3d Rot(Vector3d v, double angleAboutY)
        {
            double c = Math.Cos(angleAboutY), s = Math.Sin(angleAboutY);
            return new Vector3d(c * v.x + s * v.z, v.y, -s * v.x + c * v.z);
        }

        private static HeadRotation Normalized(double x, double y, double z, double w)
        {
            double l = Math.Sqrt(x * x + y * y + z * z + w * w);
            return new HeadRotation { X = x / l, Y = y / l, Z = z / l, W = w / l };
        }

        private static Quaternion ToUnity(HeadRotation q)
            => new Quaternion((float)q.X, (float)q.Y, (float)q.Z, (float)q.W);

        private static void AssertUnit(HeadRotation q)
            => Assert.Equal(1.0, Math.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W), 9);

        private static void AssertClose(Vector3d expected, Vector3d actual, double tol)
        {
            double d = Math.Sqrt((expected.x - actual.x) * (expected.x - actual.x)
                + (expected.y - actual.y) * (expected.y - actual.y)
                + (expected.z - actual.z) * (expected.z - actual.z));
            Assert.True(d <= tol, "expected " + expected + " actual " + actual + " distance " + d);
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void ShouldLogPolylineHeadSample_OnlyWhileALegDraws(bool anyDrawn, bool expected)
        {
            // An undrawn head is the standing state the active-leg CHANGED line reports.
            Assert.Equal(expected, GhostTrajectoryPolylineRenderer.ShouldLogPolylineHeadSample(anyDrawn));
        }
    }
}
