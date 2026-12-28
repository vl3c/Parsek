using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using KSP.Localization;
using KSP.UI.Screens;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Test only: what a player meets who opens a multiplayer save in a KSP without Parsek. It clicks stock's own
/// controls, writes what they did to PARSEK_SAVE_LOCK_OUT and quits. Does nothing unless that variable is set.
/// PARSEK_SAVE_LOCK_SAVES names the locked saves (";" between them), PARSEK_SAVE_LOCK_CONTROL a plain save whose folder
/// also holds a locked quicksave.sfs.</summary>
[KSPAddon(KSPAddon.Startup.MainMenu, true)]
public class SaveLockProbe : MonoBehaviour
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private string outDir;
    private int shot;
    private readonly List<string> errors = new List<string>();

    public void Start()
    {
        outDir = Environment.GetEnvironmentVariable("PARSEK_SAVE_LOCK_OUT");
        if (string.IsNullOrEmpty(outDir)) return;
        DontDestroyOnLoad(gameObject);
        Application.logMessageReceived += (text, stack, type) =>
        {
            if (type == LogType.Exception || type == LogType.Error) errors.Add(type + ": " + text.Split('\n')[0]);
        };
        StartCoroutine(Run());
    }

    private void Say(string line)
    {
        Debug.Log("[SaveLockProbe] " + line);
        File.AppendAllText(Path.Combine(outDir, "probe.txt"), line + "\n");
    }

    private void SayErrors(string step)
    {
        foreach (string e in errors.Distinct()) Say(step + " error=" + e);
        errors.Clear();
    }

    private IEnumerator Shot(string name)
    {
        yield return null;
        ScreenCapture.CaptureScreenshot(Path.Combine(outDir, (++shot).ToString("00") + "-" + name + ".png"));
        yield return new WaitForSecondsRealtime(1f);
    }

    private static object Get(object of, string field) => of.GetType().GetField(field, Any).GetValue(of);

    private void Call(object on, string method, params object[] args)
    {
        try { on.GetType().GetMethod(method, Any).Invoke(on, args); }
        catch (TargetInvocationException e) { Debug.LogException(e.InnerException); }
    }

    /// <summary>A click as the mouse makes it: a control that is greyed takes none, and what a handler throws is logged.</summary>
    private static void Click(GameObject on) =>
        ExecuteEvents.Execute(on, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);

    private static IEnumerable<string> Texts(Component of) => of.GetComponentsInChildren<Component>()
        .Where(c => c != null && c.GetType().Name.StartsWith("TextMeshPro"))
        .Select(c => (c.GetType().GetProperty("text").GetValue(c, null) as string ?? "").Trim()).Where(t => t.Length > 0);

    private void SayPopups(string step)
    {
        foreach (PopupDialog p in FindObjectsOfType<PopupDialog>())
            Say(step + " popup=" + string.Join(" | ", Texts(p).ToArray()).Replace("\n", " "));
    }

    private bool ClickInPopup(string words)
    {
        foreach (PopupDialog p in FindObjectsOfType<PopupDialog>())
            foreach (Button b in p.GetComponentsInChildren<Button>())
                if (Texts(b).Contains(words)) { Click(b.gameObject); return true; }
        return false;
    }

    private void SayState(string step) => Say(step + " scene=" + HighLogic.LoadedScene + " saveFolder=" + HighLogic.SaveFolder
        + " dialogOpen=" + (FindObjectOfType<LoadGameDialog>() != null) + " paused=" + FlightDriver.Pause
        + " locks=" + string.Join(",", InputLockManager.lockStack.Keys.ToArray()));

    /// <summary>In the open list: is the row there and can it be picked, does Load answer, what does it say.</summary>
    private IEnumerator TryRow(string step, string save)
    {
        yield return new WaitForSecondsRealtime(3f);
        var dialog = FindObjectOfType<LoadGameDialog>();
        if (dialog == null) { Say(step + " NO DIALOG"); yield break; }
        List<object> saves = ((IEnumerable)Get(dialog, "saves")).Cast<object>().ToList();
        var items = (List<DialogGUIToggleButton>)Get(dialog, "items");
        object info = saves.FirstOrDefault(s => (string)Get(s, "name") == save);
        if (info == null) { Say(step + " ROW MISSING, rows=" + string.Join(",", saves.Select(s => (string)Get(s, "name")).ToArray())); yield break; }
        DialogGUIToggleButton row = items.FirstOrDefault(i => i.toggle != null && Texts(i.toggle).Contains(save));
        Toggle toggle = row?.toggle;
        Say(step + " row=" + save + " compatible=" + Get(info, "gameCompatible") + " kspVersion=" + Get(info, "kspVersion") + " canBePicked="
            + (toggle != null && toggle.IsInteractable()) + " says=" + (toggle == null ? "-" : string.Join(" | ", Texts(toggle).ToArray())));
        if (toggle != null) Click(toggle.gameObject);
        yield return new WaitForSecondsRealtime(0.5f);
        var load = (Button)Get(dialog, "btnLoad");
        Say(step + " picked=" + (toggle != null && toggle.isOn) + " loadButton=" + load.IsInteractable());
        yield return Shot(step + "-list");
        Click(load.gameObject);
        yield return new WaitForSecondsRealtime(1.5f);
        SayPopups(step + " afterLoad");
        SayErrors(step + " afterLoad");
        if (FindObjectsOfType<PopupDialog>().Length > 0)
        {
            yield return Shot(step + "-asks");
            Say(step + " confirmed=" + ClickInPopup(Localizer.Format("#autoLOC_417274")));
        }
        yield return new WaitForSecondsRealtime(3f);
        SayPopups(step + " afterConfirm");
        SayErrors(step + " afterConfirm");
        SayState(step + " afterConfirm");
        yield return Shot(step + "-end");
    }

    /// <summary>The next wall, should a row be picked in some other way: the dialog's own load, without the click.</summary>
    private IEnumerator Force(string step, string save)
    {
        var dialog = FindObjectOfType<LoadGameDialog>();
        if (dialog == null) yield break;
        dialog.GetType().GetField("selectedGame", Any).SetValue(dialog, save);
        Call(dialog, "ConfirmLoadGame");
        yield return new WaitForSecondsRealtime(3f);
        SayPopups(step + " forced");
        SayErrors(step + " forced");
        SayState(step + " forced");
        yield return Shot(step + "-forced");
    }

    private IEnumerator CloseList(string step)
    {
        var dialog = FindObjectOfType<LoadGameDialog>();
        if (dialog != null) Click(((Button)Get(dialog, "btnCancel")).gameObject);
        yield return new WaitForSecondsRealtime(1f);
        SayErrors(step + " closed");
        SayState(step + " closed");
    }

    private IEnumerator WaitForScene(GameScenes scene, string step)
    {
        float until = Time.realtimeSinceStartup + 120f;
        while (HighLogic.LoadedScene != scene && Time.realtimeSinceStartup < until) yield return new WaitForSecondsRealtime(0.5f);
        yield return new WaitForSecondsRealtime(8f);
        errors.Clear();
        SayState(step);
    }

    private IEnumerator Run()
    {
        string[] locked = Environment.GetEnvironmentVariable("PARSEK_SAVE_LOCK_SAVES").Split(';');
        string control = Environment.GetEnvironmentVariable("PARSEK_SAVE_LOCK_CONTROL");
        yield return new WaitForSecondsRealtime(8f);
        errors.Clear();
        Say("parsekLoaded=" + AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Parsek"));
        var menu = FindObjectOfType<MainMenu>();
        SayState("menu");
        for (int i = 0; i < locked.Length; i++)
        {
            string step = "menu" + (i + 1);
            Call(menu, "LoadGame");
            yield return TryRow(step, locked[i]);
            yield return Force(step, locked[i]);
            yield return CloseList(step);
        }

        Game game = GamePersistence.LoadGame("persistent", locked[0], true, false);
        yield return new WaitForSecondsRealtime(1f);
        Say("loadGame game=" + (game == null ? "null" : "LOADED"));
        SayPopups("loadGame");
        SayErrors("loadGame");
        yield return Shot("loadGame");
        foreach (PopupDialog p in FindObjectsOfType<PopupDialog>()) p.Dismiss();

        // The control: the same clicks open a plain save.
        Call(menu, "LoadGame");
        yield return TryRow("control", control);
        yield return WaitForScene(GameScenes.SPACECENTER, "spaceCenter");

        KSCPauseMenu pause = KSCPauseMenu.Create(() => { });
        yield return new WaitForSecondsRealtime(1f);
        Call(pause, "InitiateLoad");
        yield return TryRow("spaceCenterLoad", "quicksave");
        yield return Force("spaceCenterLoad", "quicksave");
        yield return CloseList("spaceCenterLoad");

        FlightDriver.StartAndFocusVessel("persistent", HighLogic.CurrentGame.flightState.protoVessels.Count - 1);
        yield return WaitForScene(GameScenes.FLIGHT, "flight");
        Call(QuickSaveLoad.fetch, "quickLoad", "quicksave", HighLogic.SaveFolder);
        yield return new WaitForSecondsRealtime(4f);
        SayPopups("flightF9");
        SayErrors("flightF9");
        SayState("flightF9");
        yield return Shot("flightF9");
        Say("done");
        yield return new WaitForSecondsRealtime(1f);
        Application.Quit();
    }
}
