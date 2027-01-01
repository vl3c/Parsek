using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>The cargo bay a recorded part had: which end of its clip is shut, and the clip's module.</summary>
    internal sealed class RecordedCargoBay
    {
        internal float closedPosition;
        internal int deployModuleIndex;
    }

    internal static partial class GhostVisualBuilder
    {
        /// <summary>Ferram Aerospace Research gives every part this module and takes ModuleCargoBay away.</summary>
        internal const string FerramGeometryModuleName = "GeometryPartModule";

        /// <summary>
        /// The bay whose events a recording holds. A bay's events say open and shut, a lone animation's say
        /// which end the clip is at, and a Mk2 or Mk3 bay is shut at the clip's far end, so the ghost must go by
        /// what the part had when it was recorded. Ferram takes ModuleCargoBay off every part: a flight
        /// from before it reads the bay from the part's own file, and a flight made with it has none.
        /// </summary>
        internal static RecordedCargoBay ResolveRecordedCargoBay(Part prefab, ConfigNode partNode)
        {
            if (prefab == null) return null;
            ModuleCargoBay own = prefab.FindModuleImplementing<ModuleCargoBay>();
            if (own != null)
                return RecordedWithFerram(partNode) ? null
                    : new RecordedCargoBay
                    {
                        closedPosition = own.closedPosition,
                        deployModuleIndex = FlightRecorder.BayDoorIndex(prefab, own)
                    };
            if (FindModuleNode(partNode, nameof(ModuleCargoBay)) == null || CollectSeveralDeployModules(prefab) != null)
                return null;
            return ReadCargoBay(PristinePartFxResolver.GetForPart(
                prefab.partInfo?.name, prefab.partInfo?.configFileFullName).CargoBayNode);
        }

        /// <summary>Pure: the part was saved in a game with Ferram, so its bay had no ModuleCargoBay.</summary>
        internal static bool RecordedWithFerram(ConfigNode partNode)
            => FindModuleNode(partNode, FerramGeometryModuleName) != null
               && FindModuleNode(partNode, nameof(ModuleCargoBay)) == null;

        /// <summary>Pure: the modules with the bay's clip as a plain animation.</summary>
        internal static List<DeployClipModule> WithoutCargoBay(List<DeployClipModule> modules)
            => modules?.ConvertAll(m =>
            {
                m.cargoBay = false;
                return m;
            });

        /// <summary>Pure: a bay from its config node, with stock's defaults of 0; null without one.</summary>
        internal static RecordedCargoBay ReadCargoBay(ConfigNode config)
        {
            if (config == null) return null;
            float.TryParse(config.GetValue("closedPosition"), NumberStyles.Float, CultureInfo.InvariantCulture, out float closed);
            int.TryParse(config.GetValue("DeployModuleIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index);
            return new RecordedCargoBay { closedPosition = closed, deployModuleIndex = index };
        }
    }
}
