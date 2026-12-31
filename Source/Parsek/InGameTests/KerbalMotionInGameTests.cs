using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The moving kerbals of a replay (design docs/parsek-flight-recorder-design.md section 4.16) on ghosts
    /// built through the real pipeline from a one-part snapshot of each loaded kerbal suit.
    /// </summary>
    public class KerbalMotionInGameTests
    {
        private const string Category = "KerbalMotions";
        private const string Tag = "KerbalMotions";
        /// <summary>Longer than any clip and fade, so every motion has settled before its check.</summary>
        private const double Spacing = 40.0;
        private const double Settled = 2.0;
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        // Not by the prefab's own partInfo: stock's plain female suit carries the vintage suit's name there.
        private static List<AvailablePart> Suits()
        {
            List<AvailablePart> suits = PartLoader.LoadedPartsList
                .Where(p => p?.partPrefab != null && p.partPrefab.FindModuleImplementing<KerbalEVA>() != null)
                .ToList();
            if (suits.Count == 0) InGameAssert.Skip("no loaded part carries KerbalEVA");
            return suits;
        }

        private static List<EvaMotion> Motions()
            => ((EvaMotion[])Enum.GetValues(typeof(EvaMotion))).Where(KerbalMotionClips.Knows).ToList();

        /// <summary>A recording that does each motion for <see cref="Spacing"/> seconds, in turn.</summary>
        private static Recording Doing(AvailablePart suit, double t0, IList<EvaMotion> motions)
        {
            Recording rec = ModPartModuleGhostTests.Fixture(suit.name, t0);
            rec.ExplicitEndUT = t0 + Spacing * motions.Count;
            for (int i = 0; i < motions.Count; i++)
                ModPartModuleGhostTests.AddEvent(rec, t0 + Spacing * i, PartEventType.EvaMotionChanged, (float)(int)motions[i]);
            return rec;
        }

        private static GhostKerbalRig RigOf(GhostPlaybackState state, AvailablePart suit)
        {
            if (!state.ghost.activeSelf) state.ghost.SetActive(true);
            GhostKerbalRig rig = state.ghost.GetComponentInChildren<GhostKerbalRig>(true);
            InGameAssert.IsNotNull(rig, suit.name + ": the ghost has no kerbal rig");
            InGameAssert.IsTrue(rig.prefab.part == suit.partPrefab, suit.name + ": the ghost wears another suit");
            return rig;
        }

        private static string PathBelow(Transform t, Transform root)
        {
            string path = t.name;
            for (Transform p = t.parent; p != null && p != root; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        private static Dictionary<string, Transform> ByPath(Transform root)
        {
            var found = new Dictionary<string, Transform>();
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                string path = t == root ? string.Empty : PathBelow(t, root);
                if (!found.ContainsKey(path)) found.Add(path, t);
            }
            return found;
        }

        private static AnimationClip StockClip(GhostKerbalRig rig, KerbalClip clip, out bool wholeBody)
        {
            var setting = typeof(KerbalAnimationManager).GetField(clip.ToString())
                ?.GetValue(rig.prefab.Animations) as KerbalAnimationState;
            wholeBody = setting != null
                && (setting.addMixingTransforms == null || setting.addMixingTransforms.Length == 0)
                && (setting.specificMixingTransforms == null || setting.specificMixingTransforms.Length == 0)
                && (setting.excludeMixingTransforms == null || setting.excludeMixingTransforms.Length == 0);
            return setting != null ? rig.prefab.GetComponent<Animation>().GetClip(setting.animationName) : null;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every recorded motion moves the bones of every suit's ghost off the T pose, and into the pose of stock's own clip at that time")]
        public void EveryMotionTakesStocksOwnPose()
        {
            double t0 = Planetarium.GetUniversalTime();
            List<EvaMotion> motions = Motions();
            foreach (AvailablePart suit in Suits())
            {
                int compared = 0;
                double worst = 0.0;
                string worstAt = "-";
                Recording rec = Doing(suit, t0, motions);
                ModPartModuleGhostTests.WithGhost(rec, state =>
                    ModPartModuleGhostTests.WithGhost(rec, reference =>
                    {
                        GhostKerbalRig rig = RigOf(state, suit);
                        Transform stock = RigOf(reference, suit).transform;
                        Dictionary<string, Transform> bones = ByPath(rig.transform);
                        // Pieces stock moves by script, not by clip.
                        var scripted = new HashSet<string>(suit.partPrefab.GetComponentsInChildren<TrackRigObject>(true).Select(t => t.name));
                        List<KeyValuePair<Transform, Transform>> pairs = ByPath(stock)
                            .Where(b => bones.ContainsKey(b.Key) && !scripted.Contains(b.Value.name))
                            .Select(b => new KeyValuePair<Transform, Transform>(bones[b.Key], b.Value)).ToList();
                        List<Quaternion> tPose = pairs.Select(p => p.Key.localRotation).ToList();
                        List<Vector3> tPlace = pairs.Select(p => p.Key.localPosition).ToList();
                        AnimationClip rest = StockClip(rig, KerbalClip.idle, out _);
                        var samples = new List<KerbalClipSample>();

                        for (int m = 0; m < motions.Count; m++)
                        {
                            double ut = t0 + Spacing * m + Settled;
                            GhostKerbalAnimator.Apply(state, rec, ut, GhostPlaybackLogic.ReplayWouldPlant);
                            int moved = 0;
                            for (int i = 0; i < pairs.Count; i++)
                                if (Quaternion.Angle(pairs[i].Key.localRotation, tPose[i]) > 5f) moved++;
                            InGameAssert.IsTrue(moved >= 6, $"{suit.name}: {motions[m]} moved only {moved} bones off the T pose");

                            KerbalPoseResolver.Resolve(KerbalMotionTimeline.FromEvents(rec.PartEvents, rig.partPid), ut,
                                false, rig.lengths, samples);
                            samples.RemoveAll(s => s.weight < 0.001f);
                            if (samples.Count != 1 || samples[0].layer != KerbalClipLayer.Motion) continue;
                            AnimationClip clip = StockClip(rig, samples[0].clip, out bool wholeBody);
                            if (clip == null || !wholeBody) continue;
                            // Stock's clips leave the bones they have no curve for alone.
                            for (int i = 0; i < pairs.Count; i++)
                            {
                                pairs[i].Value.localPosition = tPlace[i];
                                pairs[i].Value.localRotation = tPose[i];
                            }
                            rest.SampleAnimation(stock.gameObject, (float)((ut - t0) % rest.length));
                            clip.SampleAnimation(stock.gameObject, samples[0].seconds);
                            foreach (var pair in pairs)
                            {
                                double off = Quaternion.Angle(pair.Key.localRotation, pair.Value.localRotation);
                                if (off > worst) { worst = off; worstAt = motions[m] + " " + pair.Key.name; }
                            }
                            compared++;
                        }
                    }));
                ParsekLog.Info(Tag, string.Format(Ic, "suit poses: part={0} motions={1} comparedWithStock={2} worstDegrees={3:F2} at {4}",
                    suit.name, motions.Count, compared, worst, worstAt));
                InGameAssert.IsTrue(compared >= 20, $"{suit.name}: only {compared} motions could be compared with stock's clips");
                InGameAssert.IsTrue(worst < 2.0, $"{suit.name}: {worst.ToString("F1", Ic)} degrees off stock's clip at {worstAt}");
            }
        }

        /// <summary>The bone a piece hangs on in the end: a lamp follows the head's collider, which follows the helmet bone.</summary>
        private static Transform BoneOf(TrackRigObject track)
        {
            Transform target = track.target;
            for (int i = 0; i < 8 && target != null; i++)
            {
                TrackRigObject next = target.GetComponent<TrackRigObject>();
                if (next == null || next.target == null) break;
                target = next.target;
            }
            return target;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The pieces stock moves along with a kerbal's bones (helmet lamp, packs, flag patch) stay at their bone, turned with it, while he bends, climbs and lies down")]
        public void PiecesOnTheSuitStayAtTheirBones()
        {
            double t0 = Planetarium.GetUniversalTime();
            var motions = new List<EvaMotion> { EvaMotion.Idle, EvaMotion.Golf, EvaMotion.LadderUp, EvaMotion.GetUpFaceDown };
            foreach (AvailablePart suit in Suits())
            {
                var held = new Dictionary<string, Vector3>();
                Recording rec = Doing(suit, t0, motions);
                ModPartModuleGhostTests.WithGhost(rec, state =>
                {
                    GhostKerbalRig rig = RigOf(state, suit);
                    for (int m = 0; m < motions.Count; m++)
                    {
                        GhostKerbalAnimator.Apply(state, rec, t0 + Spacing * m + (m == 3 ? 0.2 : Settled), GhostPlaybackLogic.ReplayWouldPlant);
                        foreach (TrackRigObject track in suit.partPrefab.GetComponentsInChildren<TrackRigObject>(true))
                        {
                            Transform end = BoneOf(track);
                            Transform piece = rig.DrawnFor(track.transform);
                            Transform bone = track.target != null ? rig.DrawnFor(track.target) : null;
                            Transform endBone = end != null ? rig.DrawnFor(end) : null;
                            if (piece == null || bone == null || endBone == null) continue;
                            float stockDistance = track.keepInitialOffset
                                ? Vector3.Distance(track.transform.position, track.target.position) : 0f;
                            float distance = Vector3.Distance(piece.position, bone.position);
                            InGameAssert.IsTrue(Mathf.Abs(distance - stockDistance) < 0.02f,
                                $"{suit.name} {motions[m]}: {track.name} is {distance.ToString("F3", Ic)} m from {track.target.name}, " +
                                $"stock {stockDistance.ToString("F3", Ic)} m");
                            string key = track.name + ">" + end.name;
                            Vector3 seen = Quaternion.Inverse(endBone.rotation) * (piece.position - endBone.position);
                            if (!held.TryGetValue(key, out Vector3 first)) held.Add(key, seen);
                            else
                                InGameAssert.IsTrue((seen - first).magnitude < 0.02f,
                                    $"{suit.name} {motions[m]}: {track.name} moved {(seen - first).magnitude.ToString("F3", Ic)} m on {end.name}");
                        }
                    }
                });
                ParsekLog.Info(Tag, $"suit pieces: part={suit.name} checked={string.Join(",", held.Keys.ToArray())}");
                InGameAssert.IsTrue(held.Count > 0, suit.name + ": no piece followed a bone");
            }
        }

        private static int Drawn(GhostPlaybackState state)
            => state.ghost.GetComponentsInChildren<MeshRenderer>(false).Count(r => r.enabled);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Golf club, banana, wingnut, rock hammer and welding gun are drawn while the kerbal uses them and gone after, and a golf ball flies the same way on every replay")]
        public void ToolsAreInHandWhileTheyAreUsed()
        {
            double t0 = Planetarium.GetUniversalTime();
            AvailablePart suit = Suits()[0];
            var motions = new List<EvaMotion>
            {
                EvaMotion.Idle, EvaMotion.Golf, EvaMotion.Idle, EvaMotion.Banana, EvaMotion.Idle, EvaMotion.Wingnut,
                EvaMotion.Idle, EvaMotion.RockSample, EvaMotion.Idle, EvaMotion.WeldGunDraw, EvaMotion.Weld,
                EvaMotion.WeldGunPutAway, EvaMotion.Idle,
            };
            var clips = new Dictionary<EvaMotion, KerbalClip>
            {
                { EvaMotion.Golf, KerbalClip.playingGolf }, { EvaMotion.Banana, KerbalClip.smashBanana },
                { EvaMotion.Wingnut, KerbalClip.spinWingnut }, { EvaMotion.RockSample, KerbalClip.rockSample },
            };
            Recording rec = Doing(suit, t0, motions);
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                GhostKerbalRig rig = RigOf(state, suit);
                GhostKerbalAnimator.Apply(state, rec, t0 + Settled, GhostPlaybackLogic.ReplayWouldPlant);
                int emptyHanded = Drawn(state);
                var shown = new List<string>();
                for (int m = 1; m < motions.Count; m++)
                {
                    double start = t0 + Spacing * m;
                    double into = clips.TryGetValue(motions[m], out KerbalClip clip) ? rig.lengths[(int)clip] * 0.3 : Settled;
                    bool holds = motions[m] != EvaMotion.Idle;
                    if (motions[m] == EvaMotion.WeldGunPutAway) into = 0.1;
                    GhostKerbalAnimator.Apply(state, rec, start + into, GhostPlaybackLogic.ReplayWouldPlant);
                    int more = Drawn(state) - emptyHanded;
                    shown.Add(motions[m] + "=" + more.ToString(Ic));
                    InGameAssert.IsTrue(holds ? more > 0 : more == 0,
                        $"{motions[m]}: {more} meshes more than empty-handed ({string.Join(" ", shown.ToArray())})");
                }

                double golf = t0 + Spacing;
                double inFlight = golf + rig.prefab.ballTime * rig.lengths[(int)KerbalClip.playingGolf] + 0.5;
                GhostKerbalAnimator.Apply(state, rec, inFlight, GhostPlaybackLogic.ReplayWouldPlant);
                Transform ball = GhostKerbalRig.FindBelow(rig.transform, "golfBallInFlight");
                InGameAssert.IsTrue(ball != null && ball.gameObject.activeInHierarchy, "the golf ball does not fly");
                Vector3 first = ball.localPosition;
                GhostKerbalAnimator.Apply(state, rec, golf + 0.5, GhostPlaybackLogic.ReplayWouldPlant);
                InGameAssert.IsTrue(!ball.gameObject.activeSelf, "the golf ball flies before the swing");
                GhostKerbalAnimator.Apply(state, rec, inFlight, GhostPlaybackLogic.ReplayWouldPlant);
                InGameAssert.IsTrue((ball.localPosition - first).magnitude < 0.001f, "the second replay's ball flies elsewhere");
                ParsekLog.Info(Tag, $"tools: part={suit.name} {string.Join(" ", shown.ToArray())} ballAt={first.ToString("F1")}");
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The flag grows on its recorded spot while the kerbal plants it, and leaves the place to the planted flag")]
        public void TheFlagGrowsWhileHePlantsIt()
        {
            double t0 = Planetarium.GetUniversalTime();
            AvailablePart suit = Suits()[0];
            Vessel here = FlightGlobals.ActiveVessel;
            Recording rec = Doing(suit, t0, new List<EvaMotion> { EvaMotion.Idle, EvaMotion.PlantFlag, EvaMotion.Idle });
            double planted = t0 + Spacing + 10.0;
            // High above the pad, where no flag can stand.
            var flag = new FlagEvent
            {
                ut = planted, flagSiteName = "parsektest", flagURL = "Squad/Flags/default", bodyName = here.mainBody.bodyName,
                latitude = here.latitude, longitude = here.longitude, altitude = here.altitude + 60.0, rotW = 1f,
            };
            rec.FlagEvents.Add(flag);
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                GhostKerbalRig rig = RigOf(state, suit);
                GhostKerbalAnimator.Apply(state, rec, t0 + Spacing + 0.1, GhostPlaybackLogic.ReplayWouldPlant);
                Transform drawn = GhostKerbalRig.FindBelow(rig.transform, "plantedFlag");
                InGameAssert.IsTrue(drawn != null && !drawn.gameObject.activeSelf, "the flag is out before he has it in hand");
                GhostKerbalAnimator.Apply(state, rec, t0 + Spacing + 2.0, GhostPlaybackLogic.ReplayWouldPlant);
                Vector3 spot = here.mainBody.GetWorldSurfacePosition(flag.latitude, flag.longitude, flag.altitude);
                int renderers = drawn.GetComponentsInChildren<Renderer>(false).Length;
                InGameAssert.IsTrue(drawn.gameObject.activeSelf && renderers >= 4, "no flag while he plants it, renderers=" + renderers);
                InGameAssert.IsTrue((drawn.position - spot).magnitude < 0.1f, "the flag is off its spot");
                List<Transform> bones = ByPath(drawn).Values.ToList();
                List<Quaternion> before = bones.Select(b => b.localRotation).ToList();
                GhostKerbalAnimator.Apply(state, rec, planted - 0.1, GhostPlaybackLogic.ReplayWouldPlant);
                int moved = bones.Where((b, i) => Quaternion.Angle(b.localRotation, before[i]) > 2f).Count();
                InGameAssert.IsTrue(moved >= 1, "the flag does not unfold");
                InGameAssert.IsTrue(drawn.GetComponentsInChildren<SkinnedMeshRenderer>(false).All(r => r.enabled), "the cloth is not drawn");
                GhostKerbalAnimator.Apply(state, rec, planted + 0.1, GhostPlaybackLogic.ReplayWouldPlant);
                InGameAssert.IsTrue(!drawn.gameObject.activeSelf, "the drawn flag stays with the planted one");
                ParsekLog.Info(Tag, $"flag: part={suit.name} renderers={renderers} bonesMoved={moved}");
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The helmet lamp of every suit is read off the kerbal and lights on the replay from the moment it was switched on to the moment it was switched off, with stock's own light")]
        public void TheHelmetLampLightsWhenItDid()
        {
            double t0 = Planetarium.GetUniversalTime();
            foreach (AvailablePart suit in Suits())
            {
                KerbalEVA kerbal = suit.partPrefab.FindModuleImplementing<KerbalEVA>();
                Light stock = kerbal.headLamp.GetComponentsInChildren<Light>(true).First();
                var read = new List<PartEvent>();
                var lightsOn = new HashSet<uint>();
                bool was = kerbal.lampOn;
                try
                {
                    foreach (bool on in new[] { false, true, true, false })
                    {
                        kerbal.lampOn = on;
                        PartStatePoller.PollKerbalLamp(suit.partPrefab, lightsOn, t0, read, Tag);
                    }
                }
                finally
                {
                    kerbal.lampOn = was;
                }
                InGameAssert.IsTrue(read.Count == 2, suit.name + ": " + read.Count + " lamp changes read, not 2");

                Recording rec = Doing(suit, t0, new[] { EvaMotion.Idle });
                ModPartModuleGhostTests.AddEvent(rec, t0 + 10.0, read[0].eventType);
                ModPartModuleGhostTests.AddEvent(rec, t0 + 20.0, read[1].eventType);
                ModPartModuleGhostTests.WithGhost(rec, state =>
                {
                    GhostKerbalRig rig = RigOf(state, suit);
                    Transform lamp = rig.DrawnFor(kerbal.headLamp.transform);
                    Light light = lamp != null ? lamp.GetComponentInChildren<Light>(true) : null;
                    InGameAssert.IsNotNull(light, suit.name + ": the ghost's lamp has no light");
                    InGameAssert.IsTrue(light.type == stock.type && light.range == stock.range && light.intensity == stock.intensity
                        && light.spotAngle == stock.spotAngle && light.color == stock.color, suit.name + ": not stock's light");
                    foreach (var at in new[] { (5.0, false), (15.0, true), (25.0, false) })
                    {
                        ModPartModuleGhostTests.Play(rec, state, t0 + at.Item1);
                        InGameAssert.IsTrue(light.isActiveAndEnabled == at.Item2 && lamp.gameObject.activeSelf == at.Item2,
                            $"{suit.name}: at {at.Item1.ToString("F0", Ic)} s light={light.isActiveAndEnabled} lamp={lamp.gameObject.activeSelf}");
                    }
                });
                // An older flight: no change recorded, only the lamp as the snapshot saved it, by the field's own saved name.
                var saved = new ConfigNode("MODULE");
                kerbal.lampOn = true;
                try { kerbal.Fields.Save(saved); }
                finally { kerbal.lampOn = was; }
                Recording old = ModPartModuleGhostTests.Fixture(suit.name, t0,
                    ("KerbalEVA", nameof(KerbalEVA.lampOn), saved.GetValue(nameof(KerbalEVA.lampOn))));
                ModPartModuleGhostTests.WithGhost(old, state =>
                {
                    GhostKerbalRig rig = RigOf(state, suit);
                    Light light = rig.DrawnFor(kerbal.headLamp.transform).GetComponentInChildren<Light>(true);
                    ModPartModuleGhostTests.Play(old, state, t0 + 5.0);
                    InGameAssert.IsTrue(light.isActiveAndEnabled, suit.name + ": a lamp saved as lit is dark on the replay");
                });
                ParsekLog.Info(Tag, $"helmet lamp: part={suit.name} range={stock.range.ToString("F0", Ic)} " +
                    $"intensity={stock.intensity.ToString("F1", Ic)}");
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The helmet and neck ring of every suit are read off the kerbal and off his saved module, and the replay takes them off and puts them on when he did")]
        public void TheHelmetComesOffWhenItDid()
        {
            double t0 = Planetarium.GetUniversalTime();
            foreach (AvailablePart suit in Suits())
            {
                KerbalEVA kerbal = suit.partPrefab.FindModuleImplementing<KerbalEVA>();
                BaseField helmetField = kerbal.Fields["isHelmetEnabled"], ringField = kerbal.Fields["isNeckRingEnabled"];
                InGameAssert.IsTrue(helmetField != null && ringField != null, suit.name + ": stock's helmet fields are not there");
                object helmetWas = helmetField.GetValue(kerbal), ringWas = ringField.GetValue(kerbal);
                var read = new List<PartEvent>();
                var looks = new Dictionary<uint, int>();
                var saved = new ConfigNode("MODULE");
                try
                {
                    foreach (var worn in new[] { (true, true), (false, true), (false, true), (false, false), (true, false) })
                    {
                        helmetField.SetValue(worn.Item1, kerbal);
                        ringField.SetValue(worn.Item2, kerbal);
                        PartStatePoller.PollKerbalLamp(suit.partPrefab, new HashSet<uint>(), t0, read, Tag, looks);
                        if (!worn.Item1 && !worn.Item2) kerbal.Fields.Save(saved);
                    }
                }
                finally
                {
                    helmetField.SetValue(helmetWas, kerbal);
                    ringField.SetValue(ringWas, kerbal);
                }
                read.RemoveAll(e => e.eventType != PartEventType.KerbalHelmetSet);
                InGameAssert.IsTrue(string.Join(",", read.Select(e => ((int)e.value).ToString(Ic)).ToArray()) == "1,0,3",
                    suit.name + ": the helmet changes read are " + string.Join(",", read.Select(e => e.value.ToString(Ic)).ToArray()));

                // The kerbal had it all off as the recording began.
                Recording rec = ModPartModuleGhostTests.Fixture(suit.name, t0,
                    ("KerbalEVA", "isHelmetEnabled", saved.GetValue("isHelmetEnabled")),
                    ("KerbalEVA", "isNeckRingEnabled", saved.GetValue("isNeckRingEnabled")));
                ModPartModuleGhostTests.AddEvent(rec, t0 + 10.0, read[0].eventType, read[0].value);
                ModPartModuleGhostTests.AddEvent(rec, t0 + 20.0, read[2].eventType, read[2].value);
                ModPartModuleGhostTests.WithGhost(rec, state =>
                {
                    GhostKerbalRig rig = RigOf(state, suit);
                    Transform helmet = rig.DrawnFor(kerbal.helmetTransform);
                    Transform ring = kerbal.neckRingTransform != null ? rig.DrawnFor(kerbal.neckRingTransform) : null;
                    InGameAssert.IsTrue(helmet != null && helmet.GetComponentsInChildren<Renderer>(true).Length > 0,
                        suit.name + ": the ghost draws no helmet");
                    foreach (var at in new[] { (5.0, false, false), (15.0, false, true), (25.0, true, true) })
                    {
                        ModPartModuleGhostTests.Play(rec, state, t0 + at.Item1);
                        InGameAssert.IsTrue(helmet.gameObject.activeInHierarchy == at.Item2
                            && (ring == null || ring.gameObject.activeInHierarchy == at.Item3),
                            $"{suit.name}: at {at.Item1.ToString("F0", Ic)} s helmet={helmet.gameObject.activeInHierarchy} " +
                            $"ring={(ring != null ? ring.gameObject.activeInHierarchy.ToString() : "none")}");
                    }
                    GhostPlaybackLogic.RestoreKerbalHelmets(state);
                    InGameAssert.IsTrue(!helmet.gameObject.activeSelf, suit.name + ": a loop's next pass starts with the helmet on");
                    ParsekLog.Info(Tag, $"helmet: part={suit.name} ring={ring != null}");
                });
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A recording without movement changes, as every one made before them, still walks: the movement is worked out from its samples")]
        public void AnOlderFlightsKerbalWalks()
        {
            double t0 = Planetarium.GetUniversalTime();
            AvailablePart suit = Suits()[0];
            CelestialBody body = Planetarium.fetch.Home;
            Recording rec = ModPartModuleGhostTests.Fixture(suit.name, t0);
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i <= 200; i++)
                frames.Add(new TrajectoryPoint
                {
                    ut = t0 + i * 0.1,
                    latitude = i * 0.1 * 0.8 / (body.Radius + 70.0) * 180.0 / Math.PI,
                    altitude = 70.0,
                    recordedGroundClearance = 0.3,
                    bodyName = body.bodyName,
                });
            rec.Points.AddRange(frames);
            rec.TrackSections.Add(new TrackSection
            {
                startUT = t0, endUT = t0 + 20.0, environment = SegmentEnvironment.SurfaceMobile,
                referenceFrame = ReferenceFrame.Absolute, frames = frames,
            });
            rec.SegmentEvents.Add(HeldPartTrack.BuildPoseEvent(t0 + 9.0, "noseCone", null, HeldPartTrack.SourceInventory,
                new Vector3(0f, 0f, 1f), Quaternion.identity));
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                GhostKerbalRig rig = RigOf(state, suit);
                // First drawn in the middle of placing a part: the part in front of him is not one of his.
                GhostHeldPart.Apply(state, rec, t0 + 10.0, GhostVisualBuilder.BuildHeldPartVisual);
                InGameAssert.IsNotNull(state.heldPartVisual, "he holds no part");
                GhostKerbalAnimator.Apply(state, rec, t0 + 10.0, GhostPlaybackLogic.ReplayWouldPlant);
                KerbalMotionTimeline timeline = rig.GetComponent<GhostKerbal>().timeline;
                EvaMotion motion = timeline.Spans[timeline.IndexAt(t0 + 10.0)].motion;
                InGameAssert.IsTrue(timeline.Inferred && motion == EvaMotion.WalkForward, "he does " + motion);
                List<Transform> bones = ByPath(rig.transform).Values.ToList();
                List<Quaternion> before = bones.Select(b => b.localRotation).ToList();
                GhostKerbalAnimator.Apply(state, rec, t0 + 10.3, GhostPlaybackLogic.ReplayWouldPlant);
                int moved = bones.Where((b, i) => Quaternion.Angle(b.localRotation, before[i]) > 2f).Count();
                ParsekLog.Info(Tag, $"worked out: part={suit.name} motion={motion} bonesMovedIn0.3s={moved}");
                InGameAssert.IsTrue(moved >= 6, "his legs stand still: " + moved + " bones moved");
            });
        }

        private const int Tile = 256;
        private const int MotionsPerRow = 5;
        /// <summary>Up from the vessel the test runs on, which would stand in the picture.</summary>
        private const float SheetHeight = 60f;

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Draws every motion to Screenshots/kerbal-motions.png, from the front and, a moment later, from the side")]
        public IEnumerator EveryMotionIsDrawnToASheet()
        {
            double t0 = Planetarium.GetUniversalTime();
            AvailablePart suit = Suits()[0];
            List<EvaMotion> motions = Motions();
            Recording rec = Doing(suit, t0, motions);
            GhostBuildResult build = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(rec, "ParsekTest_KerbalSheet");
            InGameAssert.IsNotNull(build?.root, "no ghost built");
            PartParityCapture camera = PartParityCapture.Create(Tile);
            var rows = new byte[(motions.Count + MotionsPerRow - 1) / MotionsPerRow][][];
            try
            {
                var state = new GhostPlaybackState { ghost = build.root, vesselName = rec.VesselName };
                GhostPlaybackLogic.PopulateGhostInfoDictionaries(state, build);
                Transform vessel = FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.transform : null;
                if (vessel != null) build.root.transform.position = vessel.position + vessel.up * SheetHeight;
                GhostKerbalRig rig = RigOf(state, suit);
                PartParityAabb box = PartParityAabb.FromMinMax(new[] { -0.75, -0.75, -0.75 }, new[] { 0.75, 0.75, 0.75 });
                for (int m = 0; m < motions.Count; m++)
                {
                    if (rows[m / MotionsPerRow] == null) rows[m / MotionsPerRow] = new byte[2 * MotionsPerRow][];
                    KerbalMotionClips.Play play = KerbalMotionClips.Of(motions[m]);
                    double length = rig.lengths[(int)play.clip];
                    for (int side = 0; side < 2; side++)
                    {
                        double into = play.loops ? Settled + 0.35 * length * side : length * (side == 0 ? 0.35 : 0.6);
                        GhostKerbalAnimator.Apply(state, rec, t0 + Spacing * m + into, GhostPlaybackLogic.ReplayWouldPlant);
                        // A skinned mesh takes its bones' new places once a frame.
                        yield return new WaitForEndOfFrame();
                        List<Renderer> body = build.root.GetComponentsInChildren<Renderer>(false)
                            .Where(r => r is MeshRenderer || r is SkinnedMeshRenderer).ToList();
                        PartParityViewShot shot = camera.CaptureSides(rig.transform, box, 0.75,
                            side == 0 ? TestCommandPartParitySweep.ViewSideC : TestCommandPartParitySweep.ViewSideB,
                            body, new IList<Renderer>[] { body }, 1 << build.root.layer | 1 << rig.gameObject.layer);
                        InGameAssert.IsTrue(shot.Error == null, motions[m] + ": " + shot.Error);
                        rows[m / MotionsPerRow][2 * (m % MotionsPerRow) + side] = shot.Sides[0];
                    }
                }
            }
            finally
            {
                camera.Dispose();
                UnityEngine.Object.Destroy(build.root);
            }
            byte[] sheet = PartParityImage.BuildAtlas(rows, 2 * MotionsPerRow, Tile, out int width, out int height);
            string folder = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, "Screenshots");
            Directory.CreateDirectory(folder);
            FileIOUtils.SafeWriteBytes(PartParityPng.EncodeRgba(width, height, sheet), Path.Combine(folder, "kerbal-motions.png"), Tag);
            ParsekLog.Info(Tag, $"sheet drawn: part={suit.name} motions={motions.Count} perRow={MotionsPerRow} order=" +
                string.Join(",", motions.Select(m => m.ToString()).ToArray()));
        }
    }
}
