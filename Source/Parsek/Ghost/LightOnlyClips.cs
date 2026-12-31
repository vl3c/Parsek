using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Parts whose lights are an animation clip (stock <c>ModuleAnimateGeneric</c>). The
    /// recorder writes such a clip as DeployableExtended / DeployableRetracted, like a part that
    /// unfolds, and the replay needs it that way; but switching lights is cosmetic, so it keeps no
    /// idle visit and claims no ship (flight recorder design 5.4 rule 5 and 12.6, "Does NOT
    /// trigger ghosting").
    ///
    /// <para>Read from the clip in the part's model
    /// (<see cref="GhostVisualBuilder.ClipOnlyLights"/>), once per clip and game run: it is a light
    /// when playing it moves nothing and changes a glow or a lamp. Whatever cannot be read counts as a
    /// part that unfolds: a part that is not installed, a clip that is not in the model, a clip with
    /// nothing to see.</para>
    ///
    /// <para>A bay that names its lamp clip as its door (<c>DeployModuleIndex</c>; the two octagonal
    /// bays of Lithobrake Exploration Technologies) has the lamp recorded as CargoBayOpened /
    /// CargoBayClosed, and its real doors, the part's second clip, as a deploy.</para>
    /// </summary>
    internal static class LightOnlyClips
    {
        /// <summary>Stands for the clip that a part's cargo bay takes for its door.</summary>
        internal const int BayClip = -1;

        // part name, module index (or BayClip) -> the name of the module whose clip only lights; null
        // when the clip moves something or could not be read.
        private static readonly Dictionary<KeyValuePair<string, int>, string> lampModules =
            new Dictionary<KeyValuePair<string, int>, string>();

        /// <summary>Test seam: stands for the read of the part's model. Null in the game.</summary>
        internal static Func<string, int, string> LampModuleForTesting;

        /// <summary>
        /// True when <paramref name="evt"/> is the switch of a clip that only lights. A deploy event
        /// names its module by index, so <paramref name="owner"/>'s snapshots (by part pid, then by
        /// part name) must show that module there: a part no snapshot shows, or one whose modules stand
        /// in another order, is not the light.
        /// </summary>
        internal static bool IsLightEvent(PartEvent evt, Recording owner)
        {
            if (evt.eventType == PartEventType.CargoBayOpened || evt.eventType == PartEventType.CargoBayClosed)
                return IsLampBay(evt.partName);
            if (evt.eventType != PartEventType.DeployableExtended
                && evt.eventType != PartEventType.DeployableRetracted)
                return false;
            if (owner == null || evt.moduleIndex < 0 || string.IsNullOrEmpty(evt.partName)) return false;
            string module = LampModule(evt.partName, evt.moduleIndex);
            if (module == null) return false;
            ConfigNode part = FindPart(owner.GhostVisualSnapshot, evt) ?? FindPart(owner.VesselSnapshot, evt);
            ConfigNode[] modules = part?.GetNodes("MODULE");
            return modules != null && evt.moduleIndex < modules.Length
                && string.Equals(modules[evt.moduleIndex].GetValue("name"), module, StringComparison.Ordinal);
        }

        /// <summary>The clip that the part's cargo bay takes for its door only lights.</summary>
        internal static bool IsLampBay(string partName)
            => !string.IsNullOrEmpty(partName) && LampModule(partName, BayClip) != null;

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

        private static string LampModule(string partName, int moduleIndex)
        {
            if (LampModuleForTesting != null) return LampModuleForTesting(partName, moduleIndex);
            var key = new KeyValuePair<string, int>(partName, moduleIndex);
            if (lampModules.TryGetValue(key, out string known)) return known;
            try
            {
                if (!TryReadPrefab(partName, moduleIndex, out string module)) return null;
                return lampModules[key] = module;
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"lamp-clip-unread-{partName}",
                    $"Clip of '{partName}' midx={moduleIndex} could not be read ({ex.GetType().Name}); " +
                    "it counts as a part that unfolds", 60.0);
                return null;
            }
        }

        /// <summary>False when the game has no such part (yet), so the answer is not kept.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadPrefab(string partName, int moduleIndex, out string module)
        {
            module = null;
            Part prefab = ReferenceEquals(PartLoader.Instance, null)
                ? null : PartLoader.getPartInfoByName(partName)?.partPrefab;
            if (prefab == null || prefab.Modules == null) return false;
            ModuleAnimateGeneric clip = FindClip(prefab, moduleIndex);
            // A clip that adds seats changes the ship, whatever it looks like.
            if (clip == null || string.IsNullOrEmpty(clip.animationName) || clip.CrewCapacity > 0) return true;
            if (GhostVisualBuilder.ClipOnlyLights(prefab, clip.animationName)) module = clip.moduleName;
            return true;
        }

        /// <summary>The module whose clip an event with this index is about; null when it is another
        /// module's (<see cref="FlightRecorder.SkipsStandaloneAnimateGeneric"/>, the recorder's choice).</summary>
        internal static ModuleAnimateGeneric FindClip(Part prefab, int moduleIndex)
        {
            if (moduleIndex == BayClip)
            {
                int door = FlightRecorder.BayDoorIndex(prefab, prefab.FindModuleImplementing<ModuleCargoBay>());
                return door >= 0 && door < prefab.Modules.Count ? prefab.Modules[door] as ModuleAnimateGeneric : null;
            }
            if (moduleIndex >= prefab.Modules.Count
                || FlightRecorder.SkipsStandaloneAnimateGeneric(prefab, out int bayModuleIndex)
                || moduleIndex == bayModuleIndex) return null;
            // The part's first deployable writes index 0 wherever it stands.
            if (moduleIndex == 0 && prefab.FindModuleImplementing<ModuleDeployablePart>() != null) return null;
            return prefab.Modules[moduleIndex] as ModuleAnimateGeneric;
        }

        internal static void ResetForTesting()
        {
            LampModuleForTesting = null;
            lampModules.Clear();
        }
    }
}
