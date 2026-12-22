using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Analyzer;
using Parsek.Tests.Analyzer;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// todo GHOST-DEBRIS-LACKS-CARRIED-FAIRING: stock ModuleJettison.SetupJettisonState re-parents
    /// an intact isFairing + decoupleEnabled shroud under the part on its bottom node (keeping its
    /// world pose), so the falling piece carries it. The piece's own snapshot cannot show it; a
    /// parent-anchored ghost borrows it from its parent recording's snapshot. These cells pin which
    /// part lends which shroud to which carrier, in both directions, and the carrier-frame pose.
    /// </summary>
    [Collection("Sequential")]
    public class GhostDebrisCarriedShroudTests : IDisposable
    {
        private const uint EnginePid = 1000;
        private const uint DecouplerPid = 2000;
        private const uint TankPid = 3000;

        private readonly List<string> logLines = new List<string>();
        private readonly ITestOutputHelper output;

        public GhostDebrisCarriedShroudTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static void Near(double expected, double actual)
        {
            Assert.True(Math.Abs(expected - actual) < 1e-4, $"expected {expected:R}, got {actual:R}");
        }

        private static string S(uint v) => v.ToString(CultureInfo.InvariantCulture);

        private static ConfigNode Part(string name, uint pid, string pos, string rot, params string[] attN)
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", name);
            part.AddValue("persistentId", S(pid));
            if (pos != null) part.AddValue("position", pos);
            if (rot != null) part.AddValue("rotation", rot);
            foreach (string row in attN)
                part.AddValue("attN", row);
            return part;
        }

        private static ConfigNode WithJettisonModule(ConfigNode part, bool isJettisoned = false, bool hideOverride = false)
        {
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", "ModuleJettison");
            module.AddValue("isJettisoned", isJettisoned ? "True" : "False");
            module.AddValue("shroudHideOverride", hideOverride ? "True" : "False");
            return part;
        }

        /// <summary>Parent: [0] engine (bottom -> 1), [1] decoupler (top -> 0, bottom -> 2), [2] tank.</summary>
        private static ConfigNode[] ParentParts(bool engineJettisoned = false, bool emptyBottom = false)
        {
            return new[]
            {
                WithJettisonModule(Part("liquidEngine2-2.v2", EnginePid, "0,0,0", "0,0,0,1",
                    "top, -1", emptyBottom ? "bottom, -1" : "bottom, 1"), engineJettisoned),
                Part("Decoupler.1", DecouplerPid, "0,-1.2,0", "0,0,0,1", "top, 0", "bottom, 2"),
                Part("fuelTank", TankPid, "0,-3,0", "0,0,0,1", "top, 1", "bottom, -1"),
            };
        }

        /// <summary>The falling piece: [0] decoupler (root), [1] tank.</summary>
        private static ConfigNode[] DebrisParts()
        {
            return new[]
            {
                Part("Decoupler.1", DecouplerPid, "0,0,0", "0,0,0,1", "top, -1", "bottom, 1"),
                Part("fuelTank", TankPid, "0,-1.8,0", "0,0,0,1", "top, 0", "bottom, -1"),
            };
        }

        private static HashSet<uint> Pids(params uint[] pids) => new HashSet<uint>(pids);

        private static uint Resolve(ConfigNode[] parent, HashSet<uint> ghost, out string reason,
            bool isFairing = true, bool decoupleEnabled = true, bool ignoreNodes = false)
        {
            ConfigNode owner = parent[0];
            ConfigNode module = owner.GetNodes("MODULE").FirstOrDefault();
            return GhostVisualBuilder.ResolveInheritedShroudCarrierPid(owner, parent, ghost,
                isFairing, decoupleEnabled, ignoreNodes, "bottom", module, out reason);
        }

        // ---------- the lend decision ----------------------------------------

        [Fact]
        public void Resolve_OwnerOffGhost_CarrierOnGhost_Lends()
        {
            uint carrier = Resolve(ParentParts(), Pids(DecouplerPid, TankPid), out string reason);
            Assert.Equal(DecouplerPid, carrier);
            Assert.Equal(GhostVisualBuilder.InheritedShroudCarried, reason);
        }

        [Fact]
        public void Resolve_OwnerOnGhost_DoesNotLend()
        {
            // Mirror direction: the stage that keeps the engine draws its own model (the PR #2876
            // hide covers it); nothing is borrowed.
            Assert.Equal(0u, Resolve(ParentParts(), Pids(EnginePid, DecouplerPid), out string reason));
            Assert.Equal("owner-on-ghost", reason);
        }

        [Fact]
        public void Resolve_CarrierOnAnotherVessel_DoesNotLend()
        {
            // A piece holding only the tank: the shroud went with the decoupler, not with it.
            Assert.Equal(0u, Resolve(ParentParts(), Pids(TankPid), out string reason));
            Assert.Equal("carrier-not-on-ghost", reason);
        }

        [Fact]
        public void Resolve_NotFairing_OrDecoupleOff_DoesNotLend()
        {
            Assert.Equal(0u, Resolve(ParentParts(), Pids(DecouplerPid), out string r1, isFairing: false));
            Assert.Equal("not-carried", r1);
            Assert.Equal(0u, Resolve(ParentParts(), Pids(DecouplerPid), out string r2, decoupleEnabled: false));
            Assert.Equal("not-carried", r2);
        }

        [Fact]
        public void Resolve_ShroudTheOwnerStartedWithout_DoesNotLend()
        {
            Assert.Equal(0u, Resolve(ParentParts(emptyBottom: true), Pids(DecouplerPid), out string r1));
            Assert.Equal("hidden-at-start-BottomNodeEmpty", r1);
            Assert.Equal(0u, Resolve(ParentParts(engineJettisoned: true), Pids(DecouplerPid), out string r2));
            Assert.Equal("owner-jettisoned", r2);

            ConfigNode[] hidden = ParentParts();
            hidden[0] = WithJettisonModule(Part("liquidEngine2-2.v2", EnginePid, "0,0,0", "0,0,0,1",
                "top, -1", "bottom, 1"), hideOverride: true);
            Assert.Equal(0u, Resolve(hidden, Pids(DecouplerPid), out string r3));
            Assert.Equal("hidden-at-start-HideOverride", r3);
        }

        [Fact]
        public void Resolve_UnreadableOwnerOrCarrier_DoesNotLend()
        {
            ConfigNode[] parent = ParentParts();
            parent[0].SetValue("persistentId", "x");
            Assert.Equal(0u, Resolve(parent, Pids(DecouplerPid), out string r1));
            Assert.Equal("owner-unresolved", r1);

            ConfigNode[] badIndex = ParentParts();
            badIndex[0] = WithJettisonModule(Part("liquidEngine2-2.v2", EnginePid, "0,0,0", "0,0,0,1",
                "top, -1", "bottom, 9"));
            Assert.Equal(0u, Resolve(badIndex, Pids(DecouplerPid), out string r2));
            Assert.Equal("carrier-unresolved", r2);

            Assert.Equal(0u, Resolve(ParentParts(), new HashSet<uint>(), out string r3));
            Assert.Equal("no-ghost-parts", r3);
        }

        // ---------- the carrier-frame pose -----------------------------------

        [Fact]
        public void Pose_IdentityCarrier_IsTheOffset()
        {
            GhostVisualBuilder.ComputePoseInCarrierFrame(
                new Vector3(0f, 0f, 0f), Quaternion.identity,
                new Vector3(0f, -1.2f, 0f), Quaternion.identity,
                out Vector3 pos, out Quaternion rot);
            Near(0f, pos.x);
            Near(1.2f, pos.y);
            Near(0f, pos.z);
            Near(1f, Math.Abs(rot.w));
        }

        [Fact]
        public void Pose_RotatedCarrier_RoundTripsToTheOwnerWorldPose()
        {
            // Carrier turned 90 deg about +y in the parent frame, owner 1 m along +x.
            float h = (float)Math.Sqrt(0.5);
            var carrierRot = new Quaternion(0f, h, 0f, h);
            var ownerRot = new Quaternion(0f, h, 0f, h);
            var carrierPos = new Vector3(2f, 0f, 0f);
            var ownerPos = new Vector3(3f, 0f, 0f);
            GhostVisualBuilder.ComputePoseInCarrierFrame(ownerPos, ownerRot, carrierPos, carrierRot,
                out Vector3 local, out Quaternion localRot);
            // +x in the parent frame is +z in the carrier frame (inverse of a +90 deg yaw).
            Near(0f, local.x);
            Near(0f, local.y);
            Near(1f, local.z);
            Near(1f, Math.Abs(localRot.w));

            // Put the carrier anywhere (the debris frame): carrier * local gives back the owner's
            // pose relative to it, exactly as in the parent.
            Vector3 back = TrajectoryMath.PureRotateVector(carrierRot, local);
            Near(ownerPos.x - carrierPos.x, back.x);
            Near(ownerPos.z - carrierPos.z, back.z);
            Quaternion backRot = TrajectoryMath.PureMultiply(carrierRot, localRot);
            Near(1f, Math.Abs(backRot.x * ownerRot.x + backRot.y * ownerRot.y
                + backRot.z * ownerRot.z + backRot.w * ownerRot.w));
        }

        [Fact]
        public void Pose_MissingPose_IsNoEvidence()
        {
            ConfigNode owner = Part("a", 1, null, "0,0,0,1");
            ConfigNode carrier = Part("b", 2, "0,0,0", "0,0,0,1");
            Assert.False(GhostVisualBuilder.TryResolveInheritedOwnerPose(owner, carrier, out _, out _));
        }

        // ---------- the plan over whole snapshots -----------------------------

        private static List<GhostVisualBuilder.JettisonModuleFacts> PoodleFacts(string partName)
        {
            if (partName != "liquidEngine2-2.v2" && partName != "HeatShield1") return null;
            return new List<GhostVisualBuilder.JettisonModuleFacts>
            {
                new GhostVisualBuilder.JettisonModuleFacts
                {
                    isFairing = true, decoupleEnabled = true, ignoreNodes = false, bottomNodeName = "bottom",
                },
            };
        }

        [Fact]
        public void Plan_DebrisBorrowsTheEngineShroud_AndLogsTheScan()
        {
            var lends = GhostVisualBuilder.PlanInheritedShroudLends(
                "rec-debris-a", "Stage", "rec-parent-a", DebrisParts(), ParentParts(), PoodleFacts);
            var lend = Assert.Single(lends);
            Assert.Equal(EnginePid, lend.ownerPid);
            Assert.Equal(DecouplerPid, lend.carrierPid);
            Assert.Equal(0, lend.ownerIndex);
            Near(1.2f, lend.localPos.y);
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]")
                && l.Contains("Inherited shroud scan 'Stage' rec=rec-debris-a: parent rec-parent-a")
                && l.Contains("jettisonCandidates=1") && l.Contains("lends=1"));
        }

        [Fact]
        public void Plan_UpperStage_BorrowsNothing()
        {
            var upper = new[] { ParentParts()[0] };
            var lends = GhostVisualBuilder.PlanInheritedShroudLends(
                "rec-upper-b", "Upper", "rec-parent-b", upper, ParentParts(), PoodleFacts);
            Assert.Empty(lends);
            Assert.Contains(logLines, l => l.Contains("rec=rec-upper-b") && l.Contains("lends=0"));
        }

        [Fact]
        public void Plan_RefusalWorthReading_IsLogged()
        {
            var lends = GhostVisualBuilder.PlanInheritedShroudLends(
                "rec-debris-c", "Stage", "rec-parent-c", DebrisParts(), ParentParts(engineJettisoned: true),
                PoodleFacts);
            Assert.Empty(lends);
            Assert.Contains(logLines, l => l.Contains("Inherited shroud: part 'liquidEngine2-2.v2'")
                && l.Contains("rec=rec-debris-c") && l.Contains("reason=owner-jettisoned"));
        }

        [Fact]
        public void Plan_HeatShieldFairing_RidesTheDecouplerBelow()
        {
            // Y1's case: HeatShield1's 'fairing' (isFairing, bottom node holds the decoupler).
            var parent = new[]
            {
                Part("mk1pod.v2", 10, "0,0,0", "0,0,0,1", "bottom, 1"),
                WithJettisonModule(Part("HeatShield1", 11, "0,-0.6,0", "0,0,0,1", "top, 0", "bottom, 2")),
                Part("Decoupler.1", 12, "0,-0.9,0", "0,0,0,1", "top, 1", "bottom, -1"),
            };
            var debris = new[] { Part("Decoupler.1", 12, "0,0,0", "0,0,0,1", "top, -1", "bottom, -1") };
            var lend = Assert.Single(GhostVisualBuilder.PlanInheritedShroudLends(
                "rec-debris-d", "Decoupler", "rec-parent-d", debris, parent, PoodleFacts));
            Assert.Equal(11u, lend.ownerPid);
            Assert.Equal(12u, lend.carrierPid);
            Near(0.3f, lend.localPos.y);
        }

        // ---------- a part with two shroud modules ---------------------------

        private static List<GhostVisualBuilder.JettisonModuleFacts> TwoModuleFacts(string partName)
        {
            if (partName != "twoShroudPart") return null;
            return new List<GhostVisualBuilder.JettisonModuleFacts>
            {
                new GhostVisualBuilder.JettisonModuleFacts
                    { isFairing = true, decoupleEnabled = true, bottomNodeName = "bottom" },
                new GhostVisualBuilder.JettisonModuleFacts
                    { isFairing = true, decoupleEnabled = true, bottomNodeName = "bottom2" },
            };
        }

        /// <summary>[0] two-shroud owner (bottom -> 1, bottom2 -> 2), [1] decoupler A, [2] decoupler B.</summary>
        private static ConfigNode[] TwoModuleParent()
        {
            ConfigNode owner = Part("twoShroudPart", 50, "0,0,0", "0,0,0,1", "bottom, 1", "bottom2, 2");
            WithJettisonModule(owner);
            WithJettisonModule(owner);
            return new[]
            {
                owner,
                Part("Decoupler.1", 51, "0,-1,0", "0,0,0,1", "top, 0"),
                Part("Decoupler.1", 52, "1,-1,0", "0,0,0,1", "top, 0"),
            };
        }

        [Fact]
        public void TwoModules_FirstCarrierOnGhost_LendsModuleZero()
        {
            var debris = new[] { Part("Decoupler.1", 51, "0,0,0", "0,0,0,1", "top, -1") };
            var lend = Assert.Single(GhostVisualBuilder.PlanInheritedShroudLends(
                "rec-two-a", "A", "rec-two-parent", debris, TwoModuleParent(), TwoModuleFacts));
            Assert.Equal(51u, lend.carrierPid);
        }

        [Fact]
        public void TwoModules_OnlySecondCarrierOnGhost_IsRefusedAsAMismatch()
        {
            // The donor build carries module 0's shroud only; drawing it on module 1's carrier
            // would put the wrong shroud on the wrong part.
            var debris = new[] { Part("Decoupler.1", 52, "0,0,0", "0,0,0,1", "top, -1") };
            Assert.Empty(GhostVisualBuilder.PlanInheritedShroudLends(
                "rec-two-b", "B", "rec-two-parent", debris, TwoModuleParent(), TwoModuleFacts));
            Assert.Contains(logLines, l => l.Contains("rec=rec-two-b") && l.Contains("reason=carrier-module-mismatch"));
        }

        [Fact]
        public void TwoModules_FirstNotCarried_SecondDecides()
        {
            var facts = new List<GhostVisualBuilder.JettisonModuleFacts>
            {
                new GhostVisualBuilder.JettisonModuleFacts
                    { isFairing = false, decoupleEnabled = true, bottomNodeName = "bottom" },
                new GhostVisualBuilder.JettisonModuleFacts
                    { isFairing = true, decoupleEnabled = true, bottomNodeName = "bottom2" },
            };
            ConfigNode[] parent = TwoModuleParent();
            uint carrier = GhostVisualBuilder.ResolveBuildCarriedModuleCarrierPid(
                parent[0], parent, new HashSet<uint> { 52 }, facts, out string reason);
            Assert.Equal(52u, carrier);
            Assert.Equal(GhostVisualBuilder.InheritedShroudCarried, reason);
        }

        // ---------- the reported recording ------------------------------------

        private const string ParentRecordingId = "32ca55469ac1400da66fcebb3c791d65";
        private const string LowerStageRecordingId = "d096297d815647de988c380fb6931d0a";
        private const uint PoodlePid = 2032658568;
        private const uint PoodleBottomDecouplerPid = 3087746488;

        private static string ResolveFixtureDir()
        {
            string full = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "fixtures", "saves", "refly-a-recorded"));
            return File.Exists(Path.Combine(full, "persistent.sfs")) ? full : null;
        }

        /// <summary>
        /// refly-a-recorded, "Kerbal X With Probe": the lower stage (rooted at the decoupler under
        /// the Poodle) is parent-anchored to the launch recording, whose start snapshot holds the
        /// Poodle with that decoupler on its bottom node. The lower stage's ghost borrows the
        /// Poodle's shroud onto the decoupler, a little above it; the upper stage borrows nothing.
        /// </summary>
        [Fact]
        public void ReflyARecorded_LowerStage_BorrowsThePoodleShroudOntoItsDecoupler()
        {
            string dir = ResolveFixtureDir();
            Assert.True(dir != null, "refly-a-recorded fixture is committed and must be found");
            bool priorSuppress = RecordingStore.SuppressLogging;
            RecordingStore.SuppressLogging = true;
            AnalyzerModel model;
            try
            {
                model = SaveDirectoryLoader.Load(dir, _ => null);
            }
            finally
            {
                RecordingStore.SuppressLogging = priorSuppress;
                RecordingStore.ResetForTesting();
            }
            Recording parent = model.Recordings.First(r => r != null && r.RecordingId == ParentRecordingId);
            Recording lower = model.Recordings.First(r => r != null && r.RecordingId == LowerStageRecordingId);
            Assert.Equal(ParentRecordingId, lower.ParentAnchorRecordingId);
            ConfigNode[] parentParts = parent.GhostVisualSnapshot.GetNodes("PART");
            ConfigNode[] lowerParts = lower.GhostVisualSnapshot.GetNodes("PART");

            var lend = Assert.Single(GhostVisualBuilder.PlanInheritedShroudLends(
                lower.RecordingId, lower.VesselName, ParentRecordingId, lowerParts, parentParts, PoodleFacts));
            Assert.Equal(PoodlePid, lend.ownerPid);
            Assert.Equal(PoodleBottomDecouplerPid, lend.carrierPid);
            output.WriteLine($"localPos={lend.localPos.x:R},{lend.localPos.y:R},{lend.localPos.z:R} " +
                $"localRot={lend.localRot.x:R},{lend.localRot.y:R},{lend.localRot.z:R},{lend.localRot.w:R}");
            // The Poodle sits on the decoupler's top: up the carrier's +y, within a part length.
            Assert.InRange(lend.localPos.y, 0.05f, 3f);
            Assert.InRange(Math.Abs(lend.localPos.x) + Math.Abs(lend.localPos.z), 0f, 0.05f);

            // Mirror: the parent's own ghost holds the Poodle and lends nothing to itself.
            Assert.Empty(GhostVisualBuilder.PlanInheritedShroudLends(
                parent.RecordingId, parent.VesselName, ParentRecordingId, parentParts, parentParts, PoodleFacts));
        }
    }
}
