using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Cheats = KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using ContractScreens = KSP.UI.Screens.DebugToolbar.Screens.Contract;
using DebugScreens = KSP.UI.Screens.DebugToolbar;
using GamePlayScreens = KSP.UI.Screens.DebugToolbar.Screens.GamePlay;
using PhysicsScreens = KSP.UI.Screens.DebugToolbar.Screens.Physics;
using ResourceScreens = KSP.UI.Screens.DebugToolbar.Screens.Resources;

namespace Parsek.InGameTests.Spikes
{
    // R0 spike branch only. The press table of S9 (pure): every debug control the lanes press, on
    // which stock page it sits, and how many lines of each kind ONE press must leave. The counts
    // were read from the decompiled handlers (KSP 1.12.5) before any flight.

    /// <summary>How many lines of one kind and name one press must leave.</summary>
    internal struct SpikeS9Want
    {
        /// <summary>Reported, never judged.</summary>
        internal const int Any = -1;

        internal readonly string Kind;
        internal readonly string Name;
        internal readonly int PerPress;

        internal SpikeS9Want(string kind, string name, int perPress)
        {
            Kind = kind;
            Name = name;
            PerPress = perPress;
        }
    }

    /// <summary>One debug control: where it is, what it runs, what a press must leave.</summary>
    internal sealed class SpikeS9Tool
    {
        internal string Id;
        internal string Group;
        /// <summary>The stock page component that holds the control; null for the console and the legacy window.</summary>
        internal Type Page;
        /// <summary>The page's field with the Button, Toggle, Slider or DebugScreenToggle; null when the page itself takes the click.</summary>
        internal string Control;
        /// <summary>The method the control's listener runs: the fallback when a click cannot be delivered. Null: a compiler lambda.</summary>
        internal string Handler;
        /// <summary>The console line to submit.</summary>
        internal string Command;
        internal bool RightClick;
        internal int Presses = SpikeS9Table.N;
        /// <summary>Longest wait for a greyed out control before the press falls back to the method.</summary>
        internal float ReadySeconds = 0.5f;
        internal SpikeS9Want[] Wants;

        internal bool IsSwitch => Presses == SpikeS9Table.Clicks;

        /// <summary>The same tool with one expected count replaced (a count known only from the live game).</summary>
        internal SpikeS9Tool With(string kind, string name, int perPress)
        {
            var copy = (SpikeS9Tool)MemberwiseClone();
            copy.Wants = Wants.Select(w => w.Kind == kind && w.Name == name ? new SpikeS9Want(kind, name, perPress) : w).ToArray();
            return copy;
        }

        internal SpikeS9Tool Times(int presses)
        {
            var copy = (SpikeS9Tool)MemberwiseClone();
            copy.Presses = presses;
            return copy;
        }
    }

    internal static class SpikeS9Table
    {
        /// <summary>Presses per button (plan S9, N = 3).</summary>
        internal const int N = 3;
        /// <summary>Clicks per switch: on and off, three times.</summary>
        internal const int Clicks = 6;

        internal const string Career = "career";
        internal const string Contracts = "contracts";
        internal const string Max = "max";
        internal const string Kerbal = "kerbal";
        internal const string Physics = "physics";
        internal const string Difficulty = "difficulty";
        internal const string Console = "console";
        internal const string Toggles = "toggles";
        internal const string Gravity = "gravity";
        internal const string Comets = "comets";
        internal const string Teleport = "teleport";
        internal const string Repair = "repair";
        internal const string Milestones = "milestones";

        /// <summary>What Parsek did with one player teleport (its confirm dialog or its refusal), written by the driver.</summary>
        internal const string TeleportTaken = "teleport-taken";

        internal static SpikeS9Want Seen(string tool, int n = 1) => new SpikeS9Want(SpikeS9Format.KindObserved, tool, n);
        internal static SpikeS9Want Event(string name, int n = SpikeS9Want.Any) => new SpikeS9Want(SpikeS9Format.KindEvent, name, n);
        internal static SpikeS9Want Poll(string key) => new SpikeS9Want(SpikeS9Format.KindPoll, key, 1);

