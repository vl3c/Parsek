using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Contracts;
using Contracts.Templates;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo CONTRACT-CLOSE-SKIPS-CLEANUP: stock's PartTest.OnFinished takes back the part its
    /// accept lent. The silent close runs no OnFinished, so it gives the loan back itself.
    /// </summary>
    [Collection("Sequential")]
    public class SilentCloseExperimentalPartTests : IDisposable
    {
        private const BindingFlags Any =
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public SilentCloseExperimentalPartTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            KspStatePatcher.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
        }

        public void Dispose()
        {
            SetRnd(null);
            KspStatePatcher.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // Stock's PartTest title needs the localizer, which has no data headless.
        private sealed class TitledPartTest : PartTest
        {
            protected override string GetTitle() => "Test an engine";
        }

        private static void SetRnd(ResearchAndDevelopment rnd)
        {
            foreach (FieldInfo f in typeof(ResearchAndDevelopment).GetFields(Any))
                if (f.IsStatic && f.FieldType == typeof(ResearchAndDevelopment))
                    f.SetValue(null, rnd);
        }

        private static void SetContract(Contract c, string field, object value) =>
            typeof(Contract).GetField(field, Any).SetValue(c, value);

        private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

        private static PartTest OpenPartTest(AvailablePart ap, Guid id, bool experimental = true)
        {
            var contract = new TitledPartTest { PartIsExperimental = experimental };
            typeof(PartTest).GetField("tgtPart", Any).SetValue(contract, ap);
            SetContract(contract, "contractGuid", id);
            SetContract(contract, "state", Contract.State.Active);
            SetContract(contract, "dateAccepted", 50.0);
            return contract;
        }

        private static AvailablePart LendPart(int count)
        {
            var ap = (AvailablePart)FormatterServices.GetUninitializedObject(typeof(AvailablePart));
            ap.name = "liquidEngine2";
            var rnd = (ResearchAndDevelopment)FormatterServices.GetUninitializedObject(typeof(ResearchAndDevelopment));
            typeof(UnityEngine.Object).GetField("m_CachedPtr", Any).SetValue(rnd, new IntPtr(1));
            typeof(ResearchAndDevelopment).GetField("experimentalPartsStock", Any)
                .SetValue(rnd, new Dictionary<AvailablePart, int> { [ap] = count });
            SetRnd(rnd);
            return ap;
        }

        private static int Close(List<Contract> current, Guid id, ContractTerminalOutcome outcome) =>
            KspStatePatcher.CloseCommittedContractOutcomes(current, new List<Contract>(),
                new List<CommittedContractOutcome>
                {
                    new CommittedContractOutcome { ContractId = id.ToString(), Outcome = outcome, UT = 100.0 },
                }, 200.0);

        [Theory]
        [InlineData((int)ContractTerminalOutcome.Completed)]
        [InlineData((int)ContractTerminalOutcome.Failed)]
        [InlineData((int)ContractTerminalOutcome.Cancelled)]
        public void ClosingAPartTestTheTimelineEnded_TakesTheLentPartBack(int outcome)
        {
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = lines.Add;
            AvailablePart ap = LendPart(1);
            Assert.True(ResearchAndDevelopment.IsExperimentalPart(ap));

            Assert.Equal(1, Close(new List<Contract> { OpenPartTest(ap, Id(1)) }, Id(1), (ContractTerminalOutcome)outcome));

            Assert.False(ResearchAndDevelopment.IsExperimentalPart(ap),
                "the contract is finished but its experimental part is still lent to the player");
            Assert.Contains(lines, l => l.Contains("experimental part 'liquidEngine2' of ended contract")
                && l.Contains("count 1 -> 0"));
        }

        [Fact]
        public void ClosingAPartTestOfAPurchasedPart_TouchesNoCount()
        {
            AvailablePart ap = LendPart(1);
            Assert.Equal(1, Close(new List<Contract> { OpenPartTest(ap, Id(1), experimental: false) },
                Id(1), ContractTerminalOutcome.Completed));
            Assert.True(ResearchAndDevelopment.IsExperimentalPart(ap));
        }

        [Fact]
        public void APartTestStillOpen_KeepsItsPart()
        {
            AvailablePart ap = LendPart(1);
            Assert.Equal(0, Close(new List<Contract> { OpenPartTest(ap, Id(1)) },
                Id(2), ContractTerminalOutcome.Completed));
            Assert.True(ResearchAndDevelopment.IsExperimentalPart(ap));
        }

        [Theory]
        [InlineData(true, 1, 0, true)]
        [InlineData(true, 2, 1, true)]
        [InlineData(true, 1, 1, false)]   // the one loan is another open test's
        [InlineData(true, 0, 0, false)]
        [InlineData(true, -1, 0, false)]  // R&D not readable
        [InlineData(false, 1, 0, false)]
        public void ShouldReturnExperimentalPart_OnlyTheContractsOwnLoan(
            bool experimental, int count, int others, bool expected)
        {
            Assert.Equal(expected,
                ContractAcceptWorldEffects.ShouldReturnExperimentalPart(experimental, count, others));
        }
    }
}
