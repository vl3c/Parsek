using System;
using System.Collections.Generic;
using Parsek.Patches;
using Xunit;

// The members of the mod Trajectories 2.4.5.6 that Parsek reads, by its names and access, with
// what its own steps do to the screen. Another namespace than the mod's, so that a lookup by the
// mod's name still finds nothing in the test host.
namespace TrajectoriesShape
{
    internal static class Screen
    {
        internal static bool MapLine, FlightLine, Window, NavBallMarks;
        internal static bool FlightStepThrows;
        internal static int Steps;
    }

    internal sealed class Settings
    {
        internal static bool DisplayTrajectories { get; set; }
        internal static bool DisplayTrajectoriesInFlight { get; set; }
        internal static bool MainGUIEnabled { get; set; }
    }

    internal static class MapOverlay
    {
        internal static void Update() { Screen.MapLine = Settings.DisplayTrajectories; }
    }

    internal static class FlightOverlay
    {
        internal static void Update()
        {
            if (Screen.FlightStepThrows) throw new InvalidOperationException("no line");
            Screen.FlightLine = Settings.DisplayTrajectories && Settings.DisplayTrajectoriesInFlight;
        }
    }

    internal static class MainGUI
    {
        internal static void Update() { Screen.Window = Settings.MainGUIEnabled; }
        public static void Hide() { Screen.Window = false; }
    }

    internal static class NavBallOverlay
    {
        internal static void Update() { SetDisplayEnabled(true); }
        private static void SetDisplayEnabled(bool enabled) { Screen.NavBallMarks = enabled; }
    }

    internal static class AppLauncherButton
    {
        internal static object toolbarControl = null;
    }

    internal sealed class Trajectories
    {
        internal void Update()
        {
            Screen.Steps++;
            MapOverlay.Update();
            FlightOverlay.Update();
            NavBallOverlay.Update();
            MainGUI.Update();
        }
    }
}

namespace Parsek.Tests
{
    /// <summary>Trajectories is off while a ghost is watched and comes back as the player had it
    /// (owner request 2026-12-24, todo TRAJECTORIES-OFF-IN-WATCH).</summary>
    [Collection("Sequential")]
    public class TrajectoriesWatchOffTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> removedLocks = new List<string>();
        private readonly TrajectoriesShape.Trajectories mod = new TrajectoriesShape.Trajectories();
        private readonly TrajectoriesWatchOff off;

        public TrajectoriesWatchOffTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            off = new TrajectoriesWatchOff(ShapeType, removedLocks.Add);
            Choose(line: true, inFlight: true, window: true);
            TrajectoriesShape.Screen.FlightStepThrows = false;
            TrajectoriesShape.Screen.Steps = 0;
        }

        public void Dispose()
        {
            Choose(false, false, false);
            TrajectoriesShape.Screen.FlightStepThrows = false;
            ParsekLog.ResetTestOverrides();
        }

        private static Type ShapeType(string name)
        {
            return typeof(TrajectoriesShape.Settings).Assembly.GetType(name.Replace("Trajectories.", "TrajectoriesShape."));
        }

        private static void Choose(bool line, bool inFlight, bool window)
        {
            TrajectoriesShape.Settings.DisplayTrajectories = line;
            TrajectoriesShape.Settings.DisplayTrajectoriesInFlight = inFlight;
            TrajectoriesShape.Settings.MainGUIEnabled = window;
        }

        // One frame, as Harmony runs it: the prefix's answer decides whether the mod steps.
        private void Frame(bool watching)
        {
            if (off.AllowStep(watching)) mod.Update();
        }

        private static void AssertScreen(bool shown)
        {
            Assert.Equal(shown, TrajectoriesShape.Screen.MapLine);
            Assert.Equal(shown, TrajectoriesShape.Screen.FlightLine);
            Assert.Equal(shown, TrajectoriesShape.Screen.Window);
            Assert.Equal(shown, TrajectoriesShape.Screen.NavBallMarks);
        }

        [Fact]
        public void On_BeforeAWatch_IsHiddenInIt_AndComesBackAfter()
        {
            Frame(false);
            AssertScreen(true);

            Frame(true);
            AssertScreen(false);
            Assert.True(off.IsHeld);
            Assert.Equal(1, TrajectoriesShape.Screen.Steps);

            Frame(false);
            AssertScreen(true);
            Assert.False(off.IsHeld);
            Assert.Contains(logLines, l => l.Contains("[Trajectories]") && l.Contains("off for the watch: line=True inFlight=True window=True"));
            Assert.Contains(logLines, l => l.Contains("[Trajectories]") && l.Contains("back after the watch: line=True inFlight=True window=True"));
        }

        [Fact]
        public void TheChoices_AreNeverChanged_ByAWatch()
        {
            foreach (bool line in new[] { false, true })
            foreach (bool window in new[] { false, true })
            {
                Choose(line, !line, window);
                Frame(true);
                Assert.Equal(line, TrajectoriesShape.Settings.DisplayTrajectories);
                Assert.Equal(!line, TrajectoriesShape.Settings.DisplayTrajectoriesInFlight);
                Assert.Equal(window, TrajectoriesShape.Settings.MainGUIEnabled);
                Frame(false);
                Assert.Equal(line, TrajectoriesShape.Screen.MapLine);
                Assert.Equal(window, TrajectoriesShape.Screen.Window);
            }
        }

        [Fact]
        public void AWindowSpawnedInTheWatch_IsHiddenOnTheNextFrame()
        {
            // The mod spawns its window shown when a scene loads, and a rewatch loads one.
            Frame(true);
            TrajectoriesShape.Screen.Window = true;
            Frame(true);
            AssertScreen(false);
        }

        [Fact]
        public void TheWindowsInputLocks_AreRemovedOnce_AtTheStart()
        {
            Frame(true);
            Frame(true);
            Assert.Equal(new[] { "TrajectoriesKeyboardLockout", "TrajectoriesGUILockout" }, removedLocks);
            Assert.Single(logLines, l => l.Contains("off for the watch"));
        }

        [Fact]
        public void AFailingCall_KeepsTheChoice_IsLoggedOnce_AndTheRestStaysHidden()
        {
            Frame(false);
            TrajectoriesShape.Screen.FlightStepThrows = true;
            Frame(true);
            Frame(true);
            Assert.True(TrajectoriesShape.Settings.DisplayTrajectories);
            Assert.False(TrajectoriesShape.Screen.MapLine);
            Assert.False(TrajectoriesShape.Screen.Window);
            Assert.False(TrajectoriesShape.Screen.NavBallMarks);
            Assert.Single(logLines, l => l.Contains("call failed") && l.Contains("FlightOverlay.Update"));
        }

        [Fact]
        public void EveryMember_IsFoundOnTheModsShape_AndNamedWhenItIsGone()
        {
            Frame(true);
            Assert.Equal("", off.Missing());
            Assert.Contains(logLines, l => l.Contains("Trajectories found: version="));

            var gone = new TrajectoriesWatchOff(_ => null, removedLocks.Add);
            Assert.False(gone.AllowStep(true));
            Assert.Equal(8, gone.Missing().Split(' ').Length);
            Assert.Contains(logLines, l => l.Contains("another shape") && l.Contains("MainGUI.Hide"));
            Assert.Contains(logLines, l => l.Contains("line=unknown inFlight=unknown window=unknown"));
            Assert.True(gone.AllowStep(false));
        }

        [Fact]
        public void TheStep_IsFoundOnTheModsShape_AndNotOnAnother()
        {
            Assert.NotNull(TrajectoriesWatchPatch.Resolve(typeof(TrajectoriesShape.Trajectories)));
            Assert.Null(TrajectoriesWatchPatch.Resolve(typeof(TrajectoriesShape.AppLauncherButton)));
            Assert.Null(TrajectoriesWatchPatch.Resolve(null));
        }
    }
}
