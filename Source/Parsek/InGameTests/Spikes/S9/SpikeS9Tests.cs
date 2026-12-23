using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using KSP.UI.Screens.DebugToolbar.Screens.Contract;
using UnityEngine;

namespace Parsek.InGameTests.Spikes
{
    /// <summary>
    /// S9's lanes: press every stock debug control and count the lines each press left. One
    /// category per lane step; every answer is a CHECK line. Presses change the career, so each
    /// lane ends without a save and the milestone ways each start their own process.
    /// </summary>
    public class SpikeS9InGameTests
    {
        private const string Id = SpikeS9Format.SpikeId;

        private static void Begin()
        {
            if (!SpikeHost.IsArmed(Id)) InGameAssert.Skip("PARSEK_SPIKE does not name S9");
            SpikeCheck.That(Id, HighLogic.LoadedScene.ToString(), "s9.hooks",
                SpikeS9Cheats.HooksMissing == 0 && SpikeS9Cheats.HooksApplied == SpikeS9Hooks.All().Count,
                "applied=" + SpikeS9Cheats.HooksApplied + " missing=" + SpikeS9Cheats.HooksMissing,
                "applied=" + SpikeS9Hooks.All().Count + " missing=0");
        }

        private static IEnumerator PressGroup(string group)
        {
            foreach (SpikeS9Tool tool in SpikeS9Table.Group(group))
            {
                var presses = new List<SpikeS9Press>();
                yield return SpikeS9Driver.Run(tool, presses);
                SpikeS9Driver.Report(tool, presses);
            }
        }

        private static List<SpikeS9Tool> Switches(string group) => SpikeS9Table.Group(group).Where(t => t.IsSwitch).ToList();

        // ---- Space Center ----

        [InGameTest(Category = "SpikeS9Career", Scene = GameScenes.SPACECENTER,
            Description = "Spike S9: presses every Space Center debug control (career, contracts, max buttons, kerbal, physics, difficulty, console) and counts what a mod sees")]
        public IEnumerator PressSpaceCenterTools()
        {
            Begin();
            Legacy();
            yield return PressGroup(SpikeS9Table.Career);
            yield return SpikeShot.Take(Id, "s9-career-page");
            yield return PressContracts();
            yield return PressGroup(SpikeS9Table.Max);
            yield return PressGroup(SpikeS9Table.Kerbal);
            yield return PressGroup(SpikeS9Table.Physics);
            yield return SpikeS9Driver.RunSwitches(Switches(SpikeS9Table.Difficulty));
            yield return PressGroup(SpikeS9Table.Console);
            SpikeS9Driver.Close();
            SpikeS9Driver.AssertMeasured();
        }

        private static readonly string[] GenerateButtons = { "trivialButton", "significantButton", "exceptionalButton" };
        private static readonly string[] GenerateHandlers = { "OnTrivialClicked", "OnSignificantClicked", "OnExceptionalClicked" };

        private static List<ScreenContractExistingItem> Rows(Component list)
            => list.GetComponentsInChildren<ScreenContractExistingItem>(false).Where(i => i.contract != null).ToList();

        private static IEnumerator PressRows(string id, ScreenContractList.ScreenContractListMode mode, int count, bool cancellableFirst)
        {
            SpikeS9Tool tool = SpikeS9Table.Tool(id).Times(Math.Max(1, count));
            var presses = new List<SpikeS9Press>();
            yield return SpikeS9Driver.Open(typeof(ScreenContractList), c => ((ScreenContractList)c).mode == mode);
            Component list = SpikeS9Driver.Page;
            // Stock rebuilds the rows in the next Update, so each press finds its row again.
            yield return SpikeS9Driver.Run(tool, presses, i => list == null ? null
                : Rows(list).OrderBy(r => cancellableFirst == r.rightButton.interactable ? 0 : 1).FirstOrDefault());
            SpikeS9Driver.Report(tool, presses);
        }

