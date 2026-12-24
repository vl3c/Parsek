using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// A part's ModuleDeployableParts after its first (the two wings of a solar truss beside the
    /// joint that turns them, a radiator beside a panel; todo SECOND-DEPLOYABLE-NOT-RECORDED).
    ///
    /// The FIRST one is the part's: its state is tracked by part pid and its events carry module
    /// index 0 (<see cref="PartStatePoller.PollDeployables"/>). Each LATER one that names a clip is
    /// tracked as a module of the ModuleAnimateGeneric family, by its own module index, and moves
    /// a clip of its own on the ghost (<c>GhostVisualBuilder.JoinFurtherDeployables</c>). The two
    /// never collide: a later module's index is above 0. The recorders, the seeds, the promotion
    /// facts, the ghost builder and the part parity sweep all ask <see cref="Next"/>.
    /// A later one's break is not recorded: its panel keeps the pose it had.
    /// </summary>
    internal static class FurtherDeployables
    {
        /// <summary>
        /// The module index of the part's next further deployable after <paramref name="previous"/>
        /// (-1 to start), or -1. A robot arm scanner has a family of its own, and one with no clip
        /// or a placeholder one only tracks.
        /// </summary>
        internal static int Next(Part p, int previous, out ModuleDeployablePart module)
        {
            module = null;
            if (p == null || p.Modules == null) return -1;
            bool afterFirst = previous >= 0;
            for (int m = previous + 1; m < p.Modules.Count; m++)
            {
                var deployable = p.Modules[m] as ModuleDeployablePart;
                if (deployable == null) continue;
                if (!afterFirst)
                {
                    afterFirst = true;
                    continue;
                }
                if (string.Equals(deployable.moduleName, "ModuleRobotArmScanner", StringComparison.Ordinal)
                    || PartStateSeeder.DeployableHasNoPoseAnimation(deployable.animationName)
                    || FlightRecorder.IsPlaceholderClip(deployable.animationName)) continue;
                module = deployable;
                return m;
            }
            return -1;
        }

        /// <summary>Pure: whether the module stands at an end of its clip, and which. Moving and
        /// broken are no opinion.</summary>
        internal static bool TryReadEnd(ModuleDeployablePart.DeployState state, out bool extended)
        {
            extended = state == ModuleDeployablePart.DeployState.EXTENDED;
            return extended || state == ModuleDeployablePart.DeployState.RETRACTED;
        }

        /// <summary>
        /// The saved states of a snapshot part with two or more deployables, by module index; null for
        /// fewer than two.
        /// A saved part names no clips, so one without a clip is listed too, and the ghost reads only
        /// those it built.
        /// </summary>
        internal static List<KeyValuePair<int, bool>> ReadSaved(ConfigNode[] modules)
        {
            var states = new List<KeyValuePair<int, bool>>();
            int count = 0;
            for (int i = 0; modules != null && i < modules.Length; i++)
            {
                string saved = SavedState(modules[i]);
                if (saved == null) continue;
                count++;
                if (Enum.TryParse(saved.Trim(), true, out ModuleDeployablePart.DeployState state)
                    && TryReadEnd(state, out bool extended))
                    states.Add(new KeyValuePair<int, bool>(i, extended));
            }
            return count < 2 ? null : states;
        }

        /// <summary>The saved <c>deployState</c> of a stock deployable (any subclass, known by the key);
        /// null for every other module, a covered mod module that uses the same key included.</summary>
        internal static string SavedState(ConfigNode module)
        {
            string state = module?.GetValue("deployState");
            return string.IsNullOrEmpty(state) || module.GetValue("name") == "ModuleRobotArmScanner"
                || ModPartModuleTable.Covers(module.GetValue("name")) ? null : state;
        }
    }
}
