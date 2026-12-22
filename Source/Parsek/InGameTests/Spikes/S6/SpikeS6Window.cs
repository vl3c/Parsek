using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using KSP.Localization;
using Parsek.TestCommands;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek.InGameTests.Spikes.S6
{
    // R0 spike branch only. The prototype pages, each a stock PopupDialog made of stock's own
    // parts in the skin of stock's new game dialog (decompiled MainMenu.CreateNewGameDialog:
    // 500 wide, controls 200 x 30, bottom buttons 80 wide, guiSkinDef.SkinDef).
    //
    // Two stock facts shape the exits. PopupDialog.OnDismiss fires on Escape only, never for a
    // button, so every button releases the lock itself. DialogGUITextInput hands its text over
    // only when the field loses focus, so every way off a page reads the fields first.
    internal static class SpikeS6Window
    {
        internal const string LockId = "ParsekRaceMenu";
        private const string Prefix = "ParsekSpikeS6";

        internal static SpikeS6Page Page { get; private set; } = SpikeS6Page.Closed;
        internal static PopupDialog Dialog { get; private set; }

        /// <summary>The second drawing of the first page: stock's radio buttons with a picture box.</summary>
        internal static bool PictureVariant;
        /// <summary>Open the page a frame after the panel closed, not inside its callback.</summary>
        internal static bool DeferReopen;

        // Typed values live outside the windows: Escape closes any popup.
        internal static string RaceName, PlayerName, SharedFolder, JoinFolder, Problem;
        internal static int Look;
        internal static bool NoRetakes, AlternateSites;
        internal static Game.Modes Mode;
        internal static GameParameters Pars;
        internal static bool PanelAccepted;
        internal static GameParameters PanelGiven, PanelReturned;
        internal static string CreateSaveName, PickedSave;
        private static bool multiplayerPicked;
        private static readonly Dictionary<string, DialogGUITextInput> fields = new Dictionary<string, DialogGUITextInput>();

        internal static void ResetValues()
        {
            RaceName = "Mun or Bust";
            PlayerName = "Jeb's Garage";
            SharedFolder = JoinFolder = Problem = "";
            Look = 0;
            NoRetakes = AlternateSites = false;
            Mode = Game.Modes.CAREER;
            Pars = GameParameters.GetDefaultParameters(Mode, GameParameters.Preset.Normal);
            PanelGiven = PanelReturned = null;
            PickedSave = null;
        }

        internal static void SceneReset()
        {
            if (Pars == null) ResetValues();
            Page = SpikeS6Page.Closed;
            Dialog = null;
            InputLockManager.RemoveControlLock(LockId);
        }

        /// <summary>What Start New calls. A window that cannot open falls back to stock's own.</summary>
        internal static void OpenFromMenu()
        {
            try
            {
                Act(SpikeS6Act.Open);
            }
            catch (Exception ex)
            {
                SpikeS6.Warn("start new window failed, stock's opens: " + ex);
                SceneReset();
                SpikeS6Host.Kept();
            }
        }

        internal static void Act(SpikeS6Act act)
        {
            PullFields();
            SpikeS6Page from = Page;
            SpikeS6Page to = SpikeS6Flow.Next(from, act);
            SpikeS6.Info("page from=" + from + " to=" + to + " act=" + act);
            if (to == from) return;
            PopupDialog old = Dialog;
            Dialog = null;
            fields.Clear();
            Page = to;
            if (SpikeS6Flow.HoldsLock(to)) InputLockManager.SetControlLock(ControlTypes.MAIN_MENU, LockId);
            if (to == SpikeS6Page.Stock) SpikeS6Host.Kept(); // takes stock's lock before ours goes
            else if (to == SpikeS6Page.Difficulty) OpenPanel();
            else if (to != SpikeS6Page.Closed) Spawn();
            // On Escape stock dismisses the popup itself, right after this callback.
            if (old != null && act != SpikeS6Act.Escape) old.Dismiss();
            if (!SpikeS6Flow.HoldsLock(to)) InputLockManager.RemoveControlLock(LockId);
        }

        /// <summary>The same page again with a new line of text on it.</summary>
        internal static void Redraw()
        {
            PullFields();
            PopupDialog old = Dialog;
            fields.Clear();
            Spawn(); // same name: SpawnPopupDialog dismisses the old one
            if (old != null && old != Dialog) old.Dismiss();
        }

        private static UISkinDef Skin => SpikeS6Host.Menu.guiSkinDef.SkinDef;

        private static void Spawn()
        {
            float height;
            string title;
            List<DialogGUIBase> body;
            switch (Page)
            {
                case SpikeS6Page.StartNew:
                    title = "Start New Game";
                    body = PictureVariant ? StartNewPictures() : StartNewButtons();
                    height = 150f;
                    break;
                case SpikeS6Page.Multiplayer: title = "Multiplayer"; body = MultiplayerPage(); height = 190f; break;
                case SpikeS6Page.CreateOne: title = "New Multiplayer Game (1/2)"; body = CreateOne(); height = 300f; break;
                case SpikeS6Page.CreateTwo: title = "New Multiplayer Game (2/2)"; body = CreateTwo(); height = 300f; break;
                case SpikeS6Page.Join: title = "Join a Multiplayer Game"; body = JoinPage(); height = 200f; break;
                case SpikeS6Page.Continue: title = "Continue a Multiplayer Game"; body = ContinuePage(); height = 300f; break;
                default: throw new InvalidOperationException("no window for " + Page);
            }
            var centre = new Vector2(0.5f, 0.5f);
            Dialog = PopupDialog.SpawnPopupDialog(centre, centre,
                new MultiOptionDialog(Prefix + Page, "", title, Skin, new Rect(0.5f, 0.5f, 500f, height), body.ToArray()),
                false, Skin);
            Dialog.OnDismiss = () => Act(SpikeS6Act.Escape);
            MenuNavigation.SpawnMenuNavigation(Dialog.gameObject, Navigation.Mode.Automatic, hasText: true, limitCheck: true);
        }

        // ---- pages ----

        private static List<DialogGUIBase> StartNewButtons() => new List<DialogGUIBase>
        {
            Choice("Singleplayer", "Your own space program, as always.", SpikeS6Act.Singleplayer),
            Choice("Multiplayer", "The same solar system as your friends.", SpikeS6Act.Multiplayer),
            Bottom(Small("Cancel", SpikeS6Act.Cancel)),
        };

        private static List<DialogGUIBase> StartNewPictures()
        {
            MainMenu menu = SpikeS6Host.Menu;
            return new List<DialogGUIBase>
            {
                Row(new DialogGUILabel("Players:", true), new DialogGUIFlexibleSpace(),
                    new DialogGUIVerticalLayout(false, true, 0f, new RectOffset(), TextAnchor.UpperLeft,
                        new DialogGUIToggleGroup(
                            new DialogGUIToggle(!multiplayerPicked, "Singleplayer", b => { if (b) multiplayerPicked = false; }, 200f, 30f),
                            new DialogGUIToggle(multiplayerPicked, "Multiplayer", b => { if (b) multiplayerPicked = true; }, 200f, 30f)))),
                Picture(() => !multiplayerPicked, menu.careerIcon, "Your own space program, as always.\n\nNext you pick the type of game: sandbox, science or career."),
                Picture(() => multiplayerPicked, menu.scenarioIcon, "The same solar system as your friends.\n\nEveryone plays in their own time, and sees what the others flew."),
                Bottom(Small("Cancel", SpikeS6Act.Cancel),
                    new DialogGUIButton("Next", () => Act(multiplayerPicked ? SpikeS6Act.Multiplayer : SpikeS6Act.Singleplayer), 80f, -1f, false)),
            };
        }

        private static List<DialogGUIBase> MultiplayerPage() => new List<DialogGUIBase>
        {
            Choice("Create a game", "Start a new one and invite your friends.", SpikeS6Act.Create),
            Choice("Join a game", "A friend shared a folder with you.", SpikeS6Act.Join),
            Choice("Continue a game", "Go on with one you already play.", SpikeS6Act.Continue),
            Bottom(Small("Back", SpikeS6Act.Back), Small("Cancel", SpikeS6Act.Cancel)),
        };

        private static List<DialogGUIBase> CreateOne()
        {
            var modes = new DialogGUIVerticalLayout(false, true, 0f, new RectOffset(), TextAnchor.UpperLeft,
                new DialogGUIToggleGroup(
                    ModeToggle(Game.Modes.SANDBOX, "#autoLOC_190706"),
                    ModeToggle(Game.Modes.SCIENCE_SANDBOX, "#autoLOC_190714"),
                    ModeToggle(Game.Modes.CAREER, "#autoLOC_190722")));
            return new List<DialogGUIBase>
            {
                Row(new DialogGUILabel("Name of the game:", true), new DialogGUIFlexibleSpace(), Field("race", RaceName, 48, 200f)),
                Row(new DialogGUILabel("Your name:", true), new DialogGUIFlexibleSpace(), Field("player", PlayerName, 32, 200f)),
                Row(new DialogGUILabel("Shared folder:", true), new DialogGUIFlexibleSpace(), Field("folder", SharedFolder, 400, 340f)),
                Row(new DialogGUILabel(Localizer.Format("#autoLOC_190702"), true), new DialogGUIFlexibleSpace(), modes),
                new DialogGUIHorizontalLayout(false, false, 8f, new RectOffset(), TextAnchor.MiddleLeft,
                    new DialogGUIButton(() => Localizer.Format("#autoLOC_190762", GameParameters.GetPresetColorHex(Pars.preset),
                        Pars.preset.displayDescription()), () => Act(SpikeS6Act.Difficulty), 180f, -1f, false),
                    new DialogGUIFlexibleSpace(), Small("Back", SpikeS6Act.Back), Small("Cancel", SpikeS6Act.Cancel), Small("Next", SpikeS6Act.Next)),
            };
        }

        private static DialogGUIToggle ModeToggle(Game.Modes mode, string text) =>
            new DialogGUIToggle(Mode == mode, Localizer.Format(text), b =>
            {
                if (!b || Mode == mode) return;
                Mode = mode;
                Pars = GameParameters.GetDefaultParameters(mode, GameParameters.Preset.Normal);
            }, 200f, 30f);

        private static List<DialogGUIBase> CreateTwo()
        {
            var body = new List<DialogGUIBase>
            {
                Row(new DialogGUILabel(() => "Look of your space center: " + (Look + 1) + " of " + RaceSlots.LookCount, true),
                    new DialogGUIFlexibleSpace(),
                    new DialogGUIButton("Previous", () => Look = (Look + RaceSlots.LookCount - 1) % RaceSlots.LookCount, 96f, 30f, false),
                    new DialogGUIButton("Next look", () => Look = (Look + 1) % RaceSlots.LookCount, 96f, 30f, false)),
                new DialogGUIToggle(AlternateSites, "Other launch sites count (needs Making History)", b => AlternateSites = b, 460f, 30f),
                new DialogGUIToggle(NoRetakes, "No second tries: every flight counts", b => NoRetakes = b, 460f, 30f),
                new DialogGUILabel("Parts: the base game and " + PartSetText() + ".", true),
                new DialogGUILabel("Ends: 90 days from now.", true),
            };
            if (!string.IsNullOrEmpty(Problem)) body.Add(new DialogGUILabel("<color=orange>" + Problem + "</color>", true));
            body.Add(Bottom(Small("Back", SpikeS6Act.Back), Small("Cancel", SpikeS6Act.Cancel),
                new DialogGUIButton("Create", Create, 80f, -1f, false)));
            return body;
        }

        private static string PartSetText()
        {
            string[] sets = RaceInstallFacts.Read(Mode, Pars).PartSets;
            return sets.Length == 0 ? "nothing else" : string.Join(", ", sets);
        }

        private static List<DialogGUIBase> JoinPage() => new List<DialogGUIBase>
        {
            new DialogGUILabel("Paste the path of the folder your friend shared:", true),
            Field("join", JoinFolder, 400, 480f),
            Bottom(Small("Back", SpikeS6Act.Back), Small("Cancel", SpikeS6Act.Cancel),
                new DialogGUIButton("Next", () => { }, () => FieldText("join").Length > 0, 80f, -1f, false)),
        };

        private static List<DialogGUIBase> ContinuePage()
        {
            List<string> saves = RaceSaves();
            if (PickedSave == null || !saves.Contains(PickedSave)) PickedSave = saves.FirstOrDefault();
            DialogGUIBase list;
            if (saves.Count == 0)
                list = new DialogGUILabel("You have no multiplayer games yet.", true);
            else
                list = new DialogGUIScrollList(new Vector2(480f, 190f), false, true,
                    new DialogGUIVerticalLayout(10f, 100f, 4f, new RectOffset(6, 24, 10, 10), TextAnchor.UpperLeft,
                        new DialogGUIContentSizer(ContentSizeFitter.FitMode.Unconstrained, ContentSizeFitter.FitMode.PreferredSize, true),
                        new DialogGUIToggleGroup(saves.Select(s =>
                            (DialogGUIToggle)new DialogGUIToggleButton(s == PickedSave, s, b => { if (b) PickedSave = s; }, 440f, 30f)).ToArray())));
            return new List<DialogGUIBase>
            {
                list,
                Bottom(Small("Back", SpikeS6Act.Back), Small("Cancel", SpikeS6Act.Cancel),
                    new DialogGUIButton("Play", ContinuePicked, () => PickedSave != null, 80f, -1f, false)),
            };
        }

        // ---- parts ----

        private static DialogGUIBase Row(params DialogGUIBase[] parts) => new DialogGUIHorizontalLayout(parts);

        private static DialogGUIBase Choice(string text, string about, SpikeS6Act act) =>
            new DialogGUIHorizontalLayout(false, false, 12f, new RectOffset(4, 4, 2, 2), TextAnchor.MiddleLeft,
                new DialogGUIButton(text, () => Act(act), 200f, 30f, false), new DialogGUILabel(about, true));

        private static DialogGUIBase Picture(Func<bool> shown, Texture icon, string about) =>
            new DialogGUIBox("", -1f, 100f, shown, new DialogGUIHorizontalLayout(false, false, 2f, new RectOffset(8, 8, 8, 8), TextAnchor.MiddleLeft,
                new DialogGUIImage(new Vector2(96f, 96f), Vector2.zero, Color.white, icon),
                new DialogGUILabel(about, Skin.customStyles[6], true, true)));

        private static DialogGUIButton Small(string text, SpikeS6Act act) => new DialogGUIButton(text, () => Act(act), 80f, -1f, false);

        private static DialogGUIBase Bottom(params DialogGUIBase[] buttons)
        {
            var all = new List<DialogGUIBase> { new DialogGUIFlexibleSpace() };
            all.AddRange(buttons);
            return new DialogGUIHorizontalLayout(false, false, 8f, new RectOffset(), TextAnchor.MiddleLeft, all.ToArray());
        }

        // Some DialogGUITextInput constructors name TMPro types, and TMPro is not among Parsek's
        // references, so the compiler cannot pick between them. The field itself is TMPro too.
        private static DialogGUIBase Field(string name, string text, int maxLength, float width)
        {
            ConstructorInfo make = typeof(DialogGUITextInput).GetConstructor(new[]
                { typeof(string), typeof(bool), typeof(int), typeof(Func<string, string>), typeof(float), typeof(float) });
            var input = (DialogGUITextInput)make.Invoke(new object[] { text, false, maxLength, (Func<string, string>)(s => s), width, 30f });
            fields[name] = input;
            return input;
        }

        internal static object LiveField(string name)
        {
            DialogGUITextInput input;
            if (!fields.TryGetValue(name, out input)) return null;
            return typeof(DialogGUITextInput).GetField("field", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(input);
        }

        internal static string FieldText(string name)
        {
            object live = LiveField(name);
            return live == null ? "" : (string)live.GetType().GetProperty("text").GetValue(live, null) ?? "";
        }

        private static void PullFields()
        {
            foreach (string name in fields.Keys.ToList())
            {
                if (LiveField(name) == null) continue;
                string text = FieldText(name);
                if (name == "race") RaceName = text;
                else if (name == "player") PlayerName = text;
                else if (name == "folder") SharedFolder = text;
                else if (name == "join") JoinFolder = text;
            }
        }

        // ---- the stock difficulty panel ----

        private static void OpenPanel()
        {
            PanelGiven = Pars;
            PanelReturned = null;
            DifficultyOptionsMenu.Create(Mode, Pars, true, OnPanelClosed);
        }

        private static void OnPanelClosed(GameParameters pars, bool accepted)
        {
            // Never the object that was given: a preset button makes the panel a new one, and Cancel
            // hands back a copy (decompiled DifficultyOptionsMenu.SetPreset and Dismiss).
            Pars = PanelReturned = pars;
            PanelAccepted = accepted;
            AlternateSites = pars.Difficulty.AllowOtherLaunchSites;
            if (DeferReopen) SpikeS6Host.Menu.StartCoroutine(ReopenNextFrame());
            else Act(SpikeS6Act.PanelClosed);
        }

        private static System.Collections.IEnumerator ReopenNextFrame()
        {
            yield return null;
            Act(SpikeS6Act.PanelClosed);
        }

        // ---- create and continue ----

        private static void Create()
        {
            var request = new RaceCreateRequest
            {
                RaceName = RaceName,
                DisplayName = PlayerName,
                Look = Look,
                SharedFolderPath = SharedFolder,
                AlternateSites = AlternateSites,
                EndRealTime = DateTime.UtcNow.AddDays(90),
                NoRetakes = NoRetakes,
                SaveName = CreateSaveName,
            };
            RaceCreatePlan plan;
            string reason;
            bool made = ParsekRaceSetup.Create(request, Mode, Pars, TestCommandNewGame.ResolveFlagUrl(SpikeS6Host.Menu.DefaultFlagURL), out plan, out reason);
            SpikeS6.Info("create made=" + made + " save=" + plan?.SaveName + " reason=" + reason);
            Problem = made ? "" : "The game could not be created: " + reason;
            if (made) Act(SpikeS6Act.Leave);
            else Redraw();
        }

        /// <summary>Stock's own way in, the one behind Resume Saved.</summary>
        private static void ContinuePicked()
        {
            string save = PickedSave;
            Act(SpikeS6Act.Leave);
            typeof(MainMenu).GetMethod("OnLoadDialogFinished", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(SpikeS6Host.Menu, new object[] { save });
        }

        /// <summary>Saves with the race's scenario in them. Text search: a real page reads the node.</summary>
        internal static List<string> RaceSaves()
        {
            var found = new List<string>();
            string root = Path.Combine(KSPUtil.ApplicationRootPath, "saves");
            foreach (string dir in Directory.GetDirectories(root))
            {
                string sfs = Path.Combine(dir, "persistent.sfs");
                if (File.Exists(sfs) && File.ReadAllText(sfs).Contains("name = " + RaceFormat.ScenarioModuleName))
                    found.Add(Path.GetFileName(dir));
            }
            return found;
        }
    }
}
