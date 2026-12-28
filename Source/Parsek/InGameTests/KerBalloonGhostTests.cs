using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// KerBalloons balloons on ghosts (todo KERBALLOONS-SUPPORT): the states of a balloon part on its
    /// recorded events, and the flown ship's own balloon beside its ghost. Each cell skips without the mod.
    /// </summary>
    public class KerBalloonGhostTests
    {
        private const string Category = "KerBalloonGhost";
        private const double MinPressure = 5.0, MaxPressure = 102.0, MinScale = 1.0, MaxScale = 5.0;
        private const float PlaceMeters = 0.1f, TurnDegrees = 5f, SizeShare = 0.03f;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>A one-part ship of a balloon as the editor saves a small Kerbin one.</summary>
        private static Recording Balloon(double t0, bool inflated)
        {
            Part prefab = ModPartModuleGhostTests.FindPrefab(KerBalloonModule.ModuleName);
            string module = KerBalloonModule.ModuleName, full = inflated ? "True" : "False";
            return ModPartModuleGhostTests.Fixture(prefab, t0,
                (module, KerBalloonModule.InflatedField, full), (module, KerBalloonModule.HasInflatedField, full),
                (module, KerBalloonModule.InflatingField, "False"), (module, KerBalloonModule.DeflatingField, "False"),
                (module, KerBalloonModule.BurstField, "False"),
                (module, KerBalloonModule.MinPressureField, MinPressure.ToString("R", IC)),
                (module, KerBalloonModule.MaxPressureField, MaxPressure.ToString("R", IC)),
                (module, KerBalloonModule.MinScaleField, MinScale.ToString("R", IC)),
                (module, KerBalloonModule.MaxScaleField, MaxScale.ToString("R", IC)),
                (module, KerBalloonModule.RopeNameField, KerBalloonModule.ModelRopeName));
        }

        private static KerBalloonGhost BalloonOf(GhostPlaybackState state)
        {
            List<ModPoseGhostInfo> poses = state.synthesizedMotionInfos?.modPoses;
            for (int i = 0; poses != null && i < poses.Count; i++)
                if (poses[i].balloon != null) return poses[i].balloon;
            InGameAssert.Fail("the ghost has no balloon");
            return null;
        }

        private static bool Shown(Transform t) => t.gameObject.activeSelf;

        private static double FullSizeAt(Vector3 position)
            => KerBalloonModule.FullScale(FlightGlobals.getStaticPressure(position),
                MinPressure, MaxPressure, MinScale, MaxScale);

        /// <summary>Puts the ghost beside the flown ship, on its side, so its place in the air is a real one.</summary>
        private static void PlaceBesideTheShip(GhostPlaybackState state)
        {
            Vessel ship = FlightGlobals.ActiveVessel;
            InGameAssert.IsNotNull(ship, "needs a flown ship");
            Vector3 up = ship.upAxis;
            Transform root = state.ghost.transform;
            root.position = (Vector3)ship.CoMD + up * 60f;
            root.rotation = Quaternion.FromToRotation(Vector3.up, Vector3.ProjectOnPlane(Vector3.forward, up).normalized);
        }

        private static void AssertUpright(KerBalloonGhost b, string when)
        {
            Vector3 up = (b.balloon.position - (Vector3)FlightGlobals.currentMainBody.position).normalized;
            InGameAssert.IsTrue(Vector3.Angle(b.balloon.forward, up) < 0.5f, when + ": the balloon points up");
            InGameAssert.IsTrue(Vector3.Angle(b.rope.forward, up) < 0.5f, when + ": the rope points up");
            InGameAssert.IsTrue((b.balloon.position - b.ropeEnd.position).magnitude < 0.01f,
                when + ": the balloon hangs at the rope's end");
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A KerBalloons balloon is folded under its cap, fills in 4 s to the size the air gives it, points up on a tilted ship, empties in 2 s and is gone")]
        public void TheBalloonFollowsItsEvents()
        {
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = Balloon(t0, false);
            ModPartModuleGhostTests.AddEvent(rec, t0 + 10.0, PartEventType.ModulePoseSet, KerBalloonModule.Inflated);
            ModPartModuleGhostTests.AddEvent(rec, t0 + 100.0, PartEventType.ModulePoseSet, KerBalloonModule.GoneFrom(0.98));
            ModPartModuleGhostTests.AddEvent(rec, t0 + 200.0, PartEventType.ModulePoseSet, KerBalloonModule.Packed);
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                PlaceBesideTheShip(state);
                KerBalloonGhost b = BalloonOf(state);
                InGameAssert.IsTrue(b.rope != null && b.cap != null && b.ropeEnd != null, "rope, cap and rope end resolve");

                ModPartModuleGhostTests.Play(rec, state, t0 + 5.0);
                InGameAssert.IsTrue(Shown(b.cap), "packed: the cap is on");
                InGameAssert.IsTrue(b.balloon.localScale.x < 0.05f, "packed: the balloon is folded");

                ModPartModuleGhostTests.Play(rec, state, t0 + 12.0);
                double full = FullSizeAt(b.balloon.parent.position);
                InGameAssert.IsFalse(Shown(b.cap), "filling: the cap is off");
                InGameAssert.IsTrue(Math.Abs(b.balloon.localScale.x / full - 0.5) < SizeShare,
                    string.Format(IC, "half full after 2 s: size {0:F3} of {1:F3}", b.balloon.localScale.x, full));
                AssertUpright(b, "filling");

                ModPartModuleGhostTests.Play(rec, state, t0 + 50.0);
                InGameAssert.IsTrue(Math.Abs(b.balloon.localScale.x / full - 1.0) < SizeShare,
                    string.Format(IC, "full: size {0:F3} of {1:F3}", b.balloon.localScale.x, full));
                AssertUpright(b, "full");

                ModPartModuleGhostTests.Play(rec, state, t0 + 101.0);
                InGameAssert.IsTrue(Math.Abs(b.balloon.localScale.x / full - 0.48) < SizeShare,
                    string.Format(IC, "let out for 1 s: size {0:F3} of {1:F3}", b.balloon.localScale.x, full));
                ModPartModuleGhostTests.Play(rec, state, t0 + 110.0);
                InGameAssert.IsFalse(Shown(b.balloon) || Shown(b.rope) || Shown(b.cap), "let out: balloon, rope and cap are gone");

                ModPartModuleGhostTests.Play(rec, state, t0 + 201.0);
                InGameAssert.IsTrue(Shown(b.balloon) && Shown(b.cap), "repacked: the cap is back on");
                InGameAssert.IsTrue(b.balloon.localScale.x < 0.05f, "repacked: the balloon is folded");
                ParsekLog.Info("TestRunner", string.Format(IC, "KerBalloonGhost states passed: fullSize={0:F3}", full));
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A recording that starts with a full KerBalloons balloon shows it full at once, and a burst takes it away at once")]
        public void AFullBalloonBursts()
        {
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = Balloon(t0, true);
            ModPartModuleGhostTests.AddEvent(rec, t0 + 100.0, PartEventType.ModulePoseSet, KerBalloonModule.Gone);
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                PlaceBesideTheShip(state);
                KerBalloonGhost b = BalloonOf(state);
                ModPartModuleGhostTests.Play(rec, state, t0);
                InGameAssert.IsFalse(Shown(b.cap), "full at the start: the cap is off");
                InGameAssert.IsTrue(Math.Abs(b.balloon.localScale.x / FullSizeAt(b.balloon.parent.position) - 1.0) < SizeShare,
                    "full at the start");
                ModPartModuleGhostTests.Play(rec, state, t0 + 100.0);
                InGameAssert.IsFalse(Shown(b.balloon) || Shown(b.rope), "a burst balloon is gone at once");
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The flown ship's own KerBalloons balloon and the ghost of the same ship at the same place stand alike: shown parts, place, tilt and size")]
        public IEnumerator TheShipsBalloonAndItsGhostMatch()
        {
            Vessel ship = FlightGlobals.ActiveVessel;
            if (ship == null || ship.packed) InGameAssert.Skip("needs a flown, unpacked ship");
            Part part = ship.parts.Find(p => ModPartModulePoll.ModuleNames(p).Contains(KerBalloonModule.ModuleName));
            if (part == null) InGameAssert.Skip("the flown ship has no KerBalloons balloon");
            PartModule module = null;
            foreach (PartModule m in part.Modules)
                if (m.moduleName == KerBalloonModule.ModuleName) module = m;
            float? state = KerBalloonModule.StateInNode(SavedModule(module));
            InGameAssert.IsTrue(state.HasValue, "the balloon's state is read");

            // The mod poses its balloon in the physics step, so the comparison waits for one.
            yield return new WaitForFixedUpdate();
            yield return null;
            GhostCoOrbitalRig.LiveGhost ghost = null;
            try
            {
                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromLiveVessel(ship, "parsektest-kerballoon",
                    "ParsekTest_KerBalloon", out ghost, out string fail), "no ghost: " + fail);
                Transform drawnPart = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, part.persistentId);
                InGameAssert.IsNotNull(drawnPart, "the ghost has the balloon part");
                Transform root = ghost.State.ghost.transform;
                root.rotation = part.transform.rotation * Quaternion.Inverse(drawnPart.rotation) * root.rotation;
                root.position += part.transform.position - drawnPart.position;
                GhostPlaybackLogic.UpdateKerBalloons(ghost.State, Planetarium.GetUniversalTime());

                KerBalloonGhost b = BalloonOf(ghost.State);
                Transform balloon = Live(module, "balloonObject"), rope = Live(module, "ropeObject"), cap = Live(module, "capObject");
                bool shownAlike = Shown(b.balloon) == Shown(balloon) && Shown(b.rope) == Shown(rope) && Shown(b.cap) == Shown(cap);
                float off = (b.balloon.position - balloon.position).magnitude;
                float turned = Quaternion.Angle(b.balloon.rotation, balloon.rotation);
                float ropeTurned = Quaternion.Angle(b.rope.rotation, rope.rotation);
                float drawnSize = b.balloon.lossyScale.x, liveSize = balloon.lossyScale.x;
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "KerBalloonGhost match: state={0} shownAlike={1} offM={2:F3} turnDeg={3:F2} ropeTurnDeg={4:F2} size={5:F3} liveSize={6:F3} altitude={7:F0}",
                    state.Value, shownAlike, off, turned, ropeTurned, drawnSize, liveSize, ship.altitude));
                InGameAssert.IsTrue(shownAlike, "balloon, rope and cap are shown alike");
                if (state.Value != KerBalloonModule.Inflated) yield break;
                InGameAssert.IsTrue(off < PlaceMeters, string.Format(IC, "the balloon is off by {0:F3} m", off));
                InGameAssert.IsTrue(turned < TurnDegrees && ropeTurned < TurnDegrees,
                    string.Format(IC, "turned by {0:F2} degrees, the rope by {1:F2}", turned, ropeTurned));
                InGameAssert.IsTrue(Math.Abs(drawnSize / liveSize - 1f) < SizeShare,
                    string.Format(IC, "size {0:F3}, live {1:F3}", drawnSize, liveSize));
            }
            finally
            {
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
            }
        }

        private static ConfigNode SavedModule(PartModule module)
        {
            var node = new ConfigNode("MODULE");
            module.Save(node);
            return node;
        }

        private static Transform Live(PartModule module, string field)
        {
            var found = module.GetType().GetField(field)?.GetValue(module) as GameObject;
            InGameAssert.IsNotNull(found, "the mod's module has " + field);
            return found.transform;
        }
    }
}
