using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The propeller one <c>FSpropellerTweak</c> builds when its part starts in flight (Firespitter 7.17,
    /// decompiled): copies of the one modelled blade, a blade length and an engine length, all from three
    /// numbers the player sets in the editor and the part saves. Pure: the numbers and the poses they
    /// give; <c>GhostVisualBuilder.BuildTweakedPropeller</c> puts them on the ghost.
    /// </summary>
    internal sealed class PropellerTweakPlan
    {
        internal string PropellerRoot = "propellerRoot";
        internal string BladeRoot = "bladeRoot";
        internal string BladeScaler = "bladeScaler";
        /// <summary>The objects the parts list alone shows.</summary>
        internal string Preview = "preview";
        internal string EngineEnd = "engineEndPoint";
        internal string MovableSection = "movableSection";
        internal string EngineExtender = "engineExtender";
        internal string Exhaust = "exhaust";

        internal int Blades = 2;
        internal Vector3 BladeScale;
        internal Vector3 ExtenderScale;
        /// <summary>How many exhausts are drawn; the modelled one is hidden at 0.</summary>
        internal int Exhausts;
        internal Vector3 ExhaustStep;

        private Vector3 rotationAxis = new Vector3(0f, 0f, 1f);
        private float firstBladeAngle;

        /// <summary>The Euler angles of copy <paramref name="i"/>, from 1; the modelled blade keeps its own.</summary>
        internal Vector3 BladeEuler(int i) => rotationAxis * (firstBladeAngle + 360f / Blades * i);

        /// <summary>The part's propeller; null for a part without the module.</summary>
        internal static PropellerTweakPlan Resolve(ConfigNode partConfig, ConfigNode snapshotPart)
        {
            ConfigNode config = FindModule(partConfig);
            if (config == null) return null;
            ConfigNode saved = FindModule(snapshotPart);
            var plan = new PropellerTweakPlan();
            ReadName(config, "propellerRootName", ref plan.PropellerRoot);
            ReadName(config, "bladeRootName", ref plan.BladeRoot);
            ReadName(config, "bladeScalerName", ref plan.BladeScaler);
            ReadName(config, "previewObjectsName", ref plan.Preview);
            ReadName(config, "engineEndPointName", ref plan.EngineEnd);
            ReadName(config, "movableSectionName", ref plan.MovableSection);
            ReadName(config, "engineExtenderName", ref plan.EngineExtender);
            ReadName(config, "exhaustName", ref plan.Exhaust);
            plan.rotationAxis = GhostB9Subtypes.ParseVector(config.GetValue("propellerRotationAxis")) ?? plan.rotationAxis;
            plan.firstBladeAngle = Number(config, null, "originalBladeRotation", 0f);

            // The editor's slider ends at 12; the module itself has no limit.
            plan.Blades = Mathf.Clamp((int)Number(config, saved, "bladeNumber", 2f), 1, 32);
            float length = Number(config, saved, "bladeLengthSlider", 1f);
            plan.BladeScale = new Vector3(length, 1f + (length - 1f) * Number(config, null, "widthMultiplier", 0.5f), 1f);

            float engine = Number(config, saved, "engineLengthSlider", 0f);
            Vector2 range = ReadRange(config.GetValue("engineScaleRange"), new Vector2(1f, 5f));
            Vector3 axis = GhostB9Subtypes.ParseVector(config.GetValue("engineExtensionAxis")) ?? new Vector3(0f, 0f, 1f);
            plan.ExtenderScale = new Vector3(1f, 1f, 1f) + axis * (range.x + (range.y - range.x) * Mathf.Clamp01(engine));
            plan.Exhausts = engine == 0f
                ? 0 : Mathf.Clamp((int)(engine * Number(config, null, "exhaustFrequency", 1f) + 1f), 0, 32);
            plan.ExhaustStep = (GhostB9Subtypes.ParseVector(config.GetValue("exhaustTranslateAxis")) ?? new Vector3(0f, 1f, 0f))
                * Number(config, null, "exhaustDistance", 0.25f);
            return plan;
        }

        private static ConfigNode FindModule(ConfigNode part)
        {
            if (part == null) return null;
            foreach (ConfigNode module in part.GetNodes("MODULE"))
                if (module.GetValue("name") == ModPartModuleTable.FirespitterTweakModuleName) return module;
            return null;
        }

        private static void ReadName(ConfigNode config, string key, ref string name)
        {
            string text = config.GetValue(key)?.Trim();
            if (!string.IsNullOrEmpty(text)) name = text;
        }

        private static float Number(ConfigNode config, ConfigNode saved, string key, float otherwise)
            => TryFloat(saved?.GetValue(key), out float value) || TryFloat(config.GetValue(key), out value)
                ? value : otherwise;

        private static Vector2 ReadRange(string text, Vector2 otherwise)
        {
            string[] parts = text?.Split(',');
            return parts != null && parts.Length == 2 && TryFloat(parts[0], out float from) && TryFloat(parts[1], out float to)
                ? new Vector2(from, to) : otherwise;
        }

        private static bool TryFloat(string text, out float value)
            => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
