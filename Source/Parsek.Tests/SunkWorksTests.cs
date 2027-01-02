using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Sunk Works Maritime 1.4.4: what a saved part says, and what the recorder writes from it.</summary>
    [Collection("Sequential")]
    public class SunkWorksTests : IDisposable
    {
        public SunkWorksTests() => ParsekLog.ResetTestOverrides();

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ConfigNode Node(string name, string values, params ConfigNode[] children)
        {
            var node = new ConfigNode(name);
            foreach (string pair in values.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                node.AddValue(pair.Substring(0, pair.IndexOf('=')), pair.Substring(pair.IndexOf('=') + 1));
            foreach (ConfigNode child in children) node.AddNode(child);
            return node;
        }

        private static ConfigNode Part(params ConfigNode[] modules)
        {
            ConfigNode part = Node("PART", "name=wbiProceduralBoatHull|position=0,0,0|rotation=0,0,0,1");
            foreach (ConfigNode m in modules) part.AddNode(m);
            return part;
        }

        private static ConfigNode Hull(string extra = "")
            => Node("MODULE", "name=WBIModuleProceduralHull|hullLength=10|beam=4|hullDepth=2|bowRake=1|sideFlare=45" + extra);

        // ----- the hull -----

        [Fact]
        public void AHullsKey_HoldsItsShapeAndNotItsBuoyancy()
        {
            string Key(string extra) => ProceduralPartShape.ShapeKey(ProceduralPartKind.BoatHull, "hull", Part(Hull(extra)));
            Assert.NotNull(Key(""));
            Assert.NotEqual(Key("|railingHeight=0.3"), Key("|railingHeight=0.5"));
            Assert.Equal(Key(""), Key("|adjustedBuoyancy=0.3|showWireframe=True|generatedVolume=5|generatedArea=7"));
        }

        [Fact]
        public void AHullReachesToItsBow_AndStandsInABoxOfItsOwnSize()
        {
            Assert.True(ProceduralPartShape.TryReadReach(Part(Hull()), out float reach));
            Assert.Equal(6f, reach, 1e-3f);
            Assert.False(ProceduralPartShape.TryReadReach(Part(Node("MODULE", "name=WBIModuleProceduralHull")), out _));

            ConfigNode ship = Node("VESSEL", "", Part(Hull()));
            foreach (StandingShape shape in new[]
            {
                SpawnCollisionDetector.ReadStandingShape(ship, _ => default),
                SpawnCollisionDetector.ReadOrbitShape(ship, _ => null),
            })
            {
                ShapeBox box = Assert.Single(shape.Boxes);
                Assert.Equal(4f, box.HalfExtents.x, 1e-3f);
                Assert.Equal(6f, box.HalfExtents.y, 1e-3f);
                Assert.Equal(1f, box.HalfExtents.z, 1e-3f);
                Assert.Equal(1f, box.Center.z, 1e-3f);
            }
        }

        [Fact]
        public void TheTestToolMakesTwoHulls_AndReadsThemBack()
        {
            ConfigNode config = Part(Hull());
            List<PartParityShapeCase> cases = PartParityShapeRules.CasesOf(config);
            Assert.Equal(new[] { "pointed-hull", "round-hull" }, cases.Select(c => c.Label));
            foreach (PartParitySkinOption option in PartParityShapeRules.EnumerateOptions(config, 1))
            {
                ConfigNode part = Part(Hull());
                Assert.True(PartParityShapeRules.Author(part, config, option));
                Assert.Equal(option.Value, PartParityShapeRules.ReadBack(option.Module, option.Value,
                    (module, key) => GhostPartScale.FindModule(part, module)?.GetValue(key)));
                Assert.NotEqual(ProceduralPartShape.ShapeKey(ProceduralPartKind.BoatHull, "hull", config),
                    ProceduralPartShape.ShapeKey(ProceduralPartKind.BoatHull, "hull", part));
            }
        }

        [Fact]
        public void AHullsColour_GoesOnEveryNamedPiece()
        {
            ConfigNode config = Part(Node("MODULE", "name=WBIModulePartSubvariants",
                Node("VARIANT", "name=light", Node("TEXTURES", "mainTextureURL=a/light|transformName=side|transformName=rails")),
                Node("VARIANT", "name=dark",
                    Node("TEXTURES", "mainTextureURL=a/dark|bumpMapURL=a/bumps|transformName=side|transformName=rails"))));
            string[] Textures(string saved) => GhostMeshSwitches.Resolve(config, Part(Node("MODULE", "name=WBIModulePartSubvariants" + saved)))
                .Textures.Select(t => t.ObjectName + t.ShaderProperty + "=" + t.TexturePath + (t.IsNormalMap ? "!" : "")).ToArray();
            Assert.Empty(Textures("|variantIndex=1|variantApplied=False"));
            Assert.Equal(new[] { "side_MainTex=a/light", "rails_MainTex=a/light" }, Textures("|variantIndex=0|variantApplied=True"));
            Assert.Equal(new[] { "side_MainTex=a/dark", "side_BumpMap=a/bumps!", "rails_MainTex=a/dark", "rails_BumpMap=a/bumps!" },
                Textures("|variantIndex=1|variantApplied=True"));
        }

        // ----- the divers' gear -----

        private enum Place { back, backOrJetpack, leftFoot }

        private class WornStub
        {
            public Place bodyLocation;
            public string anchorTransform, meshTransform = "mesh", hideTransformsWhenWorn, evaChuteModel = "None";
            public bool hideStockPacksWhenWorn;
            public Vector3 positionOffset = new Vector3(0f, 0f, 1f), positionOffsetJetpack = new Vector3(0f, 0f, 2f), rotationOffset;
        }

        [Fact]
        public void EachWornModule_IsAPieceOnItsBone()
        {
            var tank = new WornStub { anchorTransform = "tank", hideStockPacksWhenWorn = true, hideTransformsWhenWorn = "stand; label" };
            var fin = new WornStub { anchorTransform = "fin", bodyLocation = Place.leftFoot, rotationOffset = new Vector3(35f, -90f, 0f) };
            WornGearPlan plan = WornGearPlan.Read(new object[] { tank, fin, new WornStub() }, hasJetpack: true);
            Assert.Equal(new[] { ("tank", "bn_jetpack01"), ("fin", "bn_l_foot01") }, plan.pieces.Select(p => (p.anchorName, p.boneName)));
            Assert.Equal(new Vector3(35f, -90f, 0f), plan.pieces[1].turn);
            Assert.Equal(new[] { "label", "stand" }, plan.hidden.OrderBy(n => n));
            Assert.True(plan.hidesPacks);
            Assert.Null(plan.chuteModel);
            Assert.Null(WornGearPlan.Read(new object[0], hasJetpack: false));
        }

        [Theory]
        [InlineData(false, 1f)]
        [InlineData(true, 2f)]
        public void GearForThePacksBack_HangsFurtherOutOverAJetpack(bool hasJetpack, float expected)
            => Assert.Equal(expected, Assert.Single(WornGearPlan.Read(new object[]
                { new WornStub { anchorTransform = "tank", bodyLocation = Place.backOrJetpack } }, hasJetpack).pieces).position.z);

        [Theory]
        [InlineData(false, null, "Jetpack, ChuteJetpack")]
        [InlineData(true, null, "Jetpack")]
        [InlineData(true, "Stock", "Jetpack, ChuteJetpack")]
        [InlineData(true, "Standalone", "Jetpack, ChuteSt")]
        [InlineData(false, "Container", "Jetpack, ChuteContainer")]
        public void StocksPacks_GiveWayToTheGear(bool hides, string chute, string expected)
        {
            const EvaPackModels stock = EvaPackModels.Jetpack | EvaPackModels.ChuteJetpack;
            var worn = new[] { new WornGearPlan(), new WornGearPlan { hidesPacks = hides, chuteModel = chute } };
            Assert.Equal(expected, WornGearPlan.PacksUnder(stock, worn).ToString());
            Assert.Equal(stock, WornGearPlan.PacksUnder(stock, new WornGearPlan[0]));
        }

        // ----- what moves and what shows -----

        private const uint Pid = 77;

        private class EngineStub { public bool isReverseThrust; public string thrustVectorTransformName = "thrust"; }

        private class TankStub { public string ventState = "Closed"; public string ventBallastEffect = "ventBallast"; }

        private class BubbleStub { public float CavityScale; public string cavityTransformName = "nose"; }

        private static ModPartPoseEntry Entry(object module, string moduleName)
        {
            List<ModPartPoseEntry> entries = ModPartPoses.BuildEntries(
                module, Assert.Single(ModPartModuleTable.RowsOf(moduleName)), out string failure);
            Assert.Null(failure);
            return Assert.Single(entries);
        }

        [Fact]
        public void AReversedEngine_TurnsItsThrustRound()
        {
            var engine = new EngineStub();
            ModPartPoseEntry entry = Entry(engine, ModPartModuleTable.AquaticEngineModuleName);
            Assert.Equal(0f, ModPartPoses.Read(entry, engine));
            engine.isReverseThrust = true;
            Assert.Equal(1f, ModPartPoses.Read(entry, engine));
            Assert.Equal(180f, entry.row.sign);
            Assert.True(entry.row.aboutY);
        }

        [Fact]
        public void ATank_ShowsOnlyTheBlowingOfItsBallast()
        {
            var tank = new TankStub();
            ModPartPoseEntry entry = Entry(tank, ModPartModuleTable.BallastTankModuleName);
            foreach ((string state, float value) in new[] { ("Closed", 0f), ("FloodingBallast", 0f), ("VentingBallast", 1f) })
            {
                tank.ventState = state;
                Assert.Equal(value, ModPartPoses.Read(entry, tank));
            }
        }

        [Fact]
        public void TheBubblesSize_IsRead_AndIsNegativeWhileItIsHidden()
        {
            var module = new BubbleStub { CavityScale = 0.4f };
            Assert.Equal(0.4f, ModPartPoses.Read(Entry(module, ModPartModuleTable.SupercavitatorModuleName), module));
            Assert.Equal(-0.4f, SupercavityModule.State(0.4f, shown: false));
            Assert.Equal(1f, SupercavityModule.State(3f, shown: true));
            Assert.Null(SupercavityModule.State(null, shown: true));
        }

        private static SupercavityGhost Bubble() => new SupercavityGhost
        {
            smallestRadius = 0.25f, largestRadius = 3f, tipRadius = 0.25f, lengthInRadii = 10f, straightInRadii = 2f,
            noseShare = 0.125f, flowShare = 0.75f, foamRepeat = 3f, foamSlow = 8f, foamFast = 18f, foamSlowSpeed = 20f, foamFastSpeed = 100f,
        };

        [Fact]
        public void TheBubblesOutline_OpensRunsStraightAndCloses()
        {
            SupercavityShape full = SupercavityShape.At(Bubble(), 1.0);
            Assert.Equal((3f, 30f), (full.radius, full.length));
            Assert.Equal(0.25f, full.RadiusAt(0f), 1e-4f);
            Assert.Equal(3f, full.RadiusAt(full.noseLength), 1e-4f);
            Assert.Equal(3f, full.RadiusAt(full.straightEnd), 1e-4f);
            Assert.Equal(0f, full.RadiusAt(full.length), 1e-4f);
            Assert.Equal(1.625f, SupercavityShape.At(Bubble(), 0.5).radius, 1e-4f);
            for (int ring = 1; ring <= SupercavityGhost.Rings; ring++)
                Assert.True(full.RingAt(ring) > full.RingAt(ring - 1));
            Assert.Equal(full.length, full.RingAt(SupercavityGhost.Rings), 1e-3f);
        }

        [Fact]
        public void TheBubblesMesh_FacesItsAxisLikeTheMods()
        {
            int[] triangles = GhostPlaybackLogic.SupercavityTriangles();
            Vector3 At(int i)
            {
                int across = SupercavityGhost.Sides + 1;
                double angle = 2.0 * Math.PI * (i % across) / SupercavityGhost.Sides;
                return new Vector3((float)Math.Cos(angle), (float)Math.Sin(angle), i / across);
            }
            Assert.Equal(SupercavityGhost.Rings * SupercavityGhost.Sides * 6, triangles.Length);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = At(triangles[i]), b = At(triangles[i + 1]), c = At(triangles[i + 2]);
                Vector3 u = b - a, v = c - a, middle = a + b + c;
                float outward = (u.y * v.z - u.z * v.y) * middle.x + (u.z * v.x - u.x * v.z) * middle.y;
                Assert.True(outward < 0f, "triangle " + i);
            }
        }

        [Fact]
        public void TheFoam_RunsFasterTheFasterTheShip()
            => Assert.Equal(new[] { 8f, 8f, 13f, 18f, 18f },
                new[] { 0f, 20f, 60f, 100f, 300f }.Select(speed => SupercavityGhost.FoamSpeed(Bubble(), speed)));

        private static GhostPlaybackState StateWith(SynthesizedMotionGhostInfos infos)
            => new GhostPlaybackState { vesselName = "Sub", synthesizedMotionInfos = infos };

        private static PartEvent Event(double ut, PartEventType type, float value)
            => new PartEvent { ut = ut, partPersistentId = Pid, partName = "p", eventType = type, value = value };

        [Fact]
        public void HidingTheBubble_LeavesItsSize()
        {
            var pose = new ModPoseGhostInfo
                { partPersistentId = Pid, bubble = Bubble(), unitsPerSecond = 2f, backUnitsPerSecond = 5f };
            GhostPlaybackState state = StateWith(new SynthesizedMotionGhostInfos { modPoses = new List<ModPoseGhostInfo> { pose } });
            GhostPlaybackLogic.ApplyModPoseBaseline(state, Pid, new SnapshotPartBaseline());
            GhostPlaybackLogic.ApplyModPoseEvent(state, Event(100.0, PartEventType.ModulePoseSet, 0.8f), 50.0);
            Assert.Equal(0.4, GhostPlaybackLogic.ModPoseValueAt(pose, 100.2), 3);
            Assert.Equal(0.8, GhostPlaybackLogic.ModPoseValueAt(pose, 102.0), 3);
            GhostPlaybackLogic.ApplyModPoseEvent(state, Event(103.0, PartEventType.ModulePoseSet, -0.8f), 50.0);
            Assert.Equal(-0.8, GhostPlaybackLogic.ModPoseValueAt(pose, 103.0), 3);
            GhostPlaybackLogic.UpdateSupercavities(state, 103.1);
            Assert.Equal(-0.8, pose.writtenValue, 3);
        }

        [Fact]
        public void AScrew_TurnsWithTheThruster_AndStopsWhereItStands()
        {
            var body = new ModSpinBody { degreesPerSecond = 600f };
            var spin = new ModSpinGhostInfo { partPersistentId = Pid, rcsModuleIndex = 0, bodies = { body } };
            GhostPlaybackState state = StateWith(new SynthesizedMotionGhostInfos { modSpins = new List<ModSpinGhostInfo> { spin } });
            GhostPlaybackLogic.ApplyRcsLinkedMods(state, Event(100.0, PartEventType.RCSActivated, 1f));
            Assert.Equal(300.0, GhostPlaybackLogic.ModSpinAngleAt(body, 100.5), 3);
            GhostPlaybackLogic.ApplyRcsLinkedMods(state, Event(100.5, PartEventType.RCSThrottle, 0.5f));
            Assert.Equal(330.0, GhostPlaybackLogic.ModSpinAngleAt(body, 100.6), 3);
            GhostPlaybackLogic.ApplyRcsLinkedMods(state, Event(100.6, PartEventType.RCSStopped, 0f));
            Assert.Equal(330.0, GhostPlaybackLogic.ModSpinAngleAt(body, 200.0), 3);
            // Too weak to turn it, and a deploy of the same part says nothing of it.
            GhostPlaybackLogic.ApplyRcsLinkedMods(state, Event(201.0, PartEventType.RCSActivated, 0.1f));
            GhostPlaybackLogic.ApplyModSpinEvent(state, Event(201.0, PartEventType.ModuleSpinStarted, 1f));
            Assert.Equal(330.0, GhostPlaybackLogic.ModSpinAngleAt(body, 210.0), 3);
        }

        [Fact]
        public void TheModsParachute_IsReadAsAStockOne()
        {
            Assert.True(ParachuteProtoModuleRead.TryReadCanopy(ParachuteProtoModuleRead.ParafoilModuleName,
                Node("MODULE", "name=ModuleParafoil|persistentState=DEPLOYED|deployAltitude=900"), out string open, out double height));
            Assert.Equal(("DEPLOYED", 900.0), (open, height));
        }
    }
}
