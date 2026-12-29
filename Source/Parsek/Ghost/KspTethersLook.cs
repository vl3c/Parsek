using System;
using System.Reflection;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// How KSP Tethers draws its lines and cables now: the player's style and thickness, which the mod
    /// keeps for all lines and for all cables, not for each one. Read by name, like
    /// <see cref="KspTethersRead"/>. Without the mod, or when it can not be read, a plain white one.
    /// </summary>
    internal sealed class KspTethersLook
    {
        private const string Tag = "GhostCables";
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static;

        private bool looked;
        private PropertyInfo version, userSettings;
        private MethodInfo styleFor;
        private Type kindType;
        private CableLook line, cable, plain;
        private int lookVersion;

        internal CableLook For(bool isLine)
        {
            if (!looked) Bind();
            if (styleFor == null) return Plain();
            try
            {
                int now = (int)version.GetValue(null, null);
                if (now != lookVersion)
                {
                    lookVersion = now;
                    line = cable = null;
                }
                if (isLine) return line ?? (line = Read("Kerbal"));
                return cable ?? (cable = Read("Vessel"));
            }
            catch (Exception ex)
            {
                styleFor = null;
                ParsekLog.Warn(Tag, $"The style of KSP Tethers can not be read: {ex.GetType().Name}: {ex.Message}; drawn plain");
                return Plain();
            }
        }

        private CableLook Read(string kind)
        {
            object style = styleFor.Invoke(null, new[] { Enum.Parse(kindType, kind) });
            object user = userSettings.GetValue(null, null);
            float thickness = (float)user.GetType().GetField("thickness", Members).GetValue(user);
            var look = new CableLook
            {
                rope = (Material)Property(style, "RopeMaterial"),
                fitting = (Material)Property(style, "FittingMaterial"),
                radius = (float)style.GetType().GetField("Radius", Members).GetValue(style) * thickness,
                aspect = (bool)Property(style, "Flat")
                    ? (float)style.GetType().GetField("Aspect", Members).GetValue(style) : 1f,
                tilesPerMeter = (float)Property(style, "Tiling"),
            };
            ParsekLog.Verbose(Tag, $"Style of KSP Tethers read: kind={kind} material='{look.rope.name}'");
            return look;
        }

        private static object Property(object of, string name) => of.GetType().GetProperty(name, Members).GetValue(of, null);

        private CableLook Plain()
        {
            if (plain != null) return plain;
            Shader shader = Shader.Find("KSP/Diffuse") ?? Shader.Find("Diffuse");
            return plain = new CableLook
            {
                rope = new Material(shader) { name = "ParsekCable", color = new Color(0.85f, 0.85f, 0.85f) },
                fitting = new Material(shader) { name = "ParsekCableEnd", color = new Color(0.5f, 0.5f, 0.52f) },
            };
        }

        /// <summary>The mod's materials are its own; only the plain ones were made here.</summary>
        internal void Destroy()
        {
            if (plain == null) return;
            UnityEngine.Object.Destroy(plain.rope);
            UnityEngine.Object.Destroy(plain.fitting);
            plain = null;
        }

        private void Bind()
        {
            looked = true;
            Assembly mod = LoadedMods.Find(KspTethersRead.AssemblyName)?.assembly;
            if (mod == null) return;
            Type styles = mod.GetType("KSPTethers.CableStyles");
            kindType = mod.GetType("KSPTethers.TetherKind");
            version = styles?.GetProperty("Version", Members);
            userSettings = mod.GetType("KSPTethers.TetherUserSettings")?.GetProperty("Instance", Members);
            if (kindType != null && version != null && userSettings != null)
                styleFor = styles.GetMethod("For", Members, null, new[] { kindType }, null);
            if (styleFor == null)
                ParsekLog.Warn(Tag, "KSP Tethers is installed but its style can not be read; replayed cables are drawn plain");
        }
    }
}
