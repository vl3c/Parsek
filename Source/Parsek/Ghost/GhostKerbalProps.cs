using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// What a ghost kerbal holds while he works: the golf club and ball, the frozen banana, the wingnut, the
    /// rock hammer and the welding gun. Meshes only, copied from stock's own prop prefabs on
    /// <c>KerbalEVA</c> the first time each is needed; their clips are sampled at the kerbal's own time. What
    /// stock hands to the physics (the ball in flight, the banana's shards) follows a fixed path here, so a
    /// loop or a seek shows the same thing twice.
    /// </summary>
    internal sealed class GhostKerbalProps
    {
        internal enum KerbalPropKind { None, Golf, Banana, Wingnut, WingnutJetpack, Hammer, WeldGun }

        private sealed class Prop
        {
            public GameObject root;
            public Animation player;
            public AnimationState state;
            public Transform flying;
            public Vector3 launch;
            public bool launchKnown;
            public Transform[] shards;
            public Vector3[] shardHome;
            public Transform gunPivot, gunRest, gunWelding, gunWeldingFloating;
        }

        private readonly Dictionary<KerbalPropKind, Prop> props = new Dictionary<KerbalPropKind, Prop>();
        private readonly GhostKerbalRig rig;
        private Prop shown;

        // Stock: a force of 95 for one physics step of 0.02 s on a ball of 0.01 mass units, 45 degrees up.
        private const float BallSpeed = 190f;
        private const double BallSeconds = 6.0;
        /// <summary>Stock's <c>bananaForce</c>: the fastest a shard goes along each axis, m/s.</summary>
        private const float ShardSpeed = 1.5f;
        // KerbalEVA.spawnHammer shows the hammer for this part of its clip.
        private const float HammerFrom = 0.04f, HammerTo = 0.55f;
        // WeldFX: in hand half a second into drawing it, gone a second before putting it away ends;
        // the laser burns from 0.4 s for 1.85 s.
        private const double GunShownAfter = 0.5, GunHiddenBefore = 1.0, WeldAimFrom = 0.4, WeldAimTo = 2.25;

        internal GhostKerbalProps(GhostKerbalRig rig) => this.rig = rig;

        /// <summary>Which prop the kerbal has in hand at a UT, and for how long he has been at it. Pure.</summary>
        internal static KerbalPropKind At(KerbalMotionTimeline timeline, double ut, bool jetpackOut, float putAwayLength, out double seconds)
        {
            seconds = 0.0;
            int index = timeline != null ? timeline.IndexAt(ut) : -1;
            if (index < 0) return KerbalPropKind.None;
            KerbalMotionSpan span = timeline.Spans[index];
            seconds = ut - span.phaseUT;
            switch (span.motion)
            {
                case EvaMotion.Golf: return KerbalPropKind.Golf;
                case EvaMotion.Banana: return KerbalPropKind.Banana;
                case EvaMotion.Wingnut: return jetpackOut ? KerbalPropKind.WingnutJetpack : KerbalPropKind.Wingnut;
                case EvaMotion.RockSample: return KerbalPropKind.Hammer;
            }
            bool gunOut = timeline.WeldGunOutAt(index, out int at);
            if (at >= 0)
            {
                double since = ut - timeline.Spans[at].phaseUT;
                return (gunOut ? since >= GunShownAfter : since < putAwayLength - GunHiddenBefore) ? KerbalPropKind.WeldGun : KerbalPropKind.None;
            }
            return gunOut ? KerbalPropKind.WeldGun : KerbalPropKind.None;
        }

        internal void Apply(KerbalMotionTimeline timeline, double ut, bool jetpackOut)
        {
            KerbalPropKind kind = At(timeline, ut, jetpackOut, rig.lengths[(int)KerbalClip.weldGunPutAway], out double seconds);
            Prop prop = null;
            if (kind != KerbalPropKind.None && !props.TryGetValue(kind, out prop))
            {
                prop = Build(kind);
                props.Add(kind, prop);
            }
            if (shown != null && shown != prop) shown.root.SetActive(false);
            shown = prop;
            if (prop == null) return;

            if (!prop.root.activeSelf) prop.root.SetActive(true);
            if (kind == KerbalPropKind.WeldGun) { AimGun(prop, timeline, ut); return; }
            Sample(prop, seconds);
            if (kind == KerbalPropKind.Hammer)
            {
                double part = prop.state != null ? seconds / prop.state.length : 0.0;
                prop.root.SetActive(part >= HammerFrom && part <= HammerTo);
            }
            else if (kind == KerbalPropKind.Golf)
                FlyBall(prop, seconds, timeline.Gee);
            else if (kind == KerbalPropKind.Banana)
                Scatter(prop, seconds, timeline.Gee);
        }

        private Prop Build(KerbalPropKind kind)
        {
            GameObject source = null;
            Transform anchor = rig.scienceAnchor;
            KerbalProp prop = null;
            switch (kind)
            {
                case KerbalPropKind.Golf: prop = GhostKerbalRig.FindProp(rig.prefab, "GolfClub"); break;
                case KerbalPropKind.Banana: prop = GhostKerbalRig.FindProp(rig.prefab, "Banana"); break;
                case KerbalPropKind.Wingnut:
                case KerbalPropKind.WingnutJetpack: prop = GhostKerbalRig.FindProp(rig.prefab, "Wingnut"); break;
                case KerbalPropKind.Hammer: source = rig.prefab.hammerPrefab; anchor = rig.hammerAnchor; break;
                // Stock's gun tracks the right wrist exactly (TrackRigObject without an offset).
                case KerbalPropKind.WeldGun: source = rig.prefab.weldToolPrefab; anchor = rig.gunHand; break;
            }
            if (prop != null)
                source = kind == KerbalPropKind.WingnutJetpack && prop.jetpackPrefab != null ? prop.jetpackPrefab : prop.prefab;
            if (source == null || anchor == null)
            {
                ParsekLog.Verbose(GhostKerbalRig.Tag, $"Kerbal prop not drawn: {kind} pid={rig.partPid} " +
                    $"(prefab={(source != null)} anchor={(anchor != null)})");
                return null;
            }

            var built = new Prop();
            var copies = new Dictionary<Transform, Transform>();
            Transform root = CopyMeshes(source.transform, anchor, copies, out int meshes);
            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.identity;
            built.root = root.gameObject;

            Animation from = source.GetComponentInChildren<Animation>(true);
            if (from != null && from.clip != null)
            {
                built.player = copies[from.transform].gameObject.AddComponent<Animation>();
                built.player.playAutomatically = false;
                built.player.cullingType = AnimationCullingType.AlwaysAnimate;
                built.player.AddClip(from.clip, "prop");
                built.state = built.player["prop"];
                built.state.speed = 0f;
                built.state.wrapMode = WrapMode.ClampForever;
                built.state.weight = 1f;
            }

            if (kind == KerbalPropKind.Golf)
            {
                Transform ball = GhostKerbalRig.FindBelow(root, "golfBall");
                if (ball != null)
                {
                    built.flying = CopyMeshes(ball, rig.transform, new Dictionary<Transform, Transform>(), out _);
                    built.flying.name = "golfBallInFlight";
                    built.flying.gameObject.SetActive(false);
                }
            }
            else if (kind == KerbalPropKind.Banana)
            {
                Transform shattered = GhostKerbalRig.FindBelow(root, "bananaShattered");
                if (shattered != null)
                {
                    built.shards = new Transform[shattered.childCount];
                    built.shardHome = new Vector3[shattered.childCount];
                    for (int i = 0; i < built.shards.Length; i++)
                    {
                        built.shards[i] = shattered.GetChild(i);
                        built.shardHome[i] = built.shards[i].localPosition;
                    }
                }
            }
            else if (kind == KerbalPropKind.WeldGun)
            {
                WeldFX fx = source.GetComponent<WeldFX>();
                if (fx != null)
                {
                    built.gunPivot = Copied(copies, fx.AimPivot);
                    built.gunRest = Copied(copies, fx.RestTransform);
                    built.gunWelding = Copied(copies, fx.WeldingTransform);
                    built.gunWeldingFloating = Copied(copies, fx.WeldingTransformFl);
                }
            }
            ParsekLog.Verbose(GhostKerbalRig.Tag,
                $"Kerbal prop built: {kind} pid={rig.partPid} meshes={meshes} clip={(built.state != null)}");
            return built;
        }

        private static Transform Copied(Dictionary<Transform, Transform> copies, Transform source)
            => source != null && copies.TryGetValue(source, out Transform copy) ? copy : null;

        // Meshes alone, never Instantiate: a prop prefab carries colliders and scripts, which would act on the game.
        internal static Transform CopyMeshes(
            Transform source, Transform parent, Dictionary<Transform, Transform> copies, out int meshes)
        {
            meshes = 0;
            var copy = new GameObject(source.name) { layer = parent.gameObject.layer };
            Transform t = copy.transform;
            t.SetParent(parent, false);
            t.localPosition = source.localPosition;
            t.localRotation = source.localRotation;
            t.localScale = source.localScale;
            copies[source] = t;
            MeshFilter mesh = source.GetComponent<MeshFilter>();
            MeshRenderer renderer = source.GetComponent<MeshRenderer>();
            if (mesh != null && renderer != null && mesh.sharedMesh != null)
            {
                copy.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
                copy.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
                meshes++;
            }
            for (int i = 0; i < source.childCount; i++)
            {
                CopyMeshes(source.GetChild(i), t, copies, out int below);
                meshes += below;
            }
            return t;
        }

        private static void Sample(Prop prop, double seconds)
        {
            if (prop.state == null) return;
            prop.state.enabled = true;
            prop.state.time = Mathf.Clamp((float)seconds, 0f, prop.state.length);
            prop.player.Sample();
            prop.state.enabled = false;
        }

        // The ghost kerbal's own up: he stands while he plays, and a ghost has no vessel to ask for gravity.
        private void FlyBall(Prop prop, double seconds, double gee)
        {
            if (prop.flying == null || prop.state == null) return;
            double hitAt = rig.prefab.ballTime * rig.lengths[(int)KerbalClip.playingGolf];
            float t = (float)(seconds - hitAt);
            bool flies = t >= 0f && t < BallSeconds;
            if (prop.flying.gameObject.activeSelf != flies) prop.flying.gameObject.SetActive(flies);
            if (!flies) return;
            if (!prop.launchKnown)
            {
                Sample(prop, hitAt);
                Transform ball = GhostKerbalRig.FindBelow(prop.root.transform, "golfBall");
                prop.launch = rig.transform.InverseTransformPoint(ball.position);
                prop.launchKnown = true;
                Sample(prop, seconds);
            }
            Vector3 along = Quaternion.Euler(rig.prefab.ballAngle, 0f, 0f) * Vector3.forward;
            prop.flying.localPosition = Fallen(prop.launch, along * BallSpeed, t, gee);
        }

        private void Scatter(Prop prop, double seconds, double gee)
        {
            if (prop.shards == null) return;
            float t = (float)(seconds - BananaTime * rig.lengths[(int)KerbalClip.smashBanana]);
            for (int i = 0; i < prop.shards.Length; i++)
            {
                Transform shard = prop.shards[i];
                if (t <= 0f) { shard.localPosition = prop.shardHome[i]; continue; }
                Transform holder = shard.parent;
                Vector3 home = rig.transform.InverseTransformPoint(holder.TransformPoint(prop.shardHome[i]));
                Vector3 at = Fallen(home, ShardVelocity(i), t, gee);
                float floor = rig.scienceAnchor.localPosition.y - home.y;
                if (at.y - home.y < floor) at.y = home.y + floor;
                shard.position = rig.transform.TransformPoint(at);
            }
        }

        /// <summary>Stock's <c>bananaTime</c>, private there: how far into the clip the banana breaks.</summary>
        private const float BananaTime = 0.595f;

        internal static Vector3 Fallen(Vector3 from, Vector3 velocity, float seconds, double gee)
            => from + velocity * seconds + Vector3.down * (float)(0.5 * 9.81 * gee * seconds * seconds);

        /// <summary>One shard's way off, the same in every replay: spread by the golden ratio.</summary>
        internal static Vector3 ShardVelocity(int shard)
        {
            double turn = shard * 0.6180339887 % 1.0 * 2.0 * Math.PI;
            double strength = 0.4 + 0.6 * (shard * 0.7548776662 % 1.0);
            return new Vector3(
                (float)(Math.Cos(turn) * strength * ShardSpeed),
                (float)((1.0 - strength * 0.5) * ShardSpeed),
                (float)(Math.Sin(turn) * strength * ShardSpeed));
        }

        private static void AimGun(Prop prop, KerbalMotionTimeline timeline, double ut)
        {
            if (prop.gunPivot == null) return;
            KerbalMotionSpan span = timeline.Spans[timeline.IndexAt(ut)];
            double seconds = ut - span.phaseUT;
            bool aims = seconds >= WeldAimFrom && seconds < WeldAimTo;
            Transform holder = aims && span.motion == EvaMotion.Weld ? prop.gunWelding
                : aims && span.motion == EvaMotion.WeldSuspended ? prop.gunWeldingFloating : prop.gunRest;
            if (holder == null || prop.gunPivot.parent == holder) return;
            prop.gunPivot.SetParent(holder, false);
        }
    }
}
