using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Mod parts whose lights are an animation clip (stock <c>ModuleAnimateGeneric</c>). The
    /// recorder writes such a clip as DeployableExtended / DeployableRetracted, like a part that
    /// unfolds, and the replay needs it that way; but switching lights is cosmetic, so it keeps no
    /// idle visit and claims no ship (flight recorder design 5.4 rule 5 and 12.6, "Does NOT
    /// trigger ghosting").
    ///
    /// <para>By part name, never by "has a clip": an entry is a part whose clip was read from its
    /// model file and moves no transform. Station Science 2.6.2.1: <c>lab_lights</c>,
    /// <c>cyclotron_lights</c>, <c>zoo_lights</c> and <c>spectro_lights</c> hold curves of
    /// <c>_EmissiveColor</c> only.</para>
    /// </summary>
    internal static class LightOnlyClips
    {
        private const string ClipModule = "ModuleAnimateGeneric";

        private static readonly HashSet<string> Parts = new HashSet<string>(StringComparer.Ordinal)
        {
            "StnSciLab", "StnSciCyclo", "StnSciZoo", "StnSciSpectro",
        };

        /// <summary>
        /// Pure: true when <paramref name="evt"/> is the light clip of a listed part. The clip is the
        /// part's FIRST <c>ModuleAnimateGeneric</c> (the one the mod drives), read from
        /// <paramref name="owner"/>'s snapshots by part pid, then by part name; any other module of
        /// the part, or a part no snapshot shows, is not the light.
        /// </summary>
        internal static bool IsLightEvent(PartEvent evt, Recording owner)
        {
            if (evt.eventType != PartEventType.DeployableExtended
                && evt.eventType != PartEventType.DeployableRetracted)
                return false;
            if (owner == null || string.IsNullOrEmpty(evt.partName) || !Parts.Contains(evt.partName))
                return false;
            ConfigNode part = FindPart(owner.GhostVisualSnapshot, evt) ?? FindPart(owner.VesselSnapshot, evt);
            return part != null && FirstClipIndex(part) == evt.moduleIndex;
        }

        private static ConfigNode FindPart(ConfigNode vesselSnapshot, PartEvent evt)
        {
            ConfigNode[] parts = vesselSnapshot?.GetNodes("PART");
            if (parts == null)
                return null;
            ConfigNode byName = null;
            for (int i = 0; i < parts.Length; i++)
            {
                ConfigNode part = parts[i];
                if (part == null || !string.Equals(part.GetValue("name"), evt.partName, StringComparison.Ordinal))
                    continue;
                if (uint.TryParse(part.GetValue("persistentId"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out uint pid)
                    && pid == evt.partPersistentId)
                    return part;
                byName = byName ?? part;
            }
            return byName;
        }

        private static int FirstClipIndex(ConfigNode part)
        {
            ConfigNode[] modules = part.GetNodes("MODULE");
            for (int i = 0; i < modules.Length; i++)
                if (string.Equals(modules[i]?.GetValue("name"), ClipModule, StringComparison.Ordinal))
                    return i;
            return -1;
        }
    }
}