        private static IEnumerator PressContracts()
        {
            // Nine offers: three contract types, three difficulty buttons each. A type that cannot
            // be generated still runs the handler; only the number of offers differs.
            SpikeS9Tool generate = SpikeS9Table.Tool("contract-generate");
            yield return SpikeS9Driver.Open(typeof(ScreenAddContracts));
            Component page = SpikeS9Driver.Page;
            var items = page == null ? new List<ScreenContractNewItem>()
                : page.GetComponentsInChildren<ScreenContractNewItem>(false).Where(i => i.ContractType != null)
                    .OrderBy(i => Array.IndexOf(new[] { "SurveyContract", "CollectScience", "PartTest" }, i.ContractType.Name)).Reverse().ToList();
            var presses = new List<SpikeS9Press>();
            yield return SpikeS9Driver.Run(generate, presses,
                i => items.Count == 0 ? null : items[Math.Min(i / 3, items.Count - 1)],
                i => new SpikeS9Tool { Control = GenerateButtons[i % 3], Handler = GenerateHandlers[i % 3] });
            SpikeS9Driver.Report(generate, presses);

            int offered = Contracts.ContractSystem.Instance.Contracts.Count(c => c.ContractState == Contracts.Contract.State.Offered);
            SpikeS9Table.PlanContracts(offered, out int accept, out int complete, out int cancel, out int decline);
            SpikeCheck.Info(Id, SpikeS9Table.Contracts, "s9.contract-plan", "offered=" + offered,
                "accept=" + accept + " complete=" + complete + " cancel=" + cancel + " decline=" + decline);
            const ScreenContractList.ScreenContractListMode Offered = ScreenContractList.ScreenContractListMode.Offered,
                Active = ScreenContractList.ScreenContractListMode.Active, Archived = ScreenContractList.ScreenContractListMode.Archived;
            yield return PressRows("contract-accept", Offered, accept, false);
            yield return SpikeShot.Take(Id, "s9-contracts-page");
            yield return PressRows("contract-complete", Active, complete, false);
            yield return PressRows("contract-cancel", Active, cancel, true);
            yield return PressRows("contract-decline", Offered, decline, true);
            yield return PressRows("contract-remove-finished", Archived, 2, true);
            foreach (string id in new[] { "contract-reset-weights", "contract-regenerate", "contract-clear-current", "contract-clear-finished" })
            {
                SpikeS9Tool tool = SpikeS9Table.Tool(id);
                presses = new List<SpikeS9Press>();
                yield return SpikeS9Driver.Run(tool, presses);
                SpikeS9Driver.Report(tool, presses);
            }
        }

        /// <summary>The pre-1.1 cheat window: no code creates it, so only an object in a scene could show it.</summary>
        private static void Legacy()
        {
            DebugToolbar[] all = Resources.FindObjectsOfTypeAll<DebugToolbar>();
            int live = all.Count(d => d.gameObject.activeInHierarchy);
            SpikeCheck.Info(Id, HighLogic.LoadedScene.ToString(), "s9.legacy-window",
                "objects=" + all.Length + " active=" + live, SpikeS9Cheats.Inventory());
            if (live == 0) return;
            DebugToolbar window = all.First(d => d.gameObject.activeInHierarchy);
            foreach (var call in new[]
            {
                Tuple.Create("CheatInFunds", new object[] { 1000.0 }), Tuple.Create("CheatInScience", new object[] { 10f }),
                Tuple.Create("CheatInReputation", new object[] { 10f }), Tuple.Create("CheatInExperience", new object[0]),
            })
            {
                int from = SpikeS9Cheats.Lines.Count;
                for (int i = 0; i < SpikeS9Table.N; i++)
                    AccessTools.Method(typeof(DebugToolbar), call.Item1, call.Item2.Select(a => a.GetType()).ToArray()).Invoke(window, call.Item2);
                int seen = SpikeS9Cheats.Lines.Skip(from).Count(l => l.Kind == SpikeS9Format.KindObserved
                    && l.Entry == "DebugToolbar." + call.Item1);
                SpikeCheck.That(Id, "legacy", "s9.press.legacy." + call.Item1, seen == SpikeS9Table.N,
                    "lines=" + seen, "lines=" + SpikeS9Table.N, "class=entry point; called by method, the window itself was not opened");
            }
        }

        // ---- flight ----

        [InGameTest(Category = "SpikeS9Flight", Scene = GameScenes.FLIGHT,
            Description = "Spike S9: presses the cheat switches, gravity, comets, teleports, repair in flight and counts what a mod sees")]
        public IEnumerator PressFlightTools()
        {
            Begin();
            Legacy();
            yield return SpikeS9Driver.RunSwitches(Switches(SpikeS9Table.Toggles));
            yield return SpikeShot.Take(Id, "s9-cheats-page");
            yield return PressGravity();
            foreach (SpikeS9Tool tool in SpikeS9Table.Group(SpikeS9Table.Comets).Where(t => t.Id != "comet-kill"))
            {
                var presses = new List<SpikeS9Press>();
                yield return SpikeS9Driver.Run(tool, presses);
                SpikeS9Driver.Report(tool, presses);
            }
            yield return PressTeleports();
            var kills = new List<SpikeS9Press>();
            SpikeS9Tool kill = SpikeS9Table.Tool("comet-kill");
            yield return SpikeS9Driver.Run(kill, kills);
            SpikeS9Driver.Report(kill, kills);
            yield return PressGroup(SpikeS9Table.Repair);
            SpikeS9Driver.Close();
            SpikeS9Driver.AssertMeasured();
        }

