using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Leaves a ghost's world-space smoke behind in the world, as stock does a real part's. Unity's
    /// world is not the game's world: while the active vessel flies, Krakensbane carries the frame
    /// along with it and <c>FloatingOrigin.setOffset</c> moves a part's world-space particles back
    /// by the offset, each physics step. Stock finds them through the Part (its EFFECTS behaviours,
    /// its FXGroups) or the <c>FXPrefab</c> on the system; a ghost has no Part and its clones'
    /// <c>FXPrefab</c> is stripped, so this component is the one thing that moves a ghost's, and
    /// smoke without it rides along with the active vessel. The FX Parsek builds itself (a part
    /// puff, the built explosion, launch dust, the reentry fire) are plain world-space systems no
    /// stock list holds, and take the same component (<see cref="AttachOwn"/>).
    ///
    /// Enabled means registered: Unity calls OnDisable on deactivation, destruction and scene
    /// unload, so nothing outside this class tracks the lifetime.
    /// </summary>
    internal sealed class GhostWorldSpaceEmitter : MonoBehaviour
    {
        private static readonly List<GhostWorldSpaceEmitter> registered = new List<GhostWorldSpaceEmitter>();

        /// <summary>Sum of every origin shift seen: compares positions read on two sides of a shift.</summary>
        private static Vector3d totalShift;

        /// <summary>Set for an emitter-fed system (stock creates its <c>ps</c> in Awake).</summary>
        internal KSPParticleEmitter emitter;

        /// <summary>Set for a plain particle system (a legacy <c>fx_*</c> clone, a PREFAB_PARTICLE).</summary>
        internal ParticleSystem system;

        /// <summary>What a standing ghost's smoke leaves the nozzle at, m/s.</summary>
        internal const float StandingFlowSpeed = 6f;

        /// <summary>The emitter-local exhaust axis of a smoke that flows on a standing ghost; zero: none.</summary>
        internal Vector3 standingAxis;

        /// <summary>
        /// Set on the root of an FX object that hangs in the world on its own (a part puff, the
        /// built explosion): stock moves such an object as well as its particles
        /// (<c>FXMonger.offsetPositions</c>), so a burst it has not emitted yet leaves from the place
        /// the effect belongs to.
        /// </summary>
        internal bool movesTransform;

        /// <summary>False where the emitter spreads its own new particles along its motion
        /// (<see cref="GhostSmokeScreenEmitter"/>): the old ones then take the origin shift alone.</summary>
        internal bool particlesDrift = true;

        /// <summary>The emitter's velocity in the physics frame; zero until two readings agree.</summary>
        internal Vector3 EmitterVelocity => driftVelocity;

        private Vector3 ownWorldVelocity;
        private bool drifts;
        private static bool? plainSystemsDrift;

        private bool hasSample;
        private int velocitySamples;
        private Vector3 lastPosition;
        private Vector3d lastTotalShift;
        private double lastUT;
        private Vector3 lastVelocity;
        private Vector3 driftVelocity;

        internal static int RegisteredCountForTesting => registered.Count;

        internal static Vector3d TotalShiftForTesting => totalShift;

        internal static void ResetForTesting()
        {
            registered.Clear();
            totalShift = Vector3d.zero;
        }

        /// <summary>
        /// Adds the component to every world-space system of a ghost FX clone. Stock drifts an
        /// emitter-fed system's particles besides shifting them; its own loops for the plain ones
        /// drop what they compute (the particle is a copy that is never written back), and
        /// KSPCommunityFixes' replacement of <c>setOffset</c> writes it. Returns the systems added.
        /// </summary>
        internal static int AttachAll(GameObject fxClone)
        {
            int added = 0;
            foreach (KSPParticleEmitter emitter in fxClone.GetComponentsInChildren<KSPParticleEmitter>(true))
            {
                if (!ShouldAttach(emitter.useWorldSpace, emitter.GetComponent<GhostWorldSpaceEmitter>() != null)) continue;
                GhostWorldSpaceEmitter e = emitter.gameObject.AddComponent<GhostWorldSpaceEmitter>();
                e.emitter = emitter;
                e.ownWorldVelocity = emitter.worldVelocity;
                e.drifts = true;
                added++;
            }
            foreach (ParticleSystem ps in fxClone.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (ps.GetComponent<KSPParticleEmitter>() != null) continue;
                if (!ShouldAttach(ps.main.simulationSpace == ParticleSystemSimulationSpace.World,
                        ps.GetComponent<GhostWorldSpaceEmitter>() != null)) continue;
                GhostWorldSpaceEmitter e = ps.gameObject.AddComponent<GhostWorldSpaceEmitter>();
                e.system = ps;
                e.drifts = PlainSystemsDrift();
                added++;
            }
            if (added > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", $"world-space-fx-{fxClone.name}",
                    $"World-space FX follow the floating origin: fx='{fxClone.name}' systems={added} " +
                    $"registered={registered.Count} plainDrift={plainSystemsDrift}", 60.0);
            return added;
        }

        /// <summary>
        /// Adds the component to every world-space system of an FX object Parsek builds itself
        /// (a part puff, the built explosion, launch dust, the reentry fire). Stock's rule for a
        /// plain system it holds in <c>FloatingOrigin.particleSystems</c> is the shift alone, and
        /// KSPCommunityFixes keeps that rule, so these never drift. An object with no parent also
        /// has its own transform moved (<see cref="movesTransform"/>). Returns the systems added.
        /// </summary>
        internal static int AttachOwn(GameObject fxObject)
        {
            if (fxObject == null) return 0;
            int added = 0;
            foreach (ParticleSystem ps in fxObject.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (!ShouldAttach(ps.main.simulationSpace == ParticleSystemSimulationSpace.World,
                        ps.GetComponent<GhostWorldSpaceEmitter>() != null)) continue;
                GhostWorldSpaceEmitter e = ps.gameObject.AddComponent<GhostWorldSpaceEmitter>();
                e.system = ps;
                e.drifts = false;
                added++;
            }
            bool rootMoves = fxObject.transform.parent == null;
            if (rootMoves)
            {
                GhostWorldSpaceEmitter root = fxObject.GetComponent<GhostWorldSpaceEmitter>();
                if (root == null) root = fxObject.AddComponent<GhostWorldSpaceEmitter>();
                root.movesTransform = true;
            }
            ParsekLog.VerboseRateLimited("GhostVisual", $"world-space-own-fx-{fxObject.name}",
                $"Parsek-built FX follow the floating origin: fx='{fxObject.name}' systems={added} " +
                $"rootMoves={rootMoves} registered={registered.Count}", 60.0);
            return added;
        }

        /// <summary>
        /// Whether a system takes the component: a world-space one (a local-space one moves with
        /// its parent) that has none yet, so a system is never moved twice.
        /// </summary>
        internal static bool ShouldAttach(bool worldSpace, bool alreadyAttached)
            => worldSpace && !alreadyAttached;

        private static bool PlainSystemsDrift()
        {
            if (!plainSystemsDrift.HasValue)
            {
                HarmonyLib.Patches info = Harmony.GetPatchInfo(AccessTools.Method(typeof(FloatingOrigin), "setOffset"));
                plainSystemsDrift = info != null && OwnersReplaceSetOffset(info.Owners);
            }
            return plainSystemsDrift.Value;
        }

        /// <summary>Whether KSPCommunityFixes is among the patch owners of <c>FloatingOrigin.setOffset</c>.</summary>
        internal static bool OwnersReplaceSetOffset(IEnumerable<string> owners)
        {
            foreach (string owner in owners)
                if (owner == "KSPCommunityFixes") return true;
            return false;
        }

        private void OnEnable()
        {
            hasSample = false;
            velocitySamples = 0;
            lastVelocity = Vector3.zero;
            driftVelocity = Vector3.zero;
            registered.Add(this);
        }

        private void OnDisable()
        {
            registered.Remove(this);
        }

        /// <summary>
        /// The emitter's velocity in the physics frame, read off its own motion (a ghost has no
        /// rigidbody). Ghosts move when the clock does, so a frame in which it stood still is not
        /// a sample.
        /// </summary>
        private void LateUpdate()
        {
            // Only a drifting system reads its own motion (the standing flow is an emitter's, and
            // every emitter drifts).
            if (!drifts) return;
            if (transform.parent == null)
            {
                // Detached to fade out after its ghost went (DetachAndLingerParticleSystems): it
                // stands still in Unity space, so its "motion" would be the active vessel's.
                driftVelocity = Vector3.zero;
                return;
            }
            double ut = Planetarium.GetUniversalTime();
            if (hasSample && ut == lastUT) return;
            Vector3 position = transform.position;
            if (hasSample)
            {
                Vector3 velocity = WorldVelocity(position - lastPosition, totalShift - lastTotalShift, ut - lastUT);
                driftVelocity = Slower(lastVelocity, velocity);
                lastVelocity = velocity;
                if (velocitySamples < 2) velocitySamples++;
                // One reading is not a speed yet: Slower compares two.
                if (velocitySamples == 2) ApplyStandingFlow();
            }
            hasSample = true;
            lastPosition = position;
            lastTotalShift = totalShift;
            lastUT = ut;
        }

        private void ApplyStandingFlow()
        {
            if (emitter == null || standingAxis == Vector3.zero) return;
            Vector3 extra = StandingFlow(emitter.localVelocity, standingAxis,
                StandingFlowSpeed, driftVelocity.magnitude);
            emitter.worldVelocity = extra == Vector3.zero
                ? ownWorldVelocity
                : ownWorldVelocity + transform.TransformDirection(extra);
        }

        /// <summary>
        /// What a standing ghost's smoke gets on top of its own velocity (emitter-local): enough to
        /// leave the nozzle at <paramref name="floorSpeed"/>, counting the ghost's own speed. Zero
        /// as soon as the ghost moves that fast, so a launched flight plays the asset as stock does.
        /// </summary>
        internal static Vector3 StandingFlow(Vector3 ownVelocity, Vector3 axis, float floorSpeed, float ghostSpeed)
        {
            float flow = floorSpeed - ghostSpeed;
            return flow > ownVelocity.magnitude ? axis * flow - ownVelocity : Vector3.zero;
        }

        /// <summary>
        /// Velocity from a transform's move over <paramref name="seconds"/> of game time and the
        /// origin shifts applied in between (a shift moves the world by its negative). Zero for a
        /// clock that went back or stood still (a rewind, a load).
        /// </summary>
        internal static Vector3 WorldVelocity(Vector3 moved, Vector3d shifted, double seconds)
        {
            if (!(seconds > 0.0) || double.IsInfinity(seconds)) return Vector3.zero;
            return new Vector3(
                (float)((moved.x + shifted.x) / seconds),
                (float)((moved.y + shifted.y) / seconds),
                (float)((moved.z + shifted.z) / seconds));
        }

        /// <summary>
        /// The slower of two successive readings: a jump of the ghost (a loop restart, a rebuilt
        /// anchor) reads as one huge velocity between two ordinary ones and must not smear the
        /// smoke along the jump.
        /// </summary>
        internal static Vector3 Slower(Vector3 previous, Vector3 current)
            => previous.sqrMagnitude < current.sqrMagnitude ? previous : current;

        /// <summary>
        /// One particle's place after an origin shift: stock's rule
        /// (<c>EffectBehaviour.OffsetParticles</c>), which also drifts each particle back along the
        /// emitter's motion by a random part of one physics step.
        /// </summary>
        internal static Vector3 ShiftParticle(Vector3 position, Vector3d shift, Vector3 driftStep, float random)
        {
            return new Vector3(
                (float)(position.x - (double)driftStep.x * random - shift.x),
                (float)(position.y - (double)driftStep.y * random - shift.y),
                (float)(position.z - (double)driftStep.z * random - shift.z));
        }

        /// <summary>False for a shift stock's <c>setOffset</c> refuses before it moves anything.</summary>
        internal static bool IsUsableShift(Vector3d shift)
        {
            double sum = shift.x + shift.y + shift.z;
            return !double.IsNaN(sum) && !double.IsInfinity(sum);
        }

        /// <summary>
        /// After <c>FloatingOrigin.setOffset(refPos, nonFrame)</c>: moves the particles of every
        /// registered emitter as stock moved the real ones. Runs once a physics step while the
        /// active vessel flies and never while it is parked; uses stock's shared particle buffer,
        /// so nothing is allocated.
        /// </summary>
        internal static void OnOriginShifted(Vector3d refPos, Vector3d nonFrame)
        {
            Vector3d shift = refPos + nonFrame;
            if (!IsUsableShift(shift)) return;
            totalShift += shift;
            for (int i = registered.Count - 1; i >= 0; i--)
                MoveParticles(registered[i], shift);
        }

        // Particle ECalls; NoInlining keeps them out of OnOriginShifted, which a headless test may
        // call with nothing registered.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MoveParticles(GhostWorldSpaceEmitter e, Vector3d shift)
        {
            if (e.movesTransform)
                e.transform.position = ShiftParticle(e.transform.position, shift, Vector3.zero, 0f);
            ParticleSystem ps = e.emitter != null ? e.emitter.ps : e.system;
            if (ps == null) return;
            int count = ps.particleCount;
            if (count == 0) return;
            Vector3 driftStep = e.drifts && e.particlesDrift ? e.driftVelocity * Time.deltaTime : Vector3.zero;
            ParticleSystem.Particle[] buffer = ps.GetParticleBuffer();
            for (int i = count - 1; i >= 0; i--)
                buffer[i].position = ShiftParticle(buffer[i].position, shift, driftStep, Random.value);
            ps.SetParticles(buffer, count);
        }
    }
}
