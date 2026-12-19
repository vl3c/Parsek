using System;
using System.Collections.Generic;
using System.IO;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    // The forward jump (TimeJumpManager.ExecuteForwardJump: the FF button, warp to a time) in a
    // rotating reference frame (todo FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS). A vessel the
    // jump keeps goes off rails in the jump frame at its pre-jump world state; while the world
    // co-rotates with the body that state is fixed to the ground, and stock rebuilds the orbit
    // from it against the Planetarium.Zup the next CBUpdate turns by the body's rotation over the
    // jump (the mechanism of todo ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP, PR #3298).
    public class ForwardJumpRotatingFrameTests
    {
        private const double KerbinRadius = 600000.0;
        private const double KerbinMu = 3.5316e12;
        private const double KerbinSoi = 84159286.0;
        private const double KerbinRotationPeriod = 21549.425;
        private const double T0 = 10000.0;
        private const double JumpSeconds = 3600.0;

        private static readonly ForwardJumpChildBand[] KerbinMoons =
        {
            TimeJumpManager.BuildForwardJumpChildBand("Mun", 12000000.0, 12000000.0, 2429559.0),
            TimeJumpManager.BuildForwardJumpChildBand("Minmus", 47000000.0, 47000000.0, 2247428.0),
        };

        /// <summary>A circular-ish 85 km Kerbin orbit (under the 100 km rotating-frame threshold,
        /// above the 70 km atmosphere), the active vessel, a rotating frame active.</summary>
        private static ForwardJumpOrbitFacts LowOrbit(bool active = true, bool frameActive = true)
        {
            double peR = KerbinRadius + 85000.0;
            double apR = KerbinRadius + 90000.0;
            return new ForwardJumpOrbitFacts
            {
                Mode = OrbitDriver.UpdateMode.UPDATE,
                IsActiveVessel = active,
                Eccentricity = (apR - peR) / (apR + peR),
                PeriapsisRadius = peR,
                ApoapsisRadius = apR,
                BodyRadius = KerbinRadius,
                BodyHasAtmosphere = true,
                AtmosphereDepth = 70000.0,
                BodyRotates = true,
                RotatingFrameThresholdAltitude = 100000.0,
                RotatingFrameActive = frameActive,
                SphereOfInfluence = KerbinSoi,
                HasPatchSolver = active,
                PatchEndTransition = Orbit.PatchTransitionType.FINAL,
                PatchEndUT = T0 + 1800.0,
                TargetUT = T0 + JumpSeconds,
                ChildBands = KerbinMoons,
            };
        }

        private static ForwardJumpPlacementVerdict Verdict(string name)
            => (ForwardJumpPlacementVerdict)Enum.Parse(typeof(ForwardJumpPlacementVerdict), name);

        // ---------------------------------------------------------------------------------
        // Characterization: what stock does to a vessel the jump keeps in a rotating frame.

        private static OrbitSegment InclinedLowOrbit()
        {
            return new OrbitSegment
            {
                bodyName = "Kerbin",
                semiMajorAxis = KerbinRadius + 87500.0,
                eccentricity = 0.0036,
                inclination = 30.0,
                longitudeOfAscendingNode = 40.0,
                argumentOfPeriapsis = 10.0,
                meanAnomalyAtEpoch = 1.0,
                epoch = T0,
            };
        }

        private static Vector3d RotateAboutPole(Vector3d v, double degrees)
        {
            double a = degrees * Math.PI / 180.0;
            double c = Math.Cos(a), s = Math.Sin(a);
            return new Vector3d(c * v.x - s * v.y, s * v.x + c * v.y, v.z);
        }

        private static double AngleDegrees(Vector3d a, Vector3d b)
        {
            double cos = Vector3d.Dot(a, b) / (a.magnitude * b.magnitude);
            return Math.Acos(Math.Max(-1.0, Math.Min(1.0, cos))) * 180.0 / Math.PI;
        }

        /// <summary>
        /// A vessel unpacked in the jump frame keeps its world state; in the rotating frame that
        /// state is fixed to the ground, so the state stock reads at the target UT is the pre-jump
        /// inertial state turned about the body's axis by the body's rotation over the jump
        /// (rotation about the pole commutes with omega x r, so the ground-relative velocity
        /// turns with it). The orbit stock rebuilds from it keeps its shape and inclination,
        /// turns its node by 60.1 deg for an hour at Kerbin, and its plane leaves the vessel's
        /// own by 29 deg at 30 deg inclination, with the vessel about 1000 km from where its
        /// orbit would have carried it. A vessel left on rails is placed from its own orbit at
        /// the target UT: nothing turns.
        /// </summary>
        [Fact]
        public void KeptLowOrbit_RebuiltFromItsGroundFixedState_IsTurnedByTheBodysRotation()
        {
            OrbitSegment seg = InclinedLowOrbit();
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, KerbinMu, out TwoBodyOrbit before));
            before.GetStateAtUT(T0, out Vector3d p0, out Vector3d v0);

            double turn = TimeJumpManager.ComputeRotatingFrameTurnDegrees(JumpSeconds, KerbinRotationPeriod);
            Assert.InRange(turn, 60.1, 60.2);

            // Kept: the ground-fixed world state, read against the frame of the new clock.
            Assert.True(TwoBodyOrbit.TryCreate(
                RotateAboutPole(p0, turn), RotateAboutPole(v0, turn), KerbinMu, T0 + JumpSeconds,
                out TwoBodyOrbit kept));
            Assert.InRange(kept.SemiMajorAxis, before.SemiMajorAxis - 1.0, before.SemiMajorAxis + 1.0);
            Assert.InRange(kept.Eccentricity, before.Eccentricity - 1e-6, before.Eccentricity + 1e-6);
            Assert.InRange(kept.Inclination * 180.0 / Math.PI, 29.999, 30.001);
            double nodeTurn = (kept.LongitudeOfAscendingNode - before.LongitudeOfAscendingNode) * 180.0 / Math.PI;
            nodeTurn = ((nodeTurn % 360.0) + 360.0) % 360.0;
            Assert.InRange(nodeTurn, turn - 0.01, turn + 0.01);

            Vector3d hBefore = Vector3d.Cross(p0, v0);
            Vector3d hKept = Vector3d.Cross(RotateAboutPole(p0, turn), RotateAboutPole(v0, turn));
            Assert.InRange(AngleDegrees(hBefore, hKept), 29.0, 30.0);

            // On rails: placed from its own orbit at the target UT.
            before.GetStateAtUT(T0 + JumpSeconds, out Vector3d pNatural, out _);
            kept.GetStateAtUT(T0 + JumpSeconds, out Vector3d pKept, out _);
            Assert.True((pKept - pNatural).magnitude > 5.0e5,
                "kept vessel " + (pKept - pNatural).magnitude + " m from its orbit's place");
        }

        // ---------------------------------------------------------------------------------
        // The gate: in a rotating frame an orbit that holds is left on rails.

        [Theory]
        // The active vessel on an 85 km orbit, the rotating frame active: today's case.
        [InlineData(true, true, 85000.0, "PlaceAtFirstFixedUpdate")]
        // A loaded station beside it on the same orbit.
        [InlineData(false, true, 85000.0, "PlaceAtFirstFixedUpdate")]
        // The active vessel above 100 km now (frame inertial) on an orbit that dips under it.
        [InlineData(true, false, 85000.0, "PlaceAtFirstFixedUpdate")]
        // A station above the threshold in an active rotating frame.
        [InlineData(false, true, 150000.0, "PlaceAtFirstFixedUpdate")]
        // No rotating frame and none to come: placed in the jump frame, as before.
        [InlineData(false, false, 85000.0, "Place")]
        [InlineData(true, false, 150000.0, "Place")]
        // A periapsis in the atmosphere is still kept.
        [InlineData(true, true, 60000.0, "IntoAirOrGround")]
        public void Decide_LowOrbit_TruthTable(bool active, bool frameActive, double pe, string expected)
        {
            ForwardJumpOrbitFacts f = LowOrbit(active, frameActive);
            f.PeriapsisRadius = KerbinRadius + pe;
            f.ApoapsisRadius = Math.Max(f.ApoapsisRadius, f.PeriapsisRadius);
            f.Eccentricity = (f.ApoapsisRadius - f.PeriapsisRadius) / (f.ApoapsisRadius + f.PeriapsisRadius);
            Assert.Equal(Verdict(expected), TimeJumpManager.DecideForwardJumpPlacement(f, out _));
        }

        /// <summary>The frame no longer short-cuts the encounter gates: a Mun-crossing orbit in a
        /// rotating frame with no patch that reaches the target is kept for the Mun.</summary>
        [Fact]
        public void Decide_RotatingFrame_StillAppliesTheEncounterGates()
        {
            ForwardJumpOrbitFacts f = LowOrbit(active: false, frameActive: true);
            f.ApoapsisRadius = 11000000.0;
            f.Eccentricity = (f.ApoapsisRadius - f.PeriapsisRadius) / (f.ApoapsisRadius + f.PeriapsisRadius);
            f.HasPatchSolver = false;
            Assert.Equal(ForwardJumpPlacementVerdict.MayMeetChildBody,
                TimeJumpManager.DecideForwardJumpPlacement(f, out string detail));
            Assert.Equal("Mun", detail);

            f = LowOrbit(active: true, frameActive: true);
            f.PatchEndTransition = Orbit.PatchTransitionType.IMPACT;
            f.PatchEndUT = T0 + 600.0;
            Assert.Equal(ForwardJumpPlacementVerdict.PatchEndsBeforeTarget,
                TimeJumpManager.DecideForwardJumpPlacement(f, out _));
        }

        [Theory]
        [InlineData("Place", true)]
        [InlineData("PlaceAtFirstFixedUpdate", true)]
        [InlineData("IntoAirOrGround", false)]
        [InlineData("NotOrbiting", false)]
        [InlineData("MayMeetChildBody", false)]
        [InlineData("PatchEndsBeforeTarget", false)]
        [InlineData("NotElliptic", false)]
        [InlineData("LeavesSoi", false)]
        [InlineData("NonFinite", false)]
        public void IsPlacedOnItsOrbit_TruthTable(string verdict, bool expected)
        {
            Assert.Equal(expected, TimeJumpManager.IsPlacedOnItsOrbit(Verdict(verdict)));
        }

        // ---------------------------------------------------------------------------------
        // The step plan: a vessel left on rails needs the unpack hold, or stock's
        // OrbitPhysicsManager.LateUpdate unpacks it in the jump frame at its pre-jump state.

        [Fact]
        public void Steps_OnlyLeftOnRails_HoldTheUnpackWithoutMovingTheOrigin()
        {
            Assert.Equal(new[]
            {
                ForwardJumpStep.ZeroKrakensbaneFrame,
                ForwardJumpStep.TakeKeptVesselsOffRails,
                ForwardJumpStep.HoldVesselUnpack,
                ForwardJumpStep.IgnoreGForcesOnPlaced,
            }, TimeJumpManager.ForwardJumpStepsAfterPlacement(0, 1, true));
        }

        [Fact]
        public void Steps_PlacedAndLeftOnRails_AreStocksPostOrbitSetTail()
        {
            Assert.Equal(TimeJumpManager.ForwardJumpStepsAfterPlacement(1, 0, true),
                TimeJumpManager.ForwardJumpStepsAfterPlacement(1, 2, true));
            Assert.Equal(new[] { ForwardJumpStep.TakeKeptVesselsOffRails },
                TimeJumpManager.ForwardJumpStepsAfterPlacement(0, 0, false));
        }

        // ---------------------------------------------------------------------------------
        // The Krakensbane frame: a kept vessel unpacked next to a packed active vessel resumes
        // orbit.GetVel() - Krakensbane.GetFrameVelocity() (Part.ResumeVelocity), and the next
        // Krakensbane.FixedUpdate zeroes the frame without ChangeWorldVelocity while the active
        // vessel is packed, so the frame must be zero before the kept vessels go off rails.

        [Theory]
        [InlineData(1, 0)] // inertial frame, the active vessel placed in the jump frame
        [InlineData(0, 1)] // rotating frame, the active vessel left on rails for stock
        [InlineData(2, 3)]
        [InlineData(0, 0)] // the active vessel on rails before the jump, its orbit not holding
        public void Steps_ActiveStaysPacked_ZeroTheFrameBeforeAnyKeptVesselGoesOffRails(int placed, int left)
        {
            ForwardJumpStep[] steps = TimeJumpManager.ForwardJumpStepsAfterPlacement(placed, left, true);
            Assert.Equal(ForwardJumpStep.ZeroKrakensbaneFrame, steps[0]);
            Assert.Equal(ForwardJumpStep.TakeKeptVesselsOffRails, steps[1]);
            Assert.Equal(1, Array.FindAll(steps, s => s == ForwardJumpStep.ZeroKrakensbaneFrame).Length);
        }

        [Theory]
        [InlineData(0, 0)] // nothing placed: the kept active vessel re-engages the frame itself
        [InlineData(1, 0)] // a neighbour placed, the active vessel kept and unpacked
        [InlineData(0, 2)]
        public void Steps_ActiveVesselKept_LeaveTheFrameAlone(int placed, int left)
        {
            // An unpacked active vessel keeps the frame valid: Krakensbane.FixedUpdate does not
            // zero it, and the active vessel's own GoOffRails re-engages it
            // (Krakensbane.AddFrameVelocity, which moves every unpacked vessel with it).
            Assert.DoesNotContain(ForwardJumpStep.ZeroKrakensbaneFrame,
                TimeJumpManager.ForwardJumpStepsAfterPlacement(placed, left, false));
        }

        [Fact]
        public void Steps_FrameZeroingAddsNothingElse()
        {
            for (int placed = 0; placed <= 1; placed++)
            for (int left = 0; left <= 1; left++)
            {
                var packed = new List<ForwardJumpStep>(
                    TimeJumpManager.ForwardJumpStepsAfterPlacement(placed, left, true));
                packed.Remove(ForwardJumpStep.ZeroKrakensbaneFrame);
                Assert.Equal(TimeJumpManager.ForwardJumpStepsAfterPlacement(placed, left, false), packed.ToArray());
            }
        }

        [Theory]
        [InlineData(true, true, false, true)]   // placed or left on rails: stays packed
        [InlineData(true, true, true, false)]   // kept: the plan takes it off rails
        [InlineData(true, false, false, false)] // not packed (never put on rails)
        [InlineData(false, false, false, false)] // no active vessel (the KSC jump)
        public void ActiveVesselStaysPacked_OnlyWhenPackedAndNotKept(
            bool hasActive, bool packed, bool kept, bool expected)
        {
            Assert.Equal(expected, TimeJumpManager.ActiveVesselStaysPackedThroughJump(hasActive, packed, kept));
        }

        // ---------------------------------------------------------------------------------
        // Wiring.

        private static string Source(string file)
        {
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", file));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
        }

        private static string MethodBody(string source, string signatureStart)
        {
            int start = source.IndexOf(signatureStart, StringComparison.Ordinal);
            Assert.True(start >= 0, "missing " + signatureStart);
            int brace = source.IndexOf('{', start);
            int depth = 0;
            for (int i = brace; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}' && --depth == 0)
                    return source.Substring(brace, i - brace + 1);
            }
            throw new InvalidOperationException("unbalanced " + signatureStart);
        }

        [Fact]
        public void ExecuteForwardJump_ReadsThePackedVesselsBeforeItPacksAny()
        {
            string body = MethodBody(Source("TimeJumpManager.cs"), "internal static void ExecuteForwardJump(");
            int collect = body.IndexOf("CollectAlreadyPackedLoadedVessels()", StringComparison.Ordinal);
            int pack = body.IndexOf("PutLoadedVesselsOnRails()", StringComparison.Ordinal);
            int clock = body.IndexOf("Planetarium.SetUniversalTime(targetUT)", StringComparison.Ordinal);
            int place = body.IndexOf("PlaceOnRailsVesselsFromOrbit(onRailsVessels, alreadyPacked, targetUT)", StringComparison.Ordinal);
            int plan = body.IndexOf("ForwardJumpStepsAfterPlacement(placement.Placed.Count, placement.LeftOnRails.Count,", StringComparison.Ordinal);
            Assert.True(body.IndexOf("placement.ActiveVesselStaysPacked), placement);", StringComparison.Ordinal) > plan,
                "the step plan reads whether the active vessel stays packed");
            Assert.True(collect >= 0 && pack > collect, "already-packed vessels read before the jump packs any");
            Assert.True(clock > pack && place > clock && plan > place, "pack, clock, place, then the step plan");
        }

        [Fact]
        public void Placement_LeavesTheDeferredOnRails_AndIgnoresTheirGForces()
        {
            string src = Source("TimeJumpManager.ForwardJumpPlacement.cs");
            string place = MethodBody(src, "private static ForwardJumpPlacement PlaceOnRailsVesselsFromOrbit(");
            int deferred = place.IndexOf("ForwardJumpPlacementVerdict.PlaceAtFirstFixedUpdate", StringComparison.Ordinal);
            int left = place.IndexOf("result.LeftOnRails.Add(v);", StringComparison.Ordinal);
            int update = place.IndexOf("v.orbitDriver.updateFromParameters();", StringComparison.Ordinal);
            Assert.True(deferred >= 0 && left > deferred && update > left,
                "a deferred vessel is left on rails before any placement in the jump frame");
            Assert.Contains("SortAlreadyPackedVessels(alreadyPacked, active, rotatingFrameActive, targetUT, result);", place);

            string collect = MethodBody(src, "private static List<Vessel> CollectAlreadyPackedLoadedVessels(");
            Assert.Contains("GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)", collect);

            int sorted = place.IndexOf("SortAlreadyPackedVessels(", StringComparison.Ordinal);
            int staysPacked = place.IndexOf("result.ActiveVesselStaysPacked = ActiveVesselStaysPackedThroughJump(", StringComparison.Ordinal);
            Assert.True(sorted >= 0 && staysPacked > sorted, "the active vessel's fate is read after every vessel is sorted");
            Assert.Contains("result.Kept.Contains(active)", place);

            string zero = MethodBody(src, "private static void ZeroKrakensbaneFrameWhileAllPacked(");
            Assert.Contains("Krakensbane.ResetVelocityFrame(false);", zero);
            Assert.DoesNotContain("ResetVelocityFrame(true)", zero);

            string run = MethodBody(src, "private static void RunForwardJumpStepsAfterPlacement(");
            int zeroCase = run.IndexOf("case ForwardJumpStep.ZeroKrakensbaneFrame:", StringComparison.Ordinal);
            int keptCase = run.IndexOf("case ForwardJumpStep.TakeKeptVesselsOffRails:", StringComparison.Ordinal);
            Assert.True(zeroCase >= 0 && run.IndexOf("ZeroKrakensbaneFrameWhileAllPacked(", zeroCase, StringComparison.Ordinal) > zeroCase
                && run.IndexOf("ZeroKrakensbaneFrameWhileAllPacked(", zeroCase, StringComparison.Ordinal) < keptCase,
                "the frame-zeroing step runs ResetVelocityFrame(false)");
            int ignore = run.IndexOf("case ForwardJumpStep.IgnoreGForcesOnPlaced:", StringComparison.Ordinal);
            Assert.True(run.IndexOf("foreach (Vessel v in placement.LeftOnRails)", ignore, StringComparison.Ordinal) > ignore,
                "the vessels left on rails get stock's g-force ignore too");
        }
    }
}