        private static IEnumerator PressGravity()
        {
            foreach (SpikeS9Tool tool in SpikeS9Table.Group(SpikeS9Table.Gravity))
            {
                var presses = new List<SpikeS9Press>();
                yield return SpikeS9Driver.Run(tool, presses, null, null,
                    tool.Control == "factorSlider" ? i => 2f + i : (Func<int, float>)null);
                SpikeS9Driver.Report(tool, presses);
            }
            double worst = FlightGlobals.Bodies.Max(b => Math.Abs(b.GeeASL - b.gMagnitudeAtCenter / (b.Radius * b.Radius) / PhysicsGlobals.GravitationalAcceleration));
            SpikeCheck.Info(Id, SpikeS9Table.Gravity, "s9.gravity-unchanged", "largest difference " + SpikeCheck.N(worst, "0.000000") + " g",
                "surface gravity of every body against its own mass after the presses");
        }

        private static Vessel CometTarget()
            => FlightGlobals.Vessels.FirstOrDefault(v => v != null && v != FlightGlobals.ActiveVessel && v.vesselType == VesselType.SpaceObject
                && !v.loaded && v.protoVessel != null && v.protoVessel.situation == Vessel.Situations.ORBITING);

        private static IEnumerator PressTeleports()
        {
            foreach (SpikeS9Tool row in SpikeS9Table.Group(SpikeS9Table.Teleport))
            {
                SpikeS9Tool tool = row;
                Vessel target = CometTarget();
                yield return SpikeS9Driver.Open(tool.Page);
                Component page = SpikeS9Driver.Page;
                if (page is SetPosition position) position.overrideSafetyCheck.isOn = true;
                if (tool.Id == "rendezvous" && page is SetOrbit orbit)
                    for (int i = 0; i < FlightGlobals.Vessels.Count && !ReferenceEquals(SelectedVessel(orbit), target); i++)
                        orbit.vesselForwardButton.onClick.Invoke();
                if (tool.Command != null)
                {
                    tool = tool.Times(tool.Presses);
                    tool.Command = string.Format(CultureInfo.InvariantCulture, tool.Command, FlightGlobals.Vessels.IndexOf(target));
                }
                int before = Taken();
                var presses = new List<SpikeS9Press>();
                yield return SpikeS9Driver.Run(tool, presses, null, null, null, press =>
                {
                    for (int now = Taken(); before < now; before++)
                        SpikeS9Cheats.Emit(SpikeS9Format.KindParsek, "-", "driver", SpikeS9Table.TeleportTaken, SpikeS9Format.NoScope, 0,
                            "outcome=" + (CheatTeleportTestMode.LastOutcome ?? "dialog"));
                    PopupDialog.DismissPopup(CheatTeleportTestMode.ConfirmDialogName);
                });
                if (target == null) presses.ForEach(p => p.Note = "no comet to aim at");
                SpikeS9Driver.Report(tool, presses);
            }
        }

        private static Vessel SelectedVessel(SetOrbit page)
            => (Vessel)AccessTools.Property(typeof(SetOrbit), "SelectedVessel").GetValue(page, null);

        /// <summary>Every player teleport Parsek answered: a dialog, or a refusal (a test batch is running).</summary>
        private static int Taken() => CheatTeleportTestMode.DialogsShown + CheatTeleportTestMode.OutcomeSeq;

        [InGameTest(Category = "SpikeS9Direct", Scene = GameScenes.FLIGHT,
            Description = "Spike S9: calls stock's SetShipOrbit three times outside every button, as another mod would, and counts PostOrbitSet")]
        public IEnumerator TeleportByMethod()
        {
            Begin();
            int body = FlightGlobals.GetHomeBodyIndex();
            double radius = FlightGlobals.Bodies[body].Radius;
            var counts = new List<int>();
            for (int i = 0; i < SpikeS9Table.N; i++)
            {
                int from = SpikeS9Cheats.Lines.Count;
                FlightGlobals.fetch.SetShipOrbit(body, 0.0, radius + 200000.0 + 10000.0 * i, 0.0, 0.0, 0.0, 0.0, 0.0);
                yield return new WaitForSecondsRealtime(3f);
                counts.Add(SpikeS9Cheats.Lines.Skip(from).Count(l => l.Kind == SpikeS9Format.KindObserved && l.Tool == "post-orbit-set"));
            }
            SpikeCheck.That(Id, SpikeS9Table.Teleport, "s9.press.teleport-by-method", counts.All(c => c == 1),
                "post-orbit-set=" + string.Join(",", counts), "post-orbit-set=1 each",
                "class=entry point; a teleport no button started runs as stock and passes PostOrbitSet");
        }

