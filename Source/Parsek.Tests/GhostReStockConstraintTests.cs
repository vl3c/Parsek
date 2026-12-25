using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// ReStock ModuleRestockConstraints on the ghost (todo GHOST-RESTOCK-CONSTRAINTS): the part
    /// config's look-at and copy constraints are read in module and node order, with ReStock's
    /// own mover and up rules, and a part without the module reads exactly the stock pairs.
    /// </summary>
    [Collection("Sequential")]
    public class GhostReStockConstraintTests : IDisposable
    {
        public GhostReStockConstraintTests()
        {
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static ConfigNode AddConstraint(ConfigNode module, string nodeName,
            string moverKey, string mover, string target, string isLocal = null)
        {
            ConfigNode node = module.AddNode(nodeName);
            if (mover != null) node.AddValue(moverKey, mover);
            if (target != null) node.AddValue("targetName", target);
            if (isLocal != null) node.AddValue("isLocal", isLocal);
            return node;
        }

        [Fact]
        public void ClawActuatorPairs_AreSelfUpLookAtsWithOneMoverEach()
        {
            var part = new ConfigNode("PART");
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", "ModuleRestockConstraints");
            AddConstraint(module, "LOOKATCONSTRAINT", "rotatorsName", "Actuator_0_lower", "Actuator_0_upper");
            AddConstraint(module, "LOOKATCONSTRAINT", "rotatorsName", "Actuator_0_upper", "Actuator_0_lower");

            List<GhostVisualBuilder.TransformConstraintSpec> specs =
                GhostVisualBuilder.ParseTransformConstraints(part);

            Assert.Equal(2, specs.Count);
            Assert.Equal(GhostTransformConstraintKind.LookAtSelfUp, specs[0].kind);
            Assert.Equal("Actuator_0_lower", specs[0].moverName);
            Assert.Equal("Actuator_0_upper", specs[0].targetName);
            Assert.False(specs[0].allMovers);
            Assert.Equal("Actuator_0_upper", specs[1].moverName);
            Assert.Equal("Actuator_0_lower", specs[1].targetName);
        }

        [Fact]
        public void StockConstrainPosition_CopiesWhatItsFlagsSay_OntoEveryMover()
        {
            // B9 Aerospace's F119 plates: rotation only. The second module has stock's defaults.
            var part = new ConfigNode("PART");
            ConfigNode plates = part.AddNode("MODULE");
            plates.AddValue("name", "FXModuleConstrainPosition");
            plates.AddValue("matchRotation", "true");
            plates.AddValue("matchPosition", "false");
            AddConstraint(plates, "CONSTRAINFX", "moversName", "plate1_holder", "lookatfx_target1");
            AddConstraint(plates, "CONSTRAINFX", "moversName", "plate2_holder", "lookatfx_target2");
            ConfigNode both = part.AddNode("MODULE");
            both.AddValue("name", "FXModuleConstrainPosition");
            AddConstraint(both, "CONSTRAINFX", "moversName", "mover", "target");

            List<GhostVisualBuilder.TransformConstraintSpec> specs =
                GhostVisualBuilder.ParseTransformConstraints(part);

            Assert.Equal(4, specs.Count);
            Assert.Equal(GhostTransformConstraintKind.CopyRotation, specs[0].kind);
            Assert.Equal("plate1_holder", specs[0].moverName);
            Assert.Equal("lookatfx_target1", specs[0].targetName);
            Assert.False(specs[0].isLocal);
            Assert.Equal("plate2_holder", specs[1].moverName);
            Assert.Equal(GhostTransformConstraintKind.CopyPosition, specs[2].kind);
            Assert.Equal(GhostTransformConstraintKind.CopyRotation, specs[3].kind);
            Assert.All(specs, s => Assert.True(s.allMovers));
        }

        [Fact]
        public void WheelLinkage_ReadsCopyKindsTheirMoverKeysAndIsLocal_InNodeOrder()
        {
            var part = new ConfigNode("PART");
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", "ModuleRestockConstraints");
            AddConstraint(module, "LOOKATCONSTRAINT", "rotatorsName", "Link1", "Link1Target");
            AddConstraint(module, "COPYROTATIONCONSTRAINT", "rotatorsName", "LowerBracket", "UpperBracket");
            AddConstraint(module, "COPYROTATIONCONSTRAINT", "rotatorsName", "WheelPivotFollower ", "WheelPivot", "True");
            AddConstraint(module, "COPYPOSITIONCONSTRAINT", "moversName", "WheelMesh", "WheelPivotFollower", "false");
            AddConstraint(module, "CONSTRAINLOOKFX", "rotatorsName", "gimbalArm_lower6", "gimbalArm_upper6");

            List<GhostVisualBuilder.TransformConstraintSpec> specs =
                GhostVisualBuilder.ParseTransformConstraints(part);

            Assert.Equal(5, specs.Count);
            Assert.Equal(GhostTransformConstraintKind.LookAtSelfUp, specs[0].kind);
            Assert.Equal(GhostTransformConstraintKind.CopyRotation, specs[1].kind);
            Assert.False(specs[1].isLocal);
            Assert.Equal(GhostTransformConstraintKind.CopyRotation, specs[2].kind);
            Assert.Equal("WheelPivotFollower", specs[2].moverName);
            Assert.True(specs[2].isLocal);
            Assert.Equal(GhostTransformConstraintKind.CopyPosition, specs[3].kind);
            Assert.Equal("WheelMesh", specs[3].moverName);
            Assert.Equal("WheelPivotFollower", specs[3].targetName);
            Assert.False(specs[3].isLocal);
            // ReStock reads CONSTRAINLOOKFX inside its own module with its own look-at rule.
            Assert.Equal(GhostTransformConstraintKind.LookAtSelfUp, specs[4].kind);
            Assert.False(specs[4].allMovers);
        }

        [Fact]
        public void IncompleteAndUnknownNodes_AreDropped()
        {
            var part = new ConfigNode("PART");
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", "ModuleRestockConstraints");
            AddConstraint(module, "LOOKATCONSTRAINT", "rotatorsName", "a", null);
            AddConstraint(module, "LOOKATCONSTRAINT", "rotatorsName", null, "b");
            // COPYPOSITION names its mover moversName; rotatorsName is not read there.
            AddConstraint(module, "COPYPOSITIONCONSTRAINT", "rotatorsName", "c", "d");
            AddConstraint(module, "AIMCONSTRAINT", "rotatorsName", "e", "f");
            ConfigNode other = part.AddNode("MODULE");
            other.AddValue("name", "ModuleWheelBase");
            AddConstraint(other, "LOOKATCONSTRAINT", "rotatorsName", "g", "h");

            Assert.Empty(GhostVisualBuilder.ParseTransformConstraints(part));
            Assert.Empty(GhostVisualBuilder.ParseTransformConstraints(null));
        }

        [Fact]
        public void StockLookAtModule_ReadsExactlyTheStockPairs_InModuleOrderWithReStock()
        {
            var part = new ConfigNode("PART");
            ConfigNode stock = part.AddNode("MODULE");
            stock.AddValue("name", "FXModuleLookAtConstraint");
            AddConstraint(stock, "CONSTRAINLOOKFX", "rotatorsName", "pistonA", "pistonTargetA");
            AddConstraint(stock, "CONSTRAINLOOKFX", "rotatorsName", null, "pistonTargetB");
            // Stock's module reads only CONSTRAINLOOKFX; a ReStock node name inside it is ignored.
            AddConstraint(stock, "LOOKATCONSTRAINT", "rotatorsName", "x", "y");

            List<GhostVisualBuilder.TransformConstraintSpec> stockOnly =
                GhostVisualBuilder.ParseTransformConstraints(part);
            Assert.Single(stockOnly);
            Assert.Equal(GhostTransformConstraintKind.LookAtPartUp, stockOnly[0].kind);
            Assert.True(stockOnly[0].allMovers);
            Assert.Equal("pistonA", stockOnly[0].moverName);
            Assert.Equal("pistonTargetA", stockOnly[0].targetName);

            ConfigNode reStock = part.AddNode("MODULE");
            reStock.AddValue("name", "ModuleRestockConstraints");
            AddConstraint(reStock, "LOOKATCONSTRAINT", "rotatorsName", "fork", "pitchTarget");
            List<GhostVisualBuilder.TransformConstraintSpec> both =
                GhostVisualBuilder.ParseTransformConstraints(part);
            Assert.Equal(2, both.Count);
            Assert.Equal(GhostTransformConstraintKind.LookAtPartUp, both[0].kind);
            Assert.Equal(GhostTransformConstraintKind.LookAtSelfUp, both[1].kind);
            Assert.Equal("fork", both[1].moverName);
        }

        [Fact]
        public void LookDirection_RejectsZeroAndNonFinite()
        {
            Assert.True(GhostPlaybackLogic.IsUsableLookDirection(new Vector3(0f, 0.01f, 0f)));
            Assert.False(GhostPlaybackLogic.IsUsableLookDirection(Vector3.zero));
            Assert.False(GhostPlaybackLogic.IsUsableLookDirection(new Vector3(float.NaN, 0f, 1f)));
            Assert.False(GhostPlaybackLogic.IsUsableLookDirection(new Vector3(float.PositiveInfinity, 0f, 0f)));
        }

        // AirplanePlus kruegerflap: C aims at a point on D, D at one on C (then A and B the same way).
        // A plain chain in dependency order, and an arm that only follows an earlier one, need one pass.
        [Theory]
        [InlineData("0>1,1>0,2>3,3>2", "0,2")]
        [InlineData("1>0", "")]
        [InlineData("0>0", "")]
        [InlineData("", "")]
        public void AimsAtLaterMovers_AreFlaggedForSettling(string hangsUnder, string expected)
        {
            var flagged = new List<int>();
            GhostPlaybackLogic.FlagAimsAtLaterMovers(4,
                (target, mover) => ("," + hangsUnder + ",").Contains("," + target + ">" + mover + ","),
                flagged.Add);
            Assert.Equal(expected, string.Join(",", flagged));
        }

        [Fact]
        public void ApplyConstraints_SkipsNullListsTargetsAndMovers()
        {
            GhostPlaybackLogic.ApplyLookAtConstraints(null);
            GhostPlaybackLogic.ApplyLookAtConstraints(new List<LookAtConstraintGhostInfo>
            {
                null,
                new LookAtConstraintGhostInfo { kind = GhostTransformConstraintKind.CopyRotation },
                new LookAtConstraintGhostInfo { kind = GhostTransformConstraintKind.LookAtSelfUp, movers = null },
            });
        }
    }
}
