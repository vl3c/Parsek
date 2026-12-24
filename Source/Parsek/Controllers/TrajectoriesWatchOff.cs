using System;
using System.Reflection;
using HarmonyLib;
using ToolbarControl_NS;

namespace Parsek
{
    /// <summary>
    /// The mod Trajectories stays off while a ghost is watched. It predicts the ACTIVE vessel, and
    /// in a watch that is the player's unattended ship or the camera drone, never the ghost on
    /// screen. Its per-frame step reads its keys, shows its window and draws its lines, so the
    /// step is skipped (<c>TrajectoriesWatchPatch</c>), what is already on screen is hidden with
    /// the mod's own code and its toolbar button is greyed. The player's choices are never
    /// written: the mod saves its settings when its window is destroyed, which a scene change in
    /// a watch does. The first step after the watch therefore shows everything again.
    /// Shapes read from the mod's source, version 2.4.5.6 (docs/dev/mod-compatibility-notes.md,
    /// "Trajectories"); a member that is gone costs only what it served, with one log line.
    /// </summary>
    internal sealed class TrajectoriesWatchOff
    {
        internal const string Tag = "Trajectories";
        internal const string StepTypeName = "Trajectories.Trajectories";
        internal const string StepMethodName = "Update";
        internal const string KeyboardLockId = "TrajectoriesKeyboardLockout";
        internal const string WindowLockId = "TrajectoriesGUILockout";

        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly Func<string, Type> findType;
        private readonly Action<string> removeLock;
        private bool resolved;
        private Func<bool> lineChosen;
        private Action<bool> chooseLine;
        private Func<bool> lineInFlightChosen;
        private Func<bool> windowChosen;
        private Action stepMapLine;
        private Action stepFlightLine;
        private Action hideWindow;
        private Action<bool> showNavBallMarks;
        private FieldInfo toolbarButton;

        internal TrajectoriesWatchOff() : this(AccessTools.TypeByName, id => InputLockManager.RemoveControlLock(id)) { }

        internal TrajectoriesWatchOff(Func<string, Type> findType, Action<string> removeLock)
        {
            this.findType = findType;
            this.removeLock = removeLock;
        }

        /// <summary>True from the first skipped step of a watch to the first step after it.</summary>
        internal bool IsHeld { get; private set; }

        /// <summary>
        /// One step of the mod: true lets it run, false skips it. Everything is hidden again on
        /// every skipped step, because a rewatch loads a scene, where the mod spawns its window shown.
        /// </summary>
        internal bool AllowStep(bool watching)
        {
            if (!watching)
            {
                if (IsHeld) Release();
                return true;
            }
            Resolve();
            if (!IsHeld)
            {
                IsHeld = true;
                // The hidden window can no longer give back the input locks it took.
                removeLock(KeyboardLockId);
                removeLock(WindowLockId);
                ParsekLog.Info(Tag, "Trajectories off for the watch: " + DescribeChoices());
            }
            Hide();
            SetButton(false);
            return false;
        }

        private void Release()
        {
            IsHeld = false;
            SetButton(true);
            ParsekLog.Info(Tag, "Trajectories back after the watch: " + DescribeChoices());
        }

        private string DescribeChoices()
        {
            return "line=" + Read(lineChosen) + " inFlight=" + Read(lineInFlightChosen) + " window=" + Read(windowChosen);
        }

        private static string Read(Func<bool> choice) => choice != null ? choice().ToString() : "unknown";

        /// <summary>
        /// The two line steps take their lines off the screen when the line is switched off, so
        /// they run once with it off and the choice is put back.
        /// </summary>
        private void Hide()
        {
            if (lineChosen != null && chooseLine != null)
            {
                bool chosen = lineChosen();
                try
                {
                    if (chosen) chooseLine(false);
                    Run(ref stepMapLine, "MapOverlay.Update");
                    Run(ref stepFlightLine, "FlightOverlay.Update");
                }
                finally
                {
                    if (chosen) chooseLine(true);
                }
            }
            Run(ref hideWindow, "MainGUI.Hide");
            if (showNavBallMarks == null) return;
            try
            {
                showNavBallMarks(false);
            }
            catch (Exception ex)
            {
                showNavBallMarks = null;
                WarnFailed("NavBallOverlay.SetDisplayEnabled", ex);
            }
        }

