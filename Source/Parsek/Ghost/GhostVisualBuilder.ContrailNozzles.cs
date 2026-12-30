using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace Parsek
{
    // The nozzles of a jet that leave the trails of the mod Contrails (GhostContrails).
    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// Adds the nozzles of a part's jets to <paramref name="nozzles"/>, once its meshes are on the
        /// ghost. Only a part the mod's own patch gave its module: without the mod no part has one. A jet
        /// Parsek draws no flame for (a propeller) gets an engine entry of its own, so its events are read.
        /// </summary>
        internal static void AddContrailNozzles(Part prefab, uint persistentId, string partName, Transform modelRoot,
            Transform ghostModelNode, Dictionary<Transform, Transform> cloneMap, ref List<EngineGhostInfo> engineInfos,
            List<GhostContrailNozzle> nozzles)
        {
            if (nozzles == null || prefab == null || prefab.Modules == null || ghostModelNode == null) return;
            PartModule contrail = null;
            for (int m = 0; m < prefab.Modules.Count && contrail == null; m++)
                if (prefab.Modules[m] != null && prefab.Modules[m].moduleName == ContrailsBinding.ModuleName)
                    contrail = prefab.Modules[m];
            if (contrail == null) return;
            float cfgDiameter = ReadContrailField(contrail, ContrailsBinding.DiameterField) is float d ? d : 0f;

            int ordinal = -1;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                var engine = prefab.Modules[m] as ModuleEngines;
                if (engine == null) continue;
                ordinal++;
                string type = engine.GetType().Name;
                if (!GhostContrails.BurnsAir(ContrailPropellants(engine), type, ReadContrailField(engine, "useOxygen") as bool?)) continue;
                // A prefab's own list is empty: stock fills it at the start of a flight, by this name.
                List<Transform> sources = FindTransformsRecursive(
                    prefab.transform, engine.thrustVectorTransformName);
                EngineGhostInfo info = ContrailEngineInfo(ref engineInfos, engine, ordinal, persistentId, partName);
                bool propeller = type.Contains("Propeller") || type.Contains("Rotor");
                for (int t = 0; t < sources.Count; t++)
                {
                    Transform source = ResolveGhostFxParent(
                        sources[t], prefab.transform, modelRoot, ghostModelNode, cloneMap);
                    if (source == null) continue;
                    float width = GhostContrails.WidthOf(cfgDiameter, ContrailNozzleAcross(source, ghostModelNode), sources.Count, propeller);
                    nozzles.Add(new GhostContrailNozzle { engine = info, source = source, width = width });
                    ParsekLog.VerboseRateLimited(GhostContrails.Tag, $"nozzle-{partName}-{ordinal}-{t}", string.Format(
                        CultureInfo.InvariantCulture, "'{0}' midx={1}: trail nozzle '{2}' width={3:F2} m",
                        partName, ordinal, source.name, width), 60.0);
                }
            }
        }

        private static EngineGhostInfo ContrailEngineInfo(ref List<EngineGhostInfo> infos, ModuleEngines engine, int ordinal,
            uint persistentId, string partName)
        {
            if (infos == null) infos = new List<EngineGhostInfo>();
            for (int i = 0; i < infos.Count; i++)
                if (infos[i] != null && infos[i].moduleIndex == ordinal) return infos[i];
            var info = new EngineGhostInfo
            {
                partPersistentId = persistentId, moduleIndex = ordinal, partName = partName, engine = engine,
            };
            infos.Add(info);
            return info;
        }

        private static IEnumerable<string> ContrailPropellants(ModuleEngines engine)
        {
            if (engine.propellants == null) yield break;
            for (int i = 0; i < engine.propellants.Count; i++)
                if (engine.propellants[i] != null) yield return engine.propellants[i].name;
        }

        private static object ReadContrailField(object owner, string field)
            => owner.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance)?.GetValue(owner);

        /// <summary>
        /// The model's smaller size across the nozzle's thrust axis (its Z), over the meshes it shows, in
        /// the nozzle's own measure; NaN without one. A ghost under construction is switched off at its
        /// root, so a mesh counts when nothing between it and the model is off.
        /// </summary>
        private static float ContrailNozzleAcross(Transform nozzle, Transform model)
        {
            Vector2 min = Vector2.one * float.MaxValue, max = Vector2.one * float.MinValue;
            foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                Renderer renderer = filter.GetComponent<Renderer>();
                if (filter.sharedMesh == null || renderer == null || !renderer.enabled || !IsOnBelowModel(filter.transform, model))
                    continue;
                Material material = renderer.sharedMaterial;
                if (material != null && material.shader != null && material.shader.name.Contains("Waterfall")) continue;
                Bounds bounds = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f);
                    Vector2 at = nozzle.InverseTransformPoint(
                        filter.transform.TransformPoint(bounds.center + Vector3.Scale(bounds.extents, corner)));
                    min = Vector2.Min(min, at);
                    max = Vector2.Max(max, at);
                }
            }
            return min.x > max.x ? float.NaN : Mathf.Min(max.x - min.x, max.y - min.y);
        }

        private static bool IsOnBelowModel(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent)
                if (!t.gameObject.activeSelf) return false;
            return true;
        }
    }
}
