using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// One part of a ghost near a tiled heat shield, as it looked when the ghost was built: the transforms of
    /// the part it was made from, the ghost's own beside them, and what the ghost shows of each. Read at
    /// build time, before playback moves a flap or a door.
    /// </summary>
    internal sealed class GhostTilePiece
    {
        internal Part basePart;
        internal ConfigNode partNode;
        internal uint persistentId;
        internal Vector3 position;
        internal Quaternion rotation = Quaternion.identity;
        private float scale = 1f;
        private Transform[] ghost;
        private Vector3[] positions;
        private Quaternion[] rotations;
        private Vector3[] scales;
        private bool[] active;
        private bool[] drawn;
        private Mesh[] meshes;

        internal Transform GhostAt(int index) => index >= 0 && index < ghost.Length ? ghost[index] : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static GhostTilePiece Read(Part basePart, ConfigNode partNode, uint persistentId, float scale,
            Transform partObject, Dictionary<Transform, Transform> cloneMap)
        {
            Transform[] own = basePart.GetComponentsInChildren<Transform>(true);
            var piece = new GhostTilePiece
            {
                basePart = basePart, partNode = partNode, persistentId = persistentId, scale = scale,
                position = partObject.localPosition, rotation = partObject.localRotation,
                ghost = new Transform[own.Length], positions = new Vector3[own.Length],
                rotations = new Quaternion[own.Length], scales = new Vector3[own.Length],
                active = new bool[own.Length], drawn = new bool[own.Length], meshes = new Mesh[own.Length],
            };
            for (int i = 0; i < own.Length; i++)
            {
                Transform seen = null;
                if (own[i] == basePart.transform) seen = partObject;
                else cloneMap?.TryGetValue(own[i], out seen);
                piece.ghost[i] = seen;
                Transform from = seen != null ? seen : own[i];
                piece.positions[i] = from.localPosition;
                piece.rotations[i] = from.localRotation;
                piece.scales[i] = from.localScale;
                piece.active[i] = from.gameObject.activeSelf;
                if (seen == null) continue;
                Renderer renderer = seen.GetComponent<Renderer>();
                piece.drawn[i] = renderer != null && renderer.enabled;
                MeshFilter filter = seen.GetComponent<MeshFilter>();
                piece.meshes[i] = filter != null ? filter.sharedMesh : null;
            }
            return piece;
        }

        /// <summary>Gives a copy of <see cref="basePart"/> the ghost's looks; every transform is set, so a
        /// copy that had another ghost's looks before keeps none.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Shape(Transform[] copy)
        {
            if (copy.Length != ghost.Length)
                throw new InvalidOperationException("a copy of " + basePart.name + " has other objects than the part");
            for (int i = 1; i < copy.Length; i++)
            {
                copy[i].localPosition = positions[i];
                copy[i].localRotation = rotations[i];
                copy[i].localScale = scales[i];
                copy[i].gameObject.SetActive(active[i]);
                Renderer renderer = copy[i].GetComponent<Renderer>();
                if (renderer != null) renderer.enabled = drawn[i];
                MeshFilter filter = meshes[i] != null ? copy[i].GetComponent<MeshFilter>() : null;
                if (filter != null) filter.sharedMesh = meshes[i];
            }
        }

        /// <summary>A scaled part has its joints further out, and the mod ends the tiles at them.</summary>
        internal void PlaceNodes(Part copy)
        {
            for (int i = 0; i < copy.attachNodes.Count && i < basePart.attachNodes.Count; i++)
                copy.attachNodes[i].position = basePart.attachNodes[i].position * scale;
            if (copy.srfAttachNode != null && basePart.srfAttachNode != null)
                copy.srfAttachNode.position = basePart.srfAttachNode.position * scale;
        }

        internal ulong Hash(ulong hash)
        {
            hash = GhostTilePlan.HashPart(hash, partNode);
            hash = GhostTilePlan.Hash(hash, basePart.GetInstanceID());
            for (int i = 0; i < ghost.Length; i++)
            {
                hash = GhostTilePlan.Hash(hash, (active[i] ? 1 : 0) + (drawn[i] ? 2 : 0));
                if (ghost[i] == null) continue;
                hash = GhostTilePlan.Hash(hash, meshes[i] != null ? meshes[i].GetInstanceID() : 0);
                for (int axis = 0; i > 0 && axis < 3; axis++)
                {
                    hash = GhostTilePlan.Hash(hash, Mathf.RoundToInt(positions[i][axis] * 10000f));
                    hash = GhostTilePlan.Hash(hash, Mathf.RoundToInt(scales[i][axis] * 10000f));
                    hash = GhostTilePlan.Hash(hash, Mathf.RoundToInt(rotations[i][axis] * 10000f));
                }
            }
            return hash;
        }
    }

    /// <summary>
    /// The heat shield tiles of a ghost, on the object that holds its parts. The tiles hang on the pieces of
    /// hull they lie on, so they turn with flaps, open with doors and leave with a part that comes off.
    /// Their glow and soot follow the ghost's own reentry heat: a recording holds no tile temperatures.
    /// </summary>
    internal sealed class GhostTiledShip : MonoBehaviour
    {
        private const string Tag = "GhostTiles";
        internal static readonly int ColorId = Shader.PropertyToID("_Color");
        internal static readonly int SpecularId = Shader.PropertyToID("_SpecColor");
        internal static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        internal static readonly int GlossScaleId = Shader.PropertyToID("_GlossMapScale");
        internal static readonly int MetalId = Shader.PropertyToID("_Metal");
        // Soot and glow directions are written again only past a step the eye can see.
        private const float SootStep = 0.02f;
        private const float FlowCosine = 0.999f;
        // Vertices all ghosts together may recolour in one frame; the mod allows itself the same.
        internal const int RecolourPerFrame = 60000;
        private const float LongestStep = 5f;

        private sealed class Tiles
        {
            internal GhostTileShield shield;
            internal GhostTileModel model;
            internal MeshRenderer[] renderers;
            internal GhostTileShieldTag tag;
            internal Material[] cold;
            internal Material[] hot;    // the same and the glow on top, once it glowed
            internal Mesh glowMesh;     // this ghost's own: the glow's share is in its vertices
            internal Vector3 glowFlow;
            internal bool glows;
            internal float darkest;     // the strongest soot of its streak layers, 0 for none
        }

        internal GhostTileLink[] Links { get; private set; }
        internal GhostTilePiece[] Pieces { get; private set; }
        internal bool[] Needed { get; private set; }
        internal int Root { get; private set; }
        internal string ShipName { get; private set; }
        internal Vessel.Situations Situation { get; private set; }
        internal ulong Key { get; private set; }

        /// <summary>What the reduced look of a far ghost switched off, null at full looks: tiles that are
        /// ready only then join it.</summary>
        internal List<Renderer> Reduced { get; set; }

        private GhostTileShieldTag[] tags;
        private readonly List<Tiles> tiles = new List<Tiles>();
        private readonly List<Material> glowMaterials = new List<Material>(); // by shield, null until it glows
        private GhostTileSet set;
        private bool asked;
        private MaterialPropertyBlock block;
        private static int recolourFrame;
        private static int recoloured;

        private float heat;
        private int heatFrame;
        private Vector3 flow;       // where the ship flies to, in the ship's axes
        private float kelvin = GhostTilePlan.ColdKelvin;
        private float seen;         // the mod's measure of how long the tiles were hot
        private float shownSoot;
        private Vector3 sootFlow;
        private int shownStep = -1;
        private double lastUT;

        // ----- the build -----

        /// <summary>The tile keeper of a ghost about to be built, null for a ship without a tiled shield.</summary>
        internal static GhostTiledShip Begin(Transform visualsRoot, ConfigNode snapshot, ConfigNode[] partNodes, string shipName)
        {
            bool any = false;
            for (int i = 0; i < partNodes.Length && !any; i++) any = GhostTilePlan.FindShieldModule(partNodes[i]) != null;
            return any ? Attach(visualsRoot, snapshot, partNodes, shipName) : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GhostTiledShip Attach(Transform visualsRoot, ConfigNode snapshot, ConfigNode[] partNodes, string shipName)
        {
            var links = new GhostTileLink[partNodes.Length];
            for (int i = 0; i < links.Length; i++) links[i] = GhostTilePlan.ReadLink(partNodes[i], i, links.Length);
            int root = GhostTilePlan.RootIndex(snapshot, links);
            bool[] needed = GhostTilePlan.PartsNeeded(links, root);
            if (needed == null) return null;
            GhostTiledShip ship = visualsRoot.gameObject.AddComponent<GhostTiledShip>();
            ship.Links = links;
            ship.Root = root;
            ship.Needed = needed;
            ship.Pieces = new GhostTilePiece[links.Length];
            ship.tags = new GhostTileShieldTag[links.Length];
            ship.ShipName = shipName;
            ship.Situation = Enum.TryParse(snapshot.GetValue("sit"), out Vessel.Situations situation)
                ? situation : Vessel.Situations.FLYING;
            return ship;
        }

        /// <summary>Notes how the ghost shows a part the tiles need.</summary>
        internal void Keep(int index, Part basePart, ConfigNode partNode, uint persistentId, float scale,
            Transform partObject, Dictionary<Transform, Transform> cloneMap)
        {
            if (index < 0 || index >= Needed.Length || !Needed[index]) return;
            Pieces[index] = GhostTilePiece.Read(basePart, partNode, persistentId, scale, partObject, cloneMap);
        }

        /// <summary>A shield part of a ghost: its model is a box the mod removes from every live part, so the
        /// part object stays empty. False for any other part.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryMark(GhostTiledShip ship, int index, GameObject partObject, Part prefab,
            ConfigNode partNode, uint persistentId)
        {
            if (GhostTilePlan.FindShieldModule(prefab.partInfo?.partConfig) == null) return false;
            GhostTileShieldTag tag = partObject.AddComponent<GhostTileShieldTag>();
            if (ship != null && index >= 0 && index < ship.tags.Length)
            {
                ship.tags[index] = tag;
                ship.Keep(index, prefab, partNode, persistentId, 1f, partObject.transform, null);
            }
            return true;
        }

        // ----- the tiles -----

        private void OnEnable() => Ask();

        private void OnDisable()
        {
            if (asked && set == null)
            {
                asked = false;
                GhostTileShop.Withdraw(this);
            }
        }

        private void OnDestroy()
        {
            GhostTileShop.Withdraw(this);
            if (set != null) set.users--;
        }

        private void Ask()
        {
            if (asked || Links == null) return;
            if (Array.TrueForAll(tags, tag => tag == null))
            {
                enabled = false; // the mod is not installed: the ghost has no shield part, and nothing lays tiles
                return;
            }
            asked = true;
            if (Key == 0)
            {
                ulong key = GhostTilePlan.Hash(GhostTilePlan.HashStart, HighLogic.LoadedSceneIsFlight ? 1 : 0);
                key = GhostTilePlan.Hash(GhostTilePlan.Hash(key, (int)Situation), Root);
                for (int i = 0; i < Pieces.Length; i++)
                    if (Pieces[i] != null) key = Pieces[i].Hash(GhostTilePlan.Hash(key, i));
                Key = key;
            }
            GhostTileSet made = GhostTileShop.Request(this);
            if (made != null) Receive(made);
        }

        /// <summary>Hangs the finished tiles on this ghost.</summary>
        internal void Receive(GhostTileSet made)
        {
            if (set != null || made.failed) return;
            set = made;
            set.users++;
            block = new MaterialPropertyBlock();
            int unplaced = 0;
            foreach (GhostTileShield shield in set.shields)
            {
                glowMaterials.Add(null);
                foreach (GhostTileModel model in shield.models)
                {
                    Transform piece = model.partIndex >= 0 ? Pieces[model.partIndex]?.GhostAt(model.pieceIndex) : null;
                    if (piece == null)
                    {
                        unplaced++;
                        continue;
                    }
                    GameObject shown = Instantiate(model.model, piece, false);
                    shown.name = GhostNotHull.TileObjectName;
                    MeshRenderer[] renderers = shown.GetComponentsInChildren<MeshRenderer>(true);
                    var laid = new Tiles
                    {
                        shield = shield, model = model, renderers = renderers, tag = tags[shield.partIndex],
                        cold = renderers[0].sharedMaterials,
                    };
                    tiles.Add(laid);
                    foreach (MeshRenderer r in renderers)
                    {
                        if (Reduced == null || !r.enabled) continue;
                        r.enabled = false;
                        Reduced.Add(r);
                    }
                    PaintSoot(laid, 0f);
                    Show(laid);
                }
            }
            foreach (GhostTileShieldTag tag in tags)
                if (tag != null) tag.ship = this;
            ParsekLog.Verbose(Tag, $"Heat shield tiles on replay '{ShipName}': pieces={tiles.Count} unplaced={unplaced} users={set.users}");
        }

        /// <summary>The tiles this ghost shows, for the in-game cells.</summary>
        internal List<MeshRenderer> ShownTiles()
        {
            var shown = new List<MeshRenderer>();
            foreach (Tiles t in tiles)
                if (t.renderers[0] != null) shown.Add(t.renderers[0]);
            return shown;
        }

        internal GhostTileSet Set => set;
        internal float Kelvin => kelvin;
        internal float Soot => shownSoot;

        /// <summary>A shield whose part object was hidden or shown again (it came off, it burned up).</summary>
        internal void ShieldSwitched(GhostTileShieldTag tag)
        {
            foreach (Tiles t in tiles)
                if (t.tag == tag) Show(t);
        }

        // Not Renderer.enabled, which the reduced look of a far ghost switches off and on again.
        private static void Show(Tiles t)
        {
            bool off = t.tag != null && !t.tag.isActiveAndEnabled && !t.tag.HiddenWithShip;
            for (int r = 0; r < t.renderers.Length; r++)
                if (t.renderers[r] != null) t.renderers[r].forceRenderingOff = off || (r > 0 && t.darkest <= 0f);
        }

        // ----- glow and soot -----

        /// <summary>The ghost's reentry heat of this frame (0 to 1) and the way it flies, from the reentry
        /// effects. A frame without a word is a cold one.</summary>
        internal void Heat(float share, Vector3 surfaceVelocity)
        {
            heat = share;
            heatFrame = Time.frameCount;
            if (share > 0f && surfaceVelocity.sqrMagnitude > 1f)
                flow = transform.InverseTransformDirection(surfaceVelocity).normalized;
        }

        /// <summary>A replay that starts over has the soot it was recorded with again.</summary>
        internal void CoolDown()
        {
            heat = 0f;
            kelvin = GhostTilePlan.ColdKelvin;
            seen = 0f;
            shownStep = -1;
            if (set == null) return;
            foreach (Tiles t in tiles) SetGlow(t, false);
            if (shownSoot <= 0f) return;
            shownSoot = 0f;
            foreach (Tiles t in tiles)
            {
                PaintSoot(t, 0f);
                Show(t);
            }
        }

        private void LateUpdate()
        {
            double now = Planetarium.GetUniversalTime();
            float seconds = Mathf.Clamp((float)(now - lastUT), 0f, LongestStep);
            lastUT = now;
            float share = Time.frameCount - heatFrame <= 1 ? heat : 0f;
            if (set == null || (share <= 0f && kelvin <= GhostTilePlan.ColdKelvin + 1f)) return;
            kelvin = GhostTilePlan.StepKelvin(kelvin, GhostTilePlan.TargetKelvin(share), seconds);
            seen += set.mod.HeatStep(kelvin, seconds);

            int step = kelvin > GhostTilePlan.FirstHeatKelvin ? GhostTilePlan.StepOf(kelvin) : -1;
            float soot = set.mod.HeatAmount(seen);
            bool darker = soot > shownSoot + SootStep;
            bool glowChanged = step != shownStep;
            if (darker)
            {
                shownSoot = soot;
                sootFlow = flow;
            }
            shownStep = step;
            for (int i = 0; i < tiles.Count; i++)
            {
                Tiles t = tiles[i];
                if (t.renderers[0] == null) continue;
                if (darker || (glowChanged && t.model.carbonNormals.Length > 0)) PaintSoot(t, shownSoot);
                if (darker) Show(t);
                if (step >= 0 || t.glows) Glow(t, step);
            }
            if (glowChanged && step >= 0)
                for (int i = 0; i < glowMaterials.Count; i++)
                    if (glowMaterials[i] != null) glowMaterials[i].color = set.shields[i].glow[step];
        }

        // One property block per submesh, so the ghosts of a ship share its materials. A property the shader
        // does not have is ignored.
        private void PaintSoot(Tiles t, float soot)
        {
            Vector3 towards = t.renderers[0].transform.InverseTransformDirection(transform.TransformDirection(flow));
            t.darkest = 0f;
            for (int i = 0; i < t.model.surfaces.Length; i++)
            {
                GhostTileSurface surface = t.model.surfaces[i];
                MeshRenderer renderer = t.renderers[surface.renderer];
                if (renderer == null) continue;
                float share = soot <= 0f ? 0f : soot * Mathf.Clamp01(set.mod.DirectionFactor(
                    transform.InverseTransformDirection(renderer.transform.TransformDirection(surface.normal)), -sootFlow, true));
                Color color = Color.Lerp(surface.start.color, surface.charred.color, share);
                if (surface.renderer > 0) t.darkest = Mathf.Max(t.darkest, color.a);
                block.Clear();
                block.SetColor(ColorId, color);
                block.SetColor(SpecularId, Color.Lerp(surface.start.specular, surface.charred.specular, share));
                block.SetFloat(SmoothnessId, Mathf.Lerp(surface.start.smoothness, surface.charred.smoothness, share));
                block.SetFloat(GlossScaleId, Mathf.Lerp(surface.start.glossScale, surface.charred.glossScale, share));
                block.SetFloat(MetalId, Mathf.Lerp(surface.start.metal, surface.charred.metal, share));
                if (surface.carbon && shownStep >= 0 && t.shield.glow != null && t.shield.glowProperty != 0)
                    block.SetColor(t.shield.glowProperty, t.shield.glow[GhostTilePlan.GlowSteps + shownStep]
                        * GhostTilePlan.FacingShare(Vector3.Dot(surface.normal, towards)));
                renderer.SetPropertyBlock(block, surface.submesh);
            }
        }

        private void Glow(Tiles t, int step)
        {
            bool can = step >= 0 && t.model.glowNormals != null && t.model.binNormals.Length > 0 && t.shield.glowMaterial != null;
            if (can)
            {
                Vector3 towards = t.renderers[0].transform.InverseTransformDirection(transform.TransformDirection(flow)).normalized;
                if ((t.glowMesh == null || Vector3.Dot(towards, t.glowFlow) < FlowCosine) && MayRecolour(t.model.vertices))
                    Recolour(t, towards);
                can = t.glowMesh != null;
            }
            SetGlow(t, can);
        }

        private static bool MayRecolour(int vertices)
        {
            if (recolourFrame != Time.frameCount)
            {
                recolourFrame = Time.frameCount;
                recoloured = 0;
            }
            if (recoloured > 0 && recoloured + vertices > RecolourPerFrame) return false;
            recoloured += vertices;
            return true;
        }

        private void Recolour(Tiles t, Vector3 towards)
        {
            if (t.glowMesh == null)
            {
                MeshFilter filter = t.renderers[0].GetComponent<MeshFilter>();
                t.glowMesh = GhostAssetOwner.Resolve(transform).Copy(filter.sharedMesh);
                filter.sharedMesh = t.glowMesh;
            }
            Vector3[] normals = t.model.glowNormals;
            var shares = new Color32[normals.Length];
            for (int i = 0; i < shares.Length; i++)
                shares[i] = new Color32(255, 255, 255,
                    (byte)(255f * GhostTilePlan.FacingShare(Vector3.Dot(normals[i], towards)) + 0.5f));
            t.glowMesh.colors32 = shares;
            t.glowFlow = towards;
        }

        // The mesh's last submesh is the glow: it is drawn only while the renderer has a material for it.
        private void SetGlow(Tiles t, bool on)
        {
            if (t.glows == on || t.renderers[0] == null) return;
            t.glows = on;
            if (on && t.hot == null)
            {
                int shield = set.shields.IndexOf(t.shield);
                if (glowMaterials[shield] == null)
                {
                    glowMaterials[shield] = GhostAssetOwner.Resolve(transform).Copy(t.shield.glowMaterial);
                    glowMaterials[shield].color = t.shield.glow[Mathf.Max(shownStep, 0)];
                }
                t.hot = new Material[t.cold.Length + 1];
                t.cold.CopyTo(t.hot, 0);
                t.hot[t.cold.Length] = glowMaterials[shield];
            }
            t.renderers[0].sharedMaterials = on ? t.hot : t.cold;
        }
    }

    /// <summary>On the empty part object of a shield: its tiles lie on other parts, and go when it goes.</summary>
    internal sealed class GhostTileShieldTag : MonoBehaviour
    {
        internal GhostTiledShip ship;

        /// <summary>Off only because the whole ghost is: its tiles are hidden with it anyway.</summary>
        internal bool HiddenWithShip => gameObject.activeSelf && enabled;

        private void OnEnable()
        {
            if (ship != null) ship.ShieldSwitched(this);
        }

        private void OnDisable()
        {
            if (ship != null) ship.ShieldSwitched(this);
        }
    }
}
