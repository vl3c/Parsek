using System;
using System.Collections;
using TMPro;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Adds "&lt;version&gt; Parsek" under stock's version readout on the main menu (owner request
    /// 2026-12-14; the line's shape and placement are <see cref="MainMenuVersionLine"/>'s).
    ///
    /// <para>Stock fills the readout in <c>VersionReadout.Start</c>, so the line is appended
    /// from a later frame: the first frame after this addon starts, retried for a few frames
    /// while no readout or an empty one is found. When the readout never appears (another mod
    /// replaced it, a future KSP renamed it) the addon logs one Warn and leaves the menu as it
    /// is. Nothing here touches game state.</para>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, false)]
    public class MainMenuVersionAddon : MonoBehaviour
    {
        /// <summary>Frames to look for a filled readout before giving up.</summary>
        internal const int MaxFramesToWait = 120;

        public void Start()
        {
            StartCoroutine(AppendWhenReady());
        }

        private IEnumerator AppendWhenReady()
        {
            string line = MainMenuVersionLine.FormatLine(typeof(MainMenuVersionAddon).Assembly.GetName().Version);
            for (int frame = 1; frame <= MaxFramesToWait; frame++)
            {
                yield return null;
                bool done;
                try
                {
                    done = TryAppend(line, frame);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(MainMenuVersionLine.Tag, "Version line not added: " + ex.GetType().Name
                        + ": " + ex.Message);
                    yield break;
                }
                if (done)
                    yield break;
            }
            ParsekLog.Warn(MainMenuVersionLine.Tag, "Version line not added: no filled stock version readout"
                + " found on the main menu after " + MaxFramesToWait + " frames");
        }

        /// <summary>True when the pass is over (line added, already there, or nothing to add);
        /// false to try again next frame.</summary>
        private static bool TryAppend(string line, int frame)
        {
            if (string.IsNullOrEmpty(line))
            {
                ParsekLog.Warn(MainMenuVersionLine.Tag, "Version line not added: no assembly version");
                return true;
            }

            VersionReadout[] readouts = FindObjectsOfType<VersionReadout>();
            if (readouts == null || readouts.Length == 0)
                return false;

            int added = 0, present = 0, empty = 0;
            for (int i = 0; i < readouts.Length; i++)
            {
                VersionReadout readout = readouts[i];
                if (readout == null)
                    continue;
                TMP_Text tmp = readout.GetComponent<TextMeshProUGUI>();
                if (tmp != null)
                {
                    CountOutcome(ApplyTo(tmp.text, line, t => tmp.text = t), ref added, ref present, ref empty);
                    continue;
                }
                UnityEngine.UI.Text legacy = readout.GetComponent<UnityEngine.UI.Text>();
                if (legacy != null)
                    CountOutcome(ApplyTo(legacy.text, line, t => legacy.text = t), ref added, ref present, ref empty);
                else
                    empty++;
            }

            if (added == 0 && present == 0)
                return false;

            ParsekLog.Info(MainMenuVersionLine.Tag, "Version line added on the main menu line='" + line.Trim()
                + "' readouts=" + readouts.Length + " added=" + added + " alreadyPresent=" + present
                + " notFilled=" + empty + " frame=" + frame);
            return true;
        }

        private enum ApplyOutcome { Added, AlreadyPresent, NotFilled }

        private static ApplyOutcome ApplyTo(string existing, string line, Action<string> write)
        {
            if (string.IsNullOrEmpty(existing))
                return ApplyOutcome.NotFilled;
            string next = MainMenuVersionLine.AppendLine(existing, line);
            if (next == null)
                return ApplyOutcome.AlreadyPresent;
            write(next);
            return ApplyOutcome.Added;
        }

        private static void CountOutcome(ApplyOutcome outcome, ref int added, ref int present, ref int empty)
        {
            if (outcome == ApplyOutcome.Added) added++;
            else if (outcome == ApplyOutcome.AlreadyPresent) present++;
            else empty++;
        }
    }
}
