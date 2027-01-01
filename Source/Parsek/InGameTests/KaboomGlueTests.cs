using System;
using System.Collections;
using System.Linq;
using System.Reflection;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The glue of the mod Kaboom! (<see cref="JointWeld"/>), which blows a part up and joins what was
    /// on both sides: first two docked ports, then an ordinary part between two others. The ghost is
    /// compared as in <see cref="KonstructionWeldTests"/>.
    /// </summary>
    public class KaboomGlueTests
    {
        private const string ModuleName = "ModuleKaboom";

        private static readonly JointTurnGhostTests.Link[] Ships =
        {
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.CorePart },
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.PortPart, parentNode = "top" },
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.PortPart, docked = true },
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.FarPart, ownNode = "bottom" },
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.CorePart, ownNode = "bottom", parentNode = "top" },
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.FarPart, ownNode = "bottom", parentNode = "top" },
        };

        [InGameTest(Category = "KaboomGlue", Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Kaboom! with its glue on takes two docked ports and then a battery out of a ship; the ghost stands as the ship does before, between and after, and in a loop's next pass")]
        public IEnumerator GluedShipAndItsGhostMatch()
        {
            SkipWithoutKaboom();
            return KonstructionWeldTests.ShipAndGhostMatch(Ships, "glue", 3,
                all => GluePorts(all[1], all[2]), all => Blow(all[3], glued: true));
        }

        internal static void SkipWithoutKaboom()
        {
            if (PartLoader.getPartInfoByName(JointTurnGhostTests.CorePart)?.partPrefab?.Modules.Contains(ModuleName) != true)
                InGameAssert.Skip("Kaboom! is not installed");
        }

        /// <summary>Glues at two docked ports. The rig saves them joined at their docking nodes, as ships
        /// built docked are; a dock made in flight leaves those nodes free, and then both ports go.</summary>
        internal static void GluePorts(Part near, Part far)
        {
            foreach (Part port in new[] { near, far })
                port.FindModuleImplementing<ModuleDockingNode>().referenceNode.attachedPart = null;
            Blow(far, glued: true);
        }

        /// <summary>Presses the mod's own button on the part.</summary>
        internal static void Blow(Part part, bool glued)
        {
            PartModule module = part.Modules.Cast<PartModule>().FirstOrDefault(m => m.moduleName == ModuleName);
            InGameAssert.IsNotNull(module, part.partInfo.name + " has " + ModuleName);
            FieldInfo glue = module.GetType().GetField("isGlued");
            MethodInfo press = module.GetType().GetMethod("KaboomEvent", Type.EmptyTypes);
            InGameAssert.IsTrue(glue != null && press != null, "Kaboom! has isGlued and KaboomEvent");
            glue.SetValue(module, glued);
            press.Invoke(module, null);
        }
    }
}