        // ---- milestones completed outside a flight ----

        [InGameTest(Category = "SpikeS9MsRight", Scene = GameScenes.SPACECENTER,
            Description = "Spike S9: right click on Max Progression, on a fresh career: which milestones complete and what a mod sees")]
        public IEnumerator MilestonesRightClick() => Milestones("max-progress-right");

        [InGameTest(Category = "SpikeS9MsLeft", Scene = GameScenes.SPACECENTER,
            Description = "Spike S9: left click on Max Progression, on a fresh career: which milestones complete and what a mod sees")]
        public IEnumerator MilestonesLeftClick() => Milestones("max-progress-left");

        [InGameTest(Category = "SpikeS9MsConsole", Scene = GameScenes.SPACECENTER,
            Description = "Spike S9: console b4d455, on a fresh career: which milestones complete and what a mod sees")]
        public IEnumerator MilestonesConsole() => Milestones("console-b4d455");

        private static void Walk(ProgressTree tree, HashSet<string> skipped, bool cheatable, List<ProgressNode> all, List<ProgressNode> reachable)
        {
            for (int i = 0; tree != null && i < tree.Count; i++)
            {
                ProgressNode n = tree[i];
                if (n == null) continue;
                bool on = cheatable && !(n is KSPAchievements.PointOfInterest p && skipped.Contains(PoiKey(p)));
                all.Add(n);
                if (on) reachable.Add(n);
                Walk(n.Subtree, skipped, on, all, reachable);
            }
        }

        private static string PoiKey(KSPAchievements.PointOfInterest p) => p.name + "@" + p.body;

        private static string Name(ProgressNode n) => SpikeS9Cheats.NodeId(n);

        private static readonly string[] MilestoneHeader =
            { "session", "way", "press", "milestone", "ut", "entry_ut", "events", "completed", "has_entry_line" };

