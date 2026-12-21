using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Coverage for the BG go-on-rails identity-loss override:
    /// <see cref="IdentityLossClassifier.ShouldClassifyRecordedIdentityLost"/> (pure)
    /// and <see cref="Recording.MarkDestroyedAtTerminal"/> (hygiene helper).
    /// Live adapter (<see cref="IdentityLossClassifier.IsRecordedIdentityLost"/>) is
    /// covered by in-game tests in <c>RuntimeTests.cs</c>; it needs a live Vessel
    /// for <see cref="ParsekFlight.IsTrackableVessel"/>.
    /// </summary>
    [Collection("Sequential")]
    public class IdentityLossClassifierTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public IdentityLossClassifierTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        #region ControllersHandedOffBySeparation - pure predicate

        private static Recording WithController(string id, uint controllerPid, bool isDebris = false,
            string chainId = null)
        {
            return new Recording
            {
                RecordingId = id,
                IsDebris = isDebris,
                ChainId = chainId,
                Controllers = controllerPid == 0 ? null : new List<ControllerInfo>
                {
                    new ControllerInfo { type = "CrewedPod", partName = "landerCabinSmall", partPersistentId = controllerPid }
                }
            };
        }

        private static RecordingTree TreeWith(BranchPointType type, string parentId, string childId,
            params Recording[] recs)
        {
            var tree = new RecordingTree { Id = "t" };
            foreach (var r in recs) tree.Recordings[r.RecordingId] = r;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp",
                Type = type,
                ParentRecordingIds = new List<string> { parentId },
                ChildRecordingIds = new List<string> { childId }
            });
            return tree;
        }

        private static bool HandedOff(Recording rec, RecordingTree tree, out string child, out string bp)
        {
            return IdentityLossClassifier.ControllersHandedOffBySeparation(
                rec, tree?.BranchPoints, tree?.Recordings, out child, out bp);
        }

        private static bool HandedOff(Recording rec, RecordingTree tree)
        {
            return HandedOff(rec, tree, out _, out _);
        }

        [Theory]
        [InlineData(BranchPointType.JointBreak)]
        [InlineData(BranchPointType.Undock)]
        public void HandedOff_SeparationChildCarriesTheController_True(BranchPointType type)
        {
            var remnant = WithController("base", 632109504u);
            var cabin = WithController("cabin", 632109504u);
            var tree = TreeWith(type, "base", "cabin", remnant, cabin);

            Assert.True(HandedOff(remnant, tree, out string child, out string bp));
            Assert.Equal("cabin", child);
            Assert.Equal("bp", bp);
        }

        [Fact]
        public void HandedOff_BranchFromAnEarlierChainPiece_True()
        {
            // The Mun 9 shape: the undock was recorded on the first chain piece; the
            // remnant's surface piece (same chain) is the one that goes on rails.
            var head = WithController("head", 7u, chainId: "chain");
            var surface = WithController("surface", 7u, chainId: "chain");
            var cabin = WithController("cabin", 7u);
            var tree = TreeWith(BranchPointType.JointBreak, "head", "cabin", head, surface, cabin);

            Assert.True(HandedOff(surface, tree));
        }

        [Fact]
        public void HandedOff_OnlyOneOfTwoControllersLeft_False()
        {
            // A lander (cabin 7) that earlier dropped a probe (core 9) and later crashed,
            // leaving a wreck with neither: the cabin never left in a separation, so the
            // wreck keeps the crash verdict.
            var remnant = WithController("lander", 7u);
            remnant.Controllers.Add(new ControllerInfo { type = "ProbeCore", partName = "probeCoreOcto", partPersistentId = 9u });
            var probe = WithController("probe", 9u);
            var tree = TreeWith(BranchPointType.JointBreak, "lander", "probe", remnant, probe);

            Assert.False(HandedOff(remnant, tree, out string child, out string bp));
            Assert.Null(child);
            Assert.Null(bp);
        }

        [Fact]
        public void HandedOff_EveryControllerLeftInSeparations_True()
        {
            var remnant = WithController("carrier", 7u);
            remnant.Controllers.Add(new ControllerInfo { type = "ProbeCore", partName = "probeCoreOcto", partPersistentId = 9u });
            var cabin = WithController("cabin", 7u);
            var probe = WithController("probe", 9u);
            var tree = TreeWith(BranchPointType.JointBreak, "carrier", "probe", remnant, cabin, probe);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp2",
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { "carrier" },
                ChildRecordingIds = new List<string> { "cabin" }
            });

            Assert.True(HandedOff(remnant, tree, out string child, out string bp));
            Assert.Equal("cabin", child);
            Assert.Equal("bp2", bp);
        }

        [Fact]
        public void HandedOff_CrashBreakup_False()
        {
            // A controller carried off in a crash breakup keeps the crash verdict.
            var remnant = WithController("wreck", 7u);
            var pod = WithController("pod", 7u);
            var tree = TreeWith(BranchPointType.Breakup, "wreck", "pod", remnant, pod);

            Assert.False(HandedOff(remnant, tree));
        }

        [Fact]
        public void HandedOff_ChildWithOtherControllersOrDebris_False()
        {
            var remnant = WithController("base", 7u);
            var otherProbe = WithController("probe", 9u);
            Assert.False(HandedOff(remnant, TreeWith(BranchPointType.JointBreak, "base", "probe", remnant, otherProbe)));

            var debris = WithController("debris", 7u, isDebris: true);
            Assert.False(HandedOff(remnant, TreeWith(BranchPointType.JointBreak, "base", "debris", remnant, debris)));
        }

        [Fact]
        public void HandedOff_BranchOfAnotherVesselLine_False()
        {
            var remnant = WithController("base", 7u, chainId: "chain-a");
            var otherParent = WithController("other", 7u, chainId: "chain-b");
            var child = WithController("child", 7u);
            Assert.False(HandedOff(remnant, TreeWith(BranchPointType.JointBreak, "other", "child", remnant, otherParent, child)));
        }

        [Fact]
        public void HandedOff_NullOrNoControllers_False()
        {
            var remnant = WithController("base", 0u);
            var cabin = WithController("cabin", 7u);
            var tree = TreeWith(BranchPointType.JointBreak, "base", "cabin", remnant, cabin);
            Assert.False(HandedOff(remnant, tree));
            Assert.False(HandedOff(null, tree));
            Assert.False(HandedOff(WithController("x", 7u), null));
        }

        #endregion

        #region ShouldClassifyRecordedIdentityLost — pure predicate

        [Fact]
        public void Debris_ReturnsFalse_EvenWhenAllControllersGone()
        {
            // Debris recordings opt out — they never carried controllable identity.
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLost(
                isDebris: true,
                recordedControllerPids: new uint[] { 100u },
                liveIsTrackable: false,
                livePartPids: new uint[] { 200u });

            Assert.False(lost);
        }

        [Fact]
        public void NullControllers_ReturnsFalse()
        {
            // Forward-only: pre-existing recordings have null Controllers and the
            // override does not fire — preserves today's behavior on legacy data.
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLost(
                isDebris: false,
                recordedControllerPids: null,
                liveIsTrackable: false,
                livePartPids: new uint[] { 200u });

            Assert.False(lost);
        }

        [Fact]
        public void EmptyControllers_ReturnsFalse()
        {
            // Recording captured at start time but the vessel had no controller
            // parts (rare but possible for unusual craft); treat as no-identity-
            // to-lose.
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLost(
                isDebris: false,
                recordedControllerPids: new uint[0],
                liveIsTrackable: false,
                livePartPids: new uint[] { 200u });

            Assert.False(lost);
        }

        [Fact]
        public void LiveTrackable_ReturnsFalse_EvenIfNoneOfRecordedPidsSurvive()
        {
            // Live remnant is trackable in its own right (e.g. a replacement
            // crewed pod after a dock-merge or part replacement). The mod's
            // top-level controllability contract already governs that case.
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLost(
                isDebris: false,
                recordedControllerPids: new uint[] { 100u, 101u },
                liveIsTrackable: true,
                livePartPids: new uint[] { 200u, 201u });

            Assert.False(lost);
        }

        [Fact]
        public void NoLiveParts_ReturnsTrue()
        {
            // Vessel exists but has no parts — definitionally no recorded identity.
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLost(
                isDebris: false,
                recordedControllerPids: new uint[] { 100u },
                liveIsTrackable: false,
                livePartPids: new uint[0]);

            Assert.True(lost);
        }

        [Fact]
        public void AllRecordedControllerPidsMissing_ReturnsTrue()
        {
            // The probe-fall-and-explode shape from logs/2026-05-15_2031:
            // recorded controllers gone, surviving remnant is non-trackable.
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLost(
                isDebris: false,
                recordedControllerPids: new uint[] { 723919894u }, // probeStackLarge
                liveIsTrackable: false,
                livePartPids: new uint[] { 3087746488u }); // Decoupler.2 remnant

            Assert.True(lost);
        }

        [Fact]
        public void OneOfTwoRecordedControllersSurvives_ReturnsFalse()
        {
            // Two-command-pod craft loses one pod (e.g. command tower destroyed
            // but probe core survives). Original identity preserved.
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLost(
                isDebris: false,
                recordedControllerPids: new uint[] { 100u, 101u },
                liveIsTrackable: false, // hypothetical: live trackability check disabled
                livePartPids: new uint[] { 101u, 999u });

            Assert.False(lost);
        }

        [Fact]
        public void ZeroPidRecordedController_IsSkipped()
        {
            // Defensive: any zero-pid controller entries are skipped (they can't
            // match anything and should not poison the predicate).
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLost(
                isDebris: false,
                recordedControllerPids: new uint[] { 0u, 100u },
                liveIsTrackable: false,
                livePartPids: new uint[] { 100u });

            Assert.False(lost); // 100 still matches
        }

        [Fact]
        public void AllZeroPidRecordedControllers_TreatedAsIdentityLost()
        {
            // Pathological: every recorded controller pid is zero (defensive shape
            // that shouldn't happen in practice but the predicate must not return
            // false positively "identity preserved"). Every recorded pid is skipped
            // by the zero-pid guard, the inner loop never finds a survivor, and
            // the predicate falls through to true.
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLost(
                isDebris: false,
                recordedControllerPids: new uint[] { 0u, 0u },
                liveIsTrackable: false,
                livePartPids: new uint[] { 100u });

            Assert.True(lost);
        }

        #endregion

        #region Part source - unloaded vessels read their proto parts (SURVIVOR-DESTROYED-AT-SCENE-EXIT)

        // SURV-2 (2026-11-20): a crash destroyed the crewed root; the probe-cored lower stage
        // survived as a background-recorded controlled child, went on rails and unloaded. At
        // the scene exit the finalizer found it by pid, read its live Part list (empty on an
        // unloaded vessel), and the predicate's "no parts survive at all" branch sealed the
        // living probe Destroyed and dropped its spawn snapshot.

        private const uint ProbeCorePid = 2104924005u;

        [Fact]
        public void UnloadedSurvivor_ProtoPartsCarryTheRecordedController_IsNotLost()
        {
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLostFromSources(
                isDebris: false,
                recordedControllerPids: new uint[] { ProbeCorePid },
                typeTrackable: false,
                vesselDead: false,
                vesselLoaded: false,
                loadedPartPids: null,
                loadedHasCommand: false,
                protoPartPids: new uint[] { 2833781794u, ProbeCorePid, 3087746488u },
                protoHasCommand: true,
                out IdentityLossClassifier.PartSource source);

            Assert.False(lost);
            Assert.Equal(IdentityLossClassifier.PartSource.Proto, source);
        }

        [Fact]
        public void UnloadedSurvivor_ControllerPidMissingButProtoCommandPart_IsNotLost()
        {
            // Trackability over the proto snapshots: a surviving command part keeps the
            // vessel controllable even when the recorded controller pid is not among them.
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLostFromSources(
                isDebris: false,
                recordedControllerPids: new uint[] { 5000u },
                typeTrackable: false,
                vesselDead: false,
                vesselLoaded: false,
                loadedPartPids: new uint[0],
                loadedHasCommand: false,
                protoPartPids: new uint[] { 6000u },
                protoHasCommand: true,
                out _);

            Assert.False(lost);
        }

        [Fact]
        public void UnloadedWreck_ProtoPartsLostEveryController_IsLost()
        {
            // Mirror: the breakup remnant that kept no controller is still a wreck when it is
            // unloaded at the finalize (BREAKUP-REMNANT-ENDING-DEPENDS-ON-DISTANCE holds).
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLostFromSources(
                isDebris: false,
                recordedControllerPids: new uint[] { 5000u },
                typeTrackable: false,
                vesselDead: false,
                vesselLoaded: false,
                loadedPartPids: null,
                loadedHasCommand: false,
                protoPartPids: new uint[] { 3087746488u },
                protoHasCommand: false,
                out IdentityLossClassifier.PartSource source);

            Assert.True(lost);
            Assert.Equal(IdentityLossClassifier.PartSource.Proto, source);
        }

        [Fact]
        public void LoadedVesselWithNoLiveParts_StaleProtoListsController_IsLost()
        {
            // A LOADED vessel with zero live parts is one whose parts all just died (the
            // end-of-frame Destroy is pending). Its protoVessel is a stale snapshot that still
            // lists the recorded controller, so reading it would call a dead vessel a survivor.
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLostFromSources(
                isDebris: false,
                recordedControllerPids: new uint[] { ProbeCorePid },
                typeTrackable: false,
                vesselDead: false,
                vesselLoaded: true,
                loadedPartPids: new uint[0],
                loadedHasCommand: false,
                protoPartPids: new uint[] { ProbeCorePid, 3087746488u },
                protoHasCommand: true,
                out IdentityLossClassifier.PartSource source);

            Assert.True(lost);
            Assert.Equal(IdentityLossClassifier.PartSource.Loaded, source);
        }

        [Fact]
        public void LoadedVessel_ReadsLiveParts_VerdictUnchanged()
        {
            bool wreck = IdentityLossClassifier.ShouldClassifyRecordedIdentityLostFromSources(
                isDebris: false,
                recordedControllerPids: new uint[] { 5000u },
                typeTrackable: false,
                vesselDead: false,
                vesselLoaded: true,
                loadedPartPids: new uint[] { 3087746488u },
                loadedHasCommand: false,
                protoPartPids: new uint[] { 5000u }, // a stale proto must not rescue a loaded wreck
                protoHasCommand: true,
                out IdentityLossClassifier.PartSource wreckSource);
            bool intact = IdentityLossClassifier.ShouldClassifyRecordedIdentityLostFromSources(
                isDebris: false,
                recordedControllerPids: new uint[] { 5000u },
                typeTrackable: false,
                vesselDead: false,
                vesselLoaded: true,
                loadedPartPids: new uint[] { 5000u, 3087746488u },
                loadedHasCommand: false,
                protoPartPids: null,
                protoHasCommand: false,
                out _);

            Assert.True(wreck);
            Assert.Equal(IdentityLossClassifier.PartSource.Loaded, wreckSource);
            Assert.False(intact);
        }

        [Fact]
        public void NoPartsInEitherSource_IsUnreadable_NotLost()
        {
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLostFromSources(
                isDebris: false,
                recordedControllerPids: new uint[] { 5000u },
                typeTrackable: false,
                vesselDead: false,
                vesselLoaded: false,
                loadedPartPids: null,
                loadedHasCommand: false,
                protoPartPids: new uint[0],
                protoHasCommand: false,
                out IdentityLossClassifier.PartSource source);

            Assert.False(lost);
            Assert.Equal(IdentityLossClassifier.PartSource.Unreadable, source);
        }

        [Fact]
        public void UnloadedDebris_OptsOut()
        {
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLostFromSources(
                isDebris: true,
                recordedControllerPids: new uint[] { 5000u },
                typeTrackable: false,
                vesselDead: false,
                vesselLoaded: false,
                loadedPartPids: null,
                loadedHasCommand: false,
                protoPartPids: new uint[] { 3087746488u },
                protoHasCommand: false,
                out _);

            Assert.False(lost);
        }

        [Theory]
        [InlineData(false, true, 3, 3, (int)IdentityLossClassifier.PartSource.Loaded)]
        [InlineData(false, false, 0, 3, (int)IdentityLossClassifier.PartSource.Proto)]
        [InlineData(false, false, 3, 3, (int)IdentityLossClassifier.PartSource.Proto)]
        [InlineData(false, true, 0, 3, (int)IdentityLossClassifier.PartSource.Loaded)]
        [InlineData(false, false, 3, 0, (int)IdentityLossClassifier.PartSource.Loaded)]
        [InlineData(false, false, 0, 0, (int)IdentityLossClassifier.PartSource.Unreadable)]
        [InlineData(true, false, 0, 3, (int)IdentityLossClassifier.PartSource.Dead)]
        [InlineData(true, true, 3, 3, (int)IdentityLossClassifier.PartSource.Dead)]
        [InlineData(true, false, 0, 0, (int)IdentityLossClassifier.PartSource.Dead)]
        public void SelectPartSource_Table(
            bool dead, bool loaded, int loadedCount, int protoCount, int expected)
        {
            Assert.Equal((IdentityLossClassifier.PartSource)expected,
                IdentityLossClassifier.SelectPartSource(dead, loaded, loadedCount, protoCount));
        }

        [Fact]
        public void DeadUnloadedVessel_ProtoStillListsController_IsLost()
        {
            // Killed on rails (e.g. in atmosphere): FindVesselByPid still returns it, and its
            // proto snapshots still list the recorded controller, but nothing survived.
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLostFromSources(
                isDebris: false,
                recordedControllerPids: new uint[] { ProbeCorePid },
                typeTrackable: false,
                vesselDead: true,
                vesselLoaded: false,
                loadedPartPids: null,
                loadedHasCommand: false,
                protoPartPids: new uint[] { ProbeCorePid },
                protoHasCommand: true,
                out IdentityLossClassifier.PartSource source);

            Assert.True(lost);
            Assert.Equal(IdentityLossClassifier.PartSource.Dead, source);
        }

        [Fact]
        public void DeadVessel_TypeTrackableDoesNotRescueIt()
        {
            bool lost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLostFromSources(
                isDebris: false,
                recordedControllerPids: new uint[] { ProbeCorePid },
                typeTrackable: true,
                vesselDead: true,
                vesselLoaded: true,
                loadedPartPids: new uint[] { ProbeCorePid },
                loadedHasCommand: true,
                protoPartPids: null,
                protoHasCommand: false,
                out _);

            Assert.True(lost);
        }

        [Fact]
        public void DeadVessel_DebrisAndLegacyOptOutsStillHold()
        {
            bool debris = IdentityLossClassifier.ShouldClassifyRecordedIdentityLostFromSources(
                isDebris: true,
                recordedControllerPids: new uint[] { ProbeCorePid },
                typeTrackable: false,
                vesselDead: true,
                vesselLoaded: false,
                loadedPartPids: null,
                loadedHasCommand: false,
                protoPartPids: null,
                protoHasCommand: false,
                out _);
            bool legacy = IdentityLossClassifier.ShouldClassifyRecordedIdentityLostFromSources(
                isDebris: false,
                recordedControllerPids: null,
                typeTrackable: false,
                vesselDead: true,
                vesselLoaded: false,
                loadedPartPids: null,
                loadedHasCommand: false,
                protoPartPids: null,
                protoHasCommand: false,
                out _);

            Assert.False(debris);
            Assert.False(legacy);
        }

        [Fact]
        public void ProtoPartCarriesCommand_PrefabVerdictWins_NameMatchIsTheFallback()
        {
            var plain = new List<ProtoPartModuleSnapshot> { ProtoModule("ModuleDecouple") };
            var named = new List<ProtoPartModuleSnapshot> { ProtoModule("ModuleCommand") };
            var subclass = new List<ProtoPartModuleSnapshot> { ProtoModule("ModuleCommandMod") };

            // A mod's ModuleCommand subclass: only the prefab sees it.
            Assert.True(IdentityLossClassifier.ProtoPartCarriesCommand(true, subclass));
            Assert.False(IdentityLossClassifier.ProtoPartCarriesCommand(null, subclass));
            // The prefab answers for the part's module set.
            Assert.False(IdentityLossClassifier.ProtoPartCarriesCommand(false, plain));
            // No prefab (headless, unknown part): the exact name match.
            Assert.True(IdentityLossClassifier.ProtoPartCarriesCommand(null, named));
            Assert.False(IdentityLossClassifier.ProtoPartCarriesCommand(null, plain));
            Assert.False(IdentityLossClassifier.ProtoPartCarriesCommand(null, null));
        }

        private static ProtoPartModuleSnapshot ProtoModule(string name)
        {
            var mod = (ProtoPartModuleSnapshot)FormatterServices.GetUninitializedObject(
                typeof(ProtoPartModuleSnapshot));
            mod.moduleName = name;
            return mod;
        }

        private static ProtoPartSnapshot ProtoPart(uint pid, string partName, params string[] moduleNames)
        {
            var pps = (ProtoPartSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartSnapshot));
            pps.persistentId = pid;
            pps.partName = partName;
            pps.modules = new List<ProtoPartModuleSnapshot>();
            foreach (string name in moduleNames)
                pps.modules.Add(ProtoModule(name));
            return pps;
        }

        [Fact]
        public void CollectProtoPartIdentity_NoPrefab_ReadsPidsAndCommandModuleName()
        {
            var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            pv.protoPartSnapshots = new List<ProtoPartSnapshot>
            {
                ProtoPart(2104924005u, "HeatShield1", "ModuleAblator"),
                ProtoPart(1111u, "probeCoreOcto.v2", "ModuleReactionWheel", "ModuleCommand"),
                ProtoPart(2222u, "Decoupler.1", "ModuleDecouple")
            };

            List<uint> pids = IdentityLossClassifier.CollectProtoPartIdentity(
                pv, name => null, out bool hasCommand);

            Assert.Equal(new uint[] { 2104924005u, 1111u, 2222u }, pids);
            Assert.True(hasCommand);

            pv.protoPartSnapshots = new List<ProtoPartSnapshot>
            {
                ProtoPart(3333u, "Decoupler.1", "ModuleDecouple")
            };
            pids = IdentityLossClassifier.CollectProtoPartIdentity(pv, null, out hasCommand);
            Assert.Equal(new uint[] { 3333u }, pids);
            Assert.False(hasCommand);

            Assert.Null(IdentityLossClassifier.CollectProtoPartIdentity(null, name => null, out hasCommand));
            Assert.False(hasCommand);
        }

        [Fact]
        public void CollectProtoPartIdentity_PrefabSeesAModCommandSubclass()
        {
            // The loaded path uses FindModuleImplementing<ModuleCommand>, so a mod's subclass
            // counts there; the proto path resolves the same through the part's prefab.
            var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            pv.protoPartSnapshots = new List<ProtoPartSnapshot>
            {
                ProtoPart(4444u, "modProbe", "ModuleCommandMod"),
                ProtoPart(5555u, "Decoupler.1", "ModuleDecouple")
            };
            var asked = new List<string>();

            List<uint> pids = IdentityLossClassifier.CollectProtoPartIdentity(
                pv,
                name => { asked.Add(name); return name == "modProbe"; },
                out bool hasCommand);

            Assert.Equal(new uint[] { 4444u, 5555u }, pids);
            Assert.True(hasCommand);
            Assert.Equal(new[] { "modProbe" }, asked); // stops asking once a command part is found

            IdentityLossClassifier.CollectProtoPartIdentity(pv, name => null, out hasCommand);
            Assert.False(hasCommand); // name fallback misses the subclass
        }

        #endregion

        #region Recording.MarkDestroyedAtTerminal — hygiene helper

        [Fact]
        public void MarkDestroyedAtTerminal_SetsTerminalFields()
        {
            var rec = new Recording
            {
                RecordingId = "test-rec-1",
                VesselDestroyed = false,
                TerminalStateValue = null,
                ExplicitEndUT = double.NaN
            };

            rec.MarkDestroyedAtTerminal(123.45, "test-source");

            Assert.True(rec.VesselDestroyed);
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.Equal(123.45, rec.ExplicitEndUT);
        }

        [Fact]
        public void MarkDestroyedAtTerminal_ClearsVesselSituationAndSceneExitSituation()
        {
            // Opus review [M1]: leaving stale "Landed on Kerbin" / "Orbiting Mun" in
            // VesselSituation alongside a Destroyed terminal would surface in the
            // recordings UI (Timeline/TimelineBuilder reads VesselSituation directly).
            // SceneExitSituation is similarly out-of-date for a destroyed vessel.
            var rec = new Recording
            {
                RecordingId = "test-rec-situation-clear",
                VesselSituation = "Landed on Kerbin",
                SceneExitSituation = (int)Vessel.Situations.LANDED
            };

            rec.MarkDestroyedAtTerminal(400.0, "test-source");

            Assert.Null(rec.VesselSituation);
            Assert.Equal(-1, rec.SceneExitSituation);
        }

        [Fact]
        public void MarkDestroyedAtTerminal_ClearsStaleTerminalOrbitData()
        {
            // A recording previously classified Orbiting carries terminal-orbit
            // metadata; flipping it Destroyed via identity-loss must clear that
            // so the codec does not persist contradictory Orbiting/Destroyed
            // state. TerminalOrbitBody is the load-bearing gate
            // (RecordingTreeRecordCodec.cs:41 only writes orbital fields when it
            // is non-empty); the numeric resets are belt-and-suspenders.
            var rec = new Recording
            {
                RecordingId = "test-rec-orbit-clear",
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitInclination = 12.0,
                TerminalOrbitEccentricity = 0.5,
                TerminalOrbitSemiMajorAxis = 700000.0,
                TerminalOrbitLAN = 1.0,
                TerminalOrbitArgumentOfPeriapsis = 2.0,
                TerminalOrbitMeanAnomalyAtEpoch = 3.0,
                TerminalOrbitEpoch = 100.0
            };

            rec.MarkDestroyedAtTerminal(300.0, "test-source");

            Assert.Null(rec.TerminalOrbitBody);
            Assert.Equal(0.0, rec.TerminalOrbitInclination);
            Assert.Equal(0.0, rec.TerminalOrbitEccentricity);
            Assert.Equal(0.0, rec.TerminalOrbitSemiMajorAxis);
            Assert.Equal(0.0, rec.TerminalOrbitLAN);
            Assert.Equal(0.0, rec.TerminalOrbitArgumentOfPeriapsis);
            Assert.Equal(0.0, rec.TerminalOrbitMeanAnomalyAtEpoch);
            Assert.Equal(0.0, rec.TerminalOrbitEpoch);
        }

        [Fact]
        public void MarkDestroyedAtTerminal_ClearsStaleSurfaceData()
        {
            var rec = new Recording
            {
                RecordingId = "test-rec-2",
                TerminalPosition = new SurfacePosition { body = "Kerbin", latitude = 1, longitude = 2, altitude = 3 },
                SurfacePos = new SurfacePosition { body = "Kerbin", latitude = 4, longitude = 5, altitude = 6 },
                TerrainHeightAtEnd = 42.0,
                EndpointPhase = RecordingEndpointPhase.TerminalPosition,
                EndpointBodyName = "Kerbin"
            };

            rec.MarkDestroyedAtTerminal(200.0, "test-source");

            Assert.Null(rec.TerminalPosition);
            Assert.Null(rec.SurfacePos);
            Assert.True(double.IsNaN(rec.TerrainHeightAtEnd));
            Assert.Equal(RecordingEndpointPhase.Unknown, rec.EndpointPhase);
            Assert.Null(rec.EndpointBodyName);
        }

        [Fact]
        public void MarkDestroyedAtTerminal_LogsInfoFirstTime()
        {
            var rec = new Recording { RecordingId = "test-rec-3" };

            rec.MarkDestroyedAtTerminal(50.0, "unit-test");

            Assert.Contains(logLines, l => l.Contains("[Recording]")
                && l.Contains("MarkDestroyedAtTerminal")
                && l.Contains("test-rec-3")
                && l.Contains("terminalUT=50.00")
                && l.Contains("unit-test"));
        }

        [Fact]
        public void MarkDestroyedAtTerminal_Idempotent_NoRepeatLogOnSecondCall()
        {
            var rec = new Recording { RecordingId = "test-rec-4" };
            rec.MarkDestroyedAtTerminal(75.0, "first-call");
            logLines.Clear();

            // Second call on already-destroyed recording should not re-log.
            rec.MarkDestroyedAtTerminal(76.0, "second-call");

            Assert.DoesNotContain(logLines, l =>
                l.Contains("MarkDestroyedAtTerminal")
                && l.Contains("second-call"));
        }

        #endregion

        #region Controller capture forwarding — Step 1

        [Fact]
        public void AdoptControllersIfEmpty_NullSource_NoChange()
        {
            var rec = new Recording { Controllers = null };
            bool adopted = rec.AdoptControllersIfEmpty(null);
            Assert.False(adopted);
            Assert.Null(rec.Controllers);
        }

        [Fact]
        public void AdoptControllersIfEmpty_EmptySource_NoChange()
        {
            var rec = new Recording { Controllers = null };
            bool adopted = rec.AdoptControllersIfEmpty(new List<ControllerInfo>());
            Assert.False(adopted);
            Assert.Null(rec.Controllers);
        }

        [Fact]
        public void AdoptControllersIfEmpty_NullTarget_AdoptsCopy()
        {
            var rec = new Recording { Controllers = null };
            var source = new List<ControllerInfo>
            {
                new ControllerInfo { type = "CrewedPod", partName = "mk1pod.v2", partPersistentId = 100u },
                new ControllerInfo { type = "ProbeCore", partName = "probeStackLarge", partPersistentId = 200u }
            };

            bool adopted = rec.AdoptControllersIfEmpty(source);

            Assert.True(adopted);
            Assert.NotNull(rec.Controllers);
            Assert.Equal(2, rec.Controllers.Count);
            Assert.Equal(100u, rec.Controllers[0].partPersistentId);
            Assert.Equal(200u, rec.Controllers[1].partPersistentId);
            // Defensive copy: mutating source must not mutate rec.Controllers.
            source.Clear();
            Assert.Equal(2, rec.Controllers.Count);
        }

        [Fact]
        public void AdoptControllersIfEmpty_EmptyTarget_AdoptsCopy()
        {
            var rec = new Recording { Controllers = new List<ControllerInfo>() };
            var source = new List<ControllerInfo>
            {
                new ControllerInfo { type = "ProbeCore", partName = "probeStackLarge", partPersistentId = 723919894u }
            };

            bool adopted = rec.AdoptControllersIfEmpty(source);

            Assert.True(adopted);
            Assert.Single(rec.Controllers);
            Assert.Equal(723919894u, rec.Controllers[0].partPersistentId);
        }

        [Fact]
        public void AdoptControllersIfEmpty_PopulatedTarget_NoOverwrite()
        {
            // Pinning the invariant: a recording that already has a recorded
            // identity must NOT be overwritten by a later flush/recorder-start.
            // The start-of-recording identity is captured once and never replaced.
            var rec = new Recording
            {
                Controllers = new List<ControllerInfo>
                {
                    new ControllerInfo { type = "ProbeCore", partName = "original", partPersistentId = 100u }
                }
            };
            var source = new List<ControllerInfo>
            {
                new ControllerInfo { type = "CrewedPod", partName = "replacement", partPersistentId = 200u }
            };

            bool adopted = rec.AdoptControllersIfEmpty(source);

            Assert.False(adopted);
            Assert.Single(rec.Controllers);
            Assert.Equal(100u, rec.Controllers[0].partPersistentId);
            Assert.Equal("original", rec.Controllers[0].partName);
        }

        [Fact]
        public void ActiveRootBackgrounded_FlushForwardsControllers_AllowingIdentityLossOverride()
        {
            // Regression for the P1 the external reviewer flagged: an always-tree
            // root recording is created at ParsekFlight.cs:10518 with no Controllers
            // because the field used to be dead schema. The recorder captures
            // pendingStartControllers privately during StartRecording, but if the
            // active vessel gets switched away (recorder is suspended/flushed)
            // before the Controllers were ever copied onto the tree root, the
            // resulting BG-tracked recording has Controllers == null. The
            // identity-loss override at OnBackgroundVesselGoOnRails then sees a
            // null/empty list and the pure predicate returns false, falling
            // through to the buggy landed classification.
            //
            // This test pins the flush-time backstop: when the recorder is flushed
            // and the tree rec is still missing Controllers, the recorder's
            // start-controllers list IS forwarded. Combined with the pure-predicate
            // tests, this proves the override fires for the active-root-backgrounded
            // shape after the fix.

            var treeRoot = new Recording { RecordingId = "tree-root", Controllers = null };
            var tree = new RecordingTree { Id = "tree-1", ActiveRecordingId = "tree-root" };
            tree.Recordings["tree-root"] = treeRoot;
            var recorderStartControllers = new List<ControllerInfo>
            {
                new ControllerInfo { type = "ProbeCore", partName = "probeStackLarge", partPersistentId = 723919894u },
                new ControllerInfo { type = "CrewedPod", partName = "mk1pod.v2", partPersistentId = 100u }
            };

            // Drive the production backstop itself: StartRecording hands its just-captured
            // start identity to FlightRecorder.ApplyStartRecordingTreeBackstop, which is where
            // the forward onto the active tree recording happens. Nothing here calls
            // AdoptControllersIfEmpty, so short-circuiting the backstop's controllers limb
            // reds this cell.
            bool adopted = FlightRecorder.ApplyStartRecordingTreeBackstop(
                tree, recorderStartControllers, null, null, null, null, null, null);
            Assert.True(adopted);
            Assert.NotNull(treeRoot.Controllers);
            Assert.Equal(2, treeRoot.Controllers.Count);
            Assert.Equal(723919894u, treeRoot.Controllers[0].partPersistentId);

            // Now simulate the BG go-on-rails identity-loss check after the active
            // root has been backgrounded and the recorded controllers all died in
            // a destructive crash; the surviving remnant is non-trackable.
            bool identityLost = IdentityLossClassifier.ShouldClassifyRecordedIdentityLost(
                isDebris: treeRoot.IsDebris,
                recordedControllerPids: ExtractPids(treeRoot.Controllers),
                liveIsTrackable: false,
                livePartPids: new uint[] { 3087746488u }); // Decoupler.2 remnant

            Assert.True(identityLost,
                "Identity-loss override must fire for backgrounded active root whose Controllers " +
                "were forwarded at flush time and whose recorded controllers all died on crash");
        }

        private static uint[] ExtractPids(List<ControllerInfo> controllers)
        {
            if (controllers == null) return null;
            var pids = new uint[controllers.Count];
            for (int i = 0; i < controllers.Count; i++)
                pids[i] = controllers[i].partPersistentId;
            return pids;
        }

        #endregion

        #region Destroyed-recording BG-tracking guards — P2 regression coverage

        // External-review [P2] surface: the destroyed terminal UT was being
        // overwritten by UpdateOnRails (periodic per-frame) and
        // FinalizeAllForCommit (per-commit bulk), which moves the non-debris
        // explosion timing in GhostPlaybackLogic from the identity-loss UT to
        // the eventual commit/latest-remnant UT. The primary fix retires
        // destroyed records from BackgroundMap + onRailsStates at identity-loss
        // time; these tests pin the defense-in-depth guards on the two periodic
        // paths so an out-of-band destroyed record (e.g. marked Destroyed
        // somewhere else and still in BG-tracking) is also protected.

        [Fact]
        public void UpdateOnRails_SkipsDestroyedRecording_DoesNotOverwriteExplicitEndUT()
        {
            // The constructor now skips destroyed recordings (covered by
            // Constructor_SkipsDestroyedRecordings_DoesNotSeedOnRailsState), so a
            // destroyed record entering onRailsStates would require an out-of-band
            // injection path. This test pins the UpdateOnRails secondary guard for
            // exactly that case: a manually-injected onRailsStates entry pointing
            // at a destroyed recording must NOT have its ExplicitEndUT advanced.
            const uint pid = 9001u;
            const string recId = "destroyed-rec-update-on-rails";
            const double terminalUT = 100.0;
            const double tickUT = terminalUT + 60.0; // well past the 30s update interval

            var tree = new RecordingTree { Id = "tree-update-on-rails" };
            var rec = new Recording
            {
                RecordingId = recId,
                VesselPersistentId = pid,
                ExplicitStartUT = 50.0
            };
            rec.MarkDestroyedAtTerminal(terminalUT, "test-seed");
            tree.Recordings[recId] = rec;
            // Intentionally NOT adding to BackgroundMap so the constructor doesn't
            // seed onRailsStates from there — the injection below simulates the
            // out-of-band case.

            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.InjectOnRailsStateForTesting(pid, recId, terminalUT);
            Assert.True(bgRecorder.HasOnRailsState(pid),
                "Injection seam must have seeded onRailsStates for the test");

            bgRecorder.UpdateOnRails(tickUT);

            Assert.Equal(terminalUT, rec.ExplicitEndUT);
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.True(rec.VesselDestroyed);
        }

        [Fact]
        public void FinalizeAllForCommit_SkipsDestroyedRecording_DoesNotOverwriteExplicitEndUT()
        {
            const uint pid = 9002u;
            const string recId = "destroyed-rec-finalize";
            const double terminalUT = 200.0;
            const double commitUT = 500.0;

            var tree = new RecordingTree { Id = "tree-finalize" };
            var rec = new Recording
            {
                RecordingId = recId,
                VesselPersistentId = pid,
                ExplicitStartUT = 150.0
            };
            rec.MarkDestroyedAtTerminal(terminalUT, "test-seed");
            tree.Recordings[recId] = rec;
            tree.BackgroundMap[pid] = recId;

            var bgRecorder = new BackgroundRecorder(tree);

            bgRecorder.FinalizeAllForCommit(commitUT);

            Assert.Equal(terminalUT, rec.ExplicitEndUT);
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.True(rec.VesselDestroyed);
        }

        [Fact]
        public void UpdateOnRails_StillUpdatesLiveRecording()
        {
            // Counterpart to the destroyed-skip test: pin that the guard does
            // NOT regress the live-recording update path.
            const uint pid = 9003u;
            const string recId = "live-rec-update-on-rails";
            const double startUT = 50.0;
            const double tickUT = 200.0; // well past the 30s update interval

            var tree = new RecordingTree { Id = "tree-update-on-rails-live" };
            tree.Recordings[recId] = new Recording
            {
                RecordingId = recId,
                VesselPersistentId = pid,
                ExplicitStartUT = startUT,
                ExplicitEndUT = startUT
            };
            tree.BackgroundMap[pid] = recId;

            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.UpdateOnRails(tickUT);

            Assert.Equal(tickUT, tree.Recordings[recId].ExplicitEndUT);
            Assert.False(tree.Recordings[recId].VesselDestroyed);
        }

        [Fact]
        public void Constructor_SkipsDestroyedRecordings_DoesNotSeedOnRailsState()
        {
            // External-review follow-up: the constructor previously seeded onRailsStates
            // from BackgroundMap unconditionally. A destroyed recording in BackgroundMap
            // (e.g. from a legacy save) would land in onRailsStates and be subject to
            // UpdateOnRails / FinalizeAllForCommit mutation. Pin the invariant: the
            // constructor skips destroyed records.
            const uint pidDestroyed = 7001u;
            const uint pidLive = 7002u;
            const string recIdDestroyed = "destroyed-ctor-skip";
            const string recIdLive = "live-ctor-seed";

            var tree = new RecordingTree { Id = "tree-ctor-skip" };
            var destroyedRec = new Recording { RecordingId = recIdDestroyed, VesselPersistentId = pidDestroyed };
            destroyedRec.MarkDestroyedAtTerminal(100.0, "test-seed");
            tree.Recordings[recIdDestroyed] = destroyedRec;
            tree.Recordings[recIdLive] = new Recording { RecordingId = recIdLive, VesselPersistentId = pidLive };
            tree.BackgroundMap[pidDestroyed] = recIdDestroyed;
            tree.BackgroundMap[pidLive] = recIdLive;

            var bgRecorder = new BackgroundRecorder(tree);

            Assert.False(bgRecorder.HasOnRailsState(pidDestroyed),
                "Destroyed recording must not be seeded into onRailsStates by the constructor");
            Assert.True(bgRecorder.HasOnRailsState(pidLive),
                "Live recording must still be seeded into onRailsStates by the constructor");
        }

        [Fact]
        public void FinalizeAllForCommit_LoadedStateDestroyed_DoesNotMutateRecording()
        {
            // External-review follow-up: even with the on-rails loop guarded, the
            // loaded-state loop in FinalizeAllForCommit (which refreshes the cache,
            // closes the current TrackSection at commitUT, flushes it onto the
            // recording, and appends terminal engine/RCS events) had no destroyed
            // check. Recording.EndUT computes from playable TrackSection bounds
            // when frames are present, so even with ExplicitEndUT preserved a
            // flushed commit-UT section would move the destroyed-explosion timing.
            const uint pid = 9101u;
            const string recId = "destroyed-rec-finalize-loaded";
            const double terminalUT = 100.0;
            const double commitUT = 500.0;

            var tree = new RecordingTree { Id = "tree-finalize-loaded" };
            var rec = new Recording
            {
                RecordingId = recId,
                VesselPersistentId = pid,
                ExplicitStartUT = 50.0
            };
            rec.MarkDestroyedAtTerminal(terminalUT, "test-seed");
            tree.Recordings[recId] = rec;
            // NOT in BackgroundMap — the loaded-state loop iterates loadedStates
            // independently, so the test only injects into loadedStates.

            int initialPartEvents = rec.PartEvents.Count;
            int initialOrbitSegments = rec.OrbitSegments.Count;
            int initialTrackSections = rec.TrackSections.Count;

            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.InjectLoadedStateForTesting(pid, recId);
            Assert.True(bgRecorder.HasLoadedState(pid));

            bgRecorder.FinalizeAllForCommit(commitUT);

            Assert.Equal(terminalUT, rec.ExplicitEndUT);
            Assert.True(rec.VesselDestroyed);
            Assert.Equal(initialPartEvents, rec.PartEvents.Count);
            Assert.Equal(initialOrbitSegments, rec.OrbitSegments.Count);
            Assert.Equal(initialTrackSections, rec.TrackSections.Count);
        }

        [Fact]
        public void Shutdown_LoadedStateDestroyed_DoesNotMutateRecording()
        {
            // Shutdown's loaded-state loop also flushes TrackSections and persists
            // the recording. The destroyed guard short-circuits both.
            const uint pid = 9102u;
            const string recId = "destroyed-rec-shutdown-loaded";
            const double terminalUT = 200.0;

            var tree = new RecordingTree { Id = "tree-shutdown-loaded" };
            var rec = new Recording
            {
                RecordingId = recId,
                VesselPersistentId = pid,
                ExplicitStartUT = 150.0
            };
            rec.MarkDestroyedAtTerminal(terminalUT, "test-seed");
            tree.Recordings[recId] = rec;

            int initialPartEvents = rec.PartEvents.Count;
            int initialTrackSections = rec.TrackSections.Count;

            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.InjectLoadedStateForTesting(pid, recId);

            // Shutdown(double) overload bypasses the Unity Planetarium singleton
            // that the parameterless production overload reads from.
            bgRecorder.Shutdown(terminalUT + 100.0);

            Assert.Equal(terminalUT, rec.ExplicitEndUT);
            Assert.True(rec.VesselDestroyed);
            Assert.Equal(initialPartEvents, rec.PartEvents.Count);
            Assert.Equal(initialTrackSections, rec.TrackSections.Count);
        }

        [Fact]
        public void Shutdown_OnRailsStateDestroyed_DoesNotMutateRecording()
        {
            // Shutdown's on-rails loop closes any open orbit segment; a destroyed
            // recording's seal would be broken if the segment were closed at
            // shutdown UT.
            const uint pid = 9103u;
            const string recId = "destroyed-rec-shutdown-onrails";
            const double terminalUT = 300.0;

            var tree = new RecordingTree { Id = "tree-shutdown-onrails" };
            var rec = new Recording
            {
                RecordingId = recId,
                VesselPersistentId = pid,
                ExplicitStartUT = 250.0
            };
            rec.MarkDestroyedAtTerminal(terminalUT, "test-seed");
            tree.Recordings[recId] = rec;

            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.InjectOnRailsStateForTesting(pid, recId, terminalUT);
            // Force an open orbit segment so the Shutdown loop would touch it
            // absent the destroyed guard.
            bgRecorder.InjectOpenOrbitSegmentForTesting(pid, new OrbitSegment
            {
                startUT = terminalUT - 10.0,
                endUT = double.NaN,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0
            });

            int initialOrbitSegments = rec.OrbitSegments.Count;

            bgRecorder.Shutdown(terminalUT + 100.0);

            Assert.Equal(terminalUT, rec.ExplicitEndUT);
            Assert.True(rec.VesselDestroyed);
            Assert.Equal(initialOrbitSegments, rec.OrbitSegments.Count);
        }

        [Fact]
        public void RecordingOptimizer_MergeInto_SkipsDestroyedTarget()
        {
            // Opus review [L2]: RecordingOptimizer.MergeInto unconditionally clears
            // ExplicitEndUT / ExplicitStartUT at the bottom of the method, which
            // would break a destroyed recording's sealed terminalUT. Add an
            // early-return at the top + pin it here.
            const double terminalUT = 250.0;
            var target = new Recording { RecordingId = "merge-into-destroyed-target" };
            target.MarkDestroyedAtTerminal(terminalUT, "test-seed");
            int initialPointCount = target.Points.Count;
            int initialPartEvents = target.PartEvents.Count;

            var absorbed = new Recording
            {
                RecordingId = "merge-into-absorbed",
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 300.0 },
                    new TrajectoryPoint { ut = 350.0 }
                },
                PartEvents = new List<PartEvent>
                {
                    new PartEvent { ut = 320.0, eventType = PartEventType.Destroyed }
                }
            };

            string returnedId = RecordingOptimizer.MergeInto(target, absorbed);

            // Target's sealed state must survive the no-op merge.
            Assert.Equal(terminalUT, target.ExplicitEndUT);
            Assert.True(target.VesselDestroyed);
            Assert.Equal(TerminalState.Destroyed, target.TerminalStateValue);
            Assert.Equal(initialPointCount, target.Points.Count);
            Assert.Equal(initialPartEvents, target.PartEvents.Count);
            // M9: a refused merge returns null so the caller removes nothing (the old
            // contract returned absorbed's id and the optimizer deleted a recording
            // that was never merged).
            Assert.Null(returnedId);
        }

        [Fact]
        public void RetiredEntry_DoesNotTriggerBackgroundStateDrift()
        {
            // Opus review round 2 [L1]: confirm that after the identity-loss +
            // retirement path runs, the drift warner that iterates BackgroundMap
            // does not fire a "vessel-gone" or stale-entry false positive for the
            // retired pid. Round 3 review flagged the original version of this
            // test as near-tautological because an empty BackgroundMap trivially
            // produces a quiet warner. Make it meaningful by seeding a *live*
            // entry alongside the retired pid so the drift loop actually iterates
            // and the assertion exercises the warner's per-entry logic.
            const uint retiredPid = 9201u;
            // No "drift" substring in the id: the retirement's own log line names
            // the recording, and the absence assertion below matches on that word.
            const string retiredRecId = "retired-destroyed-remnant";
            const uint livePid = 9202u;
            const string liveRecId = "live-companion";

            var tree = new RecordingTree { Id = "tree-retired-drift" };
            var retiredRec = new Recording
            {
                RecordingId = retiredRecId,
                VesselPersistentId = retiredPid
            };
            tree.Recordings[retiredRecId] = retiredRec;
            // Seeded INTO BackgroundMap, and marked destroyed only after the
            // recorder is built, so the retirement below drains a real entry
            // instead of asserting a post-retirement state the test wrote itself.
            tree.BackgroundMap[retiredPid] = retiredRecId;

            // Live companion entry that the drift loop will actually iterate.
            tree.Recordings[liveRecId] = new Recording
            {
                RecordingId = liveRecId,
                VesselPersistentId = livePid
            };
            tree.BackgroundMap[livePid] = liveRecId;

            var bgRecorder = new BackgroundRecorder(tree);
            Assert.True(bgRecorder.HasOnRailsState(livePid),
                "Precondition: live companion was seeded into onRailsStates");
            Assert.True(bgRecorder.HasOnRailsState(retiredPid),
                "Precondition: the soon-to-be-retired pid IS tracked on rails");

            // Identity loss seals the recording; the retirement is what drops it
            // out of every BG-tracking structure.
            retiredRec.MarkDestroyedAtTerminal(100.0, "test-seed");
            bgRecorder.RetireDestroyedBackgroundEntry(retiredPid, retiredRecId, 100.0);

            Assert.False(tree.BackgroundMap.ContainsKey(retiredPid));
            Assert.False(bgRecorder.HasOnRailsState(retiredPid));
            // The live companion is untouched, so the drift loop below still has
            // an entry to iterate.
            Assert.Equal(liveRecId, tree.BackgroundMap[livePid]);
            Assert.True(bgRecorder.HasOnRailsState(livePid));

            bgRecorder.WarnIfBackgroundStateDriftForTesting(150.0, "test-post-retirement");

            // No drift line should mention the retired pid (the drift loop only
            // visits BackgroundMap entries, and the retired pid was removed there).
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[BgRecorder]") && l.Contains(retiredPid.ToString())
                && (l.Contains("drift") || l.Contains("Drift") || l.Contains("DRIFT")));
        }

        [Fact]
        public void HandleBackgroundVesselSplit_DestroyedParent_SkipsSplitCreation()
        {
            // Opus review round 3 [MED]: a non-debris BG parent that suffers a joint
            // break and then identity-loss on go-on-rails the same/next frame would
            // leave entries in pendingBackgroundSplitChecks + preBreakVesselPidSnapshots
            // that ProcessPendingSplitChecks → HandleBackgroundVesselSplit would
            // dispatch on, potentially creating branch points + child debris recordings
            // off the sealed parent. The primary fix drains those dicts in
            // RetireDestroyedBackgroundEntry; this test pins the defense-in-depth
            // guard inside HandleBackgroundVesselSplit itself.
            const uint parentPid = 9401u;
            const string parentRecId = "destroyed-parent-split-skip";
            const double terminalUT = 600.0;
            const double branchUT = terminalUT + 0.1;

            var tree = new RecordingTree { Id = "tree-split-skip" };
            var parentRec = new Recording
            {
                RecordingId = parentRecId,
                VesselPersistentId = parentPid,
                ChildBranchPointId = null
            };
            parentRec.MarkDestroyedAtTerminal(terminalUT, "test-seed");
            tree.Recordings[parentRecId] = parentRec;

            int initialBranchPoints = tree.BranchPoints.Count;
            int initialRecordings = tree.Recordings.Count;

            var bgRecorder = new BackgroundRecorder(tree);

            // Dispatch the split handler directly. The empty preBreakPids set is
            // unimportant — the destroyed-parent guard at the top of the method
            // must short-circuit before CollectNewBackgroundSplitVessels even runs.
            bgRecorder.HandleBackgroundVesselSplit(
                parentPid, branchUT, parentRecId, new HashSet<uint>(), parentBoundaryPoint: null);

            Assert.Equal(initialBranchPoints, tree.BranchPoints.Count);
            Assert.Equal(initialRecordings, tree.Recordings.Count);
            Assert.Null(parentRec.ChildBranchPointId);
            Assert.Equal(terminalUT, parentRec.ExplicitEndUT);
        }

        [Fact]
        public void PreserveLiveRuntimeFieldsOnReplace_DestroyedIncoming_DoesNotResurrectClearedUIStrings()
        {
            // Opus review round 3 [LOW]: MarkDestroyedAtTerminal clears VesselSituation
            // (null) and SceneExitSituation (-1). TreeCommitService.PreserveLiveRuntimeFieldsOnReplace
            // treats null/-1 as "incoming hasn't set it" and would copy stale
            // pre-destruction values back from `existing`. Gate behind
            // !incoming.VesselDestroyed so the M1 hygiene is durable across
            // commit/replace cycles.
            var existing = new Recording
            {
                RecordingId = "rec-replace-existing",
                VesselSituation = "Landed on Kerbin",
                SceneExitSituation = (int)Vessel.Situations.LANDED
            };
            var incoming = new Recording
            {
                RecordingId = "rec-replace-incoming"
            };
            incoming.MarkDestroyedAtTerminal(800.0, "test-seed");
            // Sanity preconditions: incoming has the cleared values, existing has stale.
            Assert.Null(incoming.VesselSituation);
            Assert.Equal(-1, incoming.SceneExitSituation);
            Assert.Equal("Landed on Kerbin", existing.VesselSituation);

            TreeCommitService.PreserveLiveRuntimeFieldsOnReplace(
                existing, incoming, out _, out _);

            // Both UI-string fields must stay cleared after the merge — the
            // !incoming.VesselDestroyed gate blocks the resurrection.
            Assert.Null(incoming.VesselSituation);
            Assert.Equal(-1, incoming.SceneExitSituation);
            // Other diagnostic peaks (MaxDistanceFromLaunch etc.) are unaffected
            // by the destroyed gate — counter-pin them by setting both to 0 and
            // verifying the merge still copies them.
            existing.MaxDistanceFromLaunch = 1234.5;
            incoming.MaxDistanceFromLaunch = 0;
            TreeCommitService.PreserveLiveRuntimeFieldsOnReplace(
                existing, incoming, out _, out _);
            Assert.Equal(1234.5, incoming.MaxDistanceFromLaunch);
        }

        [Fact]
        public void PreserveLiveRuntimeFieldsOnReplace_LiveIncoming_StillCopiesStaleUIStrings()
        {
            // Counterpart to the destroyed-skip pin: a non-Destroyed incoming
            // recording with null/-1 still gets stale values copied from existing.
            // This proves the gate is specifically destroyed-conditional, not a
            // blanket suppression.
            var existing = new Recording
            {
                RecordingId = "rec-live-replace-existing",
                VesselSituation = "Orbiting Kerbin",
                SceneExitSituation = (int)Vessel.Situations.ORBITING
            };
            var incoming = new Recording
            {
                RecordingId = "rec-live-replace-incoming",
                VesselSituation = null,
                SceneExitSituation = -1
            };

            TreeCommitService.PreserveLiveRuntimeFieldsOnReplace(
                existing, incoming, out _, out _);

            Assert.Equal("Orbiting Kerbin", incoming.VesselSituation);
            Assert.Equal((int)Vessel.Situations.ORBITING, incoming.SceneExitSituation);
        }

        // ---- Stale-spawn-stamp guard (liveVesselPids) ----
        // A Re-Fly merge replace re-installs the existing recording's
        // SpawnedVesselPersistentId onto the replacement. When the vessel that
        // PID named was stripped by PostLoadStripper.Strip, re-stamping a dead
        // PID lets the pid-keyed committed-tree matcher
        // (ParsekFlight.TryFindCommittedTreeForSpawnedVessel spawnedMatch) wrongly
        // attach a later relaunch that recycles the craft-baked PID. The
        // liveVesselPids guard drops the stale stamp when supplied.

        [Fact]
        public void PreserveLiveRuntimeFieldsOnReplace_StaleSpawnPidNotLive_DropsStampAndDoesNotReinstall()
        {
            const uint deadPid = 2708531065u; // the stripped Kerbal X capsule pid
            var existing = new Recording
            {
                RecordingId = "rec-stale-existing",
                VesselName = "Kerbal X",
                VesselSpawned = true,
                SpawnedVesselPersistentId = deadPid
            };
            var incoming = new Recording
            {
                RecordingId = "rec-stale-incoming",
                VesselName = "Kerbal X"
                // default spawn state: VesselSpawned=false, SpawnedVesselPersistentId=0
            };

            // Live set contains some OTHER vessel, not the dead capsule pid.
            var liveVesselPids = new HashSet<uint> { 3215646968u };

            TreeCommitService.PreserveLiveRuntimeFieldsOnReplace(
                existing, incoming, out _, out _, liveVesselPids);

            // Stale stamp must NOT be re-installed.
            Assert.False(incoming.VesselSpawned);
            Assert.Equal(0u, incoming.SpawnedVesselPersistentId);
            Assert.Contains(logLines, l =>
                l.Contains("[RecordingStore]")
                && l.Contains("dropped stale spawn stamp")
                && l.Contains(deadPid.ToString()));
        }

        [Fact]
        public void PreserveLiveRuntimeFieldsOnReplace_SpawnPidStillLive_PreservesStamp()
        {
            const uint livePid = 3215646968u;
            var existing = new Recording
            {
                RecordingId = "rec-live-existing",
                VesselName = "Probe",
                VesselSpawned = true,
                SpawnedVesselPersistentId = livePid
            };
            var incoming = new Recording
            {
                RecordingId = "rec-live-incoming",
                VesselName = "Probe"
            };

            // Live set DOES contain the spawned pid, so the stamp is legitimate.
            var liveVesselPids = new HashSet<uint> { livePid, 999u };

            TreeCommitService.PreserveLiveRuntimeFieldsOnReplace(
                existing, incoming, out _, out int otherPreserved, liveVesselPids);

            Assert.True(incoming.VesselSpawned);
            Assert.Equal(livePid, incoming.SpawnedVesselPersistentId);
            // Both VesselSpawned and SpawnedVesselPersistentId counted as preserved.
            Assert.True(otherPreserved >= 2);
            Assert.DoesNotContain(logLines, l => l.Contains("dropped stale spawn stamp"));
        }

        [Fact]
        public void PreserveLiveRuntimeFieldsOnReplace_NullLiveSet_PreservesStampAsBefore()
        {
            // Backward-compat: with no live set supplied, the guard is inert and
            // the spawn stamp is preserved exactly as the pre-guard code did.
            const uint pid = 4242u;
            var existing = new Recording
            {
                RecordingId = "rec-nullguard-existing",
                VesselName = "Lander",
                VesselSpawned = true,
                SpawnedVesselPersistentId = pid
            };
            var incoming = new Recording
            {
                RecordingId = "rec-nullguard-incoming",
                VesselName = "Lander"
            };

            TreeCommitService.PreserveLiveRuntimeFieldsOnReplace(
                existing, incoming, out _, out _, null);

            Assert.True(incoming.VesselSpawned);
            Assert.Equal(pid, incoming.SpawnedVesselPersistentId);
            Assert.DoesNotContain(logLines, l => l.Contains("dropped stale spawn stamp"));
        }

        [Fact]
        public void PreserveLiveRuntimeFieldsOnReplace_IncomingHasOwnSpawnPid_StaleExistingDoesNotClobber()
        {
            // The pending tree authored its own fresh spawn state. A stale
            // existing stamp must neither overwrite the incoming value nor reset
            // it; the helper only ever copies into a default incoming.
            const uint deadPid = 100u;
            const uint freshPid = 200u;
            var existing = new Recording
            {
                RecordingId = "rec-own-existing",
                VesselName = "Capsule",
                VesselSpawned = true,
                SpawnedVesselPersistentId = deadPid
            };
            var incoming = new Recording
            {
                RecordingId = "rec-own-incoming",
                VesselName = "Capsule",
                VesselSpawned = true,
                SpawnedVesselPersistentId = freshPid
            };

            // Neither pid is in the live set; deadPid would be stale.
            var liveVesselPids = new HashSet<uint> { 999u };

            TreeCommitService.PreserveLiveRuntimeFieldsOnReplace(
                existing, incoming, out _, out _, liveVesselPids);

            // Incoming keeps its own fresh stamp untouched.
            Assert.True(incoming.VesselSpawned);
            Assert.Equal(freshPid, incoming.SpawnedVesselPersistentId);
            // No false-alarm log: the suppression changed nothing here (the
            // else-branch guards would not have copied into a non-default
            // incoming), so the "dropped" line must not fire.
            Assert.DoesNotContain(logLines, l => l.Contains("dropped stale spawn stamp"));
        }

        [Fact]
        public void PreserveLiveRuntimeFieldsOnReplace_EmptyLiveSet_DropsStaleStamp()
        {
            // An empty (but non-null) live set is positive evidence of zero live
            // vessels; the production caller normalizes empty to null, but the
            // pure helper still treats a non-null empty set as "pid absent" so the
            // contract is unambiguous at the unit level.
            const uint deadPid = 555u;
            var existing = new Recording
            {
                RecordingId = "rec-empty-existing",
                VesselName = "Booster",
                VesselSpawned = true,
                SpawnedVesselPersistentId = deadPid
            };
            var incoming = new Recording
            {
                RecordingId = "rec-empty-incoming",
                VesselName = "Booster"
            };

            TreeCommitService.PreserveLiveRuntimeFieldsOnReplace(
                existing, incoming, out _, out _, new HashSet<uint>());

            Assert.False(incoming.VesselSpawned);
            Assert.Equal(0u, incoming.SpawnedVesselPersistentId);
        }

        [Fact]
        public void OnVesselBackgrounded_SkipsDestroyedRecording_DoesNotInitializeState()
        {
            // The OnVesselBackgrounded entrypoint is called when a vessel is added
            // to BG tracking (split children, post-switch transitions). If the
            // recording is already Destroyed, BG state must NOT be initialized.
            const uint pid = 7003u;
            const string recId = "destroyed-vessel-backgrounded";

            var tree = new RecordingTree { Id = "tree-vessel-backgrounded" };
            var rec = new Recording { RecordingId = recId, VesselPersistentId = pid };
            rec.MarkDestroyedAtTerminal(150.0, "test-seed");
            tree.Recordings[recId] = rec;
            tree.BackgroundMap[pid] = recId;

            // Build a recorder, then clear any state seeded by the constructor so we
            // can observe the OnVesselBackgrounded skip in isolation.
            var bgRecorder = new BackgroundRecorder(tree);
            // Confirm the constructor skipped already (defense for that test running
            // before this one).
            Assert.False(bgRecorder.HasOnRailsState(pid));

            bgRecorder.OnVesselBackgrounded(pid);

            Assert.False(bgRecorder.HasOnRailsState(pid),
                "OnVesselBackgrounded must not initialize on-rails state for a destroyed recording");
            Assert.False(bgRecorder.HasLoadedState(pid),
                "OnVesselBackgrounded must not initialize loaded state for a destroyed recording");
            Assert.Equal(150.0, rec.ExplicitEndUT);
        }

        #endregion

        #region Controller capture forwarding — Step 1 (continued)

        [Fact]
        public void ApplyPersistenceArtifactsFrom_CopiesControllers()
        {
            // Sanity-pin: the persistence-artifact copy (rec.ApplyPersistenceArtifactsFrom,
            // shared by CloneWithPersistenceArtifacts and the hydration repair) must forward
            // Controllers, or the BG identity-loss override will see Controllers == null on
            // the copied recording.
            var source = new Recording
            {
                Controllers = new List<ControllerInfo>
                {
                    new ControllerInfo { type = "ProbeCore", partName = "probeStackLarge", partPersistentId = 723919894u }
                }
            };
            var target = new Recording();

            target.ApplyPersistenceArtifactsFrom(source);

            Assert.NotNull(target.Controllers);
            Assert.Single(target.Controllers);
            Assert.Equal(723919894u, target.Controllers[0].partPersistentId);
            // Defensive copy — mutating source must not affect target.
            source.Controllers[0] = new ControllerInfo { partPersistentId = 999u };
            Assert.Equal(723919894u, target.Controllers[0].partPersistentId);
        }

        #endregion
    }
}
