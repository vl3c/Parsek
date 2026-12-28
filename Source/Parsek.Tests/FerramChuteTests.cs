using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

// Stand-in for Ferram Aerospace Research's parachute module, with the names and field types read
// off the mod's own source (RealChuteLite/RealChuteFAR.cs): the readers find it by type name.
namespace Parsek.Tests.FerramStandIn
{
    public enum DeploymentStates { NONE, STOWED, PREDEPLOYED, DEPLOYED, CUT }

    public class RealChuteFAR
    {
        // The game's words in the player's language (German here).
        public static readonly string stowed = "VERSTAUT";
        public static readonly string predeployed = "HALB GEOEFFNET";
        public static readonly string deployed = "AUSGELOEST";
        public static readonly string cut = "ABGETRENNT";

        public bool staged, armed = true;
        public bool invertCanopy = true;
        public float deployAltitude = 700f;
        public float preDeployedDiameter = 1f, deployedDiameter = 25f;
        public float semiDeploymentSpeed = 0.5f, deploymentSpeed = 0.16667f;
        public float currentArea;
        public string canopyName = "canopy", capName = "cap";
        public string semiDeployedAnimation = "semi", fullyDeployedAnimation = "full";
        public DeploymentStates current = DeploymentStates.STOWED;
        public bool throws;

        public DeploymentStates DeploymentState
        {
            get { return throws ? throw new KeyNotFoundException() : current; }
        }

        public int preDeploys;
        public void PreDeploy() { preDeploys++; current = DeploymentStates.PREDEPLOYED; }
    }
}

namespace Parsek.Tests
{
    using Parsek.Tests.FerramStandIn;

