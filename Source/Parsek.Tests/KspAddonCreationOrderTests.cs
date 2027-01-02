using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Pins the order in which KSP creates Parsek's [KSPAddon] MonoBehaviours.
    /// Stock AddonLoader.StartAddons walks each loaded assembly's GetTypes() and
    /// adds one component per matching [KSPAddon] type in that order, so the order
    /// below is the order of Awake / OnEnable / Start, of Update / LateUpdate / OnGUI
    /// for addons created in the same pass, and of every GameEvents subscription made
    /// in those Awakes. GetTypes() returns TypeDef row order, which the compiler
    /// derives from source file order, so a file or folder rename can reorder it
    /// without touching a line of code. The read stays reflection-only
    /// (GetCustomAttributesData, no attribute instance, no Unity call).
    /// </summary>
    public class KspAddonCreationOrderTests
    {
        private static readonly string[] Expected =
        {
            // The map icon placement pass (map icons step 6) subscribes to no GameEvents and
            // does its work in LateUpdate under [DefaultExecutionOrder(-45)], which orders it
            // against every other script whatever the creation order, so its first place
            // cannot matter.
            "Instantly once Parsek.GhostIconPlacementPass",
            // The mod update check reads the loaded mods, writes its log lines in Awake and
            // subscribes to nothing, so its place cannot matter.
            "MainMenu once Parsek.ModUpdateCheckAddon",
            "Instantly once Parsek.NoSaveSceneExitAddon",
            "Flight Parsek.ParsekFlight",
            "Instantly once Parsek.ParsekHarmony",
            "SpaceCentre Parsek.ParsekKSC",
            // The race gate's host (multiplayer R1-04) is created once, before any game is loaded.
            // Its scene-request handler reads stock's game and the inert state, which no other
            // handler of that event changes except at the main menu, where it reads neither; its
            // level-loaded handler acts a frame later. So its place cannot matter.
            "Instantly once Parsek.ParsekRaceBoot",
            // The Start New window (multiplayer R1-14) subscribes to no GameEvents and acts from a
            // later frame than stock's own MainMenu.Start, so its place cannot matter.
            "MainMenu Parsek.ParsekRaceMenu",
            "TrackingStation Parsek.ParsekTrackingStation",
            // The predicted-crash reconciler host subscribes to no GameEvents and acts only
            // seconds after FlightGlobals is ready, so its place after the scene controllers
            // cannot matter (it reads ParsekFlight.Instance in Update, after its Awake). FLIGHT
            // only: FlightGlobals.ready needs an active vessel.
            "Flight Parsek.PredictedCrashReconcilerFlight",
            // Mission Rewatch's recovery (design-mission-rewatch.md 6.4): it does all its work
            // in Awake, so its place against the other MainMenu addon cannot matter.
            "MainMenu Parsek.RewatchRecoveryAddon",
            "Instantly once Parsek.SaveFileLoadIntentAddon",
            "Instantly once Parsek.WarpToTimeConsumer",
            // The render probe (design-render-probe.md) only reads state and logs it; it
            // subscribes to onFloatingOriginShift in Start, not Awake, and its handler only
            // sums the shift, so its place after ParsekFlight in FLIGHT cannot matter.
            "Flight Parsek.RenderProbeAddon",
            // The part texture reader reads the loaded parts in Awake and subscribes to nothing, so
            // its place cannot matter.
            "MainMenu once Parsek.EmptiedPartTexturesAddon",
            "EveryScene Parsek.GuiTreeRecorderPump",
            "Instantly once Parsek.MapRenderProbe",
            "Instantly once Parsek.PostFlightDialogLogHost",
            "PSystemSpawn once Parsek.StockWarpAltitudeLimitsCapture",
            "EveryScene Parsek.CurrencyReservationOverlay",
            // The list windows' warm-up compiles methods in Start, after every other main menu addon's
            // Awake, and subscribes to nothing, so its place cannot matter.
            "MainMenu once Parsek.ListWindowWarmUpAddon",
            // The main menu version line only reads and appends to stock's readout text from
            // a later frame and subscribes to nothing, so its place cannot matter.
            "MainMenu Parsek.MainMenuVersionAddon",
            "Instantly once Parsek.ParsekToolbarRegistration",
            "SpaceCentre Parsek.StockUiOverlayController",
            "Instantly once Parsek.TestCommands.ParsekTestCommandAddon",
            // The cockpit hatch guard subscribes in Start to onAttemptEva, which no other Parsek
            // code listens to, so its place cannot matter.
            "Flight Parsek.Patches.AttemptedEvaGuard",
            // The clock jump's held-ship rule and lost-ship note: two static assignments in
            // Awake, read only by a jump, so its place cannot matter.
            "Instantly once Parsek.Patches.ClaimedVesselJumpHoldInstaller",
            "Editor Parsek.Patches.EditorLaunchMark",
            "Instantly once Parsek.MapRender.RenderCompositionRecorder",
            "Instantly once Parsek.InGameTests.TestRunnerShortcut",
            "Instantly once Parsek.Display.GhostTrajectoryPolylineRenderer+Driver",
        };

        internal static string StartupName(int startup)
        {
            switch (startup)
            {
                case -2: return "Instantly";
                case -1: return "EveryScene";
                case 2: return "MainMenu";
                case 5: return "SpaceCentre";
                case 6: return "Editor";
                case 7: return "Flight";
                case 8: return "TrackingStation";
                case 9: return "PSystemSpawn";
                default: return startup.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        internal static List<string> ReadAddonCreationOrder(Assembly assembly)
        {
            var rows = new List<string>();
            foreach (Type type in assembly.GetTypes())
            {
                foreach (CustomAttributeData data in type.GetCustomAttributesData())
                {
                    if (data.AttributeType.FullName != "KSPAddon")
                        continue;
                    IList<CustomAttributeTypedArgument> args = data.ConstructorArguments;
                    int startup = Convert.ToInt32(args[0].Value, System.Globalization.CultureInfo.InvariantCulture);
                    bool once = args.Count > 1 && args[1].Value is bool b && b;
                    rows.Add(StartupName(startup) + (once ? " once " : " ") + type.FullName);
                }
            }
            return rows;
        }

        [Fact]
        public void KspAddonCreationOrder_IsTheMeasuredOrder()
        {
            List<string> actual = ReadAddonCreationOrder(typeof(ParsekHarmony).Assembly);

            string message =
                "The [KSPAddon] types of Parsek.dll no longer come out of GetTypes() in the pinned order. " +
                "KSP's AddonLoader creates addons in exactly this order (TypeDef row order), so it decides " +
                "which Awake / Start / Update / OnGUI runs first in a pass and the order of GameEvents " +
                "subscriptions made in Awake. A file or folder rename, or a new file, can change it with no " +
                "code change. Re-derive the per-scene pairs whose order moved, decide for each whether it can " +
                "matter (see the ARCH-MODULE-FOLDERS entry in docs/dev/todo-and-known-bugs.md), and only then " +
                "re-pin. Actual order:\n  " + string.Join("\n  ", actual);

            Assert.True(Expected.SequenceEqual(actual), message);
        }

        [Fact]
        public void StartupName_MapsEveryStockValueParsekUses()
        {
            Assert.Equal("Instantly", StartupName(-2));
            Assert.Equal("EveryScene", StartupName(-1));
            Assert.Equal("Editor", StartupName(6));
            Assert.Equal("PSystemSpawn", StartupName(9));
            Assert.Equal("42", StartupName(42));
        }
    }
}