        private static IEnumerator Milestones(string way)
        {
            Begin();
            var skipped = new HashSet<string>();
            var pois = AccessTools.Field(typeof(ProgressTracking), "NonCheatablePOIs").GetValue(ProgressTracking.Instance)
                as List<KSPAchievements.PointOfInterest>;
            if (pois != null)
                foreach (var p in pois) skipped.Add(PoiKey(p));
            var all = new List<ProgressNode>();
            var reachable = new List<ProgressNode>();
            Walk(ProgressTracking.Instance.achievementTree, skipped, true, all, reachable);
            int doneBefore = all.Count(n => n.IsComplete);
            InGameAssert.IsTrue(doneBefore == 0, "the career is not fresh: " + doneBefore + " milestones are already complete");

            SpikeS9Tool tool = SpikeS9Table.Tool(way);
            int expected = way == "max-progress-left" ? reachable.Count : 4;
            tool = tool.With(SpikeS9Format.KindObserved, "CheatComplete", expected);
            var pressed = new List<SpikeS9Press>();
            var done = new HashSet<ProgressNode>();
            var added = new List<int>();
            var newNodes = new List<ProgressNode>();
            yield return SpikeS9Driver.Run(tool, pressed, null, null, null, press =>
            {
                List<ProgressNode> now = all.Where(n => n.IsComplete && !done.Contains(n)).ToList();
                added.Add(now.Count);
                foreach (ProgressNode n in now) done.Add(n);
                newNodes.AddRange(now);
            });
            SpikeS9Driver.Report(tool, pressed);

            // Every node the first press completed: its entry line, and the events stock fired for it.
            List<SpikeS9Line> lines = pressed.SelectMany(p => p.Lines).ToList();
            int withoutLine = 0, inScope = 0;
            var kinds = new HashSet<string>();
            ILookup<string, SpikeS9Line> byNode = lines.ToLookup(l => SpikeS9Tally.Field(l.Detail, "node") ?? "");
            foreach (ProgressNode n in newNodes)
            {
                List<SpikeS9Line> own = byNode[Name(n)].ToList();
                var entry = own.Where(l => l.Tool == "CheatComplete" && SpikeS9Tally.Field(l.Detail, "alreadyComplete") == "false").ToList();
                var events = own.Where(l => l.Kind == SpikeS9Format.KindEvent).ToList();
                if (entry.Count == 0) withoutLine++;
                if (events.Count > 0 && events.All(e => e.Scope != SpikeS9Format.NoScope)) inScope++;
                string fired = SpikeS9Tally.ProgressEvents(events);
                kinds.Add(fired);
                SpikeCsv.AppendRow(Id, "milestones", MilestoneHeader, SpikeS9Cheats.Session, way, 1, Name(n),
                    AccessTools.Field(typeof(ProgressNode), "AchieveDate").GetValue(n), entry.Count > 0 ? entry[0].Ut : "", fired, n.IsComplete, entry.Count > 0);
            }
            string perPress = string.Join(",", added.Select(i => i.ToString(CultureInfo.InvariantCulture)));
            SpikeCheck.That(Id, way, "s9.milestones.count", perPress == expected.ToString(CultureInfo.InvariantCulture) + ",0,0",
                "new per press=" + perPress, "new per press=" + expected + ",0,0",
                "of " + all.Count + " in the tree; names: " + (newNodes.Count <= 8 ? string.Join(" ", newNodes.Select(Name)) : "in milestones.csv"));
            SpikeCheck.That(Id, way, "s9.milestones.observed", newNodes.Count > 0 && withoutLine == 0,
                "new=" + newNodes.Count + " without a CheatComplete line=" + withoutLine, "without a line=0",
                "the line carries the milestone id and the date");
            SpikeCheck.Info(Id, way, "s9.milestones.events", string.Join(" | ", kinds) + "; all inside the debug action: " + inScope + " of " + newNodes.Count,
                "compare with s9.control-progress-events; money in scope: " + lines.Count(l => l.Kind == SpikeS9Format.KindEvent
                    && l.Scope != SpikeS9Format.NoScope && (l.Detail ?? "").Contains("reason=Progression")));
            string left = string.Join(" ", all.Where(n => !n.IsComplete).Select(Name).Take(12));
            SpikeCheck.Info(Id, way, "s9.milestones.left", "incomplete after the presses=" + all.Count(n => !n.IsComplete), left);
            SpikeS9Driver.Close();
            SpikeS9Driver.AssertMeasured();
        }

        // ---- the control ----

        [InGameTest(Category = "SpikeS9ControlA", Scene = GameScenes.SPACECENTER,
            Description = "Spike S9: after an ordinary career session (contracts, hop, recovery, upgrade, tech, quickload), counts the debug lines: must be none")]
        public void ControlSessionA() => Control(SpikeS9Tally.ControlA);

        [InGameTest(Category = "SpikeS9ControlB", Scene = GameScenes.SPACECENTER,
            Description = "Spike S9: after an ordinary flight with a transmission, counts the debug lines: must be none")]
        public void ControlSessionB() => Control(SpikeS9Tally.ControlB);

        private static void Control(string[] wanted)
        {
            Begin();
            List<SpikeS9Line> lines = SpikeS9Cheats.Lines;
            List<string> hits = SpikeS9Tally.FalsePositives(lines);
            SpikeCheck.That(Id, "control", "s9.control-observed", hits.Count == 0, "debug lines=" + hits.Count,
                "debug lines=0", hits.Count == 0 ? "" : string.Join(" ", hits.Distinct().Take(20)));
            List<string> missing = SpikeS9Tally.MissingControlSteps(lines, wanted);
            SpikeCheck.That(Id, "control", "s9.control-steps", missing.Count == 0,
                (wanted.Length - missing.Count) + " of " + wanted.Length,
                "all", missing.Count == 0 ? string.Join(" ", wanted) : "missing: " + string.Join(" ", missing));
            var completed = lines.Where(l => l.Entry == "OnProgressComplete").Select(l => SpikeS9Tally.Field(l.Detail, "node")).Distinct();
            SpikeCheck.Info(Id, "control", "s9.control-progress-events", string.Join(" | ", completed.Select(id =>
                SpikeS9Tally.ProgressEvents(lines.Where(l => SpikeS9Tally.Field(l.Detail, "node") == id))).Distinct()),
                "events a milestone really reached in flight fired");
            InGameAssert.IsTrue(missing.Count == 0, "the control session lacks: " + string.Join(" ", missing));
        }
    }
}
