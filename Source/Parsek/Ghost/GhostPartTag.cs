using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The part a ghost's <c>ghost_part_*</c> object stands for, by its runtime (dot-form) name:
    /// a ghost has no <c>Part</c>, and what an installed mod draws on a mesh can depend on which
    /// part it is.
    /// </summary>
    internal sealed class GhostPartTag : MonoBehaviour
    {
        /// <summary>The name of the part a ghost kerbal holds in front of him: drawn with the ghost, none of its parts.</summary>
        internal const string HeldPartObjectName = "ghost_held_part";

        internal string partName;
    }
}
