using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>Reads the part textures once, at the first main menu: every part is loaded by then, and
    /// the mod unloads nothing before the first flight or Space Center.</summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class EmptiedPartTexturesAddon : MonoBehaviour
    {
        private void Awake()
        {
            EmptiedPartTextures.ReadIfUnloaderLoaded();
        }
    }

    /// <summary>
    /// Kerbal OverEngineering unloads the textures of stock parts that are on no ship: it empties the
    /// slot on the part prefab's material and fills it again when somebody asks the game database for the
    /// texture (its <c>StockDormantPartTextures</c>, 0.18.5). Stock asks when it loads a part. A ghost
    /// takes the prefab's materials and asks for nothing, so it has to ask first, before any material is
    /// taken or copied: a copy made while the slot is empty never gets the texture
    /// (todo KOE-STRIPS-GHOST-PART-TEXTURES).
    /// An emptied slot does not say what was in it, so the names are read while everything is loaded.
    /// Without the mod nothing is read and a ghost build pays one null check for each part.
    /// </summary>
    internal static class EmptiedPartTextures
    {
        internal const string Tag = "PartTextures";

        /// <summary>The DLL in GameData, and the one with the unloader it loads from its own cache.</summary>
        internal static readonly string[] UnloaderAssemblies = { "0_KOE.RuntimeRouter", "KOE.StockTextureResidency" };

        /// <summary>One texture slot of a material on a part prefab, and the texture that belongs there.</summary>
        internal struct Slot
        {
            internal Material material;
            internal int property;
            internal string url;
        }

        private static Dictionary<Part, Slot[]> slotsByPrefab;

        internal static bool IsUnloaderLoaded() => LoadedMods.IsLoaded(UnloaderAssemblies);

        internal static void ReadIfUnloaderLoaded()
        {
            if (!IsUnloaderLoaded())
            {
                ParsekLog.Verbose(Tag, "No mod that unloads part textures is loaded; nothing read");
                return;
            }
            Read();
        }

        /// <summary>Notes which game database texture is in which slot of every part prefab.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Read()
        {
            var urls = new Dictionary<Texture, string>();
            foreach (GameDatabase.TextureInfo info in AllTextures())
                if (info != null && info.texture != null) urls[info.texture] = info.name;

            var read = new Dictionary<Part, Slot[]>();
            var properties = new List<int>();
            int slotCount = 0;
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                Part prefab = ap?.partPrefab;
                if (prefab == null) continue;
                var slots = new List<Slot>();
                var seen = new HashSet<Material>();
                foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
                    foreach (Material material in renderer.sharedMaterials)
                    {
                        if (material == null || !seen.Add(material)) continue;
                        material.GetTexturePropertyNameIDs(properties);
                        foreach (int property in properties)
                        {
                            Texture texture = material.GetTexture(property);
                            if (texture != null && urls.TryGetValue(texture, out string url))
                                slots.Add(new Slot { material = material, property = property, url = url });
                        }
                    }
                if (slots.Count == 0) continue;
                read[prefab] = slots.ToArray();
                slotCount += slots.Count;
            }
            slotsByPrefab = read;
            ParsekLog.Info(Tag, $"Part textures read: parts={read.Count} slots={slotCount}");
        }

        /// <summary>Every texture of the game database. Its field is read by name: the tests that walk the
        /// compiled code cannot resolve a field of GameDatabase against the reference DLLs of CI, and the
        /// stock methods that list textures want a folder.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<GameDatabase.TextureInfo> AllTextures()
        {
            var all = typeof(GameDatabase).GetField("databaseTexture")?.GetValue(GameDatabase.Instance)
                as List<GameDatabase.TextureInfo>;
            if (all != null) return all;
            ParsekLog.Warn(Tag, "The game database's texture list was not found; unloaded part textures stay unloaded on ghosts");
            return new List<GameDatabase.TextureInfo>();
        }

        internal static void Forget() => slotsByPrefab = null;

        /// <summary>The slots read for a prefab, or null.</summary>
        internal static Slot[] SlotsOf(Part prefab)
            => slotsByPrefab != null && slotsByPrefab.TryGetValue(prefab, out Slot[] slots) ? slots : null;

        /// <summary>Has the prefab's emptied textures loaded again. Call before its materials are read.</summary>
        internal static void AskFor(Part prefab, string partName)
        {
            if (slotsByPrefab == null) return;
            Slot[] slots = SlotsOf(prefab);
            if (slots != null) AskFor(slots, partName);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AskFor(Slot[] slots, string partName)
        {
            int asked = AskForEmptied(slots.Length, i => IsEmpty(slots[i]), i => slots[i].url,
                url => GameDatabase.Instance.GetTextureInfo(url), partName, out int left);
            if (asked == 0) return;
            if (left > 0)
                ParsekLog.WarnRateLimited(Tag, "still-empty-" + partName,
                    $"Unloaded textures of part '{partName}': asked for {asked}, {left} slots stay empty; its ghost lacks that paint", 60.0);
            else
                ParsekLog.VerboseRateLimited(Tag, "asked-" + partName,
                    $"Unloaded textures of part '{partName}' loaded again for its ghost: {asked}", 60.0);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsEmpty(Slot slot)
            => slot.material != null && slot.material.GetTexture(slot.property) == null;

        /// <summary>
        /// Asks once for the texture of every empty slot. One answer fills every slot of that texture, so
        /// each slot is looked at when its turn comes. <paramref name="left"/> counts the slots still
        /// empty afterwards. A request that throws (the mod's own code runs in it) costs that texture only.
        /// </summary>
        internal static int AskForEmptied(int slotCount, Func<int, bool> isEmpty, Func<int, string> urlOf,
            Action<string> ask, string partName, out int left)
        {
            HashSet<string> asked = null;
            for (int i = 0; i < slotCount; i++)
            {
                if (!isEmpty(i)) continue;
                if (asked == null) asked = new HashSet<string>(StringComparer.Ordinal);
                string url = urlOf(i);
                if (!asked.Add(url)) continue;
                try
                {
                    ask(url);
                }
                catch (Exception ex)
                {
                    ParsekLog.WarnRateLimited(Tag, "ask-failed-" + url,
                        $"Loading the unloaded texture '{url}' of part '{partName}' failed: {ex.GetType().Name}: {ex.Message}", 60.0);
                }
            }
            left = 0;
            if (asked == null) return 0;
            for (int i = 0; i < slotCount; i++)
                if (isEmpty(i)) left++;
            return asked.Count;
        }
    }
}
