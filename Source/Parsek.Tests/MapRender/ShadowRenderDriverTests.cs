using System;
using System.Collections.Generic;
using System.IO;
using Parsek;
using Parsek.Display;
using Parsek.MapRender;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Phase-4 guard for the decision-only shadow driver's PURE core: the scope classifier (which
    /// ghosts the MVP shadows vs skips) and the end-to-end pipeline composition DecideForGhost
    /// (assemble → sample → decide). The scene-iterating RunFrame is KSP-coupled and validated
    /// in-game; here we lock the decision logic the reconciler signal depends on.
    ///
    /// What makes it fail: a re-aim / overlap member is shadowed (emitting reconciler noise the MVP
    /// must skip), or the composed pipeline routes a faithful ghost to the wrong treatment / fails to
    /// hold across a gap.
    ///
    /// Mutates ShadowRenderDriver static state (the per-pid caches / seams via DecideForGhost and the
    /// test seams), so it runs in the Sequential collection.
    /// </summary>
    [Collection("Sequential")]
    public class ShadowRenderDriverTests
    {
        // ---- ClassifyScope (per-member: heliocentric member skipped, faithful members shadowed) ----

        [Fact]
        public void ClassifyScope_NoUnit_NotHeliocentric_IsFaithful()
        {
            // Faithful non-loop recording (or non-member) → shadow it.
            Assert.Equal(ShadowRenderDriver.ShadowScope.Faithful,
                ShadowRenderDriver.ClassifyScope(memberIsHeliocentric: false, hasUnit: false, overlapCadenceSeconds: 0, spanSeconds: 0));
        }

        [Fact]
        public void ClassifyScope_HeliocentricMember_SkipsReaim()
        {
            // The Sun-relative transfer member is the re-synthesized one → skip.
            Assert.Equal(ShadowRenderDriver.ShadowScope.SkipReaim,
                ShadowRenderDriver.ClassifyScope(memberIsHeliocentric: true, hasUnit: true, overlapCadenceSeconds: 1000, spanSeconds: 1000));
        }

        [Fact]
        public void ClassifyScope_FaithfulMemberOfReaimMission_IsShadowed()
        {
            // A Kerbin-departure / Duna-arrival member of a re-aimed mission is NOT heliocentric → it
            // is faithful and IS shadowed (the key fix: skip per member, not per mission). This is the
            // exact in-game case: a Duna mission's Kerbin-orbit parking member.
            Assert.Equal(ShadowRenderDriver.ShadowScope.Faithful,
                ShadowRenderDriver.ClassifyScope(memberIsHeliocentric: false, hasUnit: true, overlapCadenceSeconds: 1000, spanSeconds: 1000));
        }

        [Fact]
        public void ClassifyScope_OverlapMember_SkipsOverlap()
        {
            // launch cadence (200s) shorter than span (1000s) → several instances live at once → skip.
            Assert.Equal(ShadowRenderDriver.ShadowScope.SkipOverlap,
                ShadowRenderDriver.ClassifyScope(memberIsHeliocentric: false, hasUnit: true, overlapCadenceSeconds: 200, spanSeconds: 1000));
        }

        [Fact]
        public void ClassifyScope_HeliocentricTakesPriorityOverOverlap()
        {
            // A heliocentric member that also overlaps is skipped as re-aim (the more specific reason).
            Assert.Equal(ShadowRenderDriver.ShadowScope.SkipReaim,
                ShadowRenderDriver.ClassifyScope(memberIsHeliocentric: true, hasUnit: true, overlapCadenceSeconds: 200, spanSeconds: 1000));
        }

        [Fact]
        public void ClassifyScope_DegenerateSpan_IsFaithful()
        {
            Assert.Equal(ShadowRenderDriver.ShadowScope.Faithful,
                ShadowRenderDriver.ClassifyScope(memberIsHeliocentric: false, hasUnit: true, overlapCadenceSeconds: 5, spanSeconds: 0));
        }

        // ---- ShouldSkipReaimSegment (COVERAGE-AWARE skip-lift, the critical fix from review) ----
        // skip = intentVisible && frameBodyIsStar && memberIsReaimOwner
        //        && !(chainHasReaimedSegments && sampleInSegment)

        [Fact]
        public void ShouldSkipReaimSegment_ReaimedWindow_OnHeliocentricLeg_Draws()
        {
            // THE FIX: a re-aim owner ON its re-aimed heliocentric leg (chainHasReaimedSegments &&
            // sampleInSegment) must DRAW the re-aimed conic, not skip to legacy. Killing icon-off-orbit.
            Assert.False(ShadowRenderDriver.ShouldSkipReaimSegment(
                intentVisible: true, frameBodyIsStar: true, memberIsReaimOwner: true,
                chainHasReaimedSegments: true, sampleInSegment: true));
        }

        [Fact]
        public void ShouldSkipReaimSegment_ReaimedWindow_InTrimGap_Skips()
        {
            // THE REVIEW'S BUG CASE: re-aimed window but the sample is NOT in a covering segment (a trim gap
            // between the recorded escape/capture legs and the trimmed transfer, OR a held interior gap). The
            // held intent is still Visible and star-bodied, but with sampleInSegment=false the Director must
            // SKIP (hide), matching the legacy hide-in-gap contract; without this term a held stale Sun conic
            // would be driven across the gap.
            Assert.True(ShadowRenderDriver.ShouldSkipReaimSegment(
                intentVisible: true, frameBodyIsStar: true, memberIsReaimOwner: true,
                chainHasReaimedSegments: true, sampleInSegment: false));
        }

        [Fact]
        public void ShouldSkipReaimSegment_DeclinedWindow_Skips()
        {
            // Resolver declined the window (chainHasReaimedSegments=false): the chain carries the RECORDED
            // wrong-aimed Sun leg of a re-aim owner -> SKIP (fall to legacy), even on a covering segment.
            Assert.True(ShadowRenderDriver.ShouldSkipReaimSegment(
                intentVisible: true, frameBodyIsStar: true, memberIsReaimOwner: true,
                chainHasReaimedSegments: false, sampleInSegment: true));
        }

        [Fact]
        public void ShouldSkipReaimSegment_FaithfulNonOwner_StarLeg_Draws()
        {
            // A real NON-looped interplanetary recording (memberIsReaimOwner=false) on its Sun leg is
            // faithful and intentionally rendered (the widening): DO NOT skip.
            Assert.False(ShadowRenderDriver.ShouldSkipReaimSegment(
                intentVisible: true, frameBodyIsStar: true, memberIsReaimOwner: false,
                chainHasReaimedSegments: false, sampleInSegment: true));
        }

        [Fact]
        public void ShouldSkipReaimSegment_FaithfulKerbinLeg_DoesNotSkip()
        {
            // A re-aim owner's FAITHFUL Kerbin-escape / destination-arrival leg has frameBodyIsStar=false,
            // so it is never matched and always renders (the "Kerbal X" hyperbolic escape would otherwise
            // be dropped -> icon-off-orbit regression).
            Assert.False(ShadowRenderDriver.ShouldSkipReaimSegment(
                intentVisible: true, frameBodyIsStar: false, memberIsReaimOwner: true,
                chainHasReaimedSegments: true, sampleInSegment: true));
        }

        [Fact]
        public void ShouldSkipReaimSegment_HiddenIntent_NeverSkips()
        {
            // A hidden intent has no active segment to classify; nothing to skip, for every combination of
            // the remaining flags.
            Assert.False(ShadowRenderDriver.ShouldSkipReaimSegment(
                intentVisible: false, frameBodyIsStar: true, memberIsReaimOwner: true,
                chainHasReaimedSegments: true, sampleInSegment: false));
            Assert.False(ShadowRenderDriver.ShouldSkipReaimSegment(
                intentVisible: false, frameBodyIsStar: true, memberIsReaimOwner: true,
                chainHasReaimedSegments: false, sampleInSegment: true));
        }

        // ---- BuildChainSignature (window token is the load-bearing cache discriminator under re-aim) ----

        [Fact]
        public void BuildChainSignature_DifferentWindowIndex_ProducesDifferentSignature()
        {
            // A synodic-window advance changes the re-aimed geometry but NOT the recorded OrbitSegments.Count
            // (re-aim replaces one heliocentric leg, count is stable), so without the |w{window} token the
            // cache would NOT invalidate and the stale prior-window chain would keep rendering.
            var traj = new MockTrajectory
            {
                RecordingId = "rec-win",
                Points = new List<TrajectoryPoint> { Pt(0, "Kerbin"), Pt(2, "Kerbin") },
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment { startUT = 10, endUT = 30, bodyName = "Sun" },
                },
            };
            string sig0 = ShadowRenderDriver.BuildChainSignature(traj, 0, 40, windowIndex: 0);
            string sig1 = ShadowRenderDriver.BuildChainSignature(traj, 0, 40, windowIndex: 1);
            Assert.NotEqual(sig0, sig1);
        }

        [Fact]
        public void BuildChainSignature_SameWindowIndex_IsStable()
        {
            var traj = new MockTrajectory
            {
                RecordingId = "rec-win",
                Points = new List<TrajectoryPoint> { Pt(0, "Kerbin"), Pt(2, "Kerbin") },
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment { startUT = 10, endUT = 30, bodyName = "Sun" },
                },
            };
            Assert.Equal(
                ShadowRenderDriver.BuildChainSignature(traj, 0, 40, windowIndex: 3),
                ShadowRenderDriver.BuildChainSignature(traj, 0, 40, windowIndex: 3));
        }

        [Fact]
        public void BuildChainSignature_NonReaim_WindowMinusOne_StaysUniquePerMember()
        {
            // windowIndex = -1 for every non-re-aim member; two different members still produce distinct
            // signatures via the recording id, and the same member's signature is stable.
            var a = new MockTrajectory { RecordingId = "rec-a", Points = new List<TrajectoryPoint> { Pt(0, "Kerbin"), Pt(2, "Kerbin") } };
            var b = new MockTrajectory { RecordingId = "rec-b", Points = new List<TrajectoryPoint> { Pt(0, "Kerbin"), Pt(2, "Kerbin") } };
            Assert.NotEqual(
                ShadowRenderDriver.BuildChainSignature(a, 0, 40, windowIndex: -1),
                ShadowRenderDriver.BuildChainSignature(b, 0, 40, windowIndex: -1));
            Assert.Equal(
                ShadowRenderDriver.BuildChainSignature(a, 0, 40, windowIndex: -1),
                ShadowRenderDriver.BuildChainSignature(a, 0, 40, windowIndex: -1));
        }

        // ---- DecideForGhost composition (faithful, Empty units = identity span clock, null surface) ----

        private static TrajectoryPoint Pt(double ut, string body)
            => new TrajectoryPoint { ut = ut, bodyName = body };

        // ascent (Kerbin 0..8, TracedPath) → orbit (Kerbin 10..30, StockConic) → arrival (Mun 32..36, TracedPath)
        private static MockTrajectory FaithfulChain()
            => new MockTrajectory
            {
                RecordingId = "rec-shadow",
                VesselName = "Jeb's Ride",
                Points = new List<TrajectoryPoint>
                {
                    Pt(0, "Kerbin"), Pt(2, "Kerbin"), Pt(4, "Kerbin"), Pt(6, "Kerbin"), Pt(8, "Kerbin"),
                    Pt(32, "Mun"), Pt(34, "Mun"), Pt(36, "Mun"),
                },
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment { startUT = 10, endUT = 30, bodyName = "Kerbin", semiMajorAxis = 700000, eccentricity = 0 },
                },
            };

        private static GhostRenderIntent Decide(double currentUT, GhostRenderIntent prior = default(GhostRenderIntent))
            => ShadowRenderDriver.DecideForGhost(
                FaithfulChain(), committedIndex: 0, windowStartUT: 0, windowEndUT: 40,
                currentUT: currentUT, units: GhostPlaybackLogic.LoopUnitSet.Empty, surface: null, prior: prior);

        [Fact]
        public void DecideForGhost_InOrbitSegment_IsStockConicVisible()
        {
            var intent = Decide(20.0);
            Assert.True(intent.Visible);
            Assert.Equal(Treatment.StockConic, intent.Treatment);
            Assert.Equal("Kerbin", intent.FrameBodyName);
            Assert.Equal(20.0, intent.DriveUT); // identity span clock under Empty units
        }

        [Fact]
        public void DecideForGhost_InAscentPoints_IsTracedPathVisible()
        {
            var intent = Decide(4.0);
            Assert.True(intent.Visible);
            Assert.Equal(Treatment.TracedPath, intent.Treatment);
            Assert.Equal("Kerbin", intent.FrameBodyName);
        }

        [Fact]
        public void DecideForGhost_InArrivalPoints_IsTracedPathOnDestinationBody()
        {
            var intent = Decide(34.0);
            Assert.True(intent.Visible);
            Assert.Equal(Treatment.TracedPath, intent.Treatment);
            Assert.Equal("Mun", intent.FrameBodyName);
        }

        [Fact]
        public void DecideForGhost_PastWindowEnd_IsHidden()
        {
            var intent = Decide(50.0);
            Assert.False(intent.Visible);
            Assert.Equal(Treatment.None, intent.Treatment);
        }

        [Fact]
        public void DecideForGhost_InInteriorGap_HoldsPriorVisible()
        {
            var prior = Decide(20.0);          // visible StockConic on the orbit
            var held = Decide(31.0, prior);    // 31 is in the [30,32] gap before the Mun arrival run
            Assert.True(held.Visible);          // held, not blinked off
            Assert.Equal(prior.Treatment, held.Treatment);
            Assert.Equal(prior.DriveUT, held.DriveUT);
        }

        [Fact]
        public void DecideForGhost_InInteriorGap_NoPrior_IsHidden()
        {
            var intent = Decide(31.0);          // gap after an orbit, nothing drawn yet
            Assert.False(intent.Visible);
        }

        // catches: no line at all, orbit or flown path, for a frame of fast warp that comes from the orbit before a
        // burn into the moment between the burn's last sample and the next orbit (FFL-57 2026-12-26_0813: the burn is
        // a recording of its own, with samples to 174651.1 and an orbit from 174653.1; the frame fell on 174652.3).
        [Fact]
        public void AFrameJustPastABurn_IsStillOnTheBurnsPath()
        {
            const uint pid = 4016u;
            RenderSegment Seg(Treatment t, double s, double e) => new RenderSegment(
                SegmentKind.Other, t, s, e, "Mun", t == Treatment.StockConic
                    ? SegmentPayload.ForConic(new OrbitSegment { bodyName = "Mun", semiMajorAxis = 220000 })
                    : SegmentPayload.Traced);
            var burn = new GhostRenderChain("rec-burn", 0, 0,
                new[] { Seg(Treatment.TracedPath, 174643.1, 174651.1), Seg(Treatment.StockConic, 174653.1, 180428.9) },
                174643.1, 180428.9);
            try
            {
                GhostRenderIntent orbit = GhostRenderDirector.Decide(
                    GhostSample.InSegment(Seg(Treatment.StockConic, 172475.1, 174633.1), 0, 174632.3),
                    default(GhostRenderIntent), "X");
                ShadowRenderDriver.StampIntent(pid, 8600, orbit, inUnit: false, unit: default(GhostPlaybackLogic.LoopUnit));

                GhostSample gap = ChainSampler.Sample(burn, 174652.3, GhostPlaybackLogic.LoopUnitSet.Empty);
                Assert.Equal(Coverage.InInteriorGap, gap.Coverage);
                GhostRenderIntent now = GhostRenderDirector.Decide(gap, orbit, "X");
                ShadowRenderDriver.DropConicLeftBehind(pid, "rec-burn", in gap, in orbit, in now);
                ShadowRenderDriver.StampIntent(pid, 8601, now, inUnit: false, unit: default(GhostPlaybackLogic.LoopUnit));

                Assert.Equal(Treatment.TracedPath, now.Treatment);
                Assert.True(ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, 8601));

                // The polyline draws the burn for it, whose last sample the head has passed: nothing else is painted.
                var legs = new[] { Leg(174635.1, 174643.1), Leg(174643.1, 174651.1) };
                double End(int frame) => ShadowRenderDriver.TracedPathEndUTThisFrame(pid, frame);
                Assert.Equal(1, GhostTrajectoryPolylineRenderer.FindGapLeg(legs, 174652.3, End(8601)));
                Assert.Equal(1, GhostTrajectoryPolylineRenderer.FindHeadLeg(legs, 174652.3, End(8601)));
                Assert.Equal(-1, GhostTrajectoryPolylineRenderer.FindGapLeg(legs, 174653.2, End(8602)));
                Assert.Equal(-1, GhostTrajectoryPolylineRenderer.FindGapLeg(legs, 174650.0, End(8601)));
                Assert.Equal(1, GhostTrajectoryPolylineRenderer.FindHeadLeg(legs, 174650.0, End(8602)));
            }
            finally
            {
                ShadowRenderDriver.Reset();
            }
        }

        // catches: a burn kept as the ship's line, with the icon at its end, for the whole coast into the ground after it (lane
        // LCO-2: a burn to 21104034.9 and a coast to 21119335.1 whose orbit dips under the ground, so no segment has it).
        [Fact]
        public void CoastIntoTheGroundAfterABurn_IsNoGapOnTheBurnsPath()
        {
            const uint pid = 4017u;
            RenderSegment Path(double s, double e) => new RenderSegment(
                SegmentKind.Other, Treatment.TracedPath, s, e, "Dres", SegmentPayload.Traced);
            var coast = new RenderSegment(SegmentKind.Loiter, Treatment.StockConic, 21104034.9, 21119335.1, "Dres",
                SegmentPayload.ForConic(new OrbitSegment { bodyName = "Dres", semiMajorAxis = 809000, eccentricity = 0.8541 }));
            var chain = new GhostRenderChain("rec-deorbit", 0, 0,
                new[] { Path(21103994.9, 21104034.9), Path(21119335.1, 21119615.1) }, 21103994.9, 21119615.1,
                leftOutCoasts: new[] { coast });
            var legs = new[] { Leg(21103994.9, 21104034.9), Leg(21119335.1, 21119615.1) };
            try
            {
                GhostRenderIntent burn = GhostRenderDirector.Decide(
                    ChainSampler.Sample(chain, 21104030, GhostPlaybackLogic.LoopUnitSet.Empty), default(GhostRenderIntent), "X");
                foreach (double ut in new[] { 21104035.1, 21104055.0, 21119274.8 })
                {
                    GhostSample gap = ChainSampler.Sample(chain, ut, GhostPlaybackLogic.LoopUnitSet.Empty);
                    GhostRenderIntent now = GhostRenderDirector.Decide(gap, burn, "X");
                    ShadowRenderDriver.StampIntent(pid, 8700, now, inUnit: false, unit: default(GhostPlaybackLogic.LoopUnit),
                        onLeftOutCoast: gap.LeftOutCoast.Payload.HasConic);

                    Assert.Equal(Coverage.InInteriorGap, gap.Coverage);
                    Assert.True(ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, 8700));
                    Assert.Equal(-1, GhostTrajectoryPolylineRenderer.FindHeadLeg(
                        legs, ut, ShadowRenderDriver.TracedPathEndUTThisFrame(pid, 8700)));
                }
            }
            finally
            {
                ShadowRenderDriver.Reset();
            }
        }

        // catches: no line at all from the end of a deorbit burn to the ground when nothing is flown after the coast.
        [Theory]
        [InlineData(true)]     // a landing burn follows: the flown path is drawn on over the coast
        [InlineData(false)]    // the flight ends on it
        public void ACoastIntoTheGround_AfterABurn_IsDrawnOnItsOrbitWhenItIsTheLast(bool flownOn)
        {
            RenderSegment Path(double s, double e) => new RenderSegment(
                SegmentKind.Other, Treatment.TracedPath, s, e, "Dres", SegmentPayload.Traced);
            var coast = new RenderSegment(SegmentKind.Loiter, Treatment.StockConic, 140, 900, "Dres",
                SegmentPayload.ForConic(new OrbitSegment { bodyName = "Dres", semiMajorAxis = 809000, eccentricity = 0.8541 }));
            var chain = new GhostRenderChain("rec-deorbit", 0, 0,
                flownOn ? new[] { Path(100, 140), Path(900, 950) } : new[] { Path(100, 140) }, 100, flownOn ? 950 : 900,
                leftOutCoasts: new[] { coast });
            GhostRenderIntent At(double ut, GhostRenderIntent before) => GhostRenderDirector.Decide(
                ChainSampler.Sample(chain, ut, GhostPlaybackLogic.LoopUnitSet.Empty), before, "X");

            GhostRenderIntent burn = At(130, default(GhostRenderIntent));
            Assert.Equal(Treatment.TracedPath, burn.Treatment);
            GhostRenderIntent now = burn;
            foreach (double ut in new[] { 140.1, 500.0, 899.0 })
            {
                now = At(ut, now);
                Assert.True(now.Visible);
                Assert.Equal(flownOn ? Treatment.TracedPath : Treatment.StockConic, now.Treatment);
            }
        }

        private static GhostTrajectoryPolylineRenderer.LegPolyline Leg(double startUT, double endUT)
            => new GhostTrajectoryPolylineRenderer.LegPolyline { startUT = startUT, endUT = endUT };

        // catches: the leg of before a jump drawn in the gap after another one, or a leg that ended long before the
        // path did (a landing, whose stay on the ground has no leg).
        [Fact]
        public void InAGap_TheLegBeforeItIsDrawn_AndNoOther()
        {
            RenderSegment Path(double s, double e) => new RenderSegment(
                SegmentKind.Other, Treatment.TracedPath, s, e, "Mun", SegmentPayload.Traced);
            GhostRenderIntent first = GhostRenderDirector.Decide(
                GhostSample.InSegment(Path(100, 200), 0, 150), default(GhostRenderIntent), "X");
            GhostRenderIntent now = GhostRenderDirector.Decide(
                GhostSample.Gap(902, 900, default(RenderSegment), Path(800, 900)), first, "X");
            var legs = new[] { Leg(100, 200), Leg(800, 900) };

            Assert.Equal(1, GhostTrajectoryPolylineRenderer.FindGapLeg(legs, 902, now.SegmentEndUT));
            Assert.Equal(-1, GhostTrajectoryPolylineRenderer.FindGapLeg(new[] { Leg(800, 850) }, 902, now.SegmentEndUT));
            Assert.Equal(-1, GhostTrajectoryPolylineRenderer.FindGapLeg(legs, 902, double.NaN));
            Assert.Equal(-1, GhostTrajectoryPolylineRenderer.FindGapLeg(null, 902, 900));
        }

        // ---- Integration #2: an OVERLAP member is now PROCESSED (no longer skipped to legacy) ----
        // The Director renders an overlap member as ONE ghost at the span-clock head-UT. RunFrame is
        // Unity-coupled (Time.frameCount), so the PURE proof is that the same assemble→sample→decide
        // composition RunFrame runs (DecideForGhost) produces a visible intent for an overlap member,
        // at the selected-cycle head-UT the legacy single head would use. (The ClassifyScope tests above
        // keep the SkipOverlap enum; production simply no longer drops on it - locked by the source gate.)

        // A single-member SELF-OVERLAP unit: span [0,40], CadenceSeconds == span (single span instance)
        // but OverlapCadenceSeconds < span (so it classifies as overlap). Member window = full span. This
        // is what a Kerbin launch-to-orbit mission looped shorter than its length produces on the map.
        private static GhostPlaybackLogic.LoopUnitSet OverlapUnitFullSpan()
        {
            var unit = new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0 }, spanStartUT: 0, spanEndUT: 40, cadenceSeconds: 40,
                phaseAnchorUT: 0, overlapCadenceSeconds: 10);
            Assert.True(GhostPlaybackLogic.UnitMemberOverlaps(unit)); // must be overlap, else the test is moot
            var unitsByOwner = new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } };
            var ownerByIndex = new Dictionary<int, int> { { 0, 0 } };
            return new GhostPlaybackLogic.LoopUnitSet(unitsByOwner, ownerByIndex);
        }

        [Fact]
        public void DecideForGhost_OverlapMember_OnOrbit_IsProcessedAndVisible()
        {
            // liveUT 60: elapsed 60, cadence 40 -> cycle 1, phaseInCycle 20 -> span-clock loopUT 20, which
            // is inside the FaithfulChain orbit segment [10,30]. The overlap member is PROCESSED (not
            // dropped) and renders the StockConic at the span-clock head-UT, exactly like the legacy single
            // head. WHAT MAKES IT FAIL: re-introducing the RunFrame overlap skip would route this to legacy
            // and DecideForGhost would never be reached for an overlap member in production.
            var units = OverlapUnitFullSpan();
            double expectedHead = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                i: 0, memberStartUT: 0, memberEndUT: 40, liveUT: 60.0, units, out bool hidden);
            Assert.False(hidden);
            Assert.Equal(20.0, expectedHead, 6); // selected-cycle head-UT

            var intent = ShadowRenderDriver.DecideForGhost(
                FaithfulChain(), committedIndex: 0, windowStartUT: 0, windowEndUT: 40,
                currentUT: 60.0, units: units, surface: null, prior: default(GhostRenderIntent));

            Assert.True(intent.Visible);                       // processed + rendered, not skipped
            Assert.Equal(Treatment.StockConic, intent.Treatment);
            Assert.Equal("Kerbin", intent.FrameBodyName);
            Assert.Equal(expectedHead, intent.DriveUT, 6);     // at the legacy single-head UT
        }

        // ---- Source gate: RunFrame no longer DROPS an overlap member (the skip is lifted) ----

        private static string ReadShadowRenderDriverSource()
            => ReadMapRenderSource("ShadowRenderDriver.cs");

        // Read a Source/Parsek/MapRender/<fileName> file for a source-text gate. Shared by the spine-swap
        // source gates that span the THREE spine files (ShadowRenderDriver + ChainSampler + GhostRenderDirector).
        private static string ReadMapRenderSource(string fileName)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string path = Path.Combine(root, "Source", "Parsek", "MapRender", fileName);
            if (!File.Exists(path))
            {
                // Fallback layout (mirrors MapPresenceSeamTests): some checkouts root at Parsek/.
                path = Path.Combine(root, "Parsek", "MapRender", fileName);
            }
            Assert.True(File.Exists(path), $"Source file not found at {path}");
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
        }

        // Strips trailing // line comments so the doc prose (which legitimately names SkipOverlap /
        // continue) does not trip the negative gate; the assertions are about real statements.
        private static string StripLineComments(string source)
        {
            var sb = new System.Text.StringBuilder(source.Length);
            foreach (string line in source.Split('\n'))
            {
                int idx = line.IndexOf("//", StringComparison.Ordinal);
                sb.Append(idx >= 0 ? line.Substring(0, idx) : line);
                sb.Append('\n');
            }
            return sb.ToString();
        }

        // Collapse every run of whitespace (incl. newlines / CRLF / tabs) to a single space so the
        // source gate is robust to formatting and line endings.
        private static string CollapseWhitespace(string source)
        {
            var sb = new System.Text.StringBuilder(source.Length);
            bool inWs = false;
            foreach (char c in source)
            {
                if (char.IsWhiteSpace(c))
                {
                    if (!inWs) { sb.Append(' '); inWs = true; }
                }
                else { sb.Append(c); inWs = false; }
            }
            return sb.ToString();
        }

        // ---- Phase 5b: the cutover flag is GONE; the spine is unconditional ----
        // The two old flag pins (const-defaults-on + seam-is-redundant) died with the flag; the
        // repo-wide deletion lock is the grep-audit gate (GrepAuditMapRenderPhaseSpineDriveTests /
        // scripts/grep-audit-map-render-phase-spine-drive.ps1) forbidding the deleted symbols under
        // Source/Parsek/. The source gate below pins the post-5b RunFrame shape.

        [Fact]
        public void RunFrame_SpineUnconditional_AssemblerIsExceptionFallbackOnly_SourceGate()
        {
            // Phase 5b: the spine-select no longer reads a flag - the PhaseChain samples whenever the
            // factory built one, and the assembler chain survives ONLY as the loud-warned exception
            // fallback (phaseChain null = the factory threw). A regression that re-introduced a flag
            // read into the selector, or deleted the fenced fallback, is caught here.
            string normalized = CollapseWhitespace(StripLineComments(ReadShadowRenderDriverSource()));

            Assert.Contains("if (phaseChain != null)", normalized);
            Assert.Contains("ChainSampler.Sample(phaseChain, currentUT, units)", normalized);
            // The fenced exception fallback: warn + assembler sample.
            Assert.Contains("WarnSpineAssemblerFallback(pid, traj.RecordingId, currentUT);", normalized);
            Assert.Contains("ChainSampler.Sample(chain, currentUT, units)", normalized);
        }

        // The swapped spine is THREE files (ShadowRenderDriver + ChainSampler + GhostRenderDirector); the
        // deorbit-decoupling gate must scan ALL of them, not just the driver. A future edit that pulled the
        // deorbit clock into the sampler or the director (e.g. a sampler that consumed the transfer-leg head
        // UT) would re-introduce the Phase-3<->Phase-6 coupling this gate forbids, and these per-file
        // assertions would FAIL. All three are currently clean.
        [Theory]
        [InlineData("ShadowRenderDriver.cs")]
        [InlineData("ChainSampler.cs")]
        [InlineData("GhostRenderDirector.cs")]
        public void SwappedSpine_DoesNotConsumeDeorbitClock_SourceGate(string spineFile)
        {
            // The deorbit-head / captureShift clock is consumed only by the legacy polyline Driver + the
            // span clock, NOT the swapped spine (no Phase-3<->Phase-6 coupling). Confirm each spine file
            // never references those symbols, so Phase 3 parity does not hide a clock coupling.
            string normalized = CollapseWhitespace(StripLineComments(ReadMapRenderSource(spineFile)));
            Assert.DoesNotContain("ResolveTransferLegHeadUT", normalized);
            Assert.DoesNotContain("deorbitHead", normalized);
            Assert.DoesNotContain("captureShift", normalized);
        }

        [Fact]
        public void RunFrame_DoesNotSkipOverlapMembers_SourceGate()
        {
            // Integration #2 lifted the RunFrame overlap early-skip. A regression that re-introduces it
            // (a "scope == ShadowScope.SkipOverlap" guard that continues / drops the member) is caught
            // here. The classifier and its ClassifyScope tests stay (the enum is retained), so this gate
            // is specifically about the RunFrame DROP, not the enum value.
            // Normalize: strip // comments, then collapse all runs of whitespace to single spaces so the
            // gate is robust to formatting / CRLF. The old drop looked like:
            //   if (... == ShadowScope.SkipOverlap) { skipOverlap++; continue; }
            string normalized = CollapseWhitespace(StripLineComments(ReadShadowRenderDriverSource()));

            // The old per-drop counter is gone (it was unique to the dropped overlap path)...
            Assert.DoesNotContain("skipOverlap++", normalized);
            // ...and no SkipOverlap comparison leads into a continue-drop block (whitespace-tolerant).
            Assert.DoesNotContain("SkipOverlap) { skipOverlap++; continue; }", normalized);

            // Positively: an overlap-classified member is COUNTED-then-PROCEEDS (the diagnostic counter
            // increments WITHOUT a continue), proving the member flows into the normal pipeline.
            Assert.Contains("overlapShadowed++", normalized);
        }

        // ---- Phase 4a: re-home the TracedPath owned-draw decision to the intent (flag-gated) ----

        [Fact]
        public void IsDirectorTracedPathActiveFromIntent_FreshIntentStamp_IsActive()
        {
            // The intent-sourced sibling honors the SAME +/-SeedFreshnessFrames freshness window the
            // legacy side-channel uses, so the flag-ON owned-draw routing reads the same shape.
            const uint pid = 4001u;
            try
            {
                ShadowRenderDriver.SetTracedPathIntentStampForTesting(pid, intentFrame: 100);
                Assert.True(ShadowRenderDriver.IsDirectorTracedPathActiveFromIntent(pid, 100));
                Assert.True(ShadowRenderDriver.IsDirectorTracedPathActiveFromIntent(
                    pid, 100 + ShadowRenderDriver.SeedFreshnessFrames));
                // Beyond the freshness window: stale, not active.
                Assert.False(ShadowRenderDriver.IsDirectorTracedPathActiveFromIntent(
                    pid, 100 + ShadowRenderDriver.SeedFreshnessFrames + 1));
                // A pid with no intent stamp is never active.
                Assert.False(ShadowRenderDriver.IsDirectorTracedPathActiveFromIntent(pid + 1, 100));
            }
            finally
            {
                ShadowRenderDriver.Reset();
            }
        }

        [Fact]
        public void IsTracedPathOwnedThisFrame_CollapsedToIntentSource_FlagGone_SourceGate()
        {
            // Phase 5b (the flag-GONE pin): the selector is COLLAPSED onto the single intent source -
            // the legacy else-branch (and the legacy side-channel it read) were deleted with the cutover
            // flag. A regression that re-introduced a second source / a flag read into the selector is
            // caught here; the repo-wide symbol lock is the grep-audit gate
            // (GrepAuditMapRenderPhaseSpineDriveTests).
            string normalized = CollapseWhitespace(StripLineComments(ReadShadowRenderDriverSource()));
            Assert.Contains(
                "internal static bool IsTracedPathOwnedThisFrame(uint pid, int currentFrame) "
                + "{ return IsDirectorTracedPathActiveFromIntent(pid, currentFrame); }",
                normalized);
        }

        [Fact]
        public void IsTracedPathOwnedThisFrame_ReadsIntentSource_SingleStamp()
        {
            // Phase 5b: the owned-draw routing reads the single intent-sourced stamp. An intent stamp
            // owns the leg; no stamp -> not owned. (The old legacy-only-stamp arm died with the
            // side-channel.)
            const uint pid = 4003u;
            try
            {
                ShadowRenderDriver.SetTracedPathIntentStampForTesting(pid, intentFrame: 70);
                Assert.True(ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, 70));

                ShadowRenderDriver.SetTracedPathIntentStampForTesting(pid, intentFrame: -1);
                Assert.False(ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, 70));
            }
            finally
            {
                ShadowRenderDriver.Reset();
            }
        }

        [Fact]
        public void RunFrame_StampsIntentUnconditionally_SourceGate()
        {
            // Phase 5b: the single intent stamp is written UNCONDITIONALLY on a visible TracedPath
            // intent (every consumer reads it - the owned-draw routing, the proto/marker consumers,
            // IsDirectorTracking). A regression that re-gated the stamp (a consumer would then read a
            // missing signal) is caught here.
            string normalized = CollapseWhitespace(StripLineComments(ReadShadowRenderDriverSource()));
            Assert.Contains("else if (intent.Treatment == Treatment.TracedPath) { tracedPathIntentByPid[pid] = (frame, onLeftOutCoast ? double.NaN : intent.SegmentEndUT); }", normalized);
            Assert.Contains("StampIntent(pid, UnityFrame(), intent, inUnit, seedUnit, sample.LeftOutCoast.Payload.HasConic);", normalized);
        }

        // ---- The frame a burn ends in: the conic takes the traced stamp away ----

        // One frame of the driver: the decision at the recorded instant, and its stamp.
        private static void Frame(uint pid, int frame, double currentUT)
            => ShadowRenderDriver.StampIntent(
                pid, frame, Decide(currentUT), inUnit: false, unit: default(GhostPlaybackLogic.LoopUnit));

        [Theory]
        [InlineData(10.0)]   // the very instant the orbit starts
        [InlineData(10.02)]  // the first frame past it
        public void StampIntent_TheOrbitOwnsTheFrameItsSegmentStartsIn(double firstOrbitUT)
        {
            // catches: the last burn frame's stamp, fresh for SeedFreshnessFrames, still turning the stock line and
            // icon off in the first orbit frame, where the path has no leg: nothing drew the ghost.
            const uint pid = 4011u;
            try
            {
                Frame(pid, 69, 7.9);
                Assert.True(ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, 69));
                Assert.False(ShadowRenderDriver.TryGetFreshStockConicSeed(pid, 69, out _, out _));

                Frame(pid, 70, firstOrbitUT);
                Assert.False(ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, 70));
                Assert.True(ShadowRenderDriver.TryGetFreshStockConicSeed(pid, 70, out OrbitSegment seg, out string body));
                Assert.Equal(700000.0, seg.semiMajorAxis);
                Assert.Equal("Kerbin", body);
            }
            finally
            {
                ShadowRenderDriver.Reset();
            }
        }

        [Fact]
        public void StampIntent_ABurnOwnsItsFirstFrame_AndAHiddenFrameTakesNothingAway()
        {
            const uint pid = 4012u;
            try
            {
                Frame(pid, 70, 29.9);
                Frame(pid, 71, 32.0); // the arrival's traced run: its stamp wins over the older seed
                Assert.True(ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, 71));

                Frame(pid, 72, 50.0); // past the window: hidden
                Assert.True(ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, 71 + ShadowRenderDriver.SeedFreshnessFrames));
                Assert.False(ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, 72 + ShadowRenderDriver.SeedFreshnessFrames));
            }
            finally
            {
                ShadowRenderDriver.Reset();
            }
        }

        [Theory]
        [InlineData(40.0, false)] // a gap that began after another part of the flight
        [InlineData(10.0, true)]  // the seam right after the orbit: held, and its seed with it
        public void DropConicLeftBehind_TakesTheOldOrbitAwayInTheSameFrame(double gapStartUT, bool kept)
        {
            // catches: the orbit of before a clock jump driving icon and line for the frames its seed stays fresh.
            const uint pid = 4014u;
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = lines.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            try
            {
                var orbit = new RenderSegment(SegmentKind.Loiter, Treatment.StockConic, 0, 10, "Kerbin",
                    SegmentPayload.ForConic(new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = 700000 }));
                GhostRenderIntent prior = GhostRenderDirector.Decide(
                    GhostSample.InSegment(orbit, 0, 5), default(GhostRenderIntent), "X");
                ShadowRenderDriver.StampIntent(pid, 70, prior, inUnit: false, unit: default(GhostPlaybackLogic.LoopUnit));

                GhostSample gap = GhostSample.Gap(gapStartUT + 1.0, gapStartUT);
                GhostRenderIntent now = GhostRenderDirector.Decide(gap, prior, "X");
                ShadowRenderDriver.DropConicLeftBehind(pid, "rec-jump", in gap, in prior, in now);

                Assert.Equal(kept, ShadowRenderDriver.TryGetFreshStockConicSeed(pid, 71, out _, out _));
                Assert.Equal(!kept, lines.Exists(l => l.Contains("[MapRender]") && l.Contains("Held orbit left behind: pid=4014")
                    && l.Contains("orbitEndUT=10.0 gapStartUT=40.0 seedDropped=True")));
            }
            finally
            {
                ShadowRenderDriver.Reset();
                ParsekLog.ResetTestOverrides();
            }
        }

        [Fact]
        public void ACoastTheChainLeavesOut_HasItsOwnSeedFromItsFirstFrame()
        {
            // catches: no seed on such a coast. In flight the map vessel is given the coast before this runs, and its
            // drive then puts the seed of the frame before on it again; without a new seed that old orbit stays.
            const uint pid = 4015u;
            RenderSegment Conic(double s, double e, double sma) => new RenderSegment(
                SegmentKind.Loiter, Treatment.StockConic, s, e, "Kerbin",
                SegmentPayload.ForConic(new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = sma }));
            try
            {
                GhostRenderIntent before = GhostRenderDirector.Decide(
                    GhostSample.InSegment(Conic(0, 10, 700000), 0, 9), default(GhostRenderIntent), "X");
                ShadowRenderDriver.StampIntent(pid, 70, before, inUnit: false, unit: default(GhostPlaybackLogic.LoopUnit));

                GhostSample gap = GhostSample.Gap(10.5, 10, Conic(10, 900, 500000));
                GhostRenderIntent now = GhostRenderDirector.Decide(gap, before, "X");
                ShadowRenderDriver.DropConicLeftBehind(pid, "rec-coast", in gap, in before, in now);
                ShadowRenderDriver.StampIntent(pid, 71, now, inUnit: false, unit: default(GhostPlaybackLogic.LoopUnit));

                Assert.True(ShadowRenderDriver.TryGetFreshStockConicSeed(pid, 71, out OrbitSegment seg, out string body));
                Assert.Equal(500000.0, seg.semiMajorAxis);
                Assert.Equal("Kerbin", body);
            }
            finally
            {
                ShadowRenderDriver.Reset();
            }
        }

        [Fact]
        public void RunFrame_DropsTheConicLeftBehind_SourceGate()
        {
            string normalized = CollapseWhitespace(StripLineComments(ReadShadowRenderDriverSource()));
            Assert.Contains("priorIntentByPid[pid] = intent; DropConicLeftBehind(pid, traj.RecordingId, in sample, in prior, in intent);",
                normalized);
        }

        [Fact]
        public void StampIntent_KeepsTheLoopUnitOnlyWhileTheGhostIsInOne()
        {
            const uint pid = 4013u;
            try
            {
                Assert.True(OverlapUnitFullSpan().TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
                ShadowRenderDriver.StampIntent(pid, 70, Decide(20.0), inUnit: true, unit: unit);
                Assert.True(ShadowRenderDriver.TryGetFreshStockConicSeedLoopUnit(pid, 70, out _));
                Frame(pid, 71, 20.0);
                Assert.False(ShadowRenderDriver.TryGetFreshStockConicSeedLoopUnit(pid, 71, out _));
            }
            finally
            {
                ShadowRenderDriver.Reset();
            }
        }

        // ---- Phase 4b origin / 5b collapse: the IMGUI marker draw's TracedPath disjunct ----
        // The marker-draw decision (GhostMapPresence.ShouldDrawNonProtoMarkerForGhost, routed by both
        // the flight-map + TS marker call sites) composes THREE disjuncts; only the directorTracedPath
        // one is something the spine's intent decides, and it reads the SAME shared selector the
        // polyline Driver routes on (IsTracedPathOwnedThisFrame - single intent source since 5b), so the
        // marker decision, the polyline owned-draw, and the proto/marker consumers can never desync. The
        // other two disjuncts (polylineOwning actual-draw, iconSuppressed = the KEPT no-conic floor)
        // have no intent equivalent and stay on their sources. These tests lock the SELECTOR the marker
        // site reads; the Unity-coupled wrapper's static reads are covered by the in-game test (project
        // rule: Unity-coupled -> in-game).

        [Fact]
        public void MarkerTracedPathDisjunct_SharedSelector_DecisionConsistent()
        {
            // The no-desync proof for the marker site (Phase 5b single-source collapse): the marker's
            // TracedPath disjunct and the proto-icon suppression in GhostOrbitLinePatch read the SAME
            // selector over the SAME single stamp, so exactly one of {proto icon, our marker} draws -
            // no double, no gap. Model the stamp and assert disjunct -> decision consistency.
            const uint pid = 4103u;
            try
            {
                ShadowRenderDriver.SetTracedPathIntentStampForTesting(pid, intentFrame: 210);

                bool disjunct = ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, 210);
                bool decision = GhostMapPresence.ResolveMarkerDrawDecision(
                    directorTracedPathActive: disjunct, polylineOwning: false, iconSuppressedLegacy: false);

                Assert.True(disjunct);
                Assert.True(decision);
            }
            finally
            {
                ShadowRenderDriver.Reset();
            }
        }

        [Fact]
        public void MarkerSite_TracedPathDisjunct_ReadsSharedSelector_SourceGate()
        {
            // The marker-draw site (GhostMapPresence.ShouldDrawNonProtoMarkerForGhost) must resolve its
            // directorTracedPathActive disjunct through the shared selector IsTracedPathOwnedThisFrame
            // (the same source the polyline Driver + the proto icon/line suppress patches route on). A
            // regression that re-introduced a second source at the marker site is caught here.
            string normalized = CollapseWhitespace(StripLineComments(ReadGhostMapPresenceSource()));

            // The disjunct is assigned from the shared selector.
            Assert.Contains(
                "directorTracedPathActive = Parsek.MapRender.ShadowRenderDriver.IsTracedPathOwnedThisFrame(",
                normalized);
        }

        // Read Source/Parsek/<fileName> for a source-text gate (a top-level source file, NOT under
        // MapRender/). Mirrors ReadMapRenderSource's root resolution + the Parsek/-rooted fallback.
        private static string ReadParsekSource(string fileName)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string path = Path.Combine(root, "Source", "Parsek", fileName);
            if (!File.Exists(path))
                path = Path.Combine(root, "Parsek", fileName);
            Assert.True(File.Exists(path), $"Source file not found at {path}");
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
        }

        // GhostMapPresence is one partial class split across GhostMapPresence.cs and the
        // GhostMapPresence.<Area>.cs files. Read the whole class (the main file first, then the
        // partials in ordinal name order) so each gate still covers every member it did when
        // the class lived in one file.
        private static string ReadGhostMapPresenceSource()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string path = Path.Combine(root, "Source", "Parsek", "Ghost", "GhostMapPresence.cs");
            if (!File.Exists(path))
                path = Path.Combine(root, "Parsek", "Ghost", "GhostMapPresence.cs");
            Assert.True(File.Exists(path), $"Source file not found at {path}");
            var sb = new System.Text.StringBuilder(SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path)));
            string[] partials = Directory.GetFiles(
                Path.GetDirectoryName(path), "GhostMapPresence.*.cs");
            Array.Sort(partials, StringComparer.Ordinal);
            foreach (string partial in partials)
                sb.Append('\n').Append(SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(partial)));
            return sb.ToString();
        }
    }
}
