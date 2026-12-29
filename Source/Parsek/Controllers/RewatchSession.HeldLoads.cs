using System;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Scene loads another mod holds back (design-mission-rewatch.md 6.1). Such a mod's
    /// <c>HighLogic.LoadScene</c> prefix refuses the first call, plays its own transition in the
    /// scene that is still up and repeats the call seconds later. Parsek's gate runs last, so it
    /// is not asked on the refused call. Two rules follow:
    /// <list type="bullet">
    /// <item>the flight start's permission stays until the call is repeated or the Entering
    /// bound passes; it is never an abort by itself, because the held FLIGHT load may still land
    /// after the save was put back and write the rewound game over it;</item>
    /// <item>the return's load is asked for again until the gate has seen it.</item>
    /// </list>
    /// A load nobody holds is asked for and seen inside the same call, and nothing here runs.
    /// </summary>
    internal static partial class RewatchSession
    {
        // The flight start whose load was held: set after the refused call, cleared when a FLIGHT
        // scene loads, when the prepared start is disarmed, or with the visit.
        private static bool flightStartHeld;
        private static Game heldStartGame;
        private static FlightState heldStartFlightState;

        // The return's load was asked for and the scene-load gate has not seen it yet.
        private static bool returnLoadPending;
        private static bool returnLoadAsking;
        private static float returnLoadAskedReal;
        private static int returnLoadAsks;

        /// <summary>Test seam: put the visit's flight state back before a repeated start (null = the game's).</summary>
        internal static Action ReassertFlightStartForTesting;
        /// <summary>Test seam: point stock's prepared flight start at the restored save (null = the game's).</summary>
        internal static Action DisarmFlightStartForTesting;
        /// <summary>
        /// The Entering outer bound in seconds, for the automation's held-load lane (NaN = the
        /// design's <see cref="RewatchDecisions.EnteringOuterTimeoutSeconds"/>).
        /// </summary>
        internal static double EnteringOuterTimeoutForTesting = double.NaN;

        internal static bool IsFlightStartHeld => flightStartHeld;

        /// <summary>
        /// Right after the flight start was asked for: the gate takes the one-shot permission when
        /// the load goes through, so a permission still there means the load was held.
        /// </summary>
        internal static void NoteFlightStartAsked(Game game, FlightState flightState)
        {
            if (ownSceneLoadExpected == null)
                return;
            flightStartHeld = true;
            heldStartGame = game;
            heldStartFlightState = flightState;
            ParsekLog.Info(Tag, "Flight start held: another mod held the FLIGHT load back; it passes once when it is repeated"
                + " (waiting up to " + EnteringOuterBoundSeconds().ToString("F0", ic) + " s)");
        }

        private static double EnteringOuterBoundSeconds()
        {
            return double.IsNaN(EnteringOuterTimeoutForTesting)
                ? RewatchDecisions.EnteringOuterTimeoutSeconds : EnteringOuterTimeoutForTesting;
        }

        /// <summary>
        /// The held flight start is repeated: any save made meanwhile replaced the game's flight
        /// state (stock <c>Game.Updated</c> builds a new one), and with it the drone, so the start
        /// is put back the way it was asked for.
        /// </summary>
        private static void ReassertHeldFlightStart()
        {
            if (!flightStartHeld)
                return;
            bool replaced = false;
            if (ReassertFlightStartForTesting != null)
                ReassertFlightStartForTesting();
            else if (heldStartGame != null)
                replaced = ReassertFlightStartCore(heldStartGame, heldStartFlightState);
            ParsekLog.Info(Tag, "Flight start repeated after a hold: the visit's flight start is set again (flightStateReplaced="
                + replaced + ")");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool ReassertFlightStartCore(Game game, FlightState flightState)
        {
            bool replaced = !ReferenceEquals(game.flightState, flightState)
                || !ReferenceEquals(FlightDriver.FlightStateCache, game);
            game.flightState = flightState;
            flightState.activeVesselIdx = 0;
            FlightDriver.FlightStateCache = game;
            FlightDriver.FocusVesselAfterLoad = 0;
            FlightDriver.StartupBehaviour = FlightDriver.StartupBehaviours.RESUME_SAVED_CACHE;
            return replaced;
        }

        /// <summary>
        /// The visit gives the start up: a repeat from here on is refused, so no FLIGHT load can
        /// land between the decision and the restore.
        /// </summary>
        private static void RevokeHeldFlightStart()
        {
            if (!flightStartHeld || ownSceneLoadExpected == null)
                return;
            ownSceneLoadExpected = null;
            ParsekLog.Info(Tag, "Flight start permission taken back: the held FLIGHT load is not waited for any longer");
        }

        /// <summary>
        /// After a verified restore, before the return's load: a flight scene the other mod had
        /// already prepared can still come up without a <c>LoadScene</c> call, and stock starts it
        /// from these fields, so they name the restored save instead of the rewound game.
        /// </summary>
        private static void DisarmHeldFlightStart()
        {
            if (!flightStartHeld)
                return;
            ForgetHeldFlightStart();
            if (DisarmFlightStartForTesting != null)
                DisarmFlightStartForTesting();
            else
                DisarmFlightStartCore();
            ParsekLog.Info(Tag, "Held flight start disarmed: a flight that still comes up loads the restored save");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void DisarmFlightStartCore()
        {
            FlightDriver.FlightStateCache = null;
            FlightDriver.StateFileToLoad = "persistent";
            FlightDriver.FocusVesselAfterLoad = 0;
            FlightDriver.StartupBehaviour = FlightDriver.StartupBehaviours.RESUME_SAVED_FILE;
        }

        private static void ForgetHeldFlightStart()
        {
            flightStartHeld = false;
            heldStartGame = null;
            heldStartFlightState = null;
        }

        // ------------------------------------------------------------------ the return's load (6.3)

        /// <summary>The restore is verified and the return's load is about to be asked for.</summary>
        private static void ExpectReturnLoad()
        {
            returnLoadPending = true;
            returnLoadAskedReal = RealNow();
            returnLoadAsks = 1;
        }

        /// <summary>The scene-load gate let the return's load through.</summary>
        private static void NoteReturnLoadPassed(string dest)
        {
            if (!returnLoadPending)
                return;
            returnLoadPending = false;
            if (returnLoadAsking || ColdReturnForTesting != null || MainMenuReturnForTesting != null)
                return;
            ParsekLog.Info(Tag, "Return load repeated after a hold dest=" + dest);
            // The first ask's one-frame hold of stock's main-body write is long over.
            if (string.Equals(dest, GameScenes.SPACECENTER.ToString(), StringComparison.Ordinal))
                RewatchReturnMainBodyPatch.ArmForThisFrame();
        }

        /// <summary>
        /// Returning has nothing else to wait for: a return load the gate never saw (held, and
        /// not repeated by the mod that held it) is asked for again every
        /// <see cref="RewatchDecisions.ReturnLoadRetrySeconds"/>.
        /// </summary>
        private static void TickReturning()
        {
            if (!RewatchDecisions.ShouldAskReturnLoadAgain(returnLoadPending, RealNow() - returnLoadAskedReal))
                return;
            returnLoadAskedReal = RealNow();
            returnLoadAsks++;
            ParsekLog.Info(Tag, "Return load held: the load did not go through; asking again (ask "
                + returnLoadAsks.ToString(ic) + ", " + (returnToMainMenu ? "main menu" : "Space Center") + ")");
            if (returnToMainMenu)
                LoadMainMenuForReturn();
            else if (ColdReturnForTesting != null)
                ColdReturnForTesting();
            else
                LoadSpaceCenterForReturn();
        }

        private static void ClearHeldLoads()
        {
            ForgetHeldFlightStart();
            returnLoadPending = false;
            returnLoadAsking = false;
            returnLoadAskedReal = 0f;
            returnLoadAsks = 0;
            EnteringOuterTimeoutForTesting = double.NaN;
        }

        private static void ResetHeldLoadTestSeams()
        {
            ReassertFlightStartForTesting = null;
            DisarmFlightStartForTesting = null;
        }
    }
}
