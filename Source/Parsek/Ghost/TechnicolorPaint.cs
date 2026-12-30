using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace Parsek
{
    /// <summary>One colour of Technicolor's palette, with the mod's values for what its config leaves out.</summary>
    internal sealed class TechnicolorSwatch
    {
        internal string Name = "default";
        internal Color Colour = Color.white;
        internal float Metalness;
        internal float Smoothness = 0.2f;
        internal float MetalBlend = 1f;
        internal float SmoothBlend = 1f;
    }

    /// <summary>One paint zone of a part with the two colours it wears.</summary>
    internal sealed class TechnicolorZone
    {
        internal string Name;

        /// <summary>The names of the meshes the zone paints; empty for every mesh of the part.</summary>
        internal HashSet<string> Meshes;

        internal TechnicolorSwatch Primary;
        internal TechnicolorSwatch Secondary;

        internal string Look => Primary.Name + "/" + Secondary.Name;
    }

    /// <summary>
    /// The colours and zones an install defines, read from its configs as Technicolor 1.3 reads them
    /// (<c>SwatchLibrary</c>, <c>ZoneLibrary</c>, <c>ParsedMultiColor</c>), its faults included: a ghost must show
    /// what the real part shows, not what a pack's author meant.
    /// </summary>
    internal sealed class TechnicolorLibrary
    {
        internal const string SwatchesNode = "TECHNICOLOR_SWATCHES";
        internal const string ZonesNode = "TECHNICOLOR_ZONES";

        private readonly Dictionary<string, TechnicolorSwatch> swatches
            = new Dictionary<string, TechnicolorSwatch>(StringComparer.Ordinal);
        private readonly Dictionary<string, KeyValuePair<string, string>> zones
            = new Dictionary<string, KeyValuePair<string, string>>(StringComparer.Ordinal);
        private readonly TechnicolorSwatch plain = new TechnicolorSwatch();

        internal TechnicolorLibrary(IEnumerable<ConfigNode> swatchNodes, IEnumerable<ConfigNode> zoneNodes)
        {
            swatches[plain.Name] = plain;
            foreach (ConfigNode list in swatchNodes)
                foreach (ConfigNode node in list.GetNodes("PRESET_SWATCH"))
                {
                    // The mod drops a colour whose text it cannot read.
                    if (!TryParseColour(node.GetValue("Color"), out Color colour)) continue;
                    var swatch = new TechnicolorSwatch { Colour = colour };
                    swatch.Name = node.GetValue("Name") ?? swatch.Name;
                    swatch.Metalness = Number(node, "Metalness", swatch.Metalness);
                    swatch.Smoothness = Number(node, "Smoothness", swatch.Smoothness);
                    swatch.MetalBlend = Number(node, "MetalBlend", swatch.MetalBlend);
                    swatch.SmoothBlend = Number(node, "SmoothBlend", swatch.SmoothBlend);
                    if (!swatches.ContainsKey(swatch.Name)) swatches[swatch.Name] = swatch;
                }
            foreach (ConfigNode list in zoneNodes)
                foreach (ConfigNode node in list.GetNodes("EDITOR_COLOR_ZONE"))
                {
                    string name = node.GetValue("Name") ?? plain.Name;
                    // The mod reads these two keys. Its own zone file writes them without "Name" at the end, so
                    // a zone's default is the plain white there.
                    if (name.Length > 0)
                        zones[name] = new KeyValuePair<string, string>(
                            node.GetValue("DefaultPrimarySwatchName"), node.GetValue("DefaultSecondarySwatchName"));
                }
        }

        internal bool HasSwatch(string name) => !string.IsNullOrEmpty(name) && swatches.ContainsKey(name);

        internal bool HasZone(string name) => !string.IsNullOrEmpty(name) && zones.ContainsKey(name);

        /// <summary>A colour by its name, the plain white for one the install does not have.</summary>
        internal TechnicolorSwatch Swatch(string name) => HasSwatch(name) ? swatches[name] : plain;

        /// <summary>The colour a part's config gives a zone, the zone's own default for one the install does
        /// not have.</summary>
        internal TechnicolorSwatch DefaultSwatch(string named, string zone, bool secondary)
        {
            if (HasSwatch(named)) return swatches[named];
            if (!HasZone(zone)) return plain;
            return Swatch(secondary ? zones[zone].Value : zones[zone].Key);
        }

        private static float Number(ConfigNode node, string key, float otherwise)
            => TryFloat(node.GetValue(key), out float value) ? value : otherwise;

        private static bool TryFloat(string text, out float value)
            => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        private static bool TryInt(string text, out int value)
            => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        /// <summary>
        /// A colour's text as <c>ParsedMultiColor.Parse</c> reads it. The FIRST number decides: one with a point,
        /// 0 to 1, makes it fractions, a whole one 0 to 255. A part that does not parse, a <c>#hex</c> text (the
        /// mod drops its result) and an unknown name leave magenta. False for a text the mod throws on.
        /// </summary>
        internal static bool TryParseColour(string text, out Color colour)
        {
            colour = Color.magenta;
            if (string.IsNullOrEmpty(text)) return false;
            if (text[0] == '#') return true;
            string[] parts = text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return false;
            for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim();
            bool counted = parts.Length == 3 || parts.Length == 4;
            bool fractions = counted && parts[0].IndexOf('.') >= 0 && TryFloat(parts[0], out float f) && f >= 0f && f <= 1f;
            if (fractions || (counted && TryInt(parts[0], out int whole) && whole >= 0 && whole <= 255))
            {
                for (int i = 0; i < parts.Length; i++)
                    if (fractions && TryFloat(parts[i], out float part)) colour[i] = part;
                    else if (!fractions && TryInt(parts[i], out int n)) colour[i] = n / 255f;
                if (parts.Length == 3) colour.a = 1f;
            }
            else if (parts.Length == 1)
            {
                PropertyInfo named = NamedColour(typeof(Color), text) ?? NamedColour(typeof(XKCDColors), text);
                if (named != null) colour = (Color)named.GetValue(null, null);
            }
            return true;
        }

        private static PropertyInfo NamedColour(Type palette, string name)
        {
            PropertyInfo found = palette.GetProperty(name, BindingFlags.Static | BindingFlags.Public);
            return found != null && found.PropertyType == typeof(Color) ? found : null;
        }
    }

    /// <summary>
    /// The paint of Technicolor (in the mod Resurfaced, used by ReStockPBR) on a ghost, todo
    /// TECHNICOLOR-PAINT-ON-REPLAYS. A real part's <c>ModuleTechnicolor</c> writes two colours per zone into the
    /// property block of each mesh, every frame. A ghost has no module, so the values go on its materials: on a
    /// copy that every ghost with that look shares, or on the material itself where it belongs to this ghost.
    /// All of it is read from the ship's saved part and the install's configs; nothing calls the mod. Read from
    /// the source of 1.3.
    /// </summary>
    internal sealed class TechnicolorPaint
    {
        internal const string ModuleName = "ModuleTechnicolor";
        internal const string ConfigZoneNode = "COLORZONE";
        internal const string SavedZoneNode = "COLORZONE_DATA";

        /// <summary>The mod's class a saved zone is written from; the three keys are its members.</summary>
        internal const string SavedZoneType = "Technicolor.PartZoneData";
        internal const string SavedNameKey = "Name";
        internal const string PrimaryKey = "PrimarySwatch";
        internal const string SecondaryKey = "SecondarySwatch";
        internal const string FairingNode = "FAIRING_TEXTURES";

        /// <summary>The zone the panels of a stock fairing are painted in.</summary>
        internal const string FairingZone = "shrouds";
        internal const string FairingEditorShader = "Resurfaced/Fairing Editor (TC)";
        internal const string FairingShader = "Resurfaced/Fairing (TC)";

        private const string DefaultZone = "main";
        private const string FirstColour = "_TC1", SecondColour = "_TC2", ColourSuffix = "Color";

        // The configs do not change while the game runs, and the mod reads them once too.
        private static TechnicolorLibrary library;

        private readonly List<TechnicolorZone> zones;
        private readonly ConfigNode fairing;

        /// <summary>The two colours of every zone.</summary>
        internal string LookKey { get; }

        private TechnicolorPaint(List<TechnicolorZone> zones, ConfigNode fairing)
        {
            this.zones = zones;
            this.fairing = fairing;
            LookKey = KeyOf(zones);
        }

        /// <summary>The paint of a part, or null when the mod does not paint it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static TechnicolorPaint For(Part prefab, ConfigNode partNode)
        {
            if (prefab == null || prefab.Modules == null || !prefab.Modules.Contains(ModuleName)) return null;
            ConfigNode config = GhostPartScale.FindModule(prefab.partInfo?.partConfig, ModuleName);
            if (config == null) return null;
            return new TechnicolorPaint(
                Zones(config, ProceduralPartShape.SavedModule(partNode, ModuleName, 0), Library()),
                config.GetNode(FairingNode));
        }

        /// <summary>What the running install defines.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static TechnicolorLibrary Library()
            => library ?? (library = new TechnicolorLibrary(
                GameDatabase.Instance.GetConfigNodes(TechnicolorLibrary.SwatchesNode),
                GameDatabase.Instance.GetConfigNodes(TechnicolorLibrary.ZonesNode)));

        // ----- pure rules -----

        /// <summary>
        /// The zones of a part in the order the mod paints them. The part's config names them, their meshes and
        /// their first colours; the ship saves the chosen ones. A zone the ship has not saved (recorded before the
        /// mod was installed) wears the config's colours; a zone the install does not define is left out, and a
        /// part without any gets one zone over all its meshes.
        /// </summary>
        internal static List<TechnicolorZone> Zones(ConfigNode config, ConfigNode saved, TechnicolorLibrary library)
        {
            var zones = new List<TechnicolorZone>();
            foreach (ConfigNode node in config.GetNodes(ConfigZoneNode))
            {
                string name = node.GetValue("name");
                if (!library.HasZone(name)) continue;
                var zone = new TechnicolorZone
                {
                    Name = name, Meshes = new HashSet<string>(node.GetValues("transform"), StringComparer.Ordinal),
                    Primary = library.DefaultSwatch(node.GetValue("swatchPrimary"), name, secondary: false),
                    Secondary = library.DefaultSwatch(node.GetValue("swatchSecondary"), name, secondary: true),
                };
                // Of two zones of one name the later stands, at the earlier one's place.
                int at = zones.FindIndex(z => z.Name == name);
                if (at >= 0) zones[at] = zone;
                else zones.Add(zone);
            }
            if (zones.Count == 0)
                zones.Add(new TechnicolorZone
                {
                    Name = DefaultZone, Meshes = new HashSet<string>(StringComparer.Ordinal),
                    Primary = library.DefaultSwatch(null, DefaultZone, secondary: false),
                    Secondary = library.DefaultSwatch(null, DefaultZone, secondary: true),
                });
            foreach (TechnicolorZone zone in zones)
            {
                ConfigNode chosen = SavedZone(saved, zone.Name);
                if (chosen == null) continue;
                zone.Primary = library.Swatch(chosen.GetValue(PrimaryKey));
                zone.Secondary = library.Swatch(chosen.GetValue(SecondaryKey));
            }
            return zones;
        }

        /// <summary>A zone's node in a part's saved module, null when it has none.</summary>
        internal static ConfigNode SavedZone(ConfigNode saved, string zone)
        {
            if (saved != null)
                foreach (ConfigNode node in saved.GetNodes(SavedZoneNode))
                    if (node.GetValue(SavedNameKey) == zone) return node;
            return null;
        }

        /// <summary>The zone whose colours a mesh shows: the last one that paints it, as each writes over the
        /// one before. Null when none does.</summary>
        internal static TechnicolorZone ZoneOf(IList<TechnicolorZone> zones, string mesh)
        {
            for (int i = zones.Count - 1; i >= 0; i--)
                if (zones[i].Meshes.Count == 0 || zones[i].Meshes.Contains(mesh)) return zones[i];
            return null;
        }

        /// <summary>One text for the colours of all zones: <c>tc;main=white/black;details=red/red</c>.</summary>
        internal static string KeyOf(IList<TechnicolorZone> zones)
        {
            var key = new StringBuilder("tc");
            foreach (TechnicolorZone zone in zones) key.Append(';').Append(zone.Name).Append('=').Append(zone.Look);
            return key.ToString();
        }

        // ----- on the ghost -----

        /// <summary>
        /// Paints a finished ghost part: every mesh of a zone whose material has the mod's colours. Goes after
        /// everything that picks or changes a material (B9PartSwitch and variant rules make copies of their own)
        /// and before lamps and glow take copies. False when it reached no mesh.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal bool Apply(Transform ghostPart, string partName, uint persistentId)
        {
            GhostAssetOwner owner = GhostAssetOwner.FindFor(ghostPart);
            var ownPainted = new Dictionary<Material, string>();
            int meshes = 0, shared = 0, own = 0;
            foreach (Renderer renderer in ghostPart.GetComponentsInChildren<Renderer>(true))
            {
                TechnicolorZone zone = ZoneOf(zones, renderer.transform.name);
                if (zone == null) continue;
                Material[] slots = renderer.sharedMaterials;
                bool painted = false;
                for (int i = 0; i < slots.Length; i++)
                {
                    Material material = slots[i];
                    if (!TakesPaint(material)) continue;
                    painted = true;
                    if (owner == null || !owner.Holds(material))
                    {
                        slots[i] = GhostPaintStore.SharedCopy(material, zone.Look, ghostPart, m => Write(m, zone));
                        shared++;
                        continue;
                    }
                    // This ghost's own. Two zones may still draw one such material.
                    if (ownPainted.TryGetValue(material, out string look) && look != zone.Look)
                        slots[i] = material = owner.Copy(material);
                    ownPainted[material] = zone.Look;
                    Write(material, zone);
                    own++;
                }
                if (!painted) continue;
                renderer.sharedMaterials = slots;
                meshes++;
            }
            ParsekLog.VerboseRateLimited("GhostVisual", "technicolor-" + partName,
                $"  TechnicolorPaint part='{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)} " +
                $"look={LookKey} meshes={meshes.ToString(CultureInfo.InvariantCulture)} " +
                $"shared={shared.ToString(CultureInfo.InvariantCulture)} own={own.ToString(CultureInfo.InvariantCulture)} " +
                $"kept={GhostPaintStore.CopyCount.ToString(CultureInfo.InvariantCulture)}", 60.0);
            return meshes > 0;
        }

        /// <summary>
        /// The material of a stock fairing's panels, which the mod replaces with its own when the flight starts
        /// (<c>ModuleTechnicolor.CreateFairingMaterials</c>): its fairing shader, the pictures of the part's config,
        /// the colours of the zone <see cref="FairingZone"/>. Null when the shader is missing: the panels then keep
        /// the stock look.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal Material NewPanelMaterial(bool cone)
        {
            // Shabby answers this call for the shaders it has loaded.
            Shader editor = Shader.Find(FairingEditorShader), flight = Shader.Find(FairingShader);
            if (editor == null || flight == null) return null;
            var material = new Material(editor);
            if (!cone) material.SetColor("_Color", Color.white);
            string prefix = cone ? "Cap" : "Fairing";
            SetPicture(material, "_MainTex", prefix + "AlbedoTexture");
            SetPicture(material, "_MetalMap", prefix + "MetalTexture");
            SetPicture(material, "_BumpMap", prefix + "NormalTexture");
            SetPicture(material, "_TeamColorMap", prefix + "TCTexture");
            material.shader = flight;
            // Without that zone in the part's config the mod stops before it paints the panels.
            TechnicolorZone zone = zones.Find(z => z.Name == FairingZone);
            if (zone != null) Write(material, zone);
            return material;
        }

        private void SetPicture(Material material, string property, string key)
        {
            string url = fairing?.GetValue(key);
            if (!string.IsNullOrEmpty(url)) material.SetTexture(property, GameDatabase.Instance.GetTexture(url, false));
        }

        private static bool TakesPaint(Material material)
            => material != null && material.HasProperty(FirstColour + ColourSuffix);

        private static void Write(Material material, TechnicolorZone zone)
        {
            Write(material, FirstColour, zone.Primary);
            Write(material, SecondColour, zone.Secondary);
        }

        private static void Write(Material material, string prefix, TechnicolorSwatch swatch)
        {
            material.SetColor(prefix + ColourSuffix, swatch.Colour);
            material.SetFloat(prefix + "Metalness", swatch.Metalness);
            material.SetFloat(prefix + "Smoothness", swatch.Smoothness);
            material.SetFloat(prefix + "SmoothBlend", swatch.SmoothBlend);
            material.SetFloat(prefix + "MetalBlend", swatch.MetalBlend);
        }
    }
}
