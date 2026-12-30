using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using KSP.Localization;
using KSP.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek
{
    /// <summary>The Create pages (multiplayer plan R1-15), and the parts they share with the Join pages.</summary>
    internal partial class RaceSetupDialog
    {
        // One left edge for every field and switch of a page, also inside a scroll list.
        private const float RowWidth = 440f, FieldWidth = 300f;
        /// <summary>
        /// The page of the mods without its list, with some room to spare: RACE-21 measured 285 before the parts that count stood on it, and
        /// sees that the page fits. The list's least height shows four rows; a 1080p screen at UI Scale 2 has 540.
        /// </summary>
        private const float ModsPageRest = 410f, LeastModList = 100f;
        // A pasted link has up to nine characters for one of the path, and one cut short would name another folder.
        private const int MaxPathTyped = 1200, PathShown = 46;
        internal const string PathEndsIn = "\nIt ends in ";
        // Stock's text on the picture of a career is longer and has a style of its own.
        private const int WhiteTextCareer = 7;

        private static readonly GameParameters.Preset[] Presets =
        {
            GameParameters.Preset.Easy, GameParameters.Preset.Normal, GameParameters.Preset.Moderate, GameParameters.Preset.Hard,
        };

        private readonly List<KeyValuePair<DialogGUITextInput, Action<string>>> fields =
            new List<KeyValuePair<DialogGUITextInput, Action<string>>>();
        /// <summary>The page's field of the shared folder: what is read from it is corrected in it.</summary>
        private DialogGUITextInput folderField;

        private RaceSetupForm create;
        private Game.Modes mode = Game.Modes.CAREER;
        private GameParameters difficulty;
        private GameCalendar calendar;
        /// <summary>Stock's difficulty panel did not open once: its four presets stand on the page instead.</summary>
        private bool presetsOnly;
        /// <summary>What a check or a create said last; an empty line keeps its place on the page.</summary>
        internal string createAnswer = " ";

        private void StartCreateForm()
        {
            if (create != null)
                return;
            difficulty = GameParameters.GetDefaultParameters(mode, GameParameters.Preset.Normal);
            string reason;
            RaceInstall install = host.ReadInstall(mode, difficulty, out reason);
            create = new RaceSetupForm(install != null ? install.PartSets : new string[0],
                install != null ? install.Mods : new List<RaceInstalledMod>());
            calendar = install != null ? install.Calendar : GameCalendar.StockKerbin;
            if (reason != null)
                createAnswer = Problem(RaceSetupText.ForReason(reason));
        }

        private List<DialogGUIBase> CreateGamePage()
        {
            StartCreateForm();
            bool answerBelow = CreateGameHeight > Room();
            var parts = new List<DialogGUIBase>
            {
                WhiteLabel(RaceSetupText.ConnectCreate),
                WhiteLabel(RaceSetupText.HowToWin),
                FieldRow("Name of the game:", create.RaceName, null, RaceText.MaxGameNameLength, text => create.RaceName = text),
                PlayerNameRow(create.DisplayName, text => create.DisplayName = text),
                Row(Localizer.Format("#autoLOC_190702"), new DialogGUIVerticalLayout(false, true, 0f, new RectOffset(), TextAnchor.UpperLeft,
                    new DialogGUIToggleGroup(ModeToggle(Game.Modes.SANDBOX), ModeToggle(Game.Modes.SCIENCE_SANDBOX), ModeToggle(Game.Modes.CAREER)))),
                PictureBox(() => mode == Game.Modes.SANDBOX, art.Sandbox,
                    Localizer.Format("#autoLOC_190742") + "\n\n" + Localizer.Format("#autoLOC_190743")),
                PictureBox(() => mode == Game.Modes.SCIENCE_SANDBOX, art.Science,
                    Localizer.Format("#autoLOC_190750") + "\n\n" + Localizer.Format("#autoLOC_190751")),
                PictureBox(() => mode == Game.Modes.CAREER, art.Career,
                    Localizer.Format("#autoLOC_190758") + "\n\n" + Localizer.Format("#autoLOC_190759"), WhiteTextCareer),
                FieldRow("Ends on (your time):", create.End, "never, or 2027-01-31 20:00", 16, text => create.End = text),
                EndButtonRow(true, text => create.End = text),
            };
            parts.AddRange(FolderParts(create.SharedFolder, text => create.SharedFolder = text, () => create.SharedFolder,
                () => CheckCreate(), () => answerBelow ? " " : createAnswer));
            if (presetsOnly)
                parts.Add(PresetRow());
            parts.Add(presetsOnly
                ? BottomRow(Button("Back", RaceSetupAct.Back), Button(CancelText, RaceSetupAct.Cancel), CallButton("Next", LeaveCreateGame))
                : new DialogGUIHorizontalLayout(false, false, 8f, new RectOffset(), TextAnchor.MiddleLeft,
                    new DialogGUIButton(() => PresetText("#autoLOC_190762", difficulty.preset), OpenDifficulty, 180f, -1f, false),
                    new DialogGUIFlexibleSpace(), Button("Back", RaceSetupAct.Back), Button(CancelText, RaceSetupAct.Cancel),
                    CallButton("Next", LeaveCreateGame)));
            return parts;
        }

        /// <summary>What the page of the mods is higher by where the other launch sites are on: their sentence is the longer one.</summary>
        private float LaunchSitesLine => create.AlternateSites ? 17f : 0f;

        /// <summary>
        /// The height of the list of mods where the window has <paramref name="room"/> units of height; 0 when too little
        /// is left for a list of its own, and the rows then stand in the page's (<see cref="ToFit"/>).
        /// </summary>
        internal static float ModListHeight(float room)
        {
            float left = room - ModsPageRest;
            return left < LeastModList ? 0f : Math.Min(left, 220f);
        }

        /// <summary>
        /// The sets of parts that count, the gameplay mods of this install, which the game uses, and who can play without them (owner,
        /// 2026-12-29; multiplayer plan R1-28).
        /// </summary>
        private List<DialogGUIBase> CreateModsPage()
        {
            float listHeight = ModListHeight(Room() - LaunchSitesLine);
            var parts = new List<DialogGUIBase>
            {
                new DialogGUILabel("Parts that score:", true),
                WhiteLabel(RaceSetupText.PartsThatCount(create.AlternateSites)),
                new DialogGUIHorizontalLayout(false, false, 6f, new RectOffset(), TextAnchor.MiddleLeft,
                    Array.ConvertAll(RacePartSets.All, set => (DialogGUIBase)new DialogGUIToggle(create.Counts(set),
                        () => create.PartSetLabel(set), on => create.SetCounts(set, on), 142f, 34f))),
                new DialogGUILabel("Gameplay mods:", true),
            };
            if (create.Mods.Count == 0)
                parts.Add(WhiteLabel(RaceSetupText.NoGameplayMods));
            else
            {
                List<DialogGUIBase> rows = create.Mods.ConvertAll(mod => (DialogGUIBase)WhiteLabel(RaceSetupForm.ModLabel(mod)));
                if (listHeight == 0f)
                    parts.AddRange(rows);
                else
                {
                    // First in the layout, as in stock's own lists.
                    rows.Insert(0, new DialogGUIContentSizer(ContentSizeFitter.FitMode.Unconstrained, ContentSizeFitter.FitMode.PreferredSize, true));
                    parts.Add(new DialogGUIScrollList(new Vector2(480f, listHeight), false, true,
                        new DialogGUIVerticalLayout(10f, 100f, 4f, new RectOffset(6, 24, 10, 10), TextAnchor.UpperLeft, rows.ToArray())));
                }
                parts.Add(WhiteLabel(RaceSetupText.PlayWithoutAMod));
            }
            parts.Add(WhiteLabel(RaceSetupText.NeverListed));
            parts.Add(new DialogGUILabel("Players who differ:", true));
            parts.Add(new DialogGUIVerticalLayout(false, true, 4f, new RectOffset(), TextAnchor.UpperLeft,
                new DialogGUIToggleGroup(OthersToggle(false, RaceSetupText.OthersRefused), OthersToggle(true, RaceSetupText.OthersUnscored))));
            parts.Add(WhiteLabel(RaceSetupText.OthersMeans));
            parts.Add(BottomRow(Button("Back", RaceSetupAct.Back), Button(CancelText, RaceSetupAct.Cancel), Button("Next", RaceSetupAct.Next)));
            return parts;
        }

        private DialogGUIToggle OthersToggle(bool allow, string text)
        {
            return new DialogGUIToggle(create.AllowUnscoredPlay == allow, text, on =>
            {
                if (on)
                    create.AllowUnscoredPlay = allow;
            }, RowWidth, ControlHeight);
        }

        private List<DialogGUIBase> CreateRulesPage()
        {
            return new List<DialogGUIBase>
            {
                new DialogGUILabel("Your color:", true),
                WhiteLabel("Your ships, orbits and messages show in this color."),
                ColorRow(create.Look, look => create.Look = look, look => null),
                new DialogGUILabel("Your suit:", true),
                WhiteLabel("Your kerbals wear this suit."),
                SuitRow(create.Suit, suit => create.Suit = suit),
                new DialogGUIToggle(create.NoRetakes, "No retakes", on => create.NoRetakes = on, RowWidth, ControlHeight),
                NoRetakesLine(),
                WhiteLabel(RaceSetupText.DaysOf(calendar) + ", as your KSP is set.\nOnly your own name, color and suit can change after you press Create."),
                BottomRow(Button("Back", RaceSetupAct.Back), Button(CancelText, RaceSetupAct.Cancel), CallButton("Create", () => CreateNow(null))),
            };
        }

        /// <summary>It follows the switch above it. Three lines are kept for it, the longer text's, so the page does not jump.</summary>
        private DialogGUILabel NoRetakesLine()
        {
            DialogGUILabel line = WhiteLabel(() => RaceSetupText.NoRetakesMeans(create.NoRetakes));
            // Until the label's first update.
            line.OptionText = RaceSetupText.NoRetakesMeans(create.NoRetakes);
            line.size = new Vector2(-1f, 51f);
            return line;
        }

        // ---- what the buttons do ----

        /// <summary>Everything the setup would refuse, asked before anything is made.</summary>
        private bool CheckCreate()
        {
            RaceCreateRequest request;
            string problem, reason;
            if (create.TryRequest(out request, out problem))
                problem = host.CheckCreate(request, mode, difficulty, out reason) ? null : RaceSetupText.ForReason(reason);
            createAnswer = problem != null ? Problem(problem)
                : RaceSetupText.Ready(request.EndRealTime);
            return problem == null;
        }

        private void LeaveCreateGame()
        {
            if (!CheckCreate())
                return;
            createAnswer = " ";
            Press(RaceSetupAct.Next);
        }

        /// <param name="accepted">The warning the player has answered with Continue; null from the page.</param>
        private void CreateNow(string accepted)
        {
            RaceCreateRequest request;
            string problem, reason, warning = null;
            if (create.TryRequest(out request, out problem))
            {
                if (host.Create(request, mode, difficulty, text => (warning = text) == accepted, out reason))
                {
                    Press(RaceSetupAct.Started);
                    return;
                }
                if (reason == RaceSetupReasons.ContentNotConfirmed)
                {
                    createAnswer = " ";
                    AskUnscored(warning, () => CreateNow(warning));
                    return;
                }
                problem = RaceSetupText.ForReason(reason);
            }
            createAnswer = Problem(problem);
            if (accepted != null)
                ShowOrStock(Popup);
        }

        private DialogGUIToggle ModeToggle(Game.Modes choice)
        {
            return new DialogGUIToggle(mode == choice, ModeText(choice.ToString()), on =>
            {
                if (!on || mode == choice)
                    return;
                mode = choice;
                // As stock's window does (decompiled MainMenu.UpdatedGameParameters): settings that are
                // no preset are Normal again in another type of game.
                difficulty = GameParameters.GetDefaultParameters(mode, difficulty.preset != GameParameters.Preset.Custom
                    ? difficulty.preset : GameParameters.Preset.Normal);
            }, FieldWidth, ControlHeight);
        }

        /// <summary>
        /// Stock's difficulty panel in this page's place, and the page again when it closes. The panel
        /// hands back the settings that count: a click on a preset replaced the ones it was given, and
        /// Cancel gives a copy of the old ones (decompiled KSP 1.12.5, <c>DifficultyOptionsMenu</c>). Its "Allow other
        /// Launchsites" is the one switch for them, and a preset sets it too: on in Sandbox and Science, off in Career
        /// (<c>GameParameters.GetDefaultParameters</c>). The panel shows what a preset did.
        /// </summary>
        private void OpenDifficulty()
        {
            ReadFields();
            difficulty.Difficulty.AllowOtherLaunchSites = create.AlternateSites;
            PopupDialog page = Popup;
            Popup = null;
            try
            {
                DifficultyOptionsMenu.Create(mode, difficulty, true, (chosen, accepted) =>
                {
                    difficulty = chosen;
                    create.TakeFromPanel(chosen.Difficulty.AllowOtherLaunchSites);
                    ParsekLog.Info(Tag, "Difficulty panel closed: accepted=" + accepted + " preset=" + chosen.preset);
                    if (Page == RaceSetupPage.CreateGame)
                        ShowOrStock(null);
                });
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, "Stock's difficulty panel did not open, its presets stand on the page: " + ex);
                foreach (DifficultyOptionsMenu half in UnityEngine.Object.FindObjectsOfType<DifficultyOptionsMenu>())
                    UnityEngine.Object.Destroy(half.gameObject);
                presetsOnly = true;
                // Its switch is out of reach now.
                create.AlternateSites = false;
                ShowOrStock(page);
            }
            Dismiss(page);
        }

        private DialogGUIBase PresetRow()
        {
            return new DialogGUIHorizontalLayout(false, false, 6f, new RectOffset(), TextAnchor.MiddleLeft,
                new DialogGUIToggleGroup(Array.ConvertAll(Presets, preset => new DialogGUIToggle(difficulty.preset == preset,
                    PresetText(null, preset), on =>
                    {
                        if (on)
                            difficulty = GameParameters.GetDefaultParameters(mode, preset);
                    }, 104f, ControlHeight))));
        }

        private static string PresetText(string format, GameParameters.Preset preset)
        {
            string name = preset.displayDescription();
            return format == null ? name : Localizer.Format(format, GameParameters.GetPresetColorHex(preset), name);
        }

        // ---- the parts both have ----

        /// <summary>
        /// The four colors, each with its name; the player clicks one. A taken one is greyed and says who has it.
        /// </summary>
        private DialogGUIBase ColorRow(int picked, Action<int> pick, Func<int, string> whoHas)
        {
            var colors = new DialogGUIToggle[RaceLookTable.LookCount];
            for (int i = 0; i < colors.Length; i++)
            {
                int look = i;
                string owner = whoHas(look);
                var field = new DialogGUIImage(new Vector2(RaceSuitPictures.ShownWidth, 20f), Vector2.zero, ColorOf(look), Texture2D.whiteTexture);
                playerColors.Add(field);
                colors[i] = Tile(owner == null && look == picked, 70f, () => owner == null, () => pick(look),
                    field, SuitLine(RaceLookTable.LookAt(look).ColorName, RowTitle), SuitLine(owner == null ? "" : owner + " has it", RowDetail));
            }
            return TileRow(colors);
        }

        /// <summary>
        /// The four suits as pictures, each with its name; the player clicks one, and two players may wear the same.
        /// Where this install has no picture of a suit, the suit's own color fills its place.
        /// </summary>
        private DialogGUIBase SuitRow(int picked, Action<int> pick)
        {
            var suits = new DialogGUIToggle[RaceLookTable.LookCount];
            for (int i = 0; i < suits.Length; i++)
            {
                int suit = i;
                var size = new Vector2(RaceSuitPictures.ShownWidth, RaceSuitPictures.ShownHeight);
                DialogGUIImage picture = art.Suits[suit] != null
                    ? new DialogGUIImage(size, Vector2.zero, Color.white, art.Suits[suit])
                    : new DialogGUIImage(size, Vector2.zero, ColorOf(suit), Texture2D.whiteTexture);
                if (art.Suits[suit] == null)
                    playerColors.Add(picture);
                suits[i] = Tile(suit == picked, 148f, () => true, () => pick(suit), picture, SuitLine(SuitName(RaceLookTable.LookAt(suit).Suit), RowTitle));
            }
            return TileRow(suits);
        }

        private DialogGUIToggle Tile(bool picked, float height, Func<bool> free, Action pick, params DialogGUIBase[] parts)
        {
            var tile = new DialogGUIToggleButton(picked, string.Empty, on =>
            {
                if (on && free())
                    pick();
            }, 104f, height)
            {
                guiStyle = art.Skin.customStyles[RowButton],
                OptionInteractableCondition = free,
            };
            tile.AddChild(new DialogGUIVerticalLayout(false, false, 2f, new RectOffset(6, 6, 8, 6), TextAnchor.UpperCenter, parts));
            return tile;
        }

        private static DialogGUIBase TileRow(DialogGUIToggle[] tiles)
        {
            return new DialogGUIHorizontalLayout(false, false, 6f, new RectOffset(), TextAnchor.UpperLeft, new DialogGUIToggleGroup(tiles));
        }

        private static Color32 ColorOf(int look)
        {
            int rgb = RaceLookTable.LookAt(look).UiRgb;
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }

        private DialogGUILabel SuitLine(string text, int style)
        {
            DialogGUILabel line = RowLine(text, style);
            line.guiStyle = new UIStyle(line.guiStyle) { alignment = TextAnchor.UpperCenter };
            return line;
        }

        /// <summary>Stock's own names of the suits (decompiled <c>HelmetSuitPickerWindow.LocalizedSuitText</c>).</summary>
        internal static string SuitName(RaceSuitStyle suit)
        {
            return Localizer.Format(suit == RaceSuitStyle.Vintage ? "#autoLOC_8012022"
                : suit == RaceSuitStyle.Future ? "#autoLOC_8012023"
                : suit == RaceSuitStyle.Slim ? "#autoLOC_6011176" : "#autoLOC_8012021");
        }

        /// <summary>The shared folder: its field, what to do with it, where a long path ends, and Check with its answer.</summary>
        private DialogGUIBase[] FolderParts(string typed, Action<string> store, Func<string> now, Func<bool> check, Func<string> answer)
        {
            DialogGUIBase row = FieldRow("Shared folder:", typed, null, MaxPathTyped, store);
            folderField = fields[fields.Count - 1].Key;
            return new DialogGUIBase[]
            {
                row,
                WhiteLabel(() => RaceSetupText.StayOnThisPc
                    + (now().Length > PathShown ? PathEndsIn + RaceText.ForDialog(RaceSetupText.EndOfPath(now(), PathShown)) : "")),
                new DialogGUIHorizontalLayout(false, false, 8f, new RectOffset(), TextAnchor.MiddleLeft,
                    CallButton("Check", () => check()), WhiteLabel(answer)),
            };
        }

        private static string Problem(string text)
        {
            return "<color=orange>" + text + "</color>";
        }

        private DialogGUILabel WhiteLabel(Func<string> text)
        {
            return new DialogGUILabel(text, art.Skin.customStyles[WhiteText], true);
        }

        private DialogGUIBase Row(string label, DialogGUIBase control)
        {
            return new DialogGUIHorizontalLayout(RowLabel(label), new DialogGUIFlexibleSpace(), control);
        }

        /// <summary>
        /// The label left of an input box or of a list of choices. Stock makes a label as tall as its text
        /// and puts it at the top of the row (decompiled KSP 1.12.5, <c>DialogGUILabel</c>); one as tall as
        /// a control, with its text in the middle, stands level with the box or the first choice.
        /// </summary>
        private DialogGUILabel RowLabel(string text)
        {
            var label = new DialogGUILabel(text, true) { size = new Vector2(-1f, ControlHeight) };
            rowLabels.Add(label);
            return label;
        }

        /// <summary>
        /// Without a hint stock shows the text the field opened with as its hint (decompiled KSP 1.12.5,
        /// <c>DialogGUITextInput.Create</c>), so a cleared field would still look filled in.
        /// </summary>
        private DialogGUIBase FieldRow(string label, string text, string hint, int most, Action<string> store)
        {
            var field = new DialogGUITextInput(text, hint ?? " ", false, most, typed =>
            {
                store(typed);
                return typed;
            }, FieldWidth, ControlHeight);
            fields.Add(new KeyValuePair<DialogGUITextInput, Action<string>>(field, store));
            return Row(label, field);
        }

        /// <summary>The usual ends, one click each, for the field made last.</summary>
        private DialogGUIBase EndButtonRow(bool canBeNever, Action<string> store)
        {
            DialogGUITextInput field = fields[fields.Count - 1].Key;
            DialogGUIButton Fill(string text, float width, Func<string> end) => new DialogGUIButton(text, () =>
            {
                string typed = end();
                store(typed);
                PutText(field.uiItem, typed);
            }, width, -1f, false);
            var buttons = new List<DialogGUIBase> { new DialogGUIFlexibleSpace() };
            if (canBeNever)
                buttons.Add(Fill("Never", 60f, () => RaceSetupText.NeverEnds));
            foreach (KeyValuePair<string, Func<DateTime, DateTime>> length in RaceSetupText.EndButtons)
                buttons.Add(Fill(length.Key, 76f, () => RaceSetupText.EndIn(length.Value, DateTime.Now)));
            return new DialogGUIHorizontalLayout(false, false, 4f, new RectOffset(), TextAnchor.MiddleLeft, buttons.ToArray());
        }

        private DialogGUIBase PlayerNameRow(string name, Action<string> store)
        {
            return FieldRow("Your name:", name, RaceSetupText.PlayerNameLimit, RaceText.MaxPlayerNameLength,
                text => store(RaceNames.WithoutHalf(text)));
        }

        /// <summary>A button that reads the fields first and may leave the page open.</summary>
        private DialogGUIButton CallButton(string text, Action call)
        {
            return new DialogGUIButton(text, () =>
            {
                ReadFields();
                call();
            }, ButtonWidth, -1f, false);
        }

        private void PrepareFields()
        {
            foreach (KeyValuePair<DialogGUITextInput, Action<string>> field in fields)
            {
                TMP_InputField input = field.Key.uiItem.GetComponent<TMP_InputField>();
                CenterText(input);
                // Names show as they are typed, and Escape closes the page without taking them back.
                input.richText = false;
                input.restoreOriginalTextOnEscape = false;
                input.onValueChanged.AddListener(typed => ForgetAnswers());
            }
        }

        /// <summary>
        /// In stock's box the text, and the hint in its place, stand a unit above the middle: the area
        /// that holds them is not centered (measured in KSP 1.12.5, prefab <c>UITextInputPrefab</c>).
        /// </summary>
        private static void CenterText(TMP_InputField input)
        {
            input.textComponent.alignment = TextAlignmentOptions.Left;
            if (input.placeholder is TMP_Text hint)
                hint.alignment = TextAlignmentOptions.Left;
            RectTransform area = input.textViewport;
            if (area == null || !Mathf.Approximately(area.anchorMin.y + area.anchorMax.y, 1f))
                return;
            var off = new Vector2(0f, (area.offsetMin.y + area.offsetMax.y) / 2f);
            area.offsetMin -= off;
            area.offsetMax -= off;
        }

        /// <summary>
        /// An answer is about what stood in the fields when it was given, so it goes with the first
        /// letter typed; the empty line keeps its place on the page.
        /// </summary>
        internal void ForgetAnswers()
        {
            createAnswer = joinAnswer = changeAnswer = " ";
        }

        private void ReadFields()
        {
            foreach (KeyValuePair<DialogGUITextInput, Action<string>> field in fields)
            {
                if (field.Key.uiItem == null)
                    continue;
                string text = TextIn(field.Key.uiItem);
                field.Value(field.Key == folderField ? CorrectFolder(text) : text);
            }
        }

        /// <summary>The path as it is checked and kept, put into the field too, so the player sees what was taken.</summary>
        private string CorrectFolder(string typed)
        {
            string path = RaceSavePlan.CleanFolderPath(typed);
            if (path == typed)
                return path;
            // Never the path itself: it holds the player's user name.
            ParsekLog.Info(Tag, "Shared folder path corrected: characters=" + typed.Length + " kept=" + path.Length);
            PutText(folderField.uiItem, path);
            return path;
        }

        /// <summary>Apart from <see cref="ReadFields"/>, which a unit test runs without a window: Windows .NET compiles no Unity call there.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string TextIn(GameObject field)
        {
            return field.GetComponent<TMP_InputField>().text;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PutText(GameObject field, string text)
        {
            field.GetComponent<TMP_InputField>().text = text;
        }

        /// <summary>The height of the screen in the window's own units, which follow KSP's UI Scale.</summary>
        private static float Room() => Screen.height / UIMasterController.Instance.uiScale;

        /// <summary>
        /// The height of the first Create page with its two texts, the end of a long path and an answer of two lines beside
        /// Check, 562 as RACE-21 measured it, and 34 more for the presets' row where stock's difficulty panel did not open. A 1080p screen at UI Scale 2
        /// has 540, and there it scrolls.
        /// </summary>
        internal float CreateGameHeight => presetsOnly ? 602f : 568f;

        /// <summary>
        /// The parts with the page's answer above the buttons, as they are when a window of <paramref name="height"/>
        /// fits the screen at this UI scale; else all but the answer and the buttons in a list that scrolls, so a
        /// refusal is seen and the buttons are within reach wherever the list stands.
        /// </summary>
        /// <param name="answerInPage">The page shows the answer in a place of its own while it does not scroll.</param>
        private List<DialogGUIBase> ToFit(List<DialogGUIBase> parts, float height, Func<string> answer, bool answerInPage = false)
        {
            // The answer has room for its longest, a refusal with three mods or differences.
            const float titleAndButtons = 90f, longestAnswer = 60f;
            float room = Room();
            if (height <= room)
            {
                if (!answerInPage)
                    parts.Insert(parts.Count - 1, WhiteLabel(answer));
                return parts;
            }
            DialogGUIBase buttons = parts[parts.Count - 1];
            parts.RemoveAt(parts.Count - 1);
            // First in the layout, as in stock's own lists.
            parts.Insert(0, new DialogGUIContentSizer(ContentSizeFitter.FitMode.Unconstrained, ContentSizeFitter.FitMode.PreferredSize, true));
            return new List<DialogGUIBase>
            {
                new DialogGUIScrollList(new Vector2(480f, room - titleAndButtons - longestAnswer), false, true,
                    new DialogGUIVerticalLayout(10f, 100f, 4f, new RectOffset(6, 24, 4, 4), TextAnchor.UpperLeft, parts.ToArray())),
                WhiteLabel(answer),
                buttons,
            };
        }
    }
}
