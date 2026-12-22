using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using UnityEngine;

namespace Parsek.InGameTests.Spikes
{
    /// <summary>
    /// S4a entry points: the dump, and the two main menu ways a harness cannot click. They call
    /// MainMenu.OnLoadDialogFinished, the method stock's load dialog calls with the picked save.
    /// </summary>
    public class SpikeS4ProbeTests
    {
        private const string Id = SpikeS4Format.SpikeId;
        private const string RefusedSave = SpikeS4Format.TurnBackPrefix + "-1";
        private static string runSave;

        private static void Armed()
        {
            if (!SpikeHost.IsArmed(Id)) InGameAssert.Skip("PARSEK_SPIKE does not name S4a");
        }

        private static void Dump(string reason)
        {
            SpikeS4Probe.DumpResult r = SpikeS4Probe.Dump(SpikeS4EventOrder.Session, reason);
            InGameAssert.IsTrue(r.StateRows > 0, "no ksc_state row written");
            InGameAssert.IsTrue(r.Errors == 0, "dump sections failed: " + r.Errors + " (see [Spike.S4a] WARN lines)");
        }

        [InGameTest(Category = "SpikeS4", Scene = GameScenes.SPACECENTER,
            Description = "Spike S4a: dump the KSC city, decals, camera, facilities, launch sites, footprints and "
                + "the launch-site circles to parsek-spike/S4a/*.csv, with other launch sites as saved and switched over")]
        public void DumpKscState()
        {
            Armed();
            Dump("manual");
            var difficulty = HighLogic.CurrentGame.Parameters.Difficulty;
            bool saved = difficulty.AllowOtherLaunchSites;
            difficulty.AllowOtherLaunchSites = !saved;
            try { Dump("other-sites-" + (!saved ? "on" : "off")); }
            finally { difficulty.AllowOtherLaunchSites = saved; }
        }

        [InGameTest(Category = "SpikeS4aFlight", Scene = GameScenes.FLIGHT,
            Description = "Spike S4a: the same dump on the launch pad")]
        public IEnumerator DumpInFlight()
        {
            Armed();
            yield return new WaitForSecondsRealtime(5f);
            Dump("manual-flight");
        }

        private static void PickSave(string save)
        {
            MainMenu menu = UnityEngine.Object.FindObjectOfType<MainMenu>();
            InGameAssert.IsTrue(menu != null, "no MainMenu object");
            MethodInfo pick = typeof(MainMenu).GetMethod("OnLoadDialogFinished", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            InGameAssert.IsTrue(pick != null, "MainMenu.OnLoadDialogFinished not found");
            ParsekLog.Info(SpikeS4EventOrder.Tag, "main menu picks save " + save);
            pick.Invoke(menu, new object[] { save });
        }

        private static string SavePath(string save) => Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "saves"), save);

        private static string Hash(string path)
        {
            using (var sha = SHA256.Create())
            using (FileStream f = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "");
        }

        private static void CopyTree(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
        }

        [InGameTest(Category = "SpikeS4aTurnBack", Scene = GameScenes.MAINMENU,
            Description = "Spike S4a: picks a copied save the spike refuses; the menu must stay and the save must not change")]
        public IEnumerator TurnBack()
        {
            Armed();
            if (!SpikeS4Format.IsTurnBackArmedValue(Environment.GetEnvironmentVariable(SpikeS4Format.TurnBackEnvVar)))
                InGameAssert.Skip(SpikeS4Format.TurnBackEnvVar + " is not 1");
            runSave = HighLogic.SaveFolder;
            InGameAssert.IsTrue(!string.IsNullOrEmpty(runSave) && Directory.Exists(SavePath(runSave)), "no save to copy: '" + runSave + "'");
            string refused = SavePath(RefusedSave);
            if (Directory.Exists(refused)) Directory.Delete(refused, true);
            CopyTree(SavePath(runSave), refused);
            string sfs = Path.Combine(refused, "persistent.sfs");
            string keep = Path.Combine(SpikeCsv.ResolveSpikeRoot(), Id);
            Directory.CreateDirectory(keep);
            File.Copy(sfs, Path.Combine(keep, "turnback-before.sfs"), true);
            string before = Hash(sfs);

            PickSave(RefusedSave);
            yield return new WaitForSecondsRealtime(3f);
            yield return SpikeShot.Take(Id, "s4a-turn-back");
            yield return new WaitForSecondsRealtime(8f);

            SpikeCheck.That(Id, "turn-back", "s4a.turn-back-stays", HighLogic.LoadedScene == GameScenes.MAINMENU,
                HighLogic.LoadedScene.ToString(), "MAINMENU 11 s after the pick");
            string after = Hash(sfs);
            File.Copy(sfs, Path.Combine(keep, "turnback-after.sfs"), true);
            string a = ConfigNode.Load(Path.Combine(keep, "turnback-before.sfs")).ToString();
            string b = ConfigNode.Load(sfs).ToString();
            SpikeCheck.That(Id, "turn-back", "s4a.turn-back-file", before == after, before == after ? "same bytes" : "changed", "same SHA-256",
                before == after ? "" : a == b ? "PARTIAL: same content, only rewritten" : "content differs, run summarize_s4a.py turnback for the changed keys");
        }

        [InGameTest(Category = "SpikeS4aResume", Scene = GameScenes.MAINMENU,
            Description = "Spike S4a: Resume Saved from the main menu, after a turn-back when one ran")]
        public IEnumerator Resume()
        {
            Armed();
            if (string.IsNullOrEmpty(runSave)) runSave = HighLogic.SaveFolder;
            PickSave(runSave);
            float start = Time.realtimeSinceStartup;
            while (HighLogic.LoadedScene != GameScenes.SPACECENTER && Time.realtimeSinceStartup - start < 90f) yield return null;
            yield return new WaitForSecondsRealtime(6f);
            SpikeCheck.That(Id, "resume", "s4a.resume-works", HighLogic.LoadedScene == GameScenes.SPACECENTER && HighLogic.SaveFolder == runSave,
                HighLogic.LoadedScene.ToString(), "Space Center of the picked save");
            string refused = SavePath(RefusedSave);
            if (Directory.Exists(refused)) Directory.Delete(refused, true);
        }
    }
}
