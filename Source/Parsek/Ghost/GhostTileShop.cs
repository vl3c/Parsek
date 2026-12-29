using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>What the mod changes on a tile material as soot settles on it.</summary>
    internal struct GhostTileLook
    {
        internal Color color;
        internal Color specular;
        internal float smoothness;
        internal float glossScale;
        internal float metal;
    }

    /// <summary>One submesh that takes soot, on the tiles themselves or on a streak layer above them.</summary>
    internal struct GhostTileSurface
    {
        internal int renderer;  // among the model's own renderers, tiles first
        internal int submesh;
        internal bool carbon;   // a shield's hard edge: glows through its own material
        internal Vector3 normal;
        internal GhostTileLook start;
        internal GhostTileLook charred;
    }

    /// <summary>The finished tiles of one shield on one rigid piece of a part.</summary>
    internal sealed class GhostTileModel
    {
        internal GameObject model;
        internal Part part;
        internal Transform piece;
        internal int vertices;
        internal Vector3[] binNormals;
        internal Vector3[] carbonNormals;
        internal Vector3[] glowNormals; // in the model's own axes; null outside flight
        internal int partIndex;
        internal int pieceIndex;
        internal GhostTileSurface[] surfaces;
    }

    /// <summary>The tiles of one shield part.</summary>
    internal sealed class GhostTileShield
    {
        internal int partIndex;
        internal Part copy;
        internal PartModule module;
        internal List<GhostTileModel> models;
        internal Color[] glow;
        internal Material glowMaterial;
        internal int glowProperty;
        internal bool requested;
        internal int tiles;
    }

    /// <summary>The tiles of every shield of one saved ship, shared by all ghosts of it.</summary>
    internal sealed class GhostTileSet
    {
        internal ulong key;
        internal GhostTileMod mod;
        internal readonly List<GhostTileShield> shields = new List<GhostTileShield>();
        internal bool ready;
        internal bool failed;
        internal int users;
        internal long lastUse;
        internal int vertices;
        internal double totalMs;
        internal double worstFrameMs;
    }

    /// <summary>
    /// Has the tiled heat shield mod lay a ghost's tiles. The mod reads the hull below a shield, so it gets
    /// hidden copies of the shield and the parts round it, in the shape and place the ghost has them, and
    /// works the tiles out on its own worker, which reads copied numbers only.
    ///
    /// <para>No real part is touched and no copy is ever in a scene: they hang below an object that is
    /// active for the length of one call at a time, so they are awake but never start, are in no vessel of
    /// the game and are never saved or drawn. The mod asks a part's vessel for its neighbours; the copies
    /// answer with a vessel component that is never awake and holds these copies alone.</para>
    ///
    /// <para>One ship at a time, a few milliseconds a frame; until its tiles are there a ghost shows its
    /// bare hull. Hull copies go back to a pool, because <c>Part.OnDestroy</c> raises
    /// <c>onPartDestroyed</c>.</para>
    /// </summary>
    internal sealed class GhostTileShop : MonoBehaviour
    {
        private const string Tag = "GhostTiles";
        internal const double CopyMsPerFrame = 4.0;
        internal const int MaxWorkers = 2;
        internal const int MaxIdleSets = 12;
        internal const int MaxIdleVertices = 2000000;
        internal const int MaxPooledParts = 200;

        private enum Step { Copy, Lay, Char, Done }

        private sealed class HullCopy
        {
            internal Part part;
            internal int baseId;
            internal Transform[] transforms;
        }

        private sealed class Job
        {
            internal GhostTileSet set;
            internal GhostTiledShip ship;
            internal Step step;
            internal int next;
            internal Part[] parts;
            internal readonly Dictionary<Part, HullCopy> byPart = new Dictionary<Part, HullCopy>();
            internal GameObject stage;
            internal Vessel vessel;
        }

        private static GhostTileShop instance;
        private static readonly Dictionary<ulong, GhostTileSet> sets = new Dictionary<ulong, GhostTileSet>();
        private static readonly Dictionary<int, Stack<HullCopy>> pool = new Dictionary<int, Stack<HullCopy>>();
        private static readonly List<GhostTiledShip> waiting = new List<GhostTiledShip>();
        private static GhostTileMod mod;
        private static int pooled;
        private static long useCounter;
        private Job job;
        private GameObject cradle; // where a new copy wakes, alone
        private GameObject rest;   // where pooled hulls and finished shields stay

        /// <summary>Copies at rest and at work, sets kept, ships waiting: what the in-game cells check.</summary>
        internal static string Describe() => string.Format(CultureInfo.InvariantCulture,
            "sets={0} pooled={1} waiting={2} working={3}", sets.Count, pooled, waiting.Count,
            instance != null && instance.job != null);

        /// <summary>The ship's tiles, null until they are made (the ship is told).</summary>
        internal static GhostTileSet Request(GhostTiledShip ship)
        {
            if (sets.TryGetValue(ship.Key, out GhostTileSet set) && (set.ready || set.failed))
            {
                set.lastUse = ++useCounter;
                return set;
            }
            if (!waiting.Contains(ship)) waiting.Add(ship);
            if (instance == null)
            {
                var host = new GameObject("Parsek ghost tiles");
                DontDestroyOnLoad(host);
                instance = host.AddComponent<GhostTileShop>();
            }
            instance.enabled = true;
            return null;
        }

        internal static void Withdraw(GhostTiledShip ship) => waiting.Remove(ship);

        private void Update()
        {
            if (job == null && !TakeNext())
            {
                enabled = false;
                return;
            }
            if (!AnyWaits(job.set.key))
            {
                Finish("dropped, no replay waits for it", failed: false, keep: false);
                return;
            }
            Stopwatch clock = Stopwatch.StartNew();
            try
            {
                switch (job.step)
                {
                    case Step.Copy: CopyParts(clock); break;
                    case Step.Lay: LayNext(); break;
                    case Step.Char: CharNext(); break;
                }
            }
            catch (Exception ex)
            {
                Exception cause = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                ParsekLog.WarnRateLimited(Tag, "tiles-failed|" + cause.GetType().Name,
                    $"Heat shield tiles failed ship='{job.ship?.ShipName}' step={job.step}: " +
                    $"{cause.GetType().Name}: {cause.Message}; the replay shows the bare hull");
                Finish("failed", failed: true, keep: true);
                return;
            }
            double ms = clock.Elapsed.TotalMilliseconds;
            job.set.totalMs += ms;
            job.set.worstFrameMs = Math.Max(job.set.worstFrameMs, ms);
            if (job.step == Step.Done) Finish("laid", failed: false, keep: true);
        }

        // Not OnEnable: the shop is switched off while it has nothing to do.
        private void Awake()
        {
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoad);
            GameEvents.onLevelWasLoaded.Add(OnSceneLoaded);
        }

        private void OnDestroy()
        {
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoad);
            GameEvents.onLevelWasLoaded.Remove(OnSceneLoaded);
        }

        // A build cannot outlive its scene: the mod reads the scene it is in.
        private void OnSceneLoad(GameScenes scene)
        {
            if (job != null) Finish("dropped, the scene changes", failed: false, keep: false);
            waiting.Clear();
        }

        // The old scene's replays are gone by now, and nothing made for them stays.
        private void OnSceneLoaded(GameScenes scene) => Empty();

        /// <summary>Lets go of every set no replay shows and every hull copy at rest.</summary>
        internal static void Empty()
        {
            int hulls = pooled, before = sets.Count;
            foreach (Stack<HullCopy> kept in pool.Values)
                foreach (HullCopy hull in kept)
                    if (hull.part != null) Destroy(hull.part.gameObject);
            pool.Clear();
            pooled = 0;
            var unused = new List<GhostTileSet>();
            foreach (GhostTileSet set in sets.Values)
                if (set.failed || (set.ready && set.users <= 0)) unused.Add(set);
            foreach (GhostTileSet set in unused) Remove(set);
            if (hulls > 0 || before > 0)
                ParsekLog.Verbose(Tag, $"Heat shield tiles let go: sets={unused.Count} of {before} hulls={hulls}");
        }

        private static void Remove(GhostTileSet set)
        {
            sets.Remove(set.key);
            set.ready = false;
            Scrap(set);
        }

        private static bool AnyWaits(ulong key)
        {
            waiting.RemoveAll(s => s == null);
            foreach (GhostTiledShip ship in waiting)
                if (ship.Key == key) return true;
            return false;
        }

        private bool TakeNext()
        {
            waiting.RemoveAll(s => s == null);
            if (waiting.Count == 0) return false;
            GhostTiledShip ship = waiting[0];
            var set = new GhostTileSet { key = ship.Key, lastUse = ++useCounter };
            sets[set.key] = set;
            job = new Job { set = set, ship = ship, parts = new Part[ship.Links.Length] };
            job.stage = NewHidden("ship", transform);
            if (cradle == null) cradle = NewHidden("cradle", transform);
            if (rest == null) rest = NewHidden("rest", transform);
            GameObject vessel = NewHidden("vessel", transform);
            job.vessel = vessel.AddComponent<Vessel>(); // on an object that is never active, so never awake
            job.vessel.parts = new List<Part>();
            job.vessel.situation = ship.Situation;
            return true;
        }

        private static GameObject NewHidden(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            return go;
        }

        // ----- the copies -----

        private void CopyParts(Stopwatch clock)
        {
            do
            {
                if (job.next == job.parts.Length)
                {
                    Link();
                    job.step = Step.Lay;
                    return;
                }
                int i = job.next++;
                GhostTilePiece piece = job.ship.Pieces[i];
                if (piece == null) continue;
                if (piece.basePart == null) throw new InvalidOperationException("the shape a part was drawn from is gone");
                Part copy = job.ship.Links[i].IsShield ? CopyShield(i, piece) : CopyHull(piece);
                copy.transform.SetParent(job.stage.transform, false);
                copy.transform.localPosition = piece.position;
                copy.transform.localRotation = piece.rotation;
                job.parts[i] = copy;
            }
            while (clock.Elapsed.TotalMilliseconds < CopyMsPerFrame);
        }

        private Part CopyHull(GhostTilePiece piece)
        {
            int id = piece.basePart.GetInstanceID();
            HullCopy hull;
            if (pool.TryGetValue(id, out Stack<HullCopy> kept) && kept.Count > 0)
            {
                hull = kept.Pop();
                pooled--;
            }
            else
            {
                Part copy = Instantiate(piece.basePart, cradle.transform);
                // Before it wakes: the same objects in the same order as below the part it was made from.
                hull = new HullCopy { part = copy, baseId = id, transforms = copy.GetComponentsInChildren<Transform>(true) };
                Wake(copy, piece.basePart);
                cradle.SetActive(false);
            }
            job.byPart[hull.part] = hull;
            piece.Shape(hull.transforms);
            piece.PlaceNodes(hull.part);
            return hull.part;
        }

        private Part CopyShield(int index, GhostTilePiece piece)
        {
            Part copy = Instantiate(piece.basePart, cradle.transform);
            job.set.shields.Add(new GhostTileShield { partIndex = index, copy = copy });
            Wake(copy, piece.basePart);
            try
            {
                copy.persistentId = piece.persistentId;
                PartModule module = Find(copy, GhostTilePlan.ShieldModuleName);
                PartModule finish = Find(copy, GhostTilePlan.FinishModuleName);
                if (module == null) throw new MissingMemberException(GhostTilePlan.ShieldModuleName);
                if (mod == null) mod = new GhostTileMod(module);
                job.set.mod = mod;
                ConfigNode saved = GhostTilePlan.FindModule(piece.partNode, GhostTilePlan.ShieldModuleName);
                ConfigNode savedFinish = GhostTilePlan.FindModule(piece.partNode, GhostTilePlan.FinishModuleName);
                if (saved != null) module.Load(saved);
                if (finish != null && savedFinish != null) finish.Load(savedFinish);
                mod.Start(module, finish, piece.partNode);
                job.set.shields[job.set.shields.Count - 1].module = module;
            }
            finally { cradle.SetActive(false); }
            return copy;
        }

        private void Wake(Part copy, Part source)
        {
            copy.gameObject.name = source.partInfo.name;
            copy.partInfo = source.partInfo;
            copy.gameObject.SetActive(true);
            cradle.SetActive(true);
        }

        private static PartModule Find(Part copy, string moduleName)
        {
            foreach (PartModule m in copy.Modules)
                if (m != null && m.moduleName == moduleName) return m;
            return null;
        }

        /// <summary>Joins the copies as the saved ship is joined.</summary>
        private void Link()
        {
            Part[] parts = job.parts;
            for (int i = 0; i < parts.Length; i++)
            {
                Part part = parts[i];
                if (part == null) continue;
                GhostTileLink link = job.ship.Links[i];
                Part parent = link.Parent >= 0 ? parts[link.Parent] : null;
                part.vessel = job.vessel;
                part.parent = parent;
                part.children = new List<Part>();
                part.attachMode = link.OnSurface ? AttachModes.SRF_ATTACH : AttachModes.STACK;
                if (part.srfAttachNode != null) part.srfAttachNode.attachedPart = link.OnSurface ? parent : null;
                foreach (AttachNode node in part.attachNodes) node.attachedPart = null;
                foreach (KeyValuePair<string, int> on in link.Nodes)
                {
                    AttachNode node = part.FindAttachNode(on.Key);
                    if (node != null) node.attachedPart = parts[on.Value];
                }
                job.vessel.parts.Add(part);
            }
            foreach (Part part in job.vessel.parts)
                if (part.parent != null) part.parent.children.Add(part);
            job.vessel.rootPart = parts[job.ship.Root];
        }

        // ----- the tiles -----

        private void LayNext()
        {
            int working = 0;
            bool all = true;
            foreach (GhostTileShield shield in job.set.shields)
            {
                if (shield.models != null) continue;
                all = false;
                if (!shield.requested) continue;
                object done = mod.TakeFinished(shield.module);
                if (done == null)
                {
                    working++;
                    continue;
                }
                OnStage(() => shield.models = mod.Lay(shield.module, done, HighLogic.LoadedSceneIsFlight, out shield.tiles));
                return;
            }
            if (all)
            {
                job.next = 0;
                job.step = Step.Char;
                return;
            }
            if (working >= MaxWorkers) return;
            foreach (GhostTileShield shield in job.set.shields)
            {
                if (shield.models != null || shield.requested || MustWait(shield)) continue;
                shield.requested = true;
                if (shield.copy.parent == null || StaysEmpty(shield))
                    shield.models = new List<GhostTileModel>(); // hangs on nothing, or the hull is taken: no tiles
                else OnStage(() =>
                {
                    if (!mod.Request(shield.module)) throw new InvalidOperationException("the mod gave the build up");
                });
                return;
            }
        }

        private bool MustWait(GhostTileShield shield)
        {
            foreach (GhostTileShield other in job.set.shields)
                if (other.models == null && IsOlder(other, shield)) return true;
            return false;
        }

        /// <summary>The mod's own rule for two shields on one hull, of which one covers all of it. Outside
        /// flight it looks for the other shield in the editor's ship alone and would lay both.</summary>
        private bool StaysEmpty(GhostTileShield shield)
        {
            if (HighLogic.LoadedSceneIsFlight) return false;
            foreach (GhostTileShield other in job.set.shields)
                if (other.models?.Count > 0 && IsOlder(other, shield)
                    && !(mod.AreaLimited(shield.module) && mod.AreaLimited(other.module)))
                    return true;
            return false;
        }

        private bool IsOlder(GhostTileShield other, GhostTileShield shield)
            => other != shield && GhostTilePlan.WaitsFor(
                job.ship.Links[shield.partIndex].Parent, shield.copy.persistentId,
                job.ship.Links[other.partIndex].Parent, other.copy.persistentId);

        // The copies are active, with colliders and all, for the length of this call only.
        private void OnStage(Action work)
        {
            job.stage.SetActive(true);
            try { work(); }
            finally { job.stage.SetActive(false); }
        }

        private void CharNext()
        {
            if (job.next == job.set.shields.Count)
            {
                Pack();
                job.step = Step.Done;
                return;
            }
            GhostTileShield shield = job.set.shields[job.next++];
            if (shield.models.Count == 0) return;
            OnStage(() =>
            {
                // Charred first: the mod makes the streak layers when it first needs them.
                mod.Char(shield.module, full: true);
                foreach (GhostTileModel model in shield.models)
                {
                    model.surfaces = SurfacesOf(model);
                    ReadLooks(model, charred: true);
                }
                mod.Char(shield.module, full: false);
                foreach (GhostTileModel model in shield.models) ReadLooks(model, charred: false);
            });
            if (!HighLogic.LoadedSceneIsFlight) return;
            shield.glow = mod.GlowTable(shield.module);
            shield.glowMaterial = mod.NewGlowMaterial();
            foreach (GhostTileModel model in shield.models)
                if (model.carbonNormals.Length > 0)
                    shield.glowProperty = mod.GlowProperty(
                        model.model.GetComponent<MeshRenderer>().sharedMaterials[model.binNormals.Length + 2]);
        }

        // The mod's submeshes: tiles by the way they face, joints, undersides, then the hard edges; a streak
        // layer has the first group only.
        private static GhostTileSurface[] SurfacesOf(GhostTileModel model)
        {
            var surfaces = new List<GhostTileSurface>();
            int bins = model.binNormals.Length;
            int renderers = model.model.GetComponentsInChildren<MeshRenderer>(true).Length;
            for (int r = 0; r < renderers; r++)
                for (int b = 0; b < bins; b++)
                    surfaces.Add(new GhostTileSurface { renderer = r, submesh = b, normal = model.binNormals[b] });
            for (int c = 0; c < model.carbonNormals.Length; c++)
                surfaces.Add(new GhostTileSurface { submesh = bins + 2 + c, carbon = true, normal = model.carbonNormals[c] });
            return surfaces.ToArray();
        }

        private static void ReadLooks(GhostTileModel model, bool charred)
        {
            MeshRenderer[] renderers = model.model.GetComponentsInChildren<MeshRenderer>(true);
            var materials = new Material[renderers.Length][];
            for (int r = 0; r < renderers.Length; r++)
            {
                renderers[r].enabled = true; // a layer without soot is kept dark by its replay (GhostTiledShip)
                materials[r] = renderers[r].sharedMaterials;
            }
            for (int i = 0; i < model.surfaces.Length; i++)
            {
                Material m = materials[model.surfaces[i].renderer][model.surfaces[i].submesh];
                var look = new GhostTileLook
                {
                    color = ColorOf(m, GhostTiledShip.ColorId),
                    specular = ColorOf(m, GhostTiledShip.SpecularId),
                    smoothness = FloatOf(m, GhostTiledShip.SmoothnessId),
                    glossScale = FloatOf(m, GhostTiledShip.GlossScaleId),
                    metal = FloatOf(m, GhostTiledShip.MetalId),
                };
                if (charred) model.surfaces[i].charred = look;
                else model.surfaces[i].start = look;
            }
        }

        private static Color ColorOf(Material m, int id) => m.HasProperty(id) ? m.GetColor(id) : Color.white;

        private static float FloatOf(Material m, int id) => m.HasProperty(id) ? m.GetFloat(id) : 0f;

        /// <summary>Takes the tiles off the hull copies and keeps them with the shield that owns them.</summary>
        private void Pack()
        {
            foreach (GhostTileShield shield in job.set.shields)
            {
                foreach (GhostTileModel model in shield.models)
                {
                    model.partIndex = Array.IndexOf(job.parts, model.part);
                    model.pieceIndex = job.byPart.TryGetValue(model.part, out HullCopy hull)
                        ? Array.IndexOf(hull.transforms, model.piece) : -1;
                    // Deletes a clone of the tiles on its first frame, which is what a replay shows.
                    foreach (MonoBehaviour marker in model.model.GetComponentsInChildren<MonoBehaviour>(true))
                        DestroyImmediate(marker);
                    model.model.transform.SetParent(shield.copy.transform, false);
                    model.part = null;
                    model.piece = null;
                    job.set.vertices += model.vertices;
                }
                mod.Forget(shield.module);
            }
        }

        // ----- the end of a build -----

        private void Finish(string outcome, bool failed, bool keep)
        {
            Job done = job;
            job = null;
            GhostTileSet set = done.set;
            int tiles = 0, models = 0;
            foreach (GhostTileShield shield in set.shields)
            {
                tiles += shield.tiles;
                models += shield.models?.Count ?? 0;
                if (shield.copy == null) continue;
                Unlink(shield.copy);
                shield.copy.transform.SetParent(rest.transform, false);
            }
            mod?.ForgetSeats(done.parts);
            if (failed || !keep) Scrap(set);
            foreach (HullCopy hull in done.byPart.Values)
            {
                Unlink(hull.part);
                hull.part.transform.SetParent(rest.transform, false);
                if (pooled >= MaxPooledParts)
                {
                    Destroy(hull.part.gameObject);
                    continue;
                }
                if (!pool.TryGetValue(hull.baseId, out Stack<HullCopy> kept)) pool[hull.baseId] = kept = new Stack<HullCopy>();
                kept.Push(hull);
                pooled++;
            }
            done.vessel.parts.Clear();
            done.vessel.rootPart = null;
            Destroy(done.vessel.gameObject);
            Destroy(done.stage);

            set.failed = failed;
            set.ready = keep && !failed;
            if (!keep) sets.Remove(set.key);
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Heat shield tiles {0} ship='{1}' shields={2} tiles={3} pieces={4} vertices={5} hulls={6} mainMs={7:F1} worstFrameMs={8:F1} kept={9} pooled={10}",
                outcome, done.ship?.ShipName, set.shields.Count, tiles, models, set.vertices, done.byPart.Count,
                set.totalMs, set.worstFrameMs, sets.Count, pooled));
            if (!keep) return;
            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                GhostTiledShip ship = waiting[i];
                if (ship == null || ship.Key != set.key) continue;
                waiting.RemoveAt(i);
                ship.Receive(set);
            }
            DropIdle();
        }

        private static void Unlink(Part part)
        {
            part.vessel = null;
            part.parent = null;
            part.children = new List<Part>();
            if (part.srfAttachNode != null) part.srfAttachNode.attachedPart = null;
            foreach (AttachNode node in part.attachNodes) node.attachedPart = null;
        }

        /// <summary>The mod frees the meshes and materials of a shield with its part.</summary>
        private static void Scrap(GhostTileSet set)
        {
            foreach (GhostTileShield shield in set.shields)
            {
                if (shield.glowMaterial != null) Destroy(shield.glowMaterial);
                if (shield.copy == null) continue;
                if (shield.module != null) mod.Cancel(shield.module);
                Destroy(shield.copy.gameObject);
            }
            set.shields.Clear();
        }

        private static void DropIdle()
        {
            while (true)
            {
                int idle = 0;
                long vertices = 0;
                GhostTileSet oldest = null;
                foreach (GhostTileSet set in sets.Values)
                {
                    if (!set.ready || set.users > 0) continue;
                    idle++;
                    vertices += set.vertices;
                    if (oldest == null || set.lastUse < oldest.lastUse) oldest = set;
                }
                if (oldest == null || (idle <= MaxIdleSets && vertices <= MaxIdleVertices)) return;
                Remove(oldest);
            }
        }
    }
}
