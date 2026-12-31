using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using static Parsek.InGameTests.FelineRoverGhostTests;
using static Parsek.InGameTests.ModPartModuleGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Mk-33, MOLE and Pathfinder on ghosts (todo WILD-BLUE-LOOKS-ON-REPLAYS), each part compared with the
    /// real one: variants, logo panels, workshops and the mirrored solar panel, the lamps, the landing
    /// gear's brake light and the smoke pipe. Every cell skips when no loaded part carries its module.
    /// </summary>
    public class WildBlueGhostTests
    {
        private const string Category = "WildBlueParts";
        private const string Workshop = ModPartModuleTable.WetWorkshop, Tower = ModPartModuleTable.CoolingTower;
        private const string StockAnimation = "ModuleAnimateGeneric";
        private static readonly string[] Lamps = { "WBILight", "WBIGaslight", "MOLEModuleLight" };
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>The modules that show one group of objects or another, with the button that changes it.</summary>
        private static readonly Dictionary<string, string> Switches = new Dictionary<string, string>
        {
            { ModPartModuleTable.WildBlueMeshHelper, "NextMesh" }, { ModPartModuleTable.WildBlueMeshToggle, "ToggleMeshes" },
            { ModPartModuleTable.MirroredSolarPanel, "MirrorPanel" }, { Workshop, "ConvertToTank" },
            { "WBIConvertibleStorage", "ToggleDecals" }, { "WBIResourceSwitcher", "ToggleDecals" },
            { ModPartModuleTable.DecalsDecal, "ToggleDecal" },
        };

        private static void Judge(string cell, int counted, List<string> wrong, string counts)
        {
            ParsekLog.Info("TestRunner", $"{Category} {cell}: {counts} wrong={wrong.Count}");
            foreach (string line in wrong) ParsekLog.Info("TestRunner", $"{Category} {cell} wrong: {line}");
            InGameAssert.IsTrue(counted > 0, cell + ": nothing changed on any part");
            InGameAssert.IsTrue(wrong.Count == 0, $"{wrong.Count} differ, first {(wrong.Count > 0 ? wrong[0] : "")}");
        }

        // ------------------------------------------------------------- variants, panels, workshops

        private static string ObjectsDifference(Part real, GhostPlaybackState state)
        {
            Transform ghost = GhostVisualBuilder.FindGhostPartTransform(state.ghost, real.persistentId);
            if (ghost == null) return "no part on the ghost";
            foreach (PartModule module in real.Modules)
            {
                if (module == null || !Switches.ContainsKey(module.moduleName)) continue;
                foreach (string name in ModPartPoses.ModuleGroups(ModPartModuleTable.RowsOf(module.moduleName)[0].poses[0], module)
                    .SelectMany(g => g).Where(n => n.Length > 0).Distinct())
                {
                    int onReal = DrawnUnder(real.transform, name), onGhost = DrawnUnder(ghost, name);
                    if (onReal != onGhost) return $"'{name}' draws {onGhost} meshes, the real part {onReal}";
                }
            }
            return null;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Every Wild Blue part with variants, logo panels, a workshop or a mirrored panel: a ghost of the new part and one of the changed part draw what the real one draws, and the recorded changes turn the first into the second")]
        public IEnumerator EverySwitchedPartLooksLikeTheRealOne()
        {
            var wrong = new List<string>();
            int events = 0, parts = 0;
            IEnumerator run = OnEveryRealPart(PartsWith(Switches.Keys.ToArray()), (prefab, real) => CompareSwitches(prefab, real, wrong, n =>
            {
                parts++;
                events += n;
            }), asSaved: true);
            while (run.MoveNext()) yield return run.Current;
            Judge("switches", events, wrong, $"parts={parts} events={events}");
        }

        /// <summary>How many meshes each object of a skin or cover module draws on the real part.</summary>
        private static string Drawn(Part real, PartModule module)
            => string.Join(" ", ModPartPoses.ModuleGroups(ModPartModuleTable.RowsOf(module.moduleName)[0].poses[0], module)
                .SelectMany(g => g).Select(n => DrawnUnder(real.transform, n).ToString(IC)).ToArray());

        private static IEnumerator CompareSwitches(Part prefab, Part real, List<string> wrong, Action<int> done)
        {
            string what = prefab.partInfo.name;
            void Check(string when, Recording rec, double ut) => WithGhost(rec, state =>
            {
                Play(rec, state, ut);
                string problem = ObjectsDifference(real, state);
                if (problem != null) wrong.Add($"{what} {when}: {problem}");
            });
            for (int i = 0; i < 3; i++) yield return null;
            double t0 = Planetarium.GetUniversalTime();
            Recording first = RecordingOf(prefab, real, t0);
            Check("as built", first, t0 + 1.0);

            List<KeyValuePair<PartModule, ModPartPoseEntry>> poses = RecordedPoses(real);
            Dictionary<int, float?> before = poses.ToDictionary(p => p.Value.ordinal, Target);
            foreach (PartModule module in real.Modules.Cast<PartModule>().ToList())
            {
                if (module == null || !Switches.TryGetValue(module.moduleName, out string button)) continue;
                // Fills the list of what the conversion costs, without which the module's own button throws.
                if (module.moduleName == Workshop) ModPartMember.Call(module, "hasRequiredResources");
                // Every one of these has a second look, so a part that stays as it was did not take the press.
                bool answers = module.moduleName == ModPartModuleTable.WildBlueMeshHelper
                    || module.moduleName == ModPartModuleTable.WildBlueMeshToggle;
                string looked = answers ? Drawn(real, module) : null;
                if (!ModPartMember.Call(module, button)) wrong.Add($"{what}: {module.moduleName}.{button} failed");
                else if (answers && looked == Drawn(real, module))
                    wrong.Add($"{what}: the real part did not answer {module.moduleName}.{button} (draws {looked})");
            }
            for (int i = 0; i < 3; i++) yield return null;

            int changes = 0;
            foreach (KeyValuePair<PartModule, ModPartPoseEntry> pose in poses)
            {
                float? now = Target(pose);
                if (now == null || now == before[pose.Value.ordinal]) continue;
                AddPoseEvent(first, real, t0 + 100.0, pose.Value.ordinal, now.Value);
                changes++;
            }
            Check("changed", RecordingOf(prefab, real, t0), t0 + 1.0);
            Check("changed in flight", first, t0 + 101.0);
            done(changes);
        }

        // ------------------------------------------------------------- lamps

        /// <summary>The unlit glows of a ghost's lamp and what it shows, by surface.</summary>
        private static string GhostGlow(ModLampGhostInfo lamp)
            => lamp.glow?.materials == null ? "none" : string.Join("; ", lamp.glow.materials.Select(m => string.Format(IC,
                "{0} shows {1} of {2}", m.material.name, m.material.GetColor(lamp.glow.property), m.onColor)).ToArray());

        private static float GlowError(ModLampGhostInfo lamp, bool lit)
        {
            float worst = 0f;
            if (lamp.glow?.materials == null) return worst;
            foreach (ColorChangerMaterialState m in lamp.glow.materials)
            {
                Color far = m.material.GetColor(lamp.glow.property) - (lit ? m.onColor : m.offColor);
                worst = Mathf.Max(worst, Mathf.Abs(far.r) + Mathf.Abs(far.g) + Mathf.Abs(far.b) + Mathf.Abs(far.a));
            }
            return worst;
        }

        private static string Colours(Transform root)
            => string.Join("; ", root.GetComponentsInChildren<Light>(false).Where(l => l.enabled && l.intensity > 0.001f)
                .Select(l => string.Format(IC, "{0} {1:F2} {2:F2} {3:F2}", l.name, l.color.r, l.color.g, l.color.b))
                .OrderBy(l => l, StringComparer.Ordinal).ToArray());

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Every Wild Blue lamp: the ghost casts the light the real part casts, in its colour and strength, from its start and from the recorded switch, its lens glows, and it goes dark again")]
        public IEnumerator EveryLampShinesLikeTheRealOne()
        {
            var wrong = new List<string>();
            int lamps = 0, lights = 0;
            List<Part> found = PartsWith(Lamps.Concat(new[] { StockAnimation }).ToArray())
                .Where(p => ModPartModulePoll.ModuleNames(p).Any(m => IsTestedLamp(m, p.partInfo.name))).ToList();
            if (found.Count == 0) InGameAssert.Skip("no loaded part carries a Wild Blue lamp");
            IEnumerator run = OnEveryRealPart(found, (prefab, real) => CompareLamp(prefab, real, wrong, lit =>
            {
                lamps++;
                lights += lit;
            }));
            while (run.MoveNext()) yield return run.Current;
            Judge("lamps", lights, wrong, $"lamps={lamps} lights={lights}");
        }

        /// <summary>A Wild Blue lamp, or the stock animation that lights Mk-33's gear without their plugin.</summary>
        private static bool IsTestedLamp(string module, string part)
            => Lamps.Contains(module) || module == StockAnimation && ModPartModuleTable.Covers(module, part);

        private static IEnumerator CompareLamp(Part prefab, Part real, List<string> wrong, Action<int> done)
        {
            string what = prefab.partInfo.name;
            int place = Enumerable.Range(0, real.Modules.Count).First(m => IsTestedLamp(real.Modules[m]?.moduleName, what));
            PartModule module = real.Modules[place];
            int number = ModPartLamps.Number(place);
            bool stock = module.moduleName == StockAnimation;
            ModPartModuleTable.TryGetRow(module.moduleName, ModPartStateFamily.Lamp, out ModPartModuleRow row);
            if (!stock)
            {
                // A single part has no power, and the lamp switches itself off without.
                SetField(module, "ecRequired", 0.0);
                SetField(module, "red", 0.25f);
                SetField(module, "level", 0.5f);
            }
            IEnumerator wait = Seconds(0.5f);
            while (wait.MoveNext()) yield return wait.Current;
            double t0 = Planetarium.GetUniversalTime();
            Recording dark = RecordingOf(prefab, real, t0);
            if (!(ModPartModulePoll.LampNumbers(real) ?? new List<int>()).Contains(number)) wrong.Add($"{what}: lamp {number} is not recorded");

            string button = stock ? "Toggle" : module.moduleName == "MOLEModuleLight" ? "ToggleLights" : "ToggleAnimation";
            ModPartMember.Call(module, button);
            // The longest of the clips takes 2 s.
            wait = Seconds(3f);
            while (wait.MoveNext()) yield return wait.Current;
            if (row.Classify(ModPartMember.ReadText(module, row.stateField)) != ModPartStateRead.On)
                wrong.Add($"{what}: the switch did nothing");
            List<string> lit = LitLights(real.transform);
            string colours = Colours(real.transform);
            void Check(string when, Recording rec, double ut, bool on) => WithGhost(rec, state =>
            {
                Play(rec, state, ut);
                Transform ghost = GhostVisualBuilder.FindGhostPartTransform(state.ghost, real.persistentId);
                ModLampGhostInfo lamp = GhostPlaybackLogic.ModLampOf(state, real.persistentId, number);
                if (ghost == null || lamp == null)
                {
                    wrong.Add($"{what} {when}: the ghost has no lamp {number}");
                    return;
                }
                List<string> shown = LitLights(ghost), wanted = on ? lit : new List<string>();
                if (!shown.SequenceEqual(wanted))
                    wrong.Add($"{what} {when}: lights [{string.Join("; ", shown.ToArray())}], the real part [{string.Join("; ", wanted.ToArray())}]");
                else if (on && Colours(ghost) != colours) wrong.Add($"{what} {when}: colours [{Colours(ghost)}], the real part [{colours}]");
                if (lit.Count == 0 && lamp.glow == null) wrong.Add($"{what} {when}: neither light nor glow");
                if (GlowError(lamp, on) > 0.02f) wrong.Add($"{what} {when}: glow {GhostGlow(lamp)}");
                if (on) ParsekLog.Info("TestRunner", $"{Category} lamp {what} {when}: lights [{string.Join("; ", shown.ToArray())}] " +
                    $"glow [{GhostGlow(lamp)}] real glow [{RealGlows(real)}]");
            });
            void Switch(double after, PartEventType type) => dark.PartEvents.Add(new PartEvent
            {
                ut = t0 + after, partPersistentId = real.persistentId, partName = what, eventType = type, moduleIndex = number,
            });
            Check("dark at the start", dark, t0 + 1.0, false);
            Check("lit at the start", RecordingOf(prefab, real, t0), t0 + 1.0, true);
            Switch(100.0, PartEventType.LightOn);
            Check("lit in flight", dark, t0 + 110.0, true);
            Switch(200.0, PartEventType.LightOff);
            Check("dark again", dark, t0 + 210.0, false);
            done(lit.Count + 1);
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Mk-33's brake light: Parsek reads the real one on with the brakes and off without, and the ghost's lens takes the real lens's colour")]
        public IEnumerator TheBrakeLightFollowsTheBrakes()
        {
            var wrong = new List<string>();
            int seen = 0;
            List<Part> gears = PartsWith(ModPartModuleTable.StatusLight)
                .Where(p => ModPartModuleTable.Covers(ModPartModuleTable.StatusLight, p.partInfo.name)).ToList();
            if (gears.Count == 0) InGameAssert.Skip("Mk-33 is not installed");
            IEnumerator run = OnEveryRealPart(gears, (prefab, real) => CompareBrakeLight(prefab, real, wrong, () => seen++));
            while (run.MoveNext()) yield return run.Current;
            Judge("brakes", seen, wrong, $"gears={seen}");
        }

        private static IEnumerator CompareBrakeLight(Part prefab, Part real, List<string> wrong, Action done)
        {
            string what = prefab.partInfo.name;
            var light = real.FindModuleImplementing<ModuleStatusLight>();
            int number = ModPartLamps.Number(real.Modules.IndexOf(light));
            ModPartModuleTable.TryGetRow(ModPartModuleTable.StatusLight, ModPartStateFamily.Lamp, out ModPartModuleRow row);
            for (int i = 0; i < 3; i++) yield return null;
            double t0 = Planetarium.GetUniversalTime();
            foreach (bool on in new[] { true, false })
            {
                // What the brake module calls with the brakes pressed and released.
                light.SetStatus(on);
                if (ModPartMember.ReadText(light, row.stateField) != on.ToString()) wrong.Add($"{what}: IsOn does not say {on}");
                Color wanted = real.FindModelComponent<MeshRenderer>(light.lightMeshRendererName).material.GetColor(light.lightMatPropertyName);
                Recording rec = RecordingOf(prefab, real, t0);
                rec.PartEvents.Add(new PartEvent
                {
                    ut = t0 + 100.0, partPersistentId = real.persistentId, partName = what,
                    eventType = on ? PartEventType.LightOn : PartEventType.LightOff, moduleIndex = number,
                });
                WithGhost(rec, state =>
                {
                    Play(rec, state, t0 + 101.0);
                    ModLampGhostInfo lamp = GhostPlaybackLogic.ModLampOf(state, real.persistentId, number);
                    if (lamp?.glow == null)
                    {
                        wrong.Add($"{what}: the ghost has no brake light");
                        return;
                    }
                    Color shown = lamp.glow.materials[0].material.GetColor(light.lightMatPropertyName);
                    if (Mathf.Abs(shown.r - wanted.r) + Mathf.Abs(shown.g - wanted.g) + Mathf.Abs(shown.b - wanted.b) > 0.01f)
                        wrong.Add($"{what} {(on ? "braking" : "rolling")}: the lens shows {shown}, not {wanted}");
                });
            }
            done();
        }

        // ------------------------------------------------------------- the smoke pipe

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Pathfinder's smoke pipe: the ghost smokes when the real one does, folded, unfolded, switched off and on again")]
        public IEnumerator TheSmokePipeSmokesLikeTheRealOne()
        {
            var wrong = new List<string>();
            int changes = 0;
            IEnumerator run = OnEveryRealPart(PartsWith(Tower), (prefab, real) => CompareSmoke(prefab, real, wrong, n => changes += n));
            while (run.MoveNext()) yield return run.Current;
            Judge("smoke", changes, wrong, $"changes={changes}");
        }

        private static IEnumerator CompareSmoke(Part prefab, Part real, List<string> wrong, Action<int> done)
        {
            string what = prefab.partInfo.name;
            PartModule tower = real.Modules.Cast<PartModule>().First(m => m.moduleName == Tower);
            KSPParticleEmitter emitter = real.GetComponentInChildren<KSPParticleEmitter>(true);
            InGameAssert.IsNotNull(emitter, what + " has no emitter");
            for (int i = 0; i < 3; i++) yield return null;
            KeyValuePair<PartModule, ModPartPoseEntry> pose = RecordedPoses(real).Single(p => p.Value.row.kind == ModPoseKind.Emit);
            double t0 = Planetarium.GetUniversalTime(), at = t0;
            Recording whole = RecordingOf(prefab, real, t0);
            float? last = Target(pose);
            int changes = 0;
            void Check(string when, Recording rec, double ut) => WithGhost(rec, state =>
            {
                Play(rec, state, ut);
                ModPoseGhostInfo smoke = state.synthesizedMotionInfos?.modPoses?.Find(p => p.emitters != null);
                if (smoke == null || smoke.emitters.Count == 0) wrong.Add($"{what} {when}: the ghost has no smoke");
                else if (smoke.emitters.Exists(e => e.emitter == null || !Equals(e.emitField.GetValue(e.emitter), emitter.emit)))
                    wrong.Add($"{what} {when}: the ghost {(emitter.emit ? "does not smoke" : "smokes")}");
            });
            Check("folded", whole, t0 + 1.0);
            foreach (string button in new[] { "ToggleInflation", "ToggleCooling", "ToggleCooling", "ToggleInflation" })
            {
                if (!ModPartMember.Call(tower, button)) wrong.Add($"{what}: {button} failed");
                for (int i = 0; i < 3; i++) yield return null;
                float? now = Target(pose);
                at += 100.0;
                if (now == last) wrong.Add($"{what} after {button}: no change is recorded");
                else
                {
                    AddPoseEvent(whole, real, at, pose.Value.ordinal, now ?? 0f);
                    changes++;
                }
                last = now;
                Check("after " + button + " in flight", whole, at + 1.0);
                Check("after " + button + " at the start", RecordingOf(prefab, real, t0), t0 + 1.0);
            }
            done(changes);
        }
    }
}