        private static void Run(ref Action step, string what)
        {
            if (step == null) return;
            try
            {
                step();
            }
            catch (Exception ex)
            {
                step = null;
                WarnFailed(what, ex);
            }
        }

        private static void WarnFailed(string what, Exception ex)
        {
            ParsekLog.Warn(Tag, "Trajectories call failed, not called again: " + what + " "
                + ex.GetType().Name + ": " + ex.Message);
        }

        // ToolbarControl keeps the state itself and applies it to the button KSP rebuilds.
        private void SetButton(bool live)
        {
            var button = toolbarButton != null ? toolbarButton.GetValue(null) as ToolbarControl : null;
            if (button != null && button.Enabled != live)
                button.Enabled = live;
        }

        private void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type settings = findType("Trajectories.Settings");
            lineChosen = Getter(settings, "DisplayTrajectories");
            chooseLine = Setter(settings, "DisplayTrajectories");
            lineInFlightChosen = Getter(settings, "DisplayTrajectoriesInFlight");
            windowChosen = Getter(settings, "MainGUIEnabled");
            stepMapLine = Method<Action>(findType("Trajectories.MapOverlay"), "Update");
            stepFlightLine = Method<Action>(findType("Trajectories.FlightOverlay"), "Update");
            hideWindow = Method<Action>(findType("Trajectories.MainGUI"), "Hide");
            showNavBallMarks = Method<Action<bool>>(findType("Trajectories.NavBallOverlay"), "SetDisplayEnabled");
            Type buttonType = findType("Trajectories.AppLauncherButton");
            toolbarButton = buttonType != null ? buttonType.GetField("toolbarControl", AnyStatic) : null;
            string missing = Missing();
            if (missing.Length == 0)
                ParsekLog.Info(Tag, "Trajectories found: version=" + settings.Assembly.GetName().Version);
            else
                ParsekLog.Warn(Tag, "Trajectories has another shape than the version read, not found: " + missing);
        }

        internal string Missing()
        {
            string missing = "";
            if (lineChosen == null || chooseLine == null) missing += " Settings.DisplayTrajectories";
            if (lineInFlightChosen == null) missing += " Settings.DisplayTrajectoriesInFlight";
            if (windowChosen == null) missing += " Settings.MainGUIEnabled";
            if (stepMapLine == null) missing += " MapOverlay.Update";
            if (stepFlightLine == null) missing += " FlightOverlay.Update";
            if (hideWindow == null) missing += " MainGUI.Hide";
            if (showNavBallMarks == null) missing += " NavBallOverlay.SetDisplayEnabled";
            if (toolbarButton == null) missing += " AppLauncherButton.toolbarControl";
            return missing.TrimStart();
        }

        private static Func<bool> Getter(Type type, string property)
        {
            PropertyInfo p = type != null ? type.GetProperty(property, AnyStatic) : null;
            return Bind<Func<bool>>(p != null ? p.GetGetMethod(true) : null);
        }

        private static Action<bool> Setter(Type type, string property)
        {
            PropertyInfo p = type != null ? type.GetProperty(property, AnyStatic) : null;
            return Bind<Action<bool>>(p != null ? p.GetSetMethod(true) : null);
        }

        private static T Method<T>(Type type, string name) where T : class
        {
            Type[] args = typeof(T) == typeof(Action) ? Type.EmptyTypes : new[] { typeof(bool) };
            return Bind<T>(type != null ? type.GetMethod(name, AnyStatic, null, args, null) : null);
        }

        private static T Bind<T>(MethodInfo method) where T : class
        {
            return method != null ? Delegate.CreateDelegate(typeof(T), method, false) as T : null;
        }
    }
}
