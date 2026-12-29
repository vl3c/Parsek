using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The Waterfall plumes in the comparison of a handed-over ghost with a fresh build (todo
    /// SEAM-CHECK-READS-PLUMES-IN-MOTION). By design the two are not alike in the frame after the seam: a plume goes on
    /// where it was and dies down or spools up at its engine's rate, a fresh one starts at the recorded power, and
    /// each draws its flicker from its own row of random numbers. So the running on is checked by itself, and what the
    /// two ghosts show is compared with both plumes at the end of their ramps and on the same random number.
    /// </summary>
    internal static class GhostPlumeSeamCheck
    {
        /// <summary>A frame may move a plume twice (the ended piece's last draw, the next piece's first).</summary>
        private const float RampFrames = 3f;
        private const float ValueTolerance = 1e-3f;

        /// <summary>The ramped engine inputs of a ghost's plumes, before the seam.</summary>
        internal sealed class Inputs
        {
            public GhostWaterfallPlumes plumes;
            public bool running;
            public readonly List<WaterfallPlumeController> controllers = new List<WaterfallPlumeController>();
            public readonly List<float> values = new List<float>();
        }

        internal static Inputs Read(GhostPlaybackState state)
        {
            var inputs = new Inputs { plumes = state?.waterfallPlumes };
            if (inputs.plumes == null) return inputs;
            inputs.running = !inputs.plumes.hidden;
            foreach (WaterfallPlumeSet set in inputs.plumes.sets)
                foreach (WaterfallPlumeController controller in set.controllers)
                {
                    if (controller.plan.input != WaterfallPlumeInput.Throttle
                        && controller.plan.input != WaterfallPlumeInput.EngineOn) continue;
                    inputs.controllers.Add(controller);
                    inputs.values.Add(controller.values[0]);
                }
            return inputs;
        }

        /// <summary>The plumes crossed the seam with the ghost, and none jumped in the seam's frame.</summary>
        internal static void CheckRunsOn(Inputs before, GhostPlaybackState after, float deltaTime, List<string> differences)
        {
            if (!ReferenceEquals(before.plumes, after?.waterfallPlumes))
            {
                differences.Add("the plumes did not cross the seam with the ghost");
                return;
            }
            if (!before.running) return;
            for (int i = 0; i < before.controllers.Count; i++)
            {
                WaterfallControllerPlan plan = before.controllers[i].plan;
                float now = before.controllers[i].values[0], moved = now - before.values[i];
                float rate = moved > 0f ? plan.responseRateUp : plan.responseRateDown;
                if (Math.Abs(moved) <= rate * deltaTime * RampFrames + ValueTolerance) continue;
                differences.Add("a plume jumped at the seam: its " + plan.input + " went from "
                    + before.values[i].ToString("F3", CultureInfo.InvariantCulture) + " to "
                    + now.ToString("F3", CultureInfo.InvariantCulture) + " in one frame");
            }
        }

        /// <summary>No plume of the handed-over ghost stands still while its engine has another power: a flame that is
        /// never updated again would burn on, and settling the plumes for the comparison would hide it.</summary>
        internal static void CheckMoves(Inputs before, string when, List<string> differences)
        {
            if (!before.running) return;
            for (int i = 0; i < before.controllers.Count; i++)
            {
                WaterfallPlumeController controller = before.controllers[i];
                float power = controller.engine != null ? controller.engine.currentPower : 0f;
                if (controller.plan.input == WaterfallPlumeInput.EngineOn) power = power > 0f ? 1f : 0f;
                float left = power - before.values[i], moved = controller.values[0] - before.values[i];
                if (Math.Abs(left) <= ValueTolerance || moved * left > 0f) continue;
                differences.Add(when + ": a plume stands still: its " + controller.plan.input + " stays at "
                    + before.values[i].ToString("F3", CultureInfo.InvariantCulture) + " while the engine has "
                    + power.ToString("F3", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Makes the next update of both ghosts write their plumes at the engines' powers, and gives both the
        /// same random numbers.</summary>
        internal static void Align(GhostPlaybackState x, GhostPlaybackState y)
        {
            GhostPlaybackLogic.SnapWaterfallPlumes(x);
            GhostPlaybackLogic.SnapWaterfallPlumes(y);
            List<WaterfallPlumeSet> xs = x?.waterfallPlumes?.sets, ys = y?.waterfallPlumes?.sets;
            for (int s = 0; xs != null && ys != null && s < xs.Count && s < ys.Count; s++) ys[s].random = xs[s].random;
        }

        internal static void Settle(GhostPlaybackState x, GhostPlaybackState y, string when, List<string> differences)
        {
            // The update shows hidden plumes again, so one that is hidden on one ghost only is named here.
            bool off = x?.waterfallPlumes?.hidden ?? true, otherOff = y?.waterfallPlumes?.hidden ?? true;
            if (off != otherOff) differences.Add(when + ": plumes hidden " + off + " / " + otherOff);
            if (off || otherOff) return;
            // Twice: an input worked out from another one may read what that one had the frame before.
            for (int i = 0; i < 2; i++)
            {
                Align(x, y);
                GhostPlaybackLogic.UpdateWaterfallPlumes(x);
                GhostPlaybackLogic.UpdateWaterfallPlumes(y);
            }
        }

        /// <summary>Nothing of the plume is on the screen.</summary>
        internal static bool IsDark(WaterfallPlumeInstance instance)
            => instance.hidden || (!instance.visible && !instance.plain);

        /// <summary>The objects whose place and size nobody writes or sees, as the plume they carry is dark on both
        /// ghosts: they keep what the last lit frame left. That it is dark is compared.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static HashSet<Transform> DarkOnBoth(GhostPlaybackState x, GhostPlaybackState y)
        {
            var dark = new HashSet<Transform>();
            List<WaterfallPlumeSet> xs = x?.waterfallPlumes?.sets, ys = y?.waterfallPlumes?.sets;
            for (int s = 0; xs != null && ys != null && s < xs.Count && s < ys.Count; s++)
                for (int i = 0; i < xs[s].instances.Count && i < ys[s].instances.Count; i++)
                {
                    WaterfallPlumeInstance a = xs[s].instances[i], b = ys[s].instances[i];
                    if (IsDark(a) && IsDark(b))
                    {
                        if (a.root != null) dark.UnionWith(a.root.GetComponentsInChildren<Transform>(true));
                        continue;
                    }
                    foreach (WaterfallPlumeDrive drive in a.others)
                        if (a.groupHidden[drive.plan.group] && b.groupHidden[drive.plan.group]) dark.Add(drive.transform);
                }
            return dark;
        }
    }
}