        private static SpikeS9Tool Button(string group, string id, Type page, string control, string handler, params SpikeS9Want[] more)
            => new SpikeS9Tool
            {
                Id = id, Group = group, Page = page, Control = control, Handler = handler,
                Wants = new[] { Seen(id) }.Concat(more).ToArray(),
            };

        private static SpikeS9Tool Switch(string group, string id, Type page, string control, string handler, params SpikeS9Want[] more)
        {
            SpikeS9Tool t = Button(group, id, page, control, handler, more);
            t.Presses = Clicks;
            return t;
        }

        private static SpikeS9Tool Command(string group, string id, string line, params SpikeS9Want[] more)
        {
            SpikeS9Tool t = Button(group, id, typeof(DebugScreens.DebugScreenConsole), "submitButton", "OnSubmitclick", more);
            t.Command = line;
            return t;
        }

        internal static IReadOnlyList<SpikeS9Tool> All()
        {
            var t = new List<SpikeS9Tool>();

            Type career = typeof(Cheats.CheatsCareer);
            foreach (string big in new[] { "small", "big" })
            {
                string size = big == "big" ? "Big" : "";
                string field = big == "big" ? "Big" : "Small";
                t.Add(Button(Career, "funds-plus-" + big, career, "fundsPos" + field, "OnFundsPos" + size + "Click",
                    Seen("funds-add"), Event("OnFundsChanged")));
                t.Add(Button(Career, "science-plus-" + big, career, "sciencePos" + field, "OnSciencePos" + size + "Click",
                    Seen("CheatAddScience"), Seen("science-add"), Event("OnScienceChanged")));
                t.Add(Button(Career, "rep-plus-" + big, career, "repPos" + field, "OnRepPos" + size + "Click",
                    Seen("rep-add"), Event("OnReputationChanged")));
            }
            foreach (string big in new[] { "small", "big" })
            {
                string size = big == "big" ? "Big" : "";
                string field = big == "big" ? "Big" : "Small";
                t.Add(Button(Career, "funds-minus-" + big, career, "fundsNeg" + field, "OnFundsNeg" + size + "Click",
                    Seen("funds-add"), Event("OnFundsChanged")));
                t.Add(Button(Career, "science-minus-" + big, career, "scienceNeg" + field, "OnScienceNeg" + size + "Click",
                    Seen("CheatAddScience"), Seen("science-add"), Event("OnScienceChanged")));
                t.Add(Button(Career, "rep-minus-" + big, career, "repNeg" + field, "OnRepNeg" + size + "Click",
                    Seen("rep-add"), Event("OnReputationChanged")));
            }

            // Contracts. One left and one right button per row; what they do depends on the row's state.
            Type row = typeof(ContractScreens.ScreenContractExistingItem);
            SpikeS9Want left = Seen("contract-complete-or-accept"), right = Seen("contract-cancel-or-decline");
            t.Add(new SpikeS9Tool { Id = "contract-generate", Group = Contracts, Page = typeof(ContractScreens.ScreenContractNewItem),
                Control = "trivialButton", Handler = "OnTrivialClicked", Presses = 9, Wants = new[] { Seen("contract-generate") } });
            t.Add(ContractRow("contract-accept", row, "leftButton", "OnLeftButtonClicked", left, Event("Contract.onAccepted")));
            t.Add(ContractRow("contract-complete", row, "leftButton", "OnLeftButtonClicked", left, Event("Contract.onCompleted")));
            t.Add(ContractRow("contract-cancel", row, "rightButton", "OnRightButtonClicked", right));
            t.Add(ContractRow("contract-decline", row, "rightButton", "OnRightButtonClicked", right));
            t.Add(ContractRow("contract-remove-finished", row, "rightButton", "OnRightButtonClicked", right));
            Type tools = typeof(ContractScreens.ScreenContractTools);
            t.Add(Button(Contracts, "contract-reset-weights", tools, "resetWeights", "OnResetWeightsClicked"));
            t.Add(Button(Contracts, "contract-regenerate", tools, "regenerateCurrent", "OnRegenerateCurrentClicked"));
            t.Add(Button(Contracts, "contract-clear-current", tools, "clearCurrent", "OnClearCurrentClicked"));
            t.Add(Button(Contracts, "contract-clear-finished", tools, "clearFinished", "OnClearFinishedClicked"));

            t.Add(Button(Max, "max-tech", career, "maxTech", "OnMaxTechClick", Seen("CheatTechnology"), Event("OnTechnologyResearched")));
            t.Add(Button(Max, "max-facilities", career, "maxFacility", "OnMaxFacilityClick", Seen("CheatFacilities"), Event("OnKSCFacilityUpgraded")));
            t.Add(Button(Max, "max-xp", career, "maxXP", "OnMaxXPClick", Seen("CheatExperience"), Event("onKerbalLevelUp")));

            // After Max Facilities, or stock's crew limit may keep the button off.
            SpikeS9Tool kerbal = Button(Kerbal, "kerbal-create", typeof(GamePlayScreens.ScreenKerbalCreate), "submitButton", "OnSubmitClicked", Event("onKerbalAdded"));
            kerbal.ReadySeconds = 5f; // stock locks the page for 2 s after each press
            t.Add(kerbal);
            t.Add(Button(Physics, "physics-load", typeof(PhysicsScreens.ScreenPhysics), "loadButton", "OnLoadClicked"));

            // Seven compiler lambdas that write the game parameters at once: no entry point, poll only.
            t.Add(DifficultySwitch("allowStockVesselsInCareerMode", "Difficulty.AllowStockVessels"));
            t.Add(DifficultySwitch("lostCrewsRespawn", "Difficulty.MissingCrewsRespawn"));
            t.Add(DifficultySwitch("allowRevertToLaunch", "Flight.CanRestart"));
            t.Add(DifficultySwitch("allowRevertToEditor", "Flight.CanLeaveToEditor"));
            t.Add(DifficultySwitch("allowQuickSaving", "Flight.CanQuickSave"));
            t.Add(DifficultySwitch("allowQuickLoading", "Flight.CanQuickLoad"));
            t.Add(DifficultySwitch("ignoreAgencyMindset", "CheatOptions.IgnoreAgencyMindsetOnContracts"));

            t.Add(Command(Console, "console-funds", "/funds 1000000", Seen("funds-set"), Event("OnFundsChanged")));
            t.Add(Command(Console, "console-science", "/science 1000", Seen("science-set"), Event("OnScienceChanged")));
            t.Add(Command(Console, "console-reputation", "/reputation 100", Seen("rep-set"), Event("OnReputationChanged")));

            t.Add(CheatSwitch("allow-part-clipping", typeof(Cheats.AllowPartClipping), "AllowPartClipping"));
            t.Add(CheatSwitch("biomes-visible", typeof(Cheats.BiomesVisibleInMap), "BiomesVisible"));
            t.Add(CheatSwitch("ignore-eva-construction-mass", typeof(Cheats.IgnoreEVAConstructionMassLimit), "IgnoreEVAConstructionMassLimit"));
            t.Add(CheatSwitch("ignore-kerbal-inventory", typeof(Cheats.IgnoreKerbalInventoryLimits), "IgnoreKerbalInventoryLimits"));
            t.Add(CheatSwitch("ignore-max-temperature", typeof(Cheats.IgnoreMaxTemperature), "IgnoreMaxTemperature"));
            t.Add(CheatSwitch("infinite-electricity", typeof(Cheats.InfiniteElectricity), "InfiniteElectricity"));
            t.Add(CheatSwitch("infinite-propellant", typeof(Cheats.InfinitePropellant), "InfinitePropellant"));
            t.Add(CheatSwitch("middle-click-set-position", typeof(Cheats.MiddleMouseClickSetPosition), "MiddleMouseClickSetPosition"));
            t.Add(CheatSwitch("no-crash-damage", typeof(Cheats.NoCrashDamage), "NoCrashDamage"));
            t.Add(CheatSwitch("non-strict-attachment", typeof(Cheats.NonStrictPartAttachment), "NonStrictAttachmentOrientation"));
            t.Add(CheatSwitch("pause-on-vessel-unpack", typeof(Cheats.PauseOnVesselUnpack), "PauseOnVesselUnpack"));
            t.Add(CheatSwitch("unbreakable-joints", typeof(Cheats.UnbreakableJoints), "UnbreakableJoints"));
            t.Add(Switch(Toggles, "object-thrower-arm", typeof(Cheats.CheatsObjectThrower), "armedToggle", "OnArmedToggle",
                Poll("CheatsObjectThrower.isArmed")));
            t.Add(Switch(Toggles, "heat-generation", typeof(ResourceScreens.ScreenResources), "heatGenerationToggle", "OnHeatGenerationToggle"));
            t.Add(Switch(Toggles, "comet-colliders", typeof(Cheats.CheatsComets), "collidersEnabled", "OnCollidersClick"));

            // Parsek refuses the hack in its own games: the press is seen, SetGravityFactor is not reached.
            Type gravity = typeof(Cheats.HackGravity);
            t.Add(Button(Gravity, "hack-gravity-toggle", gravity, "toggle", "OnToggleChanged", Seen("hack-gravity-set", 0)));
            t.Add(Button(Gravity, "hack-gravity-slider", gravity, "factorSlider", "OnSliderChanged", Seen("hack-gravity-set", 0)));
            t.Add(Button(Gravity, "hack-gravity-reset", gravity, "resetButton", "OnResetClick", Seen("hack-gravity-set")));

            Type comets = typeof(Cheats.CheatsComets);
            foreach (var c in new[]
            {
                new[] { "comet-random", "genRandomButton", "OnRandomClick" }, new[] { "comet-short", "genShortButton", "OnShortClick" },
                new[] { "comet-mid", "genMidButton", "OnMidClick" }, new[] { "comet-long", "genLongButton", "OnLongClick" },
                new[] { "comet-interstellar", "genInterstellarButton", "OnInterstellarClick" },
            })
                t.Add(Button(Comets, c[0], comets, c[1], c[2], Event("onNewVesselCreated")));
            foreach (var c in new[]
            {
                new[] { "comet-sentinel", "genSentinelButton", "OnSentinelClick" }, new[] { "comet-sentinel-short", "genSentinelShortButton", "OnSentinelShortClick" },
                new[] { "comet-sentinel-mid", "genSentinelMidButton", "OnSentinelMidClick" }, new[] { "comet-sentinel-long", "genSentinelLongButton", "OnSentinelLongClick" },
                new[] { "comet-sentinel-interstellar", "genSentinelInterButton", "OnSentinelInterstellarClick" },
            })
                t.Add(Button(Comets, c[0], comets, c[1], c[2]));

            // Before Comets Kill: Rendezvous needs a target. Parsek takes a player teleport over, so
            // PostOrbitSet is not reached. The /rendezvous index is filled in live.
            t.Add(Teleporter("set-orbit", typeof(Cheats.SetOrbit), "setOrbitButton", "OnSetOrbitClick", null));
            t.Add(Teleporter("rendezvous", typeof(Cheats.SetOrbit), "rendezvousButton", "OnRendezvousClick", null));
            t.Add(Teleporter("set-position", typeof(Cheats.SetPosition), "setSurfaceButton", "OnSetPositionClick", null));
            t.Add(Teleporter("console-rendezvous", typeof(DebugScreens.DebugScreenConsole), "submitButton", "OnSubmitclick", "/rendezvous {0} 100 0 0 0 0 0"));

            t.Add(Button(Comets, "comet-kill", comets, "KillButton", "OnKillClick", Event("onVesselWillDestroy")));
            t.Add(Button(Repair, "repair", career, "fixRepairableParts", "FixRepairableParts", Seen("CheatRepair", SpikeS9Want.Any)));

            // Each on its own fresh career. CheatComplete of the left click is counted from the live tree.
            Type max = typeof(Cheats.MaxProgression);
            var early = Milestone("max-progress-right", max, "max-progress", Seen("CheatEarlyProgression"), Seen("CheatComplete", 4));
            early.RightClick = true;
            t.Add(early);
            t.Add(Milestone("max-progress-left", max, "max-progress", Seen("CheatProgression"), Seen("CheatComplete", SpikeS9Want.Any)));
            SpikeS9Tool badass = Milestone("console-b4d455", typeof(DebugScreens.DebugScreenConsole), "console-b4d455",
                Seen("funds-set"), Seen("science-set"), Seen("CheatTechnology"), Seen("rep-set"), Seen("CheatFacilities"),
                Seen("CheatEarlyProgression"), Seen("CheatComplete", 4), Seen("CheatExperience"));
            badass.Control = "submitButton";
            badass.Handler = "OnSubmitclick";
            badass.Command = "/b4d455";
            t.Add(badass);
            return t;
        }

