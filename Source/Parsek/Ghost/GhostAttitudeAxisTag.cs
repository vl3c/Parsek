using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The aligned-attitude facts of one ghost, computed once at build time from the snapshot
    /// parts and their prefabs (<c>GhostVisualBuilder.AttachAttitudeAxisTag</c>) and read by the
    /// flight positioner through <c>GhostAttitudeSeams</c>' per-ghost cache. Holds data only;
    /// no Unity message methods, so it costs nothing per frame.
    /// </summary>
    internal sealed class GhostAttitudeAxisTag : MonoBehaviour
    {
        internal bool controllable;
        internal GhostNoseAxisSource source;
        internal Vector3 noseLocal;
        internal Quaternion alignedFrameRotation;
        /// <summary>The persistent id of the root part, whose axes the ghost's own are (0 unknown).</summary>
        internal uint rootPart;
    }
}
