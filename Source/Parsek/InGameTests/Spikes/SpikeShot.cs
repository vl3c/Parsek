using System.Collections;
using System.IO;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests.Spikes
{
    // R0 spike branch only. A screenshot from inside a test, into the folder and with the names
    // the CaptureScreenshot seam verb uses, so run.py harvests it into <runId>_shots. Needed in
    // flight: the batch runner reloads its baseline when a flight category ends, so the seam verb
    // would photograph the pad again.
    internal static class SpikeShot
    {
        internal static IEnumerator Take(string spike, string label)
        {
            if (!TestCommandCaptureScreenshot.IsValidLabel(label))
            {
                ParsekLog.Warn(SpikeArming.SpikeTag(spike), "bad screenshot label " + label);
                yield break;
            }
            string dir = Path.Combine(KSPUtil.ApplicationRootPath ?? "", TestCommandCaptureScreenshot.ScreenshotsDirName);
            string path = Path.Combine(dir, TestCommandCaptureScreenshot.FileNameFor(label));
            Directory.CreateDirectory(dir);
            if (File.Exists(path)) File.Delete(path);
            ScreenCapture.CaptureScreenshot(path, TestCommandCaptureScreenshot.DefaultSuperSize);
            long previous = -1L;
            float deadline = Time.realtimeSinceStartup + 20f;
            while (true)
            {
                yield return null;
                var fi = new FileInfo(path);
                long bytes = fi.Exists ? fi.Length : -1L;
                ScreenshotPollOutcome outcome = TestCommandCaptureScreenshot.DecidePoll(fi.Exists, bytes, previous,
                    Time.realtimeSinceStartup >= deadline);
                if (outcome == ScreenshotPollOutcome.Settled || outcome == ScreenshotPollOutcome.TimedOut)
                {
                    ParsekLog.Info(SpikeArming.SpikeTag(spike), "screenshot " + label + " " + outcome + " bytes=" + bytes);
                    yield break;
                }
                previous = bytes;
            }
        }
    }
}
