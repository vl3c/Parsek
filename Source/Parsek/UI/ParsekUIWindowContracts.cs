using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    // What ParsekUI itself calls on each of its sub-windows. ParsekUI holds every window
    // through one of these, so it names no window type; the concrete windows are built and
    // held by ParsekWindowSet, which callers ask for a typed window. Each interface lists
    // exactly the members ParsekUI calls on that window, so ParsekUI's own call sites are
    // unchanged and compile-time checked.

    internal interface IRecordingsTableWindow
    {
        bool IsOpen { get; set; }
        void DrawIfOpen(Rect mainWindowRect);
        bool IsMouseOverOpenWindow(Vector2 mousePosition);
        void ReleaseInputLock();
        void ClampTabForBasic();
    }

    internal interface ITimelineWindow
    {
        bool IsOpen { get; set; }
        void DrawIfOpen(Rect mainWindowRect);
        void ReleaseInputLock();
        void InvalidateCache();
        void SubscribeTimelineDataChanged();
        void UnsubscribeTimelineDataChanged();
        /// <summary>A warp to a date can be asked for now: none is pending, and no mission is rewatched.</summary>
        bool CanAskForWarp { get; }
        /// <summary>Another window's way to the confirm dialog of "Warp to time", by a date of the game's clock.</summary>
        void AskForWarp(double ut);
    }

    internal interface IKerbalsWindow
    {
        bool IsOpen { get; set; }
        void DrawIfOpen(Rect mainWindowRect);
        void ReleaseInputLock();
        void InvalidateCache();
        void SubscribeTimelineDataChanged();
        void UnsubscribeTimelineDataChanged();
        void SubscribeLiveCrewEvents();
        void UnsubscribeLiveCrewEvents();
    }

    internal interface ISettingsWindow
    {
        bool IsOpen { get; set; }
        void DrawIfOpen(Rect mainWindowRect);
        bool IsMouseOverOpenWindow(Vector2 mousePosition);
        void ReleaseInputLock();
        void RequestHeightRemeasure();
    }

    internal interface ISpawnControlWindow
    {
        bool IsOpen { get; set; }
        bool HasInputLock { get; }
        void DrawIfOpen(Rect mainWindowRect, ParsekFlight flight, bool inFlight);
        void ReleaseInputLock();
    }

    internal interface ITestRunnerWindow
    {
        bool IsOpen { get; set; }
        bool HasInputLock { get; }
        void DrawIfOpen(Rect mainWindowRect, MonoBehaviour host);
        bool IsMouseOverOpenWindow(Vector2 mousePosition);
        void ReleaseInputLock();
    }

    internal interface ILogisticsWindow
    {
        void DrawIfOpen(Rect mainWindowRect);
        void DrawMainWindowSection(UiComplexityMode complexity);
        void ReleaseInputLock();
        bool IsLinkPickerOpen { get; }
        void CloseLinkPickerForModeChange();
    }

    // The Mission Log and the Route History: two instances of the same log-table window.
    internal interface IStructureLogWindow
    {
        void DrawIfOpen(Rect mainWindowRect);
        void ReleaseInputLock();
        void OpenForMission(string treeId, string missionIdOrNull, string displayTitle);
        void OpenForRoute(string routeId, string displayTitle);
    }

    // The Mission Profile: one instance, retargeted per mission (its Profile button).
    internal interface IMissionProfileWindow
    {
        void DrawIfOpen(Rect mainWindowRect);
        void ReleaseInputLock();
        void OpenForMission(string treeId, string missionIdOrNull, string displayTitle);
        // The rewatch's F key (design-mission-rewatch.md 13): open on this tree, or close.
        bool IsOpenOnTree(string treeId);
        void CloseFromKey(string why);
    }

    // The Route Trim window: one instance, a supply route's trim form or a candidate's
    // create form (plan-route-loop-start-choice.md 2.7). Each open returns its refusal
    // token, or null when it opened.
    internal interface IRouteTrimWindow
    {
        bool IsOpen { get; set; }
        void DrawIfOpen(Rect mainWindowRect);
        void ReleaseInputLock();
    }

    // The Space Race window: there in a running race only, which CanOpen says.
    internal interface ISpaceRaceWindow
    {
        bool CanOpen { get; }
        bool IsOpen { get; set; }
        void DrawIfOpen(Rect mainWindowRect);
        void ReleaseInputLock();
        /// <summary>Frees the pictures the window is drawn with, at the end of the scene.</summary>
        void DropLook();
    }

    // The window set as ParsekUI receives it from its constructor's build callback.
    internal interface IParsekUIWindows
    {
        IRecordingsTableWindow RecordingsTable { get; }
        ISpawnControlWindow SpawnControl { get; }
        ITimelineWindow Timeline { get; }
        IKerbalsWindow Kerbals { get; }
        ITestRunnerWindow TestRunner { get; }
        ISettingsWindow Settings { get; }
        ILogisticsWindow Logistics { get; }
        IStructureLogWindow StructureList { get; }
        IStructureLogWindow RouteHistory { get; }
        IMissionProfileWindow MissionProfile { get; }
        IRouteTrimWindow RouteTrim { get; }
        ISpaceRaceWindow SpaceRace { get; }
        // The sub-windows and pickers the Esc key and the main window's close reach.
        IList<EscClosableWindow> EscClosableSubWindows { get; }
        // The sub-windows a hide remembers and a show reopens (ParsekWindowLayout).
        IList<LayoutWindow> LayoutWindows { get; }
    }
}
