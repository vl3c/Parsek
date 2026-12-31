using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Contracts;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Station Science 2.6.2.1 (docs/dev/mod-compatibility-notes.md): its first contract per
    /// experiment and planet pays 30 times the funds and must not be offered again after a rewind
    /// (todo STATION-SCIENCE-FIRST-TIME-CONTRACT-TWICE), and its labs switch their own lights, which
    /// is no change of the ship (todo ANIMATED-LIGHT-COUNTS-AS-AN-ACTION).
    /// </summary>
    [Collection("Sequential")]
    public class StationScienceTests : IDisposable
    {
        private const string Plants = "StnSciExperiment1";
        private const string Creatures = "StnSciExperiment2";
        private const int Mun = 2;
        private const int Minmus = 3;

        private readonly List<string> logLines = new List<string>();
        private readonly List<Contract> finished = new List<Contract>();

        public StationScienceTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ContractGoalKeyReader.FinishedContractsForTesting = () => finished;
            // What the clip read finds in the mod's models: the part's one ModuleAnimateGeneric only glows.
            LightOnlyClips.LampModuleForTesting = (part, module) =>
                part.StartsWith("StnSci", StringComparison.Ordinal) && module == 1 ? "ModuleAnimateGeneric" : null;
        }

        public void Dispose()
        {
            ContractGoalKeyReader.FinishedContractsForTesting = null;
            LightOnlyClips.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------
        // The first-time contract
        // ------------------------------------------------------------------

        private static CommittedFutureIndex CommittedAccept(string goal)
            => CommittedFutureIndex.Build(new[]
            {
                new GameAction
                {
                    UT = 1000, Type = GameActionType.ContractAccept, ContractId = "g-committed",
                    ContractTitle = "Plant growth at the Mun", ContractStockId = 111, ContractGoalKey = goal,
                },
            }, id => id == "committed-rec", id => null, null);

        private static bool IsTwin(CommittedFutureIndex index, Contract candidate, double nowUT)
        {
            ContractTwinRule.TwinIdentity matched;
            return ContractTwinRule.FindTwinHolder(index, 999,
                ContractGoalKeyReader.ReadIfJudged(candidate, index, nowUT, "Generation"),
                candidate.ContractGuid.ToString(), nowUT, out matched) != null;
        }

        // catches: the 30 times first-time pay earned twice: the committed timeline accepts the
        // pair's first contract at 1000, the player rewound to 500 and the mod offers it again.
        [Fact]
        public void FirstContractOfAPair_IsNotOfferedAgainBeforeTheCommittedAccept()
        {
            CommittedFutureIndex index = CommittedAccept(
                ContractGoalKeyReader.FromLiveContract(new StnSciContract(Plants, Mun, Contract.State.Active)));

            var again = new StnSciContract(Plants, Mun, Contract.State.Offered);
            Assert.True(IsTwin(index, again, 500));
            Assert.False(IsTwin(index, again, 1000)); // the committed accept is past: as the mod offers it
        }

        [Theory]
        [InlineData(Creatures, Mun)]
        [InlineData(Plants, Minmus)]
        public void AnotherExperimentOrPlanet_IsStillOffered(string experiment, int body)
        {
            CommittedFutureIndex index = CommittedAccept(
                ContractGoalKeyReader.FromLiveContract(new StnSciContract(Plants, Mun, Contract.State.Active)));
            Assert.False(IsTwin(index, new StnSciContract(experiment, body, Contract.State.Offered), 500));
        }

        // catches: a repeat at normal pay blocked, from either side: the committed one is a repeat,
        // or the offered one is.
        [Fact]
        public void ARepeat_HasNoKey_AndIsNeverBlocked()
        {
            string firstKey = ContractGoalKeyReader.FromLiveContract(new StnSciContract(Plants, Mun, Contract.State.Active));
            Assert.Equal("StnSciContract:StnSciExperiment1@2", firstKey);

            finished.Add(new StnSciContract(Plants, Mun, Contract.State.Completed));
            var repeat = new StnSciContract(Plants, Mun, Contract.State.Offered);
            Assert.Null(ContractGoalKeyReader.FromLiveContract(repeat));
            Assert.False(IsTwin(CommittedAccept(firstKey), repeat, 500));
            Assert.False(IsTwin(CommittedAccept(ContractGoalKeyReader.FromLiveContract(repeat)), repeat, 500));
        }

        // The mod counts completed contracts of the same pair only.
        [Fact]
        public void AFailedContractOrOneOfAnotherPair_LeavesTheNextOneFirst()
        {
            finished.Add(new StnSciContract(Plants, Mun, Contract.State.Failed));
            finished.Add(new StnSciContract(Plants, Minmus, Contract.State.Completed));
            finished.Add(new StnSciContract(Creatures, Mun, Contract.State.Completed));
            Assert.Equal("StnSciContract:StnSciExperiment1@2",
                ContractGoalKeyReader.FromLiveContract(new StnSciContract(Plants, Mun, Contract.State.Offered)));
        }

        // Unknown is never first: nothing is blocked on a guess.
        [Fact]
        public void WithNoContractSystem_OrNoExperiment_ThereIsNoKey()
        {
            Assert.Null(ContractGoalKeyReader.FromLiveContract(new StnSciContract(null, Mun, Contract.State.Offered)));
            ContractGoalKeyReader.FinishedContractsForTesting = () => null;
            Assert.Null(ContractGoalKeyReader.FromLiveContract(new StnSciContract(Plants, Mun, Contract.State.Offered)));

            var node = new ConfigNode("CONTRACT");
            node.AddValue("type", "StnSciContract");
            node.AddValue("experimentType", Plants);
            node.AddValue("targetBody", "Mun");
            Assert.Null(ContractGoalKey.FromContractNode(node));
        }

        /// <summary>Named like the mod's own contract, with the public getters Parsek reads.</summary>
        private sealed class StnSciContract : Contract
        {
            private readonly AvailablePart experimentType;
            private readonly CelestialBody targetBody;

            internal StnSciContract(string experiment, int bodyIndex, State state)
            {
                typeof(Contract).GetField("contractGuid", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(this, Guid.NewGuid());
                typeof(Contract).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(this, state);
                if (experiment != null)
                {
                    experimentType = (AvailablePart)FormatterServices.GetUninitializedObject(typeof(AvailablePart));
                    experimentType.name = experiment;
                }
                targetBody = (CelestialBody)FormatterServices.GetUninitializedObject(typeof(CelestialBody));
                targetBody.flightGlobalsIndex = bodyIndex;
            }

            public AvailablePart GetPartType() => experimentType;
            public CelestialBody GetBody() => targetBody;
            protected override string GetTitle() => "Experiment";
        }

        // ------------------------------------------------------------------
        // The labs' lights
        // ------------------------------------------------------------------

        private const uint LabPid = 4242;

        private static ConfigNode Snapshot(string partName, params string[] modules)
        {
            var vessel = new ConfigNode("VESSEL");
            ConfigNode part = vessel.AddNode("PART");
            part.AddValue("name", partName);
            part.AddValue("persistentId", LabPid.ToString());
            foreach (string m in modules)
                part.AddNode("MODULE").AddValue("name", m);
            return vessel;
        }

        private static Recording Visit(string partName, int moduleIndex, ConfigNode snapshot)
        {
            var rec = new Recording { RecordingId = "visit", GhostVisualSnapshot = snapshot };
            rec.TrackSections.Add(new TrackSection
            {
                startUT = 0, endUT = 100, environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 3, eventType = PartEventType.DeployableRetracted, partName = partName,
                partPersistentId = LabPid, moduleIndex = moduleIndex,
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 6, eventType = PartEventType.DeployableExtended, partName = partName,
                partPersistentId = LabPid, moduleIndex = moduleIndex,
            });
            return rec;
        }

        private static readonly string[] LabModules =
            { "ModuleScienceExperiment", "ModuleAnimateGeneric", "StationScienceModule" };

        // catches: a look at a station with a working lab kept as a flight.
        [Theory]
        [InlineData("StnSciLab")]
        [InlineData("StnSciCyclo")]
        [InlineData("StnSciZoo")]
        [InlineData("StnSciSpectro")]
        public void AVisitInWhichALabSwitchedItsOwnLights_IsNoFlight_AndClaimsNothing(string lab)
        {
            Recording visit = Visit(lab, 1, Snapshot(lab, LabModules));
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpSegment(visit, false, out string reason), reason);
            Assert.Contains(logLines, l => l.Contains("[SwitchSegment]") && l.Contains("lightClips=2"));
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpResumeTail(visit, 1, out reason), reason);
            Assert.False(GhostingTriggerClassifier.ChangesTheVessel(visit));
            Assert.Contains(logLines, l => l.Contains("[ChainWalker]") && l.Contains("claims nothing"));
        }

        // catches: the light rule hiding a part that really unfolds: another part, another clip on
        // the lab, a module that is no clip, or a lab no snapshot shows.
        [Fact]
        public void ARealUnfolding_IsStillKept()
        {
            var cases = new[]
            {
                Visit("solarPanels4", 1, Snapshot("solarPanels4", LabModules)),
                Visit("StnSciLab", 3, Snapshot("StnSciLab", "ModuleScienceExperiment", "ModuleAnimateGeneric",
                    "StationScienceModule", "ModuleAnimateGeneric")),
                Visit("StnSciLab", 0, Snapshot("StnSciLab", "ModuleDeployableSolarPanel", "ModuleAnimateGeneric")),
                Visit("StnSciLab", 9, Snapshot("StnSciLab", LabModules)),
                Visit("StnSciLab", 1, null),
                Visit("StnSciLab", 1, Snapshot("StnSciLab", "ModuleAnimateGeneric", "StationScienceModule")),
            };
            foreach (Recording rec in cases)
            {
                Assert.False(SwitchSegmentNoOpClassifier.IsNoOpSegment(rec, false, out string reason));
                Assert.StartsWith("part-event:", reason);
                Assert.True(GhostingTriggerClassifier.ChangesTheVessel(rec));
            }
        }

        // The optimizer's own check keeps its answer: a committed flight is not cut or joined anew.
        [Fact]
        public void TheOptimizersCheck_IsUnchangedByTheLights()
            => Assert.True(GhostingTriggerClassifier.HasGhostingTriggerEvents(
                Visit("StnSciLab", 1, Snapshot("StnSciLab", LabModules))));
    }
}