        private static SpikeS9Tool ContractRow(string id, Type page, string control, string handler, params SpikeS9Want[] wants)
            => new SpikeS9Tool { Id = id, Group = Contracts, Page = page, Control = control, Handler = handler, Wants = wants };

        private static SpikeS9Tool DifficultySwitch(string control, string key)
            => new SpikeS9Tool { Id = "difficulty-" + control, Group = Difficulty, Page = typeof(GamePlayScreens.Difficulty),
                Control = control, Presses = Clicks, Wants = new[] { Poll(key) } };

        private static SpikeS9Tool CheatSwitch(string id, Type page, string option)
            => Switch(Toggles, id, page, "toggle", "OnToggleChanged", Poll("CheatOptions." + option));

        private static SpikeS9Tool Teleporter(string id, Type page, string control, string handler, string command)
        {
            SpikeS9Tool t = Button(Teleport, id, page, control, handler, Seen("post-orbit-set", 0),
                new SpikeS9Want(SpikeS9Format.KindParsek, TeleportTaken, 1));
            t.Command = command;
            return t;
        }

        private static SpikeS9Tool Milestone(string id, Type page, string entry, params SpikeS9Want[] wants)
            => new SpikeS9Tool { Id = id, Group = Milestones, Page = page, Handler = page == typeof(Cheats.MaxProgression) ? "OnPointerClick" : null,
                Wants = new[] { Seen(entry) }.Concat(wants)
                    .Concat(new[] { Event("OnProgressReached"), Event("OnProgressComplete"), Event("OnProgressAchieved") }).ToArray() };

        internal static List<SpikeS9Tool> Group(string group) => All().Where(t => t.Group == group).ToList();

        internal static SpikeS9Tool Tool(string id) => All().Single(t => t.Id == id);

        /// <summary>
        /// How the offered contracts are spent so that accept, complete, cancel and decline each get
        /// up to N presses and, with four offers (a new career's), at least one.
        /// </summary>
        internal static void PlanContracts(int offered, out int accept, out int complete, out int cancel, out int decline)
        {
            accept = Math.Max(0, Math.Min(2 * N, offered - 1));
            if (offered < 3 * N) accept = Math.Min(accept, Math.Max(N, offered - N));
            complete = accept <= 1 ? accept : Math.Min(N, accept - 1);
            cancel = Math.Min(N, accept - complete);
            decline = Math.Min(N, Math.Max(0, offered - accept));
        }
    }
}
