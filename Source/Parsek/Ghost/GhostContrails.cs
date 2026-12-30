using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>One nozzle of an air-breathing engine on a ghost.</summary>
    internal sealed class GhostContrailNozzle
    {
        internal EngineGhostInfo engine;
        /// <summary>The ghost's copy of the engine's thrust transform.</summary>
        internal Transform source;
        internal float width;
        /// <summary>The mod's trail that grows from it now, and that trail's points; null for none.</summary>
        internal object trail;
        internal ICollection points;
    }

    /// <summary>The trails of one ghost, and the last frame they were driven in.</summary>
    internal sealed class GhostContrailSet
    {
        internal readonly List<GhostContrailNozzle> nozzles;

        // What the engine offered this frame.
        internal int listedFrame = -1;
        internal bool drawn;
        internal bool watched;
        internal double playbackUT;
        internal string bodyName;
        internal int recIdx;

        // The last step it was driven in, for the test that it only flew on since.
        internal int lastStep = -1;
        internal double lastPlaybackUT;
        internal Vector3 lastSpot;
        internal double nextEmitUT;

        internal GhostContrailSet(List<GhostContrailNozzle> nozzles)
        {
            this.nozzles = nozzles;
        }

        /// <summary>Null for a ghost without a nozzle, which then costs nothing in play.</summary>
        internal static GhostContrailSet From(List<GhostContrailNozzle> nozzles)
            => nozzles != null && nozzles.Count > 0 ? new GhostContrailSet(nozzles) : null;
    }

    /// <summary>
    /// The trails of the mod Contrails behind replayed jets (docs/dev/design-part-ghost-parity.md
    /// "Contrails behind replayed jets"). A replay leaves the trail its real ship would leave now, with
    /// the player's own settings of the mod: nothing is recorded. The mod draws; this decides which
    /// ghosts have a trail, adds its points and lets go of it.
    ///
    /// The engine offers every ghost it drives with its nozzles on; a ghost not offered as drawn in a
    /// frame loses its trails in that frame, which covers every way a ghost stops being shown. Runs
    /// after the ghosts' final placement (ParsekFlight's LateUpdate) and before the mod builds its mesh
    /// (the flight camera's onPreCull).
    /// </summary>
    [DefaultExecutionOrder(10000)]
    internal sealed partial class GhostContrails : MonoBehaviour
    {
        internal const string Tag = "Contrails";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static GhostContrails instance;

        private ContrailsBinding binding;
        private bool unusable;

        private readonly List<GhostContrailSet> offers = new List<GhostContrailSet>();
        private int offersFrame = -1;
        // Every nozzle with a trail growing from it, over all ghosts.
        private readonly List<GhostContrailNozzle> growing = new List<GhostContrailNozzle>();
        private readonly HashSet<GhostContrailNozzle> kept = new HashSet<GhostContrailNozzle>();
        private float[] rank = new float[8];
        private GhostContrailSet[] ranked = new GhostContrailSet[8];
        private readonly int[] chosen = new int[MaxShips];

        private int step;
        private double lastLiveUT = double.NaN;
        private float lastWarpRate = 1f;
        private GhostContrailFrame lastFrame;
        private readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();

        /// <summary>
        /// The engine drove this ghost this frame. <paramref name="drawn"/> is false when its effects
        /// are off (hidden, past the effects range, retired). A later call in the same frame wins.
        /// </summary>
        internal static void Offer(GhostContrailSet set, double playbackUT, string bodyName, bool drawn,
            bool watched, int recIdx)
        {
            if (set == null) return;
            OfferCore(set, playbackUT, bodyName, drawn, watched, recIdx);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void OfferCore(GhostContrailSet set, double playbackUT, string bodyName, bool drawn,
            bool watched, int recIdx)
        {
            GhostContrails driver = EnsureInstance();
            if (driver == null || driver.unusable) return;
            int frame = Time.frameCount;
            if (driver.offersFrame != frame)
            {
                driver.offers.Clear();
                driver.offersFrame = frame;
            }
            set.drawn = drawn;
            set.watched = watched;
            set.playbackUT = playbackUT;
            set.bodyName = bodyName;
            set.recIdx = recIdx;
            if (set.listedFrame == frame) return;
            set.listedFrame = frame;
            driver.offers.Add(set);
        }

        private static GhostContrails EnsureInstance()
        {
            if (instance != null) return instance;
            if (!HighLogic.LoadedSceneIsFlight || FlightCamera.fetch == null) return null;
            instance = new GameObject("Parsek GhostContrails").AddComponent<GhostContrails>();
            instance.Bind();
            return instance;
        }

        private void Bind()
        {
            Assembly assembly = LoadedMods.Find(ContrailsBinding.AssemblyName)?.assembly;
            string missing = "the plugin";
            if (assembly != null)
            {
                binding = new ContrailsBinding(assembly);
                missing = binding.Missing;
            }
            unusable = missing != null;
            if (unusable)
                ParsekLog.Warn(Tag, $"Replayed jets leave no trails: this version of Contrails has no {missing}");
            else
                ParsekLog.Info(Tag, "Contrails found: replayed jets leave its trails");
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        private void LateUpdate()
        {
            if (unusable) return;
            double liveUT = Planetarium.GetUniversalTime();
            // Between two physics steps, and while the game is paused, nothing has moved.
            if (liveUT == lastLiveUT) return;
            watch.Restart();
            try
            {
                Drive(liveUT);
            }
            catch (Exception ex)
            {
                // The mod's code runs inside Emit: whatever it throws, it stops here and once.
                unusable = true;
                Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                ParsekLog.Warn(Tag, $"Replayed jets leave no more trails in this flight: {inner.GetType().Name}: {inner.Message}");
                LetGoOfAll();
            }
            lastLiveUT = liveUT;
            lastFrame.milliseconds = (float)watch.Elapsed.TotalMilliseconds;
            if (growing.Count > 0 || lastFrame.wanting > 0) LogFrame(liveUT);
        }

        private void Drive(double liveUT)
        {
            step++;
            lastFrame = default;
            float warpRate = TimeWarp.CurrentRate;
            double liveStep = liveUT - lastLiveUT;
            bool liveSteady = IsSteadyLiveStep(liveStep, Mathf.Max(warpRate, lastWarpRate), Time.unscaledDeltaTime);
            lastWarpRate = warpRate;

            CelestialBody body = FlightGlobals.currentMainBody;
            kept.Clear();
            if (body != null && offersFrame == Time.frameCount
                && binding.TryRead(out IList trails, out ContrailSettings settings))
            {
                int candidates = Rank(body, settings, liveSteady ? liveStep : double.NaN);
                int ships = GhostAeroFx.SelectNearest(rank, candidates, MaxShips, chosen);
                int places = PlacesFor(settings);
                for (int k = 0; k < ships; k++)
                {
                    int grown = Grow(ranked[chosen[k]], trails, body, settings, liveUT, first: k == 0, places);
                    places -= grown;
                    if (grown > 0) lastFrame.ships++;
                }
                Array.Clear(ranked, 0, candidates);
                lastFrame.trails = trails.Count;
            }
            for (int i = growing.Count - 1; i >= 0; i--)
                if (!kept.Contains(growing[i])) LetGo(i);
            lastFrame.nozzles = growing.Count;
        }

        /// <summary>
        /// Notes where every offered ghost is and ranks those that flew on since the last step with a
        /// nozzle inside the mod's height band. A ghost that did not (a loop restart, a cut, a time
        /// jump, its first frame) is no candidate, so its trail ends and the next one starts here.
        /// </summary>
        private int Rank(CelestialBody body, ContrailSettings settings, double liveStep)
        {
            int candidates = 0;
            Vector3 camera = FlightCamera.fetch != null ? FlightCamera.fetch.GetCameraTransform().position : Vector3.zero;
            Quaternion toBody = Quaternion.Inverse(body.bodyTransform.rotation);
            for (int i = 0; i < offers.Count; i++)
            {
                GhostContrailSet set = offers[i];
                Transform at = FirstShown(set);
                if (!set.drawn || at == null || set.bodyName != body.name) continue;
                Vector3 spot = toBody * (Vector3)((Vector3d)at.position - body.position);
                bool flewOn = set.lastStep == step - 1
                    && FlewOn(liveStep, set.playbackUT - set.lastPlaybackUT, (spot - set.lastSpot).magnitude);
                set.lastStep = step;
                set.lastPlaybackUT = set.playbackUT;
                set.lastSpot = spot;
                if (!flewOn || Running(set, body, settings) == 0) continue;
                if (candidates == rank.Length)
                {
                    Array.Resize(ref rank, candidates * 2);
                    Array.Resize(ref ranked, candidates * 2);
                }
                ranked[candidates] = set;
                rank[candidates++] = RankOf(set.watched, Vector3.Distance(camera, at.position), HasTrail(set));
            }
            lastFrame.wanting = candidates;
            return candidates;
        }

        private static Transform FirstShown(GhostContrailSet set)
        {
            for (int i = 0; i < set.nozzles.Count; i++)
                if (IsShown(set.nozzles[i])) return set.nozzles[i].source;
            return null;
        }

        private static bool IsShown(GhostContrailNozzle nozzle)
            => nozzle.source != null && nozzle.source.gameObject.activeInHierarchy;

        private static bool HasTrail(GhostContrailSet set)
        {
            for (int i = 0; i < set.nozzles.Count; i++)
                if (set.nozzles[i].trail != null) return true;
            return false;
        }

        private static int Running(GhostContrailSet set, CelestialBody body, ContrailSettings settings)
        {
            int running = 0;
            for (int i = 0; i < set.nozzles.Count; i++)
                if (StrengthOf(set.nozzles[i], body, settings) > 0f) running++;
            return running;
        }

        private static float StrengthOf(GhostContrailNozzle nozzle, CelestialBody body, ContrailSettings settings)
            => nozzle.engine.currentPower > 0f && IsShown(nozzle)
                ? Strength(settings, (float)body.GetAltitude(nozzle.source.position)) : 0f;

        /// <summary>Lets one chosen ghost's trails grow; returns how many did. A ship leaves all of its
        /// trails or none: one but the first gets none when it has more than <paramref name="places"/>.</summary>
        private int Grow(GhostContrailSet set, IList trails, CelestialBody body, ContrailSettings settings,
            double liveUT, bool first, int places)
        {
            if (!first && Running(set, body, settings) > places) return 0;
            bool due = liveUT >= set.nextEmitUT;
            if (due) set.nextEmitUT = liveUT + settings.emitInterval;
            int grown = 0;
            for (int i = 0; i < set.nozzles.Count; i++)
            {
                GhostContrailNozzle nozzle = set.nozzles[i];
                float strength = StrengthOf(nozzle, body, settings);
                if (!(strength > 0f)) continue;
                if (nozzle.trail == null) Start(set, nozzle, trails, body);
                if (due || nozzle.points.Count == 0)
                    binding.Emit(nozzle.trail, liveUT, strength, castShadow: first && grown == 0);
                kept.Add(nozzle);
                grown++;
            }
            return grown;
        }

        private void Start(GhostContrailSet set, GhostContrailNozzle nozzle, IList trails, CelestialBody body)
        {
            object trail = binding.NewTrail(body, nozzle.source, nozzle.width);
            nozzle.points = binding.PointsOf(trail);
            nozzle.trail = trail;
            trails.Add(trail);
            growing.Add(nozzle);
            lastFrame.started++;
            ParsekLog.VerboseRateLimited(Tag, "start-" + set.recIdx.ToString(IC), string.Format(IC,
                "Trail starts: replay #{0} engine pid={1} nozzle='{2}' width={3:F2} m alt={4:F0} m",
                set.recIdx, nozzle.engine.partPersistentId, nozzle.source.name, nozzle.width,
                body.GetAltitude(nozzle.source.position)), 5.0);
        }

        private void LetGo(int index)
        {
            GhostContrailNozzle nozzle = growing[index];
            growing.RemoveAt(index);
            binding.LetGo(nozzle.trail);
            lastFrame.letGo++;
            ParsekLog.VerboseRateLimited(Tag, "letgo-" + nozzle.engine.partPersistentId.ToString(IC), string.Format(IC,
                "Trail let go: engine pid={0} points={1}", nozzle.engine.partPersistentId, nozzle.points.Count), 5.0);
            nozzle.trail = null;
            nozzle.points = null;
        }

        private void LetGoOfAll()
        {
            for (int i = growing.Count - 1; i >= 0; i--) LetGo(i);
        }

        private void LogFrame(double liveUT)
            => ParsekLog.VerboseRateLimited(Tag, "frame", string.Format(IC,
                "Trails: ut={0:F1} replays={1} wanting={2} ships={3} nozzles={4} trails={5} ms={6:F3}",
                liveUT, offers.Count, lastFrame.wanting, lastFrame.ships, lastFrame.nozzles, lastFrame.trails,
                lastFrame.milliseconds), 5.0);
    }

    /// <summary>One driven frame, for the frame line and the in-game test.</summary>
    internal struct GhostContrailFrame
    {
        /// <summary>Ghosts with a lit jet in the height band, and those given a place.</summary>
        internal int wanting, ships;
        /// <summary>Nozzles a trail grows from.</summary>
        internal int nozzles;
        internal int started, letGo;
        /// <summary>The mod's whole list, real ships and fading trails included.</summary>
        internal int trails;
        internal float milliseconds;
    }
}
