using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// TOURIST-LEFT-AFTER-REWOUND-TOUR: when the timeline ends a tour again after a rewind, its
    /// tourist leaves the roster as he did the first time, but never while a committed flight
    /// holds him or a ship carries him.
    /// </summary>
    [Collection("Sequential")]
    public class TourDepartureTests : IDisposable
    {
        private const string Tourist = "Jebbro Kerman";
        private readonly List<string> logLines = new List<string>();

        public TourDepartureTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ProtoCrewMember Kerbal(string name, ProtoCrewMember.KerbalType type, bool toured)
        {
            var pcm = (ProtoCrewMember)FormatterServices.GetUninitializedObject(typeof(ProtoCrewMember));
            typeof(ProtoCrewMember).GetField("_name", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(pcm, name);
            typeof(ProtoCrewMember).GetField("_type", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(pcm, type);
            pcm.hasToured = toured;
            return pcm;
        }

        private static KerbalRoster Roster(params ProtoCrewMember[] kerbals)
        {
            var roster = (KerbalRoster)FormatterServices.GetUninitializedObject(typeof(KerbalRoster));
            var list = new DictionaryValueList<string, ProtoCrewMember>();
            foreach (ProtoCrewMember k in kerbals)
                list.Add(k.name, k);
            typeof(KerbalRoster).GetField("kerbals", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(roster, list);
            return roster;
        }

        private static HashSet<string> Aboard(params string[] names) => new HashSet<string>(names, StringComparer.Ordinal);

        [Theory]
        [InlineData(null, true, false, false, (int)KerbalsModule.TourDeparture.NotATourist)]
        [InlineData((int)ProtoCrewMember.KerbalType.Crew, true, false, false, (int)KerbalsModule.TourDeparture.NotATourist)]
        [InlineData((int)ProtoCrewMember.KerbalType.Unowned, true, false, false, (int)KerbalsModule.TourDeparture.NotATourist)]
        [InlineData((int)ProtoCrewMember.KerbalType.Tourist, false, false, false, (int)KerbalsModule.TourDeparture.TourNotOver)]
        [InlineData((int)ProtoCrewMember.KerbalType.Tourist, true, true, false, (int)KerbalsModule.TourDeparture.WaitsForFlight)]
        [InlineData((int)ProtoCrewMember.KerbalType.Tourist, true, false, true, (int)KerbalsModule.TourDeparture.WaitsForRecovery)]
        [InlineData((int)ProtoCrewMember.KerbalType.Tourist, true, false, false, (int)KerbalsModule.TourDeparture.Leaves)]
        public void Decision(int? type, bool tourOver, bool held, bool aboard, int expected)
        {
            Assert.Equal((KerbalsModule.TourDeparture)expected, KerbalsModule.DecideTourDeparture(
                (ProtoCrewMember.KerbalType?)type, tourOver, held, () => aboard));
        }

        [Fact]
        public void EndedContract_SendsItsTouristHome_AndNobodyElse()
        {
            KerbalRoster roster = Roster(
                Kerbal(Tourist, ProtoCrewMember.KerbalType.Tourist, false),
                Kerbal("Bill Kerman", ProtoCrewMember.KerbalType.Crew, false),
                Kerbal("Stelney Kerman", ProtoCrewMember.KerbalType.Tourist, false));

            Assert.Equal(1, KerbalsModule.DepartTourists(roster, new[] { Tourist, "Bill Kerman", "Gone Kerman" },
                n => true, name => false, () => Aboard(), "test"));

            Assert.Null(roster[Tourist]);
            Assert.NotNull(roster["Bill Kerman"]);
            Assert.False(roster["Bill Kerman"].hasToured);
            Assert.NotNull(roster["Stelney Kerman"]);
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]") && l.Contains("Tourist 'Jebbro Kerman' went home for good"));
        }

        // A tour cancelled in flight: the contract is over, the tourist still a passenger.
        [Fact]
        public void HeldTourist_StaysUntilHisFlightIsOver_ThenLeaves()
        {
            KerbalRoster roster = Roster(Kerbal(Tourist, ProtoCrewMember.KerbalType.Tourist, false));

            Assert.Equal(0, KerbalsModule.DepartTourists(roster, new[] { Tourist }, n => true, name => true, () => Aboard(), "test"));
            Assert.NotNull(roster[Tourist]);
            Assert.True(roster[Tourist].hasToured);

            Assert.Equal(1, KerbalsModule.DepartTourists(roster, new[] { Tourist }, n => true, name => false, () => Aboard(), "test"));
            Assert.Null(roster[Tourist]);
        }

        // Aboard a real ship he is only marked: stock sends him home when it is recovered.
        [Fact]
        public void TouristAboardAShip_IsMarkedToured_AndStays()
        {
            KerbalRoster roster = Roster(Kerbal(Tourist, ProtoCrewMember.KerbalType.Tourist, false));

            Assert.Equal(0, KerbalsModule.DepartTourists(roster, new[] { Tourist }, n => true, name => false, () => Aboard(Tourist), "test"));
            Assert.True(roster[Tourist].hasToured);
        }

        // A passenger whose tour still runs keeps his place when his flight ends.
        [Fact]
        public void TouristWhoseTourRuns_Stays()
        {
            KerbalRoster roster = Roster(Kerbal(Tourist, ProtoCrewMember.KerbalType.Tourist, false));

            Assert.Equal(0, KerbalsModule.DepartTourists(roster, new[] { Tourist }, n => false, name => false, () => Aboard(), "test"));
            Assert.NotNull(roster[Tourist]);
            Assert.False(roster[Tourist].hasToured);
        }

        [Fact]
        public void TourIsOver_OnlyWhenAnEndedTourNamesHim_AndNoRunningOneDoes()
        {
            HashSet<string> over = KerbalsModule.TouristsWhoseTourIsOver(new[]
            {
                new KeyValuePair<bool, IEnumerable<string>>(true, new[] { Tourist, "Stelney Kerman" }),
                new KeyValuePair<bool, IEnumerable<string>>(false, new[] { "Stelney Kerman", "Bob Kerman" }),
                new KeyValuePair<bool, IEnumerable<string>>(true, null),
            });

            Assert.Equal(new[] { Tourist }, over);
        }

        // Both places that file a contract as finished without stock's own code send the tourists home.
        [Fact]
        public void BothSilentClosings_SendTheTouristsHome()
        {
            string code = SourceScanText.ReadCode(System.IO.Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "GameActions", "KspStatePatcher.ContractRemoval.cs"));
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(code, @"\bSendTouristsOfClosedContractHome\(").Count);
        }
    }
}
