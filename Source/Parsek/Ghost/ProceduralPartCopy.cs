using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using static Parsek.ModMembers;

namespace Parsek
{
    /// <summary>
    /// Builds the shape a player gave a procedural part (<see cref="ProceduralPartShape"/>) on a hidden copy
    /// of its prefab, and hands that copy to the ghost builder in the prefab's place. The mod's own code
    /// makes the shape, called by reflection, so the ghost follows whatever version is installed.
    ///
    /// <para>The copy is awake for the length of one call and never starts: Unity calls <c>Start</c> on a
    /// later frame and only on an active object, and <c>Part.Start</c> is where a part registers with the
    /// game (decompiled KSP 1.12.5). What is left is what every part prefab is after loading, an inactive
    /// Part whose modules are awake. <c>Part.OnDestroy</c> raises <c>onPartDestroyed</c>, so a copy is kept,
    /// one per shape for the process, and destroyed only past <see cref="MaxCopies"/>.</para>
    ///
    /// <para>Ghosts share the copy's meshes and materials. Unity keeps both after the copy is gone.</para>
    /// </summary>
    internal static class ProceduralPartCopy
    {
        private const string Tag = "GhostVisual";
        internal const int MaxCopies = 200;

        private sealed class Entry
        {
            // Null for a shape that could not be built: its ghosts take the prefab without another try.
            internal Part Copy;
            internal long LastUse;
        }

        private static readonly Dictionary<string, Entry> copies = new Dictionary<string, Entry>(StringComparer.Ordinal);
        // By instance id: what the animation caches, keyed by part name, need to tell shapes apart.
        private static readonly Dictionary<int, string> cacheNames = new Dictionary<int, string>();
        // By instance id: the Textures Unlimited look a copy wears.
        private static readonly Dictionary<int, string> paints = new Dictionary<int, string>();
        private static long useCounter;
        private static int copySerial;

        /// <summary>
        /// The part a ghost is built from: a hidden copy in the saved shape for a procedural part, else
        /// (any other part, or a shape that cannot be built) <paramref name="prefab"/> itself.
        /// </summary>
        internal static Part ResolveForGhost(Part prefab, ConfigNode partNode, string partName, uint persistentId)
        {
            ProceduralPartKind kind = KindOfPrefab(prefab);
            if (kind == ProceduralPartKind.None) return prefab;
            string key = ProceduralPartShape.ShapeKey(kind, partName, partNode);
            if (key == null) return prefab;

            if (!copies.TryGetValue(key, out Entry entry) || (entry.Copy == null && !ReferenceEquals(entry.Copy, null)))
            {
                if (copies.Count >= MaxCopies) DropOldest();
                entry = new Entry { Copy = TryBuild(kind, prefab, partNode, partName, persistentId) };
                copies[key] = entry;
            }
            entry.LastUse = ++useCounter;
            return ReferenceEquals(entry.Copy, null) ? prefab : entry.Copy;
        }

        /// <summary>The name a cache of sampled poses keys a part by: the part's own, and for a hidden
        /// copy its shape too, because the same clip then moves differently placed transforms.</summary>
        internal static string CacheName(Part part)
            => cacheNames.Count > 0 && cacheNames.TryGetValue(part.GetInstanceID(), out string name)
                ? name : part.partInfo?.name ?? part.name;

        /// <summary>The Textures Unlimited skins a hidden copy was loaded with; null when it has none.</summary>
        internal static string PaintOf(Part copy)
            => paints.TryGetValue(copy.GetInstanceID(), out string look) ? look : null;

        /// <summary>Whether a transform of a hidden copy is switched off, itself or by a parent under the
        /// model: the mods switch off the wing edges and booster bells that were not chosen. The copy's
        /// own root is always off, so <c>activeInHierarchy</c> cannot tell. Not asked of a plain decoupler
        /// with a shroud: what is off there is a variant's, which the variant rules decide.</summary>
        internal static bool IsSwitchedOff(Transform t, Transform modelRoot)
        {
            for (; t != null && t != modelRoot; t = t.parent)
                if (!t.gameObject.activeSelf) return true;
            return false;
        }