    /// <summary>
    /// Ferram Aerospace Research's parachutes (todo FERRAM-CHUTES-AND-FLAPS): its RealChuteFAR
    /// module read as a RealChute part with one canopy, loaded and saved.
    /// </summary>
    [Collection("Sequential")]
    public class FerramChuteTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public FerramChuteTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ResetRateLimitsForTesting();
            FerramChuteRead.ResetForTesting();
            FerramChuteRead.ModuleTypeForTesting = () => typeof(RealChuteFAR);
        }

        public void Dispose()
        {
            FerramChuteRead.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static double Area(double d) => Math.PI * d * d / 4.0;

        private static ConfigNode Saved(string depState, double currentArea = double.NaN)
        {
            var node = new ConfigNode("MODULE");
            node.AddValue("name", "RealChuteFAR");
            node.AddValue("deployAltitude", "650");
            if (depState != null) node.AddValue("depState", depState);
            if (!double.IsNaN(currentArea))
                node.AddValue("currentArea", ((float)currentArea).ToString("R", CultureInfo.InvariantCulture));
            return node;
        }

        // ------------------------------------------------------------- the state

        [Fact]
        public void Module_IsReadAsACanopyModuleByName()
        {
            Assert.True(RealChuteLiveRead.IsRealChuteModuleType(typeof(RealChuteFAR)));
            Assert.True(ParachuteProtoModuleRead.IsCanopyModuleName("RealChuteFAR"));
            Assert.True(ParachuteProtoModuleRead.IsChuteModuleName("RealChuteFAR"));
            Assert.False(ParachuteProtoModuleRead.IsCanopyModuleName("ModuleParachute"));
        }

        [Theory]
        [InlineData(DeploymentStates.STOWED, "STOWED")]
        [InlineData(DeploymentStates.PREDEPLOYED, "PREDEPLOYED")]
        [InlineData(DeploymentStates.DEPLOYED, "DEPLOYED")]
        [InlineData(DeploymentStates.CUT, "CUT")]
        public void LiveState_IsOneCanopyInRealChutesWords(DeploymentStates state, string expected)
        {
            var states = new List<string>();
            Assert.True(RealChuteLiveRead.TryReadCanopyStates(new RealChuteFAR { current = state }, states, out _));
            Assert.Equal(new[] { expected }, states.ToArray());
        }

        // catches: the mod's getter throws on a word of another language; the recorder's poll must not.
        [Fact]
        public void LiveState_ThatThrows_IsAReadFailureNotAnException()
        {
            var broken = new RealChuteFAR { throws = true };
            Assert.False(RealChuteLiveRead.TryReadCanopyStates(broken, new List<string>(), out string failure));
            Assert.Equal("state-unreadable", failure);
            Assert.False(RealChuteLiveRead.TryBuildModuleNode(broken, out _, out _, out failure));
            Assert.Equal("state-unreadable", failure);
        }

        [Theory]
        [InlineData("DEPLOYED", "DEPLOYED")]
        [InlineData("Predeployed", "PREDEPLOYED")]
        [InlineData("HALB GEOEFFNET", "PREDEPLOYED")]
        [InlineData("AUSGELOEST", "DEPLOYED")]
        [InlineData("ABGETRENNT", "CUT")]
        [InlineData("VERSTAUT", "STOWED")]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void SavedState_IsReadInEnglishAndInTheGamesLanguage(string saved, string expected)
        {
            Assert.Equal(expected, FerramChuteRead.CanonicalState(saved));
            Assert.Empty(logLines);
        }

        [Fact]
        public void SavedState_InAnUnknownLanguage_IsUnreadAndLogged()
        {
            Assert.Null(FerramChuteRead.CanonicalState("RAZVERNUT"));
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]") && l.Contains("RAZVERNUT"));
            // Without the mod only the English words are known.
            FerramChuteRead.ResetForTesting();
            FerramChuteRead.ModuleTypeForTesting = () => null;
            Assert.Null(FerramChuteRead.CanonicalState("AUSGELOEST"));
            Assert.Equal("CUT", FerramChuteRead.CanonicalState("CUT"));
        }

        [Fact]
        public void SnapshotBaseline_ReadsTheOneCanopy()
        {
            var part = new ConfigNode("PART");
            part.AddValue("persistentId", "77");
            part.AddNode(Saved("AUSGELOEST", Area(25)));
            SnapshotPartBaseline baseline = PartStateSeeder.TryParseSnapshotPartBaseline(part);
            Assert.Equal(new[] { "DEPLOYED" }, baseline.realChuteCanopyStates.ToArray());
            Assert.Null(baseline.parachutePersistentState);
        }

        // ------------------------------------------------------------- the descent

        [Theory]
        [InlineData(0.0, 0.0)]     // the half open canopy
        [InlineData(0.5, 0.5)]
        [InlineData(1.0, 1.0)]
        public void OpeningElapsed_IsTheDiametersShareOfTheOpening(double t, double expectedShare)
        {
            double area = Area(1.0 + 24.0 * t);
            Assert.Equal(6.0 * expectedShare, FerramChuteRead.OpeningElapsed(area, 1.0, 25.0, 6.0), 6);
            // The float the mod saves still reads as fully open.
            Assert.Equal(6.0 * expectedShare, FerramChuteRead.OpeningElapsed((float)area, 1.0, 25.0, 6.0), 4);
        }

        [Fact]
        public void OpeningElapsed_Unread_IsNaN()
        {
            Assert.True(double.IsNaN(FerramChuteRead.OpeningElapsed(double.NaN, 1.0, 25.0, 6.0)));
            Assert.True(double.IsNaN(FerramChuteRead.OpeningElapsed(10.0, double.NaN, 25.0, 6.0)));
            Assert.True(double.IsNaN(FerramChuteRead.OpeningElapsed(10.0, 25.0, 25.0, 6.0)));
            Assert.True(double.IsNaN(FerramChuteRead.OpeningElapsed(10.0, 1.0, 25.0, double.NaN)));
        }

        // Same law as the mod's DragDeployment: the diameter in even steps, the area its square.
        [Fact]
        public void Opening_GrowsWithTheDiameterSquared()
        {
            var opening = new ParachuteOpening
            {
                StartDrag = Area(1), FullDrag = Area(25), ElapsedSeconds = 1.0, TotalSeconds = 6.0, EvenDiameter = true
            };
            Assert.Equal(Area(1.0 + 24.0 / 6.0), opening.DragIn(0.0), 6);
            Assert.Equal(Area(1.0 + 24.0 * 3.0 / 6.0), opening.DragIn(2.0), 6);
            Assert.Equal(Area(25), opening.DragIn(5.0), 6);
            Assert.Equal(Area(25), opening.DragIn(50.0), 6);
        }

        private static OpenChuteTally TallyOf(ConfigNode node)
        {
            var tally = new OpenChuteTally();
            tally.NoteRealChuteModule(node, 42u);
            return tally;
        }

        // catches: a stage under open Ferram chutes read as having none, so predicted to crash.
        [Fact]
        public void LoadedHalfOpenChute_CountsWithItsHeightAndBothAreas()
        {
            var chute = new RealChuteFAR
            {
                current = DeploymentStates.PREDEPLOYED, deployAltitude = 650f, currentArea = (float)Area(1)
            };
            Assert.True(RealChuteLiveRead.TryBuildModuleNode(chute, out ConfigNode node, out int unread, out _));
            Assert.Equal(0, unread);
            OpenChuteTally tally = TallyOf(node);
            Assert.Equal(ParachuteCanopyState.SemiDeployed, tally.Canopy);
            Assert.Equal(650.0, tally.FullDeployAltitudeAgl, 3);
            Assert.Equal(1, tally.RealChuteOpenCanopies);
            Assert.Equal(Area(1), tally.RealChuteAreaNow, 3);
            Assert.Equal(Area(25), tally.RealChuteAreaFull, 3);
        }

        [Fact]
        public void LoadedChuteInItsOpening_CountsTheAreaItHasReached()
        {
            var chute = new RealChuteFAR { current = DeploymentStates.DEPLOYED, currentArea = (float)Area(13) };
            Assert.True(RealChuteLiveRead.TryBuildModuleNode(chute, out ConfigNode node, out _, out _));
            OpenChuteTally tally = TallyOf(node);
            Assert.Equal(ParachuteCanopyState.Deployed, tally.Canopy);
            Assert.Equal(Area(13), tally.RealChuteAreaNow, 2);
            Assert.Equal(Area(25), tally.RealChuteAreaFull, 3);
            ParachuteOpening opening = Assert.Single(tally.RealChuteOpenings);
            Assert.True(opening.EvenDiameter);
            Assert.Equal(3.0, opening.RemainingSeconds, 2);
        }

        [Fact]
        public void SavedOpenChute_TakesItsSizeFromThePrefab()
        {
            var prefab = new RealChuteFAR { preDeployedDiameter = 2f, deployedDiameter = 40f };
            OpenChuteTally open = TallyOf(FerramChuteRead.BuildSavedNode(Saved("DEPLOYED", Area(40)), prefab));
            Assert.Equal(ParachuteCanopyState.Deployed, open.Canopy);
            Assert.Equal(Area(40), open.RealChuteAreaNow, 2);
            Assert.Empty(open.RealChuteOpenings);

            OpenChuteTally half = TallyOf(FerramChuteRead.BuildSavedNode(Saved("PREDEPLOYED", Area(2)), prefab));
            Assert.Equal(650.0, half.FullDeployAltitudeAgl, 3);
            Assert.Equal(Area(2), half.RealChuteAreaNow, 3);

            // No prefab: still an open canopy, its size unread.
            OpenChuteTally sizeless = TallyOf(FerramChuteRead.BuildSavedNode(Saved("DEPLOYED", Area(40)), null));
            Assert.Equal(ParachuteCanopyState.Deployed, sizeless.Canopy);
            Assert.True(double.IsNaN(sizeless.RealChuteAreaFull));
        }

        [Theory]
        [InlineData("STOWED")]
        [InlineData("CUT")]
        [InlineData(null)]
        public void SavedChuteThatIsNotOpen_DoesNotBrake(string depState)
        {
            OpenChuteTally tally = TallyOf(FerramChuteRead.BuildSavedNode(Saved(depState), new RealChuteFAR()));
            Assert.Equal(ParachuteCanopyState.None, tally.Canopy);
            Assert.Equal(0, tally.RealChuteOpenModules);
        }

        // ------------------------------------------------------------- the replay's canopy

        [Fact]
        public void GhostSpec_IsThePrefabsNamesAndClipSeconds()
        {
            RealChuteGhostSpec spec = RealChuteGhostSpecReader.ReadFerram(
                new RealChuteFAR { semiDeploymentSpeed = 0.5f, deploymentSpeed = 0.25f });
            RealChuteCanopySpec canopy = Assert.Single(spec.canopies);
            Assert.Equal(0, canopy.index);
            Assert.Equal(2.0, (double)canopy.preDeploymentSeconds, 3);
            Assert.Equal(4.0, (double)canopy.deploymentSeconds, 3);
            RealChuteCanopyNames names = Assert.Single(canopy.nameCandidates);
            Assert.Equal("canopy", names.canopyName);
            Assert.Equal("cap", names.capName);
            Assert.Equal("semi", names.preDeploymentAnimation);
            Assert.Equal("full", names.deploymentAnimation);
            Assert.False(spec.reverseOrientation);
            Assert.False(spec.hasProceduralChute);
            Assert.True(RealChuteGhostSpecReader.ReadFerram(new RealChuteFAR { invertCanopy = false }).reverseOrientation);
        }

        // ------------------------------------------------------------- the part parity sweep

        [Fact]
        public void ParityCanopy_IsTheModuleItself()
        {
            var chute = new RealChuteFAR();
            Assert.Same(chute, PartParityRealChute.Canopy(chute, 0, out string failure));
            Assert.Null(failure);
            Assert.Null(PartParityRealChute.Canopy(chute, 1, out failure));
            Assert.NotNull(failure);
            Assert.Equal("canopy", PartParityRealChute.CanopyName(chute));
            Assert.True(PartParityRealChute.SetField(chute, PartParityRealChute.DeployAltitudeField(chute), 5000f));
            Assert.Equal(5000f, chute.deployAltitude);
            Assert.False(PartParityRealChute.IsReversed(chute));
            Assert.True(PartParityRealChute.IsReversed(new RealChuteFAR { invertCanopy = false }));
        }
    }
}
