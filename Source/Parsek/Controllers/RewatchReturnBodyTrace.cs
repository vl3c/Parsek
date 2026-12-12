using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Parsek
{
    /// <summary>
    /// Diagnostic for todo REWATCH-RETURN-KSC-GROUND-BLACK (design-mission-rewatch.md 6.3): what
    /// stock's <c>FlightGlobals.currentMainBody</c> and the active vessel read across the rewatch
    /// return's scene change. Mods that reload a body's terrain only when they see the main body
    /// change (Parallax Continued's EventHandler) never saw it change on a return that left with
    /// Kerbin as the main body; a normal flight exit shows them null between the scenes. These
    /// lines say which frame and which phase holds the body, and whether the active vessel (the
    /// camera drone) is still alive there, so the next playtest proves the writer.
    /// The pure half (line format, change key, stop rule) is unit-tested; the probe reads only.
    /// The entry point is <see cref="RewatchReturnBodyTraceProbe.AtRequest"/>; this type names
    /// no Parsek type but the log, so the diagnostic adds no dependency cycle.
    /// </summary>
    internal static class RewatchReturnBodyTrace
    {
        internal const string Tag = "RewatchBodyTrace";

        /// <summary>Lines one return may write (the stage lines included).</summary>
        internal const int MaxLines = 80;

        /// <summary>Frames the probe keeps watching once the destination scene is active.</summary>
        internal const int FramesAfterDestination = 300;

        /// <summary>Frames after which the probe stops even if the destination never came.</summary>
        internal const int MaxFrames = 3000;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>The active vessel as a word: none, destroyed (a dead Unity object) or its name. Pure.</summary>
        internal static string DescribeActive(bool referenceNull, bool unityAlive, string name, uint pid, bool isDrone)
        {
            if (referenceNull)
                return "none";
            if (!unityAlive)
                return "destroyed";
            return string.Format(ic, "'{0}' pid={1} drone={2}", name ?? "(null)", pid, isDrone);
        }

        /// <summary>The key a probe line is written on a change of. Pure.</summary>
        internal static string ChangeKey(string unityScene, string mainBody, string active)
        {
            return (unityScene ?? "(none)") + "|" + (mainBody ?? "null") + "|" + (active ?? "none");
        }

        /// <summary>One trace line. Pure.</summary>
        internal static string FormatLine(string stage, int frame, string phase, string loadedScene,
            string unityScene, string mainBody, string active, bool flightGlobalsPresent, float timeScale,
            bool flightPaused, string context)
        {
            return string.Format(ic,
                "stage={0} frame={1} phase={2} loadedScene={3} unityScene={4} currentMainBody={5} activeVessel={6} flightGlobals={7} timeScale={8} paused={9} context={10}",
                stage ?? "(none)", frame, phase ?? "(none)", loadedScene ?? "(none)", unityScene ?? "(none)",
                mainBody ?? "null", active ?? "none", flightGlobalsPresent,
                timeScale.ToString("0.###", ic), flightPaused, context ?? "(none)");
        }

        /// <summary>
        /// The probe stops when it wrote its line budget, watched the destination scene for
        /// <see cref="FramesAfterDestination"/> frames, or ran <see cref="MaxFrames"/> frames. Pure.
        /// </summary>
        internal static bool ShouldStop(int linesWritten, int framesInDestination, int framesWatched)
        {
            return linesWritten >= MaxLines
                || framesInDestination >= FramesAfterDestination
                || framesWatched >= MaxFrames;
        }

        /// <summary>One line of the live state (stock reads only).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string ReadLineCore(string stage, string phase, string context, Func<Vessel, bool> isDrone)
        {
            string unityScene;
            Scene active = SceneManager.GetActiveScene();
            unityScene = active.name + "#" + active.buildIndex.ToString(ic);
            FlightGlobals fg = FlightGlobals.fetch;
            CelestialBody body = FlightGlobals.currentMainBody;
            string bodyName = body != null ? body.bodyName : null;
            string activeWord = DescribeActiveCore(fg, isDrone);
            return FormatLine(stage, Time.frameCount, phase, HighLogic.LoadedScene.ToString(), unityScene,
                bodyName, activeWord, fg != null, Time.timeScale, FlightDriver.Pause, context);
        }

        /// <summary>The change key of the live state (stock reads only).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string ReadKeyCore(Func<Vessel, bool> isDrone, out int activeBuildIndex)
        {
            Scene active = SceneManager.GetActiveScene();
            activeBuildIndex = active.buildIndex;
            CelestialBody body = FlightGlobals.currentMainBody;
            return ChangeKey(active.name, body != null ? body.bodyName : null, DescribeActiveCore(FlightGlobals.fetch, isDrone));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string DescribeActiveCore(FlightGlobals fg, Func<Vessel, bool> isDrone)
        {
            if (ReferenceEquals(fg, null))
                return "none";
            // The raw field stock's FixedUpdate reads (FlightGlobals.ActiveVessel is the same field).
            Vessel v = FlightGlobals.ActiveVessel;
            if (ReferenceEquals(v, null))
                return DescribeActive(true, false, null, 0u, false);
            bool alive = v != null;
            return DescribeActive(false, alive, alive ? v.vesselName : null, alive ? v.persistentId : 0u,
                alive && isDrone != null && isDrone(v));
        }
    }

    /// <summary>
    /// The per-frame half of <see cref="RewatchReturnBodyTrace"/>: a DontDestroyOnLoad object
    /// made at the rewatch return's request that writes a line when the main body, the active
    /// vessel or the Unity scene changes, in FixedUpdate, Update or LateUpdate, then destroys
    /// itself (<see cref="RewatchReturnBodyTrace.ShouldStop"/>).
    /// </summary>
    internal sealed class RewatchReturnBodyTraceProbe : MonoBehaviour
    {
        private GameScenes destination;
        private Func<Vessel, bool> isDrone;
        private string context;
        private string lastKey;
        private int linesWritten;
        private int framesWatched;
        private int framesInDestination;
        private bool destinationSeen;
        private bool done;

        /// <summary>
        /// The rewatch return's scene request, before (<paramref name="afterRequest"/> false) and
        /// after <c>HighLogic.LoadScene</c> returns (the request's handlers, stock's
        /// <c>PSystemSetup.SetDisabled</c> among them, have run). The first call also starts the
        /// per-frame probe. <paramref name="isDrone"/> is the camera drone identity check (passed
        /// in, so this diagnostic depends on no rewatch type). Never throws.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void AtRequest(GameScenes destination, string context, bool afterRequest,
            Func<Vessel, bool> isDrone)
        {
            try
            {
                ParsekLog.Verbose(RewatchReturnBodyTrace.Tag, RewatchReturnBodyTrace.ReadLineCore(
                    afterRequest ? "after-request" : "before-request", "request",
                    context + " dest=" + destination, isDrone));
                if (!afterRequest)
                {
                    var go = new GameObject("ParsekRewatchReturnBodyTrace");
                    DontDestroyOnLoad(go);
                    RewatchReturnBodyTraceProbe probe = go.AddComponent<RewatchReturnBodyTraceProbe>();
                    probe.Begin(destination, context, 2, isDrone);
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(RewatchReturnBodyTrace.Tag,
                    "trace at the request threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        internal void Begin(GameScenes dest, string ctx, int linesAlreadyWritten, Func<Vessel, bool> droneCheck)
        {
            isDrone = droneCheck;
            destination = dest;
            context = ctx;
            linesWritten = linesAlreadyWritten;
        }

        private void FixedUpdate() { Sample("FixedUpdate"); }

        private void Update()
        {
            if (done) return;
            framesWatched++;
            Sample("Update");
        }

        private void LateUpdate() { Sample("LateUpdate"); }

        private void Sample(string phase)
        {
            if (done) return;
            try
            {
                int buildIndex;
                string key = RewatchReturnBodyTrace.ReadKeyCore(isDrone, out buildIndex);
                bool inDestination = buildIndex == (int)destination;
                if (inDestination && phase == "Update")
                {
                    if (!destinationSeen)
                    {
                        destinationSeen = true;
                        Write("first-destination-frame", phase);
                        lastKey = key;
                    }
                    framesInDestination++;
                }
                if (key != lastKey)
                {
                    lastKey = key;
                    Write("change", phase);
                }
                if (RewatchReturnBodyTrace.ShouldStop(linesWritten, framesInDestination, framesWatched))
                {
                    Write("end", phase);
                    done = true;
                    Destroy(gameObject);
                }
            }
            catch (Exception ex)
            {
                done = true;
                ParsekLog.Verbose(RewatchReturnBodyTrace.Tag, "probe threw " + ex.GetType().Name + ": " + ex.Message);
                Destroy(gameObject);
            }
        }

        private void Write(string stage, string phase)
        {
            linesWritten++;
            ParsekLog.Verbose(RewatchReturnBodyTrace.Tag,
                RewatchReturnBodyTrace.ReadLineCore(stage, phase, context + " dest=" + destination, isDrone));
        }
    }
}
