using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What a scenery copy of the space center keeps (design 7.3): shapes to see and to stand on. An
    /// allow list by type name, so a behaviour nobody here knows, an expansion's or another mod's, is
    /// taken off, never kept: a kept one would answer clicks, take damage, or register a second building
    /// under a stock building's id.
    /// </summary>
    internal static class SceneryStripPolicy
    {
        private static readonly HashSet<string> Seen = new HashSet<string>(StringComparer.Ordinal)
        {
            "Transform", "MeshFilter", "MeshRenderer", "SkinnedMeshRenderer", "LODGroup",
        };

        private static readonly HashSet<string> Solid = new HashSet<string>(StringComparer.Ordinal)
        {
            "BoxCollider", "MeshCollider", "SphereCollider", "CapsuleCollider",
        };

        /// <summary>Trigger colliders go: stock reads "is at the KSC" from some of them.</summary>
        internal static bool Keeps(string typeName, bool isTrigger)
            => typeName != null && (Seen.Contains(typeName) || (!isTrigger && Solid.Contains(typeName)));
    }
}
