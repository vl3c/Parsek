using UnityEngine;

namespace Parsek
{
    /// <summary>One kerbal of a ghost as <see cref="GhostKerbalAnimator"/> plays him: his rig, what he holds
    /// and what he does when. Lives and dies with his ghost part.</summary>
    internal sealed class GhostKerbal : MonoBehaviour
    {
        internal GhostKerbalRig rig;
        internal GhostKerbalProps props;
        internal GhostKerbalFlag flag;
        internal KerbalMotionTimeline timeline;
        // What the timeline was built from: other lists, or longer ones, build it anew.
        internal object timelineEvents, timelinePoints;
        internal int timelineEventCount, timelinePointCount;
        internal EvaMotion loggedMotion;

        internal static GhostKerbal[] AllOf(GameObject ghost)
        {
            GhostKerbalRig[] rigs = ghost.GetComponentsInChildren<GhostKerbalRig>(true);
            var kerbals = new GhostKerbal[rigs.Length];
            for (int i = 0; i < rigs.Length; i++)
            {
                GhostKerbal kerbal = rigs[i].GetComponent<GhostKerbal>();
                if (kerbal == null)
                {
                    kerbal = rigs[i].gameObject.AddComponent<GhostKerbal>();
                    kerbal.rig = rigs[i];
                    kerbal.props = new GhostKerbalProps(rigs[i]);
                    kerbal.flag = new GhostKerbalFlag(rigs[i]);
                }
                kerbals[i] = kerbal;
            }
            return kerbals;
        }
    }
}
