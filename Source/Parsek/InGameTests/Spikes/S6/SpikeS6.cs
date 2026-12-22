using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Parsek.InGameTests.Spikes.S6
{
    // R0 spike branch only (mp/spike-s6, never merged). Plan: r0-spikes.md, task S6.
    // Run sheet: spikes/r0/S6-RUN.md. Runs only when PARSEK_SPIKE names S6.
    internal static class SpikeS6
    {
        internal const string Id = "S6";
        internal static readonly string Tag = SpikeArming.SpikeTag(Id);

        internal static void Info(string msg) => ParsekLog.Info(Tag, msg);
        internal static void Warn(string msg) => ParsekLog.Warn(Tag, msg);

        internal static void Apply(Harmony harmony)
        {
            var swap = new HarmonyMethod(typeof(SpikeS6Keys), nameof(SpikeS6Keys.Swap));
            harmony.Patch(Need(typeof(PopupDialog), "Update"), transpiler: swap);
            harmony.Patch(Need(typeof(MenuNavigation), "CheckKeyboardInput"), transpiler: swap);
            Info("keys swapped calls=" + SpikeS6Keys.CallsSwapped);
            var go = new GameObject("ParsekSpikeS6Host");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<SpikeS6Host>();
        }

        private static MethodInfo Need(Type type, string name)
        {
            MethodInfo m = AccessTools.Method(type, name, Type.EmptyTypes);
            if (m == null) throw new MissingMethodException(type.Name, name);
            return m;
        }

        internal static string Folder()
        {
            string dir = Path.Combine(SpikeCsv.ResolveSpikeRoot(), Id);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>
    /// Puts our callback behind Start New on every main menu, and keeps the one that was there:
    /// stock's NewGame, or that of a mod that came first.
    /// </summary>
    internal sealed class SpikeS6Host : MonoBehaviour
    {
        internal static MainMenu Menu;
        internal static Callback Kept;
        private int framesSeen;

        void Update()
        {
            if (HighLogic.LoadedScene != GameScenes.MAINMENU) return;
            if (Menu == null)
            {
                Menu = FindObjectOfType<MainMenu>();
                Kept = null;
                framesSeen = 0;
                SpikeS6Window.SceneReset();
                return;
            }
            // MainMenu.Start writes onTap, so taking it earlier would keep the empty default.
            if (Kept != null || ++framesSeen < 3) return;
            Kept = Menu.newGameBtn.onTap;
            Menu.newGameBtn.onTap = SpikeS6Window.OpenFromMenu;
            SpikeS6.Info("start new taken kept=" + Kept.Method.DeclaringType?.Name + "." + Kept.Method.Name);
        }
    }
}
