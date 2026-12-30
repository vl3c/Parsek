using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Parsek
{
    // The materials of a part in another paint, for GhostRepaint.
    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// The materials the part's meshes have in the paint of <paramref name="partNode"/>, by the mesh's place
        /// (<see cref="RenderersByPlace"/>): its meshes are built once more, out of sight, and thrown away.
        /// Materials made on the way belong to the ghost and go with it. Null when nothing was built.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Dictionary<string, Material[]> BuildPaintLook(
            Transform ghostPart, ConfigNode partNode, uint persistentId, string partName)
        {
            AvailablePart ap = ResolveAvailablePart(partName);
            if (ap == null || ap.partPrefab == null) return null;
            var holder = new GameObject("ghost_paint_donor");
            holder.SetActive(false);
            holder.transform.SetParent(ghostPart, false);
            try
            {
                AddPartVisuals(holder.transform, partNode, ap.partPrefab, persistentId, partName, null, out _, out _, out _,
                    out _, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _,
                    raiseLightVisualOnly: false, raiseRcsVisualOnly: false, meshesAndJettisonOnly: true,
                    withFairingPanels: true);
                Transform donor = holder.transform.Find($"ghost_part_{persistentId}");
                if (donor == null) return null;
                var look = new Dictionary<string, Material[]>(StringComparer.Ordinal);
                foreach (KeyValuePair<string, Renderer> mesh in RenderersByPlace(donor))
                    look[mesh.Key] = mesh.Value.sharedMaterials;
                return look;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("GhostVisual", $"GhostPaint: '{partName}' " +
                    $"pid={persistentId.ToString(CultureInfo.InvariantCulture)} could not be built for a repaint: " +
                    $"{ex.GetType().Name}: {ex.Message}");
                return null;
            }
            finally
            {
                holder.transform.SetParent(null, false);
                UnityEngine.Object.Destroy(holder);
            }
        }

        /// <summary>Every renderer at or below a ghost part by its path; children of one name are told apart by
        /// their order, and what a ghost gets later (effects) stands after the cloned meshes.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Dictionary<string, Renderer> RenderersByPlace(Transform part)
        {
            var found = new Dictionary<string, Renderer>(StringComparer.Ordinal);
            CollectRenderers(part, string.Empty, found);
            return found;
        }

        private static void CollectRenderers(Transform at, string place, Dictionary<string, Renderer> found)
        {
            Renderer renderer = at.GetComponent<Renderer>();
            if (renderer != null) found[place] = renderer;
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < at.childCount; i++)
            {
                Transform child = at.GetChild(i);
                seen.TryGetValue(child.name, out int number);
                seen[child.name] = number + 1;
                CollectRenderers(child, place + "/" + child.name + "#" + number.ToString(CultureInfo.InvariantCulture), found);
            }
        }

        /// <summary>
        /// Repaints a material that belongs to the ghost: what it still has from the old look becomes the new
        /// look's, what a glow, lamp, flag or part switch wrote on it stays. False when nothing differs.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool CarryPaint(Material own, Material old, Material now)
        {
            bool changed = false;
            var written = new HashSet<string>();
            Shader oldShader = old.shader;
            for (int i = 0; i < oldShader.GetPropertyCount(); i++)
            {
                string name = oldShader.GetPropertyName(i);
                if (own.HasProperty(name) && !SameProperty(own, old, name, oldShader.GetPropertyType(i))) written.Add(name);
            }

            string[] ownKeywords = own.shaderKeywords, oldKeywords = old.shaderKeywords;
            var keywords = new HashSet<string>(now.shaderKeywords);
            foreach (string keyword in ownKeywords)
                if (Array.IndexOf(oldKeywords, keyword) < 0) keywords.Add(keyword);
            foreach (string keyword in oldKeywords)
                if (Array.IndexOf(ownKeywords, keyword) < 0) keywords.Remove(keyword);
            bool sameQueue = own.renderQueue == old.renderQueue;

            Shader nowShader = now.shader;
            if (own.shader == oldShader && nowShader != oldShader)
            {
                own.shader = nowShader;
                changed = true;
            }
            if (sameQueue && own.renderQueue != now.renderQueue)
            {
                own.renderQueue = now.renderQueue;
                changed = true;
            }
            if (!keywords.SetEquals(ownKeywords))
            {
                var list = new string[keywords.Count];
                keywords.CopyTo(list);
                own.shaderKeywords = list;
                changed = true;
            }
            for (int i = 0; i < nowShader.GetPropertyCount(); i++)
            {
                string name = nowShader.GetPropertyName(i);
                ShaderPropertyType type = nowShader.GetPropertyType(i);
                if (written.Contains(name) || !own.HasProperty(name) || SameProperty(own, now, name, type)) continue;
                switch (type)
                {
                    case ShaderPropertyType.Color: own.SetColor(name, now.GetColor(name)); break;
                    case ShaderPropertyType.Vector: own.SetVector(name, now.GetVector(name)); break;
                    case ShaderPropertyType.Texture:
                        own.SetTexture(name, now.GetTexture(name));
                        own.SetTextureScale(name, now.GetTextureScale(name));
                        own.SetTextureOffset(name, now.GetTextureOffset(name));
                        break;
                    default: own.SetFloat(name, now.GetFloat(name)); break;
                }
                changed = true;
            }
            return changed;
        }

        internal static bool SameProperty(Material a, Material b, string name, ShaderPropertyType type)
        {
            switch (type)
            {
                case ShaderPropertyType.Color: return a.GetColor(name) == b.GetColor(name);
                case ShaderPropertyType.Vector: return a.GetVector(name) == b.GetVector(name);
                case ShaderPropertyType.Texture:
                    return a.GetTexture(name) == b.GetTexture(name) && a.GetTextureScale(name) == b.GetTextureScale(name)
                        && a.GetTextureOffset(name) == b.GetTextureOffset(name);
                default: return a.GetFloat(name) == b.GetFloat(name);
            }
        }
    }
}