        private static ProceduralPartKind KindOfPrefab(Part prefab)
        {
            if (prefab == null || prefab.Modules == null) return ProceduralPartKind.None;
            return ProceduralPartShape.KindOfModules(prefab.Modules.Count, i => prefab.Modules[i]?.moduleName);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Part TryBuild(ProceduralPartKind kind, Part prefab, ConfigNode partNode, string partName,
            uint persistentId)
        {
            Stopwatch clock = Stopwatch.StartNew();
            Part copy = null;
            try
            {
                copy = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
                copy.gameObject.name = partName;
                copy.partInfo = prefab.partInfo;
                UnityEngine.Object.DontDestroyOnLoad(copy.gameObject);
                copy.gameObject.SetActive(true);
                // The mirrored model is a fresh one, painted once it is in place.
                string paint = kind == ProceduralPartKind.SidedModel ? null : LoadPaint(copy, partNode);
                switch (kind)
                {
                    case ProceduralPartKind.ProceduralPart: ShapeTank(copy, partNode); break;
                    case ProceduralPartKind.FairingBase: ShapeFairingBase(copy, partNode); break;
                    case ProceduralPartKind.FairingSide: ShapeFairingSide(copy, partNode); break;
                    case ProceduralPartKind.Wing: ShapeWing(copy, partNode); break;
                    case ProceduralPartKind.SidedModel: SwapSidedModel(copy); paint = LoadPaint(copy, partNode); break;
                    case ProceduralPartKind.DecouplerShroud: SizeDecoupler(copy, partNode); break;
                    case ProceduralPartKind.BoatHull: ShapeHull(copy, partNode); break;
                }
                bool shroud = ProceduralPartShape.ShowsShroud(partNode)
                    && TryAttachShroud(copy, partNode, partName, persistentId, required: kind == ProceduralPartKind.DecouplerShroud);
                copy.gameObject.SetActive(false);
                cacheNames[copy.GetInstanceID()] =
                    partName + "#" + (++copySerial).ToString(CultureInfo.InvariantCulture);
                if (paint != null) paints[copy.GetInstanceID()] = paint;
                ParsekLog.Verbose(Tag, $"ProceduralShape built part='{partName}' " +
                    $"pid={persistentId.ToString(CultureInfo.InvariantCulture)} kind={kind} " +
                    (shroud ? "shroud=yes " : string.Empty) +
                    $"copy=#{copySerial.ToString(CultureInfo.InvariantCulture)} " +
                    $"ms={clock.Elapsed.TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture)} " +
                    (paint != null ? "paint=" + paint + " " : string.Empty) +
                    $"kept={(copies.Count + 1).ToString(CultureInfo.InvariantCulture)}");
                return copy;
            }
            catch (Exception ex)
            {
                WarnFailed(partName, persistentId, kind, ex, "the ghost keeps the default shape");
                if (copy != null)
                {
                    copy.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(copy.gameObject);
                }
                return null;
            }
        }

        private static void WarnFailed(string partName, uint persistentId, ProceduralPartKind kind, Exception ex, string outcome)
        {
            Exception cause = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            ParsekLog.WarnRateLimited(Tag, "procedural-shape-failed|" + partName + "|" + kind,
                $"ProceduralShape failed part='{partName}' " +
                $"pid={persistentId.ToString(CultureInfo.InvariantCulture)} kind={kind}: " +
                $"{cause.GetType().Name}: {cause.Message}; {outcome}");
        }

        private static void DropOldest()
        {
            string oldest = null;
            foreach (KeyValuePair<string, Entry> e in copies)
                if (oldest == null || e.Value.LastUse < copies[oldest].LastUse) oldest = e.Key;
            Part copy = copies[oldest].Copy;
            copies.Remove(oldest);
            if (copy == null) return;
            cacheNames.Remove(copy.GetInstanceID());
            paints.Remove(copy.GetInstanceID());
            UnityEngine.Object.Destroy(copy.gameObject);
        }

        // ----- the mods' own steps, in the order a live part runs them -----

        /// <summary>
        /// KSPTextureSwitch.OnLoad: Textures Unlimited paints a part while it loads, before any module above
        /// starts, and Decoupler Shroud asks the same module for the shroud's colours. Returns the look, null when
        /// the part has no such module or its own mod draws over it.
        /// </summary>
        private static string LoadPaint(Part copy, ConfigNode partNode)
        {
            int occurrence = 0;
            foreach (PartModule m in copy.Modules)
                if (m != null && m.moduleName == TexturesUnlimitedPaint.SwitchModule)
                    // Without saved data (a recording older than the mod) the part's own first skin.
                    m.Load(ProceduralPartShape.SavedModule(partNode, m.moduleName, occurrence++) ?? new ConfigNode("MODULE"));
            return occurrence == 0 || ProceduralPartShape.DrawsOverPaint(partNode)
                ? null : TexturesUnlimitedPaint.SwitchLook(copy, partNode);
        }

        /// <summary>
        /// ProceduralPart.OnStart and OnStartFinished without what a lone part has no use for. Its
        /// collider event is switched off: in flight it renders new drag cubes. A shape whose technology is
        /// not researched is dropped by InitializeShapes, which then takes the first one, so the
        /// saved shape is freed of that test (a rewound career replays parts it has not researched yet).
        /// </summary>
        private static void ShapeTank(Part copy, ConfigNode partNode)
        {
            PartModule tank = Required(copy, ProceduralPartShape.PartModuleName);
            LoadShapeModules(copy, partNode, ProceduralPartKind.ProceduralPart, skip: ProceduralPartShape.BoosterModuleName);
            string shapeName = Get(tank, ProceduralPartShape.ShapeNameKey) as string;
            var named = new List<PartModule>();
            foreach (PartModule m in copy.Modules)
                if (m.moduleName.StartsWith(ProceduralPartShape.ShapeModulePrefix, StringComparison.Ordinal)
                    && Get(m, "displayName") as string == shapeName)
                    named.Add(m);
            if (named.Count == 1)
            {
                Set(named[0], "techRequired", string.Empty);
                Set(named[0], "techObsolete", string.Empty);
            }
            BaseEvent colliderChanged = tank.Events["OnPartColliderChanged"];
            if (colliderChanged != null) colliderChanged.active = false;

            Call(tank, "InitializeObjects");
            Call(tank, "InitializeShapes");
            var shape = Get(tank, "shape") as PartModule;
            if (shape == null) throw new MissingMemberException("ProceduralPart.shape");
            Call(shape, "UpdateShape", true);

            // Before the nodes move, as live: the shield's skirt ends at the bottom node of the part config.
            PartModule shield = Find(copy, ProceduralPartShape.HeatShieldModuleName);
            if (shield != null) shield.OnStart(PartModule.StartState.None);
            Call(shape, "InitializeAttachmentNodes");
            Call(tank, "UpdateTexture");

            PartModule booster = Find(copy, ProceduralPartShape.BoosterModuleName);
            if (booster != null) ShapeBooster(copy, booster, partNode);
        }

        /// <summary>
        /// ProceduralSRB.OnLoad picks the bell, sizes and tilts it, and hides the others. Only in flight
        /// does it also move the thrust transform to the bell's end, before the bell takes its size, so a
        /// copy made in another scene repeats that move at the bell's size of that moment.
        /// </summary>
        private static void ShapeBooster(Part copy, PartModule booster, ConfigNode partNode)
        {
            var sizeBefore = new Dictionary<Transform, Vector3>();
            foreach (Transform t in copy.GetComponentsInChildren<Transform>(true)) sizeBefore[t] = t.localScale;

            ConfigNode saved = ProceduralPartShape.SavedModule(partNode, ProceduralPartShape.BoosterModuleName, 0);
            if (saved != null) booster.Load(saved);

            object bell = Get(booster, "selectedBell");
            var bellTransform = Get(booster, "bellTransform") as Transform;
            if (bell == null || bellTransform == null) throw new MissingMemberException("ProceduralSRB.selectedBell");
            Transform thrust = bellTransform.Find(Get(booster, "thrustVectorTransformName") as string ?? string.Empty);
            var model = Get(bell, "model") as Transform;
            var exit = Get(bell, "srbAttach") as Transform;
            if (thrust == null || thrust == bellTransform || model == null || exit == null) return;
            Vector3 sized = model.localScale;
            if (sizeBefore.TryGetValue(model, out Vector3 before)) model.localScale = before;
            thrust.SetParent(exit, true);
            thrust.position = exit.position;
            model.localScale = sized;
        }

        private static void ShapeFairingBase(Part copy, ConfigNode partNode)
        {
            PartModule fairing = Required(copy, ProceduralPartShape.FairingBaseModuleName);
            LoadShapeModules(copy, partNode, ProceduralPartKind.FairingBase, skip: null);
            if (Get(fairing, "requestLegacyLoad") is bool legacy && legacy) Call(fairing, "LegacyLoad");
            Call(fairing, "UpdatePartProperties");
        }

        private static void ShapeFairingSide(Part copy, ConfigNode partNode)
        {
            PartModule side = Required(copy, ProceduralPartShape.FairingSideModuleName);
            LoadShapeModules(copy, partNode, ProceduralPartKind.FairingSide, skip: null);
            // rebuildMesh takes its colliders from a pool that OnStart makes.
            FieldInfo pool = FieldOf(side.GetType(), "colliderPool");
            if (pool != null)
                pool.SetValue(side, Activator.CreateInstance(pool.FieldType, BindingFlags.Instance | BindingFlags.Public
                    | BindingFlags.NonPublic, null, new object[] { copy.FindModelComponent<MeshFilter>("model") }, null));
            Call(side, "rebuildMesh", false);
        }

        /// <summary>KSPWheelSidedModel.setupModel for the mirrored side: the model's children make room for
        /// the other model file.</summary>
        private static void SwapSidedModel(Part copy)
        {
            var path = Get(Required(copy, KspWheelModule.SidedModelModuleName), "symmetryModel") as string;
            GameObject source = string.IsNullOrEmpty(path) ? null : GameDatabase.Instance.GetModelPrefab(path);
            Transform model = copy.transform.Find("model");
            if (source == null || model == null) throw new MissingMemberException("symmetryModel '" + path + "'");
            for (int i = model.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(model.GetChild(i).gameObject);
            GameObject side = UnityEngine.Object.Instantiate(source, model, false);
            side.name = source.name;
            side.transform.localPosition = Vector3.zero;
            side.transform.localRotation = Quaternion.identity;
            side.SetActive(true);
        }

        /// <summary>WingProcedural.RefreshGeometry without its lift numbers and its window. OnStart is not
        /// run: it starts a coroutine that walks the vessel.</summary>
        private static void ShapeWing(Part copy, ConfigNode partNode)
        {
            PartModule wing = Required(copy, ProceduralPartShape.WingModuleName);
            LoadShapeModules(copy, partNode, ProceduralPartKind.Wing, skip: null);
            Call(wing, "SetupMeshFilters");
            Call(wing, "SetupMeshReferences");
            if (copy.GetComponent("KSPTextureSwitch") == null) Call(wing, "UpdateMaterials");
            Call(wing, "UpdateGeometry", false);
        }

        /// <summary>
        /// WBIModuleProceduralHull.OnStart and RebuildHull without the colliders, the buoyancy and the drag
        /// cube, which it renders in flight. RebuildHull itself keeps every error to its own log. The
        /// texture density follows the prefab's pictures, as live: the hull starts before the modules that
        /// paint it.
        /// </summary>
        private static void ShapeHull(Part copy, ConfigNode partNode)
        {
            PartModule hull = Required(copy, ProceduralPartShape.HullModuleName);
            LoadShapeModules(copy, partNode, ProceduralPartKind.BoatHull, skip: null);
            if (!(Ask(hull, "FindModelObjects") is bool found) || !found) throw new MissingMemberException("the hull's model objects");
            Call(hull, "CreateRuntimeMeshes");
            Call(hull, "ConstrainParameters");
            var stations = Ask(hull, "GenerateStations") as IList;
            if (stations == null || stations.Count == 0) throw new MissingMemberException("GenerateStations");

            object lower = null;
            foreach (string[] piece in HullPieces)
            {
                var filter = Get(hull, piece[1]) as MeshFilter;
                var mesh = Get(hull, piece[2]) as Mesh;
                if (filter == null || mesh == null) throw new MissingMemberException(piece[1]);
                object buffers = Ask(hull, piece[0], stations, Ask(hull, "GetTextureTiling", filter));
                Call(hull, "WriteMesh", mesh, filter.transform, buffers);
                if (piece == HullPieces[1]) lower = buffers;
            }
            if (Get(hull, "roundedBow") is bool rounded && rounded)
                Call(hull, "SmoothRoundedBowStemNormals", ((ICollection)Get(stations[0], "lowerProfile")).Count);
            Call(hull, "UpdateIntakeTransform", lower);

            // The modelling helpers the mod never draws: the ghost builder does not ask whether a renderer is on.
            Call(hull, "DisableReferenceColliders");
            foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
                if (!r.enabled) UnityEngine.Object.DestroyImmediate(r);
            // The module destroys the meshes it still holds with its part, and ghosts share them.
            foreach (string[] piece in HullPieces) Set(hull, piece[2], null);
        }

        // The method that makes each piece, the object that wears it and the field that holds its mesh.
        private static readonly string[][] HullPieces =
        {
            new[] { "BuildUpperHull", "upperHullFilter", "upperHullMesh" },
            new[] { "BuildLowerHull", "lowerHullFilter", "lowerHullMesh" },
            new[] { "BuildDeck", "deckFilter", "deckMesh" },
            new[] { "BuildRailings", "railingsFilter", "railingsMesh" },
        };

        /// <summary>ModuleDecouplerScaler.Start without its editor callback: every child of the model takes
        /// the player's diameter. Before the shroud, which the mod leaves out of it.</summary>
        private static void SizeDecoupler(Part copy, ConfigNode partNode)
        {
            PartModule size = Find(copy, ProceduralPartShape.DecouplerSizeModuleName);
            if (size == null || !ProceduralPartShape.IsSizedDecoupler(partNode)) return;
            LoadModule(size, partNode);
            Call(size, "setScale");
        }

        /// <summary>The shroud on a part that has a shape of its own as well: one that cannot be built costs
        /// the ghost its shroud, not the shape. <paramref name="required"/>: the shroud is all there is.</summary>
        private static bool TryAttachShroud(Part copy, ConfigNode partNode, string partName, uint persistentId, bool required)
        {
            try
            {
                AttachShroud(copy, partNode);
                return true;
            }
            catch (Exception ex) when (!required)
            {
                WarnFailed(partName, persistentId, ProceduralPartKind.DecouplerShroud, ex, "the ghost goes without its shroud");
                return false;
            }
        }

        /// <summary>
        /// ModuleDecouplerShroud.createNewShroudGO without its drag cube, which it renders in flight. The
        /// mod makes the meshes and the materials; the objects are made here, once both are there.
        /// A live shroud is made when the part starts, after a resize mod sized the model, and keeps its own
        /// world size under it; the ghost builder sizes the copy's model later, so the size is taken
        /// out of the shroud first and put into the node's place, as those mods do.
        /// </summary>
        private static void AttachShroud(Part copy, ConfigNode partNode)
        {
            PartModule shroud = Required(copy, ProceduralPartShape.ShroudModuleName);
            LoadModule(shroud, partNode);
            AttachNode top = copy.FindAttachNode("top") ?? copy.FindAttachNode("InnerNode");
            Transform model = copy.FindModelComponent<Transform>();
            if (top == null || model == null) throw new MissingMemberException("top node or model");

            // Reads the saved texture's index, which is not saved itself.
            Call(shroud, "getTextureNames");
            Call(shroud, "generateShroud");
            var meshes = Get(Get(Get(shroud, "shroudShaper"), "multiCylinder"), "meshes") as Mesh[];
            Call(shroud, "changeMaterial");
            var materials = Get(shroud, "shroudMats") as Material[];
            // The module destroys the materials it still holds with its part, and ghosts share them.
            Set(shroud, "shroudMats", null);
            if (meshes == null || meshes.Length == 0 || materials == null || materials.Length == 0)
                throw new MissingMemberException("shroud meshes or materials");

            float size = GhostPartScale.ResolveFactor(partNode);
            var root = new GameObject(ProceduralPartShape.ShroudObjectName);
            root.transform.parent = model;
            root.transform.localScale /= size;
            root.transform.localPosition = top.position * size;
            root.transform.localRotation = Quaternion.identity;
            for (int i = 0; i < meshes.Length; i++)
            {
                var segment = new GameObject("ShroudSegment: " + i.ToString(CultureInfo.InvariantCulture));
                segment.transform.SetParent(root.transform, false);
                segment.AddComponent<MeshFilter>().sharedMesh = meshes[i];
                segment.AddComponent<MeshRenderer>().sharedMaterials = materials;
            }
        }

        // ----- helpers -----

        private static void LoadModule(PartModule module, ConfigNode partNode)
        {
            ConfigNode saved = ProceduralPartShape.SavedModule(partNode, module.moduleName, 0);
            if (saved != null) module.Load(saved);
        }

        // PartModule.Load is what a live part runs: the saved fields, then the module's own OnLoad.
        private static void LoadShapeModules(Part copy, ConfigNode partNode, ProceduralPartKind kind, string skip)
        {
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < copy.Modules.Count; i++)
            {
                PartModule m = copy.Modules[i];
                if (m == null || !ProceduralPartShape.ShapesPart(kind, m.moduleName) || m.moduleName == skip) continue;
                seen.TryGetValue(m.moduleName, out int occurrence);
                seen[m.moduleName] = occurrence + 1;
                ConfigNode saved = ProceduralPartShape.SavedModule(partNode, m.moduleName, occurrence);
                if (saved != null) m.Load(saved);
            }
        }

        private static PartModule Find(Part copy, string moduleName)
        {
            foreach (PartModule m in copy.Modules)
                if (m != null && m.moduleName == moduleName) return m;
            return null;
        }

        private static PartModule Required(Part copy, string moduleName)
            => Find(copy, moduleName) ?? throw new MissingMemberException(moduleName);
    }
}
