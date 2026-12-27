using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Parsek.TestCommands
{
    /// <summary>What one <c>op=setup</c> step does to the open page.</summary>
    internal enum UiSetupAct
    {
        /// <summary>Opens the window as a player does: Start New, or a button of the Settings section.</summary>
        Open,
        /// <summary>Changes nothing: only says what stands there.</summary>
        Read,
        /// <summary>Writes into the field of a row, found by the row's label.</summary>
        Type,
        /// <summary>Turns a switch, a suit or a save on.</summary>
        Pick,
        Press,
        /// <summary>The Escape key, as stock's own <c>PopupDialog.Update</c> answers it.</summary>
        Escape,
    }

    internal enum UiSetupPartKind { Text, Button, Choice, Field }

    /// <summary>One thing a player sees on a page.</summary>
    internal sealed class UiSetupPart
    {
        internal UiSetupPartKind Kind;
        /// <summary>A field's is the label of its row.</summary>
        internal string Label;
        /// <summary>A field's text.</summary>
        internal string Value;
        internal bool Live;
        internal bool On;
        /// <summary>The live control, for the applier.</summary>
        internal object Handle;
    }

    /// <summary>What stands on the screen, and which input locks are held with it.</summary>
    internal sealed class UiSetupSight
    {
        internal string Page = TestCommandUiSetup.PageClosed;
        internal int Windows;
        internal bool OurLock, StockLock;
        /// <summary>At the main menu: Start New does not answer, and it is not for a lost window focus.</summary>
        internal bool MenuDead;
        /// <summary>The Space Center of a running race has settled.</summary>
        internal bool GameRuns;
        internal List<UiSetupPart> Parts = new List<UiSetupPart>();
    }

    internal sealed class UiSetupRequest
    {
        internal UiSetupAct Act;
        internal string From, Label, Text, Then;
    }

    /// <summary>
    /// Pure half of the automation-only <c>UiAction op=setup</c> (multiplayer plan T-43): it drives the
    /// multiplayer setup pages by what a player reads on them, a page by its name and a control by its
    /// text, never by position. So a row added to a page moves no lane.
    ///
    /// <para>The pages are stock popups at the main menu, where no Parsek window and no loaded game
    /// exists, so the op is dispatched there too (<see cref="NeedsNoGame"/>). <c>setupThen=</c> names the
    /// page the step must end on; every step also checks that the input lock is held exactly while a
    /// page stands. The answer and its log line say everything the page shows, but no folder: a path
    /// holds the name of the PC's user.</para>
    /// </summary>
    internal static class TestCommandUiSetup
    {
        internal const string ActKey = "setupAct";
        internal const string FromKey = "setupFrom";
        internal const string LabelKey = "setupLabel";
        internal const string TextKey = "setupText";
        internal const string ThenKey = "setupThen";
        internal static readonly string[] Keys = { ActKey, FromKey, LabelKey, TextKey, ThenKey };

        internal static readonly string[] ActTokens = { "open", "read", "type", "pick", "press", "escape" };

        internal const string FromStartNew = "startNew";
        internal const string FromCheck = "settingsCheck";
        internal const string FromFolder = "settingsFolder";
        internal const string FromPlayer = "settingsPlayer";
        internal const string FromSync = "settingsSync";
        internal static readonly string[] FromTokens = { FromStartNew, FromCheck, FromFolder, FromPlayer, FromSync };

        internal const string PageClosed = nameof(RaceSetupPage.Closed);
        internal const string PageStartOver = "StartOver";
        internal const string PageMove = "Move";
        internal const string PageStock = "StockNewGame";
        /// <summary>Not a page: the race's game runs at the Space Center.</summary>
        internal const string ThenGame = "Game";

        /// <summary>What <c>setupThen=</c> may name.</summary>
        internal static readonly string[] ThenTokens =
            Enum.GetNames(typeof(RaceSetupPage)).Concat(new[] { PageStartOver, PageMove, PageStock, ThenGame }).ToArray();

        /// <summary>The name of stock's new game window and of its lock (decompiled KSP 1.12.5, <c>MainMenu.NewGame</c>).</summary>
        internal const string StockWindow = "CreateNewGame", StockLock = "newGameDialog";

        /// <summary>Cancel is stock's own word; the applier gives it this name in every language.</summary>
        internal const string CancelLabel = "Cancel";

        // REJECTED: the step asks for something that cannot be.
        internal const string ActInvalidReason = "setup-act-arg-invalid";
        internal const string FromInvalidReason = "setup-from-arg-invalid";
        internal const string ThenInvalidReason = "setup-then-arg-invalid";
        /// <summary>Followed by the missing key.</summary>
        internal const string ArgMissingReason = "setup-arg-missing";
        /// <summary>Followed by the key this act does not read.</summary>
        internal const string ArgUnusedReason = "setup-arg-unused";
        internal const string WrongSceneReason = "setup-wrong-scene";
        internal const string NoRaceReason = "setup-no-race";
        internal const string NoPageReason = "setup-no-page";
        internal const string NotFoundReason = "setup-not-found";
        internal const string AmbiguousReason = "setup-ambiguous";
        /// <summary>The control is there and a player could not use it.</summary>
        internal const string GreyedReason = "setup-greyed";

        // ERROR: the step was done and the page did not follow.
        internal const string PageDiffersReason = "setup-page-differs";
        internal const string TwoWindowsReason = "setup-two-windows";
        internal const string LockLeftReason = "setup-lock-left";
        internal const string LockMissingReason = "setup-lock-missing";
        internal const string MenuDeadReason = "setup-menu-dead";
        internal const string TimeoutReason = "setup-timeout";

        /// <summary>A new window is laid out, and the old one destroyed, within these frames.</summary>
        internal const int SettleFrames = 5;
        /// <summary>For how many polls in a row the race's Space Center must stand.</summary>
        internal const int GamePolls = 10;
        internal const double PageSeconds = 60.0;
        /// <summary>Starting a game is one load of the Space Center.</summary>
        internal const double GameSeconds = 240.0;

        private const int SaysMost = 1200;
        private static readonly Regex Style = new Regex("</?(?:color|b|i|size)\\b[^>]*>");

        /// <summary>The setup pages stand at the main menu, before any game is loaded.</summary>
        internal static bool NeedsNoGame(string verb, string op, TestCommandScene scene)
        {
            return scene == TestCommandScene.MainMenu && verb == "UiAction" && op == TestCommandUiAction.SetupOpToken;
        }

        /// <summary>False with a REJECTED reason.</summary>
        internal static bool TryParse(Func<string, string> arg, out UiSetupRequest request, out string reason)
        {
            request = null;
            int act = Array.IndexOf(ActTokens, arg(ActKey));
            if (act < 0)
            {
                reason = ActInvalidReason;
                return false;
            }
            var parsed = new UiSetupRequest
            {
                Act = (UiSetupAct)act, From = arg(FromKey), Label = arg(LabelKey), Text = arg(TextKey), Then = arg(ThenKey),
            };
            bool label = parsed.Act == UiSetupAct.Type || parsed.Act == UiSetupAct.Pick || parsed.Act == UiSetupAct.Press;
            reason = CheckArg(FromKey, parsed.From, parsed.Act == UiSetupAct.Open)
                ?? CheckArg(LabelKey, parsed.Label, label)
                ?? CheckArg(TextKey, parsed.Text, parsed.Act == UiSetupAct.Type)
                ?? (parsed.From != null && Array.IndexOf(FromTokens, parsed.From) < 0 ? FromInvalidReason : null)
                ?? (parsed.Then != null && Array.IndexOf(ThenTokens, parsed.Then) < 0 ? ThenInvalidReason : null);
            if (reason == null)
                request = parsed;
            return reason == null;
        }

        private static string CheckArg(string key, string value, bool read)
        {
            return (value != null) == read ? null : (read ? ArgMissingReason : ArgUnusedReason) + " " + key;
        }

        /// <summary>The page of a popup; null for one that is none of the setup's.</summary>
        internal static string PageOf(string popupName)
        {
            if (popupName == StockWindow)
                return PageStock;
            return popupName != null && popupName.StartsWith(RaceSetupDialog.NamePrefix, StringComparison.Ordinal)
                ? popupName.Substring(RaceSetupDialog.NamePrefix.Length) : null;
        }

        /// <summary>A label as it is read: without its colors, each further line after a slash.</summary>
        internal static string Clean(string text)
        {
            return Style.Replace(text ?? "", "").Trim().Replace("\r", "").Replace("\n", " / ");
        }

        /// <summary>
        /// The one control with this text; a part of the text will do when it fits only one, so a save's
        /// row is found by its title, and <c>#3</c> is the third control of its kind, for one whose text is stock's
        /// own word. False with a REJECTED reason, also for one a player cannot use.
        /// </summary>
        internal static bool TryFind(UiSetupSight sight, UiSetupRequest request, out UiSetupPart part, out string reason)
        {
            part = null;
            UiSetupPartKind kind = request.Act == UiSetupAct.Type ? UiSetupPartKind.Field
                : request.Act == UiSetupAct.Pick ? UiSetupPartKind.Choice : UiSetupPartKind.Button;
            List<UiSetupPart> all = sight.Parts.FindAll(p => p.Kind == kind);
            List<UiSetupPart> fits = all.FindAll(p => p.Label == request.Label);
            if (fits.Count == 0 && request.Label.Length > 1 && request.Label[0] == '#'
                && int.TryParse(request.Label.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int place)
                && place >= 1 && place <= all.Count)
                fits.Add(all[place - 1]);
            if (fits.Count == 0)
                fits = all.FindAll(p => p.Label.IndexOf(request.Label, StringComparison.Ordinal) >= 0);
            reason = sight.Page == PageClosed ? NoPageReason : fits.Count == 0 ? NotFoundReason
                : fits.Count > 1 ? AmbiguousReason : !fits[0].Live ? GreyedReason : null;
            if (reason == null)
                part = fits[0];
            return reason == null;
        }

        /// <summary>Whether the step is over; <paramref name="problem"/> is then its ERROR reason, null when all is well.</summary>
        internal static bool IsOver(UiSetupSight sight, string then, int frames, double seconds, out string problem)
        {
            problem = null;
            if (frames < SettleFrames)
                return false;
            bool searching = sight.Parts.Exists(p => p.Kind == UiSetupPartKind.Text && p.Label == RaceSetupDialog.Searching);
            bool starting = then == ThenGame && sight.Page == PageClosed && !sight.GameRuns;
            if (searching || starting)
            {
                problem = seconds >= (starting ? GameSeconds : PageSeconds) ? TimeoutReason : null;
                return problem != null;
            }
            string expected = then == ThenGame ? PageClosed : then;
            problem = expected != null && sight.Page != expected ? PageDiffersReason
                : sight.Windows > 1 ? TwoWindowsReason : LockProblem(sight);
            return true;
        }

        /// <summary>
        /// The menu sleeps while a page stands and is awake once none does. Stock's window has stock's
        /// lock and must not keep ours.
        /// </summary>
        internal static string LockProblem(UiSetupSight sight)
        {
            if (sight.Page == PageClosed)
                return sight.OurLock || sight.StockLock ? LockLeftReason : sight.MenuDead ? MenuDeadReason : null;
            if (sight.Page == PageStock)
                return sight.OurLock ? LockLeftReason : sight.StockLock ? null : LockMissingReason;
            return sight.OurLock ? null : LockMissingReason;
        }

        internal static List<KeyValuePair<string, string>> BuildPayload(UiSetupRequest request, UiSetupSight sight)
        {
            Func<UiSetupPartKind, bool, bool, IEnumerable<string>> labels = (kind, live, on) =>
                sight.Parts.Where(p => p.Kind == kind && p.Live == live && p.On == on).Select(p => p.Label);
            var fields = new List<KeyValuePair<string, string>>();
            Action<string, string> add = (key, value) => fields.Add(new KeyValuePair<string, string>(key, value));
            add("op", TestCommandUiAction.SetupOpToken);
            add("act", ActTokens[(int)request.Act]);
            add("page", sight.Page);
            add("lock", sight.OurLock ? "true" : "false");
            add("stockLock", sight.StockLock ? "true" : "false");
            add("live", List(labels(UiSetupPartKind.Button, true, false)));
            add("greyed", List(sight.Parts.Where(p => !p.Live && (p.Kind == UiSetupPartKind.Button || p.Kind == UiSetupPartKind.Choice))
                .Select(p => p.Label)));
            add("picked", List(labels(UiSetupPartKind.Choice, true, true)));
            add("offered", List(labels(UiSetupPartKind.Choice, true, false)));
            add("fields", List(sight.Parts.Where(p => p.Kind == UiSetupPartKind.Field).Select(p => p.Label + ShownValue(p.Value))));
            string says = List(sight.Parts.Where(p => p.Kind == UiSetupPartKind.Text && p.Label.Length > 0).Select(p => p.Label));
            add("says", says.Length > SaysMost ? says.Substring(0, SaysMost) + "..." : says);
            return fields;
        }

        /// <summary>A path is never repeated, only that there is one.</summary>
        private static string ShownValue(string value)
        {
            return string.IsNullOrEmpty(value) ? "(empty)" : value.IndexOfAny(new[] { '/', '\\' }) >= 0 ? "(path)" : value;
        }

        private static string List(IEnumerable<string> items)
        {
            return "[" + string.Join("|", items.ToArray()) + "]";
        }

        /// <summary>The one log line of a step, <paramref name="problem"/> null when it was met.</summary>
        internal static string FormatLine(UiSetupRequest request, List<KeyValuePair<string, string>> payload, string problem, int frames)
        {
            string asked = request.From ?? request.Label;
            return "uiaction setup " + (problem == null ? "ok" : "failed reason=" + problem)
                + " act=" + ActTokens[(int)request.Act]
                + (asked != null ? " on=[" + asked + "]" : "")
                + " then=" + (request.Then ?? "-")
                + " " + string.Join(" ", payload.Skip(2).Select(f => f.Key + "=" + f.Value).ToArray())
                + " frames=" + frames.ToString(CultureInfo.InvariantCulture);
        }

        internal static string FormatRejected(UiSetupRequest request, string page, string reason)
        {
            return "uiaction setup rejected reason=" + reason + " act=" + ActTokens[(int)request.Act]
                + " on=[" + (request.From ?? request.Label) + "] page=" + page;
        }
    }
}
