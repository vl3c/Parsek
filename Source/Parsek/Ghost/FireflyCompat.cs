using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Parsek
{
    /// <summary>One planet's Firefly look, as the material and the command buffer take it.</summary>
    internal sealed class FireflyBodyLook
    {
        internal string name;
        internal float strengthMultiplier = 1f, lengthMultiplier = 1f, opacityMultiplier = 1f, glowMultiplier = 1f;
        internal float wrapOpacityMultiplier = 1f, wrapFresnelModifier = 1f, particleThreshold = 1800f;
        internal float streakProbability, streakThreshold, transitionOffset;
        /// <summary>In <see cref="FireflyBinding.ColorKeys"/> order.</summary>
        internal Color[] colors;
    }

    /// <summary>One of Firefly's particle systems (sparks, two kinds of debris, smoke).</summary>
    internal sealed class FireflyParticleSpec
    {
        internal string name;
        internal GameObject prefab;
        internal Texture mainTexture, emissionTexture;
        internal float offset;
        internal bool halfLength;
        internal Vector2 rate, lifetime, velocity;
    }

    /// <summary>
    /// Reads the player's installed Firefly (1.0.6) by name: its material, its particle prefabs, its
    /// per-planet and per-part looks and its settings. No compile-time reference and nothing copied:
    /// Firefly is GPL 3 with all-rights-reserved textures. Held by the flight scene's
    /// <see cref="GhostAeroFxRenderer"/>, so nothing outlives the scene.
    ///
    /// Firefly's own loaders are scene objects that Unity may have destroyed by the flight scene
    /// while their data is still in use by every real vessel, so they are compared by reference,
    /// never with Unity's null check. The assets they hold are checked with it: Firefly's editor
    /// can unload and reload the bundle under us.
    /// </summary>
    internal sealed class FireflyBinding
    {
        internal const string FlameShaderName = "Firefly/Firefly";

        /// <summary>Firefly's colour keys and the shader globals each one feeds.</summary>
        internal static readonly string[] ColorKeys =
        {
            "glow", "glow_hot", "trail_primary", "trail_secondary", "trail_tertiary", "trail_streak",
            "wrap_layer", "wrap_streak", "shockwave",
        };

        internal static readonly string[] ColorGlobals =
        {
            "_GlowColor", "_HotGlowColor", "_PrimaryColor", "_SecondaryColor", "_TertiaryColor", "_StreakColor",
            "_LayerColor", "_LayerStreakColor", "_ShockwaveColor",
        };

        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static;

        private readonly Assembly assembly;
        private object assetLoader, configManager, modSettings;
        private MethodInfo tryGetBodyConfig;
        private readonly Dictionary<string, FireflyBodyLook> looks =
            new Dictionary<string, FireflyBodyLook>(StringComparer.Ordinal);
        private readonly Dictionary<string, Color?[]> partColors =
            new Dictionary<string, Color?[]>(StringComparer.Ordinal);

        internal Material FlameMaterial { get; private set; }
        internal readonly List<FireflyParticleSpec> particles = new List<FireflyParticleSpec>();
        internal bool EffectsOn { get; private set; } = true;
        internal bool BowshockDisabled { get; private set; }
        internal bool ParticlesDisabled { get; private set; }
        internal float StrengthBase { get; private set; } = 2800f;
        internal float LengthSetting { get; private set; } = 1f;

        internal FireflyBinding(Assembly assembly)
        {
            this.assembly = assembly;
        }

        /// <summary>
        /// Binds everything the flames need. Returns null when usable, else the first thing that is
        /// missing (another Firefly version, a failed bundle, a graphics API it has no shader for).
        /// </summary>
        internal string Resolve()
        {
            looks.Clear();
            partColors.Clear();
            particles.Clear();
            FlameMaterial = null;
            assetLoader = ReadStatic("Firefly.AssetLoader", "Instance");
            if (assetLoader == null) return "AssetLoader.Instance";
            configManager = ReadStatic("Firefly.ConfigManager", "Instance");
            if (configManager == null) return "ConfigManager.Instance";
            modSettings = ReadStatic("Firefly.ModSettings", "I");
            if (modSettings == null) return "ModSettings.I";
            if (!(Read(assetLoader, "allAssetsLoaded") is bool loaded) || !loaded) return "loaded assets";
            tryGetBodyConfig = configManager.GetType().GetMethod("TryGetBodyConfig", Members);
            if (tryGetBodyConfig == null || tryGetBodyConfig.GetParameters().Length != 3)
                return "ConfigManager.TryGetBodyConfig";

            return ResolveMaterialAndLooks();
        }

        // Apart, so that a headless caller stopped by a missing Firefly member never compiles the Unity calls.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private string ResolveMaterialAndLooks()
        {
            Material material = Read(assetLoader, "globalMaterial") as Material;
            if (material == null) return "flame material";
            if (material.shader == null || material.shader.name != FlameShaderName) return "flame shader";
            if (!SystemInfo.supportsGeometryShaders || !material.shader.isSupported)
                return "flame shader support on " + SystemInfo.graphicsDeviceType;
            if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.Depth))
                return "depth render texture support";
            if (BodyLook("Kerbin") == null) return "planet looks";

            ReadPartColors();
            ReadParticles();
            RefreshSettings();
            FlameMaterial = material;
            return null;
        }

        /// <summary>
        /// True while the bound assets are still the ones Firefly draws its real vessels with.
        /// </summary>
        internal bool StillBound()
            => FlameMaterial != null
                && ReferenceEquals(Read(assetLoader, "globalMaterial"), FlameMaterial);

        /// <summary>The settings the player can change in flight, from Firefly's own window.</summary>
        internal void RefreshSettings()
        {
            BowshockDisabled = Setting("disable_bowshock", false);
            ParticlesDisabled = Setting("disable_particles", false);
            StrengthBase = Setting("strength_base", 2800f);
            LengthSetting = Setting("length_mult", 1f);
            object manager = ReadStatic("Firefly.GUI.WindowManager", "Instance");
            object window = manager != null ? Read(manager, "fireflyWindow") : null;
            EffectsOn = !(window != null && Read(window, "tgl_EffectToggle") is bool on) || on;
        }

        /// <summary>A planet's look, Firefly's default for a planet it does not know; null when unreadable.</summary>
        internal FireflyBodyLook BodyLook(string bodyName)
        {
            string key = bodyName ?? "";
            if (looks.TryGetValue(key, out FireflyBodyLook cached)) return cached;
            var args = new object[] { key, true, null };
            tryGetBodyConfig.Invoke(configManager, args);
            FireflyBodyLook look = args[2] != null ? ReadLook(key, args[2]) : null;
            looks[key] = look;
            return look;
        }

        /// <summary>A part's own colours, null where it keeps the planet's; null for no override.</summary>
        internal Color?[] PartColors(string partCfgName)
            => partCfgName != null && partColors.TryGetValue(partCfgName, out Color?[] own) ? own : null;

        private FireflyBodyLook ReadLook(string name, object config)
        {
            Color?[] read = ReadColors(Read(config, "colors"));
            if (read == null) return null;
            var look = new FireflyBodyLook
            {
                name = name,
                colors = new Color[ColorKeys.Length],
                strengthMultiplier = Field(config, "strength_multiplier", 1f),
                lengthMultiplier = Field(config, "length_multiplier", 1f),
                opacityMultiplier = Field(config, "opacity_multiplier", 1f),
                glowMultiplier = Field(config, "glow_multiplier", 1f),
                wrapOpacityMultiplier = Field(config, "wrap_opacity_multiplier", 1f),
                wrapFresnelModifier = Field(config, "wrap_fresnel_modifier", 1f),
                particleThreshold = Field(config, "particle_threshold", 1800f),
                streakProbability = Field(config, "streak_probability", 0f),
                streakThreshold = Field(config, "streak_threshold", 0f),
            };
            for (int i = 0; i < read.Length; i++)
            {
                if (!read[i].HasValue) return null;
                look.colors[i] = read[i].Value;
            }
            object pack = Read(config, "planetPack");
            if (pack != null && Read(pack, "transitionOffset") is float offset) look.transitionOffset = offset;
            return look;
        }

        private static Color?[] ReadColors(object bodyColors)
        {
            if (bodyColors == null || !(Read(bodyColors, "fields") is IDictionary fields)) return null;
            var colors = new Color?[ColorKeys.Length];
            for (int i = 0; i < ColorKeys.Length; i++)
            {
                object hdr = fields.Contains(ColorKeys[i]) ? fields[ColorKeys[i]] : null;
                if (hdr != null && Read(hdr, "hdr") is Color c) colors[i] = c;
            }
            return colors;
        }

        private void ReadPartColors()
        {
            if (!(Read(configManager, "partConfigs") is IDictionary parts)) return;
            foreach (DictionaryEntry entry in parts)
            {
                Color?[] own = ReadColors(entry.Value);
                if (own != null && entry.Key is string part) partColors[part] = own;
            }
        }

        private void ReadParticles()
        {
            var prefabs = Read(assetLoader, "loadedPrefabs") as IDictionary;
            var textures = Read(assetLoader, "loadedTextures") as IDictionary;
            if (prefabs == null || textures == null || !(Read(configManager, "particleConfigs") is IDictionary configs))
                return;
            foreach (DictionaryEntry entry in configs)
            {
                object cfg = entry.Value;
                if (cfg == null || !Field(cfg, "is_active", true)) continue;
                string prefabName = Read(cfg, "prefab") as string ?? "";
                string main = Read(cfg, "mainTexture") as string ?? "";
                string emission = Read(cfg, "emissionTexture") as string ?? "";
                var spec = new FireflyParticleSpec
                {
                    name = entry.Key as string ?? prefabName,
                    prefab = prefabs.Contains(prefabName) ? prefabs[prefabName] as GameObject : null,
                    mainTexture = textures.Contains(main) ? textures[main] as Texture : null,
                    emissionTexture = emission.Length > 0 && textures.Contains(emission)
                        ? textures[emission] as Texture : null,
                    offset = Field(cfg, "offset", 0f),
                    halfLength = Field(cfg, "use_half_offset", false),
                    rate = Pair(cfg, "rate"),
                    lifetime = Pair(cfg, "lifetime"),
                    velocity = Pair(cfg, "velocity"),
                };
                if (spec.prefab == null || spec.mainTexture == null
                    || (emission.Length > 0 && spec.emissionTexture == null)
                    || spec.prefab.GetComponent<ParticleSystem>() == null)
                {
                    ParsekLog.Verbose("ReentryFx",
                        $"Firefly particle system '{spec.name}' left out: prefab '{prefabName}' or texture '{main}' not loaded");
                    continue;
                }
                particles.Add(spec);
            }
        }

        private T Setting<T>(string key, T fallback) => Field(modSettings, key, fallback);

        /// <summary>A keyed Firefly config value (<c>fields[key].value</c>).</summary>
        private static T Field<T>(object owner, string key, T fallback)
        {
            if (Read(owner, "fields") is IDictionary fields && fields.Contains(key)
                && fields[key] != null && Read(fields[key], "value") is T value)
                return value;
            return fallback;
        }

        private static Vector2 Pair(object owner, string key)
        {
            object pair = Field<object>(owner, key, null);
            return pair != null && Read(pair, "x") is float x && Read(pair, "y") is float y
                ? new Vector2(x, y) : Vector2.zero;
        }

        private object ReadStatic(string typeName, string member)
        {
            Type type = assembly.GetType(typeName, false);
            return type != null ? ReadMember(type, null, member) : null;
        }

        private static object Read(object owner, string member)
            => ReferenceEquals(owner, null) ? null : ReadMember(owner.GetType(), owner, member);

        private static object ReadMember(Type type, object owner, string member)
        {
            FieldInfo field = type.GetField(member, Members);
            if (field != null) return field.GetValue(owner);
            PropertyInfo property = type.GetProperty(member, Members);
            return property != null ? property.GetValue(owner, null) : null;
        }
    }
}
