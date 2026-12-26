using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Stock saves, then focuses a vessel by its place in the live list; the debris the save left out
    /// is still in that list. These cells hold the place to the saved list (design 7.12).
    /// </summary>
    [Collection("Sequential")]
    public class RaceVesselFocusTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private static readonly Guid[] G = Enumerable.Range(0, 8).Select(_ => Guid.NewGuid()).ToArray();

        public RaceVesselFocusTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RaceGate.Clear(out _);
        }

        public void Dispose()
        {
            RaceGate.Clear(out _);
            ParsekLog.ResetTestOverrides();
        }

        private static List<Guid> List(params int[] ids) => ids.Select(i => G[i]).ToList();

        private static Func<IList<Guid>> NoSecondSave => () => throw new InvalidOperationException("saved again");

        // catches: the focus landing behind the target by the number of vessels the save left out
        // before it (three here), which is what stock does.
        [Fact]
        public void Resolve_DebrisLeftOutBeforeTheTarget_FindsTheTargetInTheSave()
        {
            int index = RaceVesselFocus.Resolve(5, List(0, 1, 2, 3, 4, 5, 6), List(0, 4, 5, 6), NoSecondSave);

            Assert.Equal(2, index);
            Assert.Contains(logLines, l => l.Contains("[Parsek][INFO][Race]") && l.Contains("index 5 -> 2 live=7 saved=4"));
        }

        [Theory]
        [InlineData(2)]    // debris left out behind the target moves nothing
        [InlineData(0)]
        public void Resolve_SamePlace_KeepsTheNumberAndLogsNothing(int target)
        {
            Assert.Equal(target, RaceVesselFocus.Resolve(target, List(0, 1, 2, 3, 4), List(0, 1, 2, 4), NoSecondSave));
            Assert.Empty(logLines);
        }

        // Fly on a debris piece the save has just left out.
        [Fact]
        public void Resolve_TargetLeftOut_SavesAgainWithIt()
        {
            int saves = 0;
            int index = RaceVesselFocus.Resolve(1, List(0, 1, 2), List(2), () => { saves++; return List(1, 2); });

            Assert.Equal(0, index);
            Assert.Equal(1, saves);
            Assert.Contains(logLines, l => l.Contains("saved again with it") && l.Contains("index 1 -> 0"));
        }

        [Fact]
        public void Resolve_TargetInNeitherSave_KeepsStocksNumberAndWarns()
        {
            Assert.Equal(1, RaceVesselFocus.Resolve(1, List(0, 1, 2), List(0, 2), () => List(0, 2)));
            Assert.Contains(logLines, l => l.Contains("[Parsek][WARN][Race]") && l.Contains("not in the save"));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(3)]
        public void Resolve_NumberOutsideTheLiveList_IsStocks(int index)
        {
            Assert.Equal(index, RaceVesselFocus.Resolve(index, List(0, 1, 2), List(2), NoSecondSave));
        }

        // The launch site's number is a place in the older saved list; through the live list it ends
        // at the same vessel in the newer one.
        [Fact]
        public void LaunchSiteNumber_ThroughTheLiveList_EndsAtTheSameVessel()
        {
            List<Guid> before = List(1, 2, 3, 4);
            List<Guid> live = List(0, 1, 2, 3, 4);
            List<Guid> after = List(3, 4);

            int liveIndex = RaceVesselFocus.ToLiveIndex(2, before, live);

            Assert.Equal(3, liveIndex);
            Assert.Equal(0, RaceVesselFocus.Resolve(liveIndex, live, after, NoSecondSave));
            Assert.Equal(9, RaceVesselFocus.ToLiveIndex(9, before, live));
            Assert.Equal(0, RaceVesselFocus.ToLiveIndex(0, List(7), live));
        }

        // catches: a quickload or the mission rewatch, which pass a place in the list they loaded,
        // being read as a place in the live list.
        [Fact]
        public void IsBuiltFromLiveVessels_TellsASavedFileFromALiveBuild()
        {
            FlightState state = Bare<FlightState>();
            Assert.False(RaceVesselFocus.IsBuiltFromLiveVessels(null));
            Assert.False(RaceVesselFocus.IsBuiltFromLiveVessels(state));

            ProtoVessel saved = Bare<ProtoVessel>();
            state.protoVessels = new List<ProtoVessel> { saved };
            Assert.False(RaceVesselFocus.IsBuiltFromLiveVessels(state));

            saved.vesselRef = Bare<Vessel>();
            Assert.True(RaceVesselFocus.IsBuiltFromLiveVessels(state));
        }

        [Fact]
        public void Correct_OutsideARaceSave_IsStocks()
        {
            Assert.Equal(7, RaceVesselFocus.Correct(Bare<Game>(), 7));
            Assert.Empty(logLines);
        }

        // Another type for the length of the build only: on the vessel and on the snapshot it made.
        [Fact]
        public void KeptDebris_HasItsTypeBackAfterTheBuild_AlsoInTheSnapshot()
        {
            Vessel debris = Bare<Vessel>();
            debris.vesselType = VesselType.Debris;

            Vessel kept = FlightStateGhostBudgetPatch.Keep(debris);
            Assert.Same(debris, kept);
            Assert.True(debris.isCommandable);
            debris.protoVessel = Bare<ProtoVessel>();
            debris.protoVessel.vesselType = debris.vesselType;
            FlightStateGhostBudgetPatch.GiveTypeBack(kept);

            Assert.Equal(VesselType.Debris, debris.vesselType);
            Assert.Equal(VesselType.Debris, debris.protoVessel.vesselType);
        }

        [Fact]
        public void Keep_LeavesAShipAndNoVesselAlone()
        {
            Vessel ship = Bare<Vessel>();
            ship.vesselType = VesselType.Ship;

            Assert.Null(FlightStateGhostBudgetPatch.Keep(ship));
            Assert.Null(FlightStateGhostBudgetPatch.Keep(null));
            Assert.Equal(VesselType.Ship, ship.vesselType);
            FlightStateGhostBudgetPatch.GiveTypeBack(null);
        }

        // Through the real prefix and finalizer, in the order Harmony calls them.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Build_KeepsTheVesselAboutToBeFlown_OnlyInARaceSave(bool race)
        {
            int budget = GameSettings.MAX_VESSELS_BUDGET;
            Vessel debris = Bare<Vessel>();
            debris.vesselType = VesselType.Debris;
            FlightStateGhostBudgetPatch.GhostCountOverrideForTesting = () => 0;
            if (race)
                RaceGate.Apply(new RaceGateDecision(RaceLaunchRulesTests.Link(false), false, RaceGate.ReasonRace), out _);
            const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
            try
            {
                object[] state = { null };
                FlightStateGhostBudgetPatch.BuildKeeping(debris, () =>
                    typeof(FlightStateGhostBudgetPatch).GetMethod("Prefix", hidden).Invoke(null, state));
                Assert.Equal(race, debris.isCommandable);
                typeof(FlightStateGhostBudgetPatch).GetMethod("Finalizer", hidden).Invoke(null, state);
                Assert.Equal(VesselType.Debris, debris.vesselType);
            }
            finally
            {
                FlightStateGhostBudgetPatch.ResetForTesting();
                GameSettings.MAX_VESSELS_BUDGET = budget;
            }
        }

        // catches: a renamed parameter (Harmony binds by name) or a stock signature that is not there.
        [Fact]
        public void Patches_BindToStock()
        {
            foreach (Type[] arguments in new[] { new[] { typeof(string), typeof(int) }, new[] { typeof(Game), typeof(int) } })
            {
                MethodInfo stock = AccessTools.DeclaredMethod(typeof(FlightDriver), "StartAndFocusVessel", arguments);
                Type patch = arguments[0] == typeof(Game)
                    ? typeof(RaceVesselFocusGamePatch) : typeof(RaceVesselFocusSavedFilePatch);
                MethodInfo prefix = AccessTools.DeclaredMethod(patch, "Prefix");
                Assert.Equal(stock.GetParameters().Select(p => p.Name), prefix.GetParameters().Select(p => p.Name));
                Assert.True(prefix.GetParameters()[1].ParameterType.IsByRef);
            }
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(LaunchSiteFacility), ClaimedVesselLaunchSite.ResumeMethodName));
            Assert.Equal(typeof(int),
                AccessTools.DeclaredField(typeof(PreFlightTests.LaunchSiteClear), "obstructingVesselIndex").FieldType);
        }

        private static T Bare<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
    }
}
