using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One screen message waiting for the next settled scene.</summary>
    internal sealed class SettledSceneNotice
    {
        internal readonly string Text;
        internal readonly float Seconds;

        /// <summary>Asked when the message is about to post: false drops it. Null: always wanted.</summary>
        internal readonly Func<GameScenes, bool> StillWanted;

        /// <summary>Runs once stock accepted the message.</summary>
        internal readonly Action Shown;

        internal SettledSceneNotice(string text, float seconds,
            Func<GameScenes, bool> stillWanted = null, Action shown = null)
        {
            Text = text;
            Seconds = seconds;
            StillWanted = stillWanted;
            Shown = shown;
        }
    }

    /// <summary>
    /// One-shot screen messages that must survive a scene load. Stock removes every message on
    /// screen at the load request and drops each post from then until the level has loaded, so a
    /// message about the end of a flight is lost when it is posted from the merge that runs
    /// around that load. <see cref="Post"/> shows a message at once when it can be read, and
    /// otherwise queues it; the poster coroutine (<c>StartupNoticePoster</c> on
    /// <c>ParsekHarmony</c>, see <see cref="InstallPoster"/>) shows the queue once the next scene
    /// has settled. The startup notices share the queue.
    /// </summary>
    internal static class SettledSceneNotices
    {
        /// <summary>Seconds a message that waited for the next scene stays on screen.</summary>
        internal const float AfterLoadSeconds = 6f;

        private static readonly List<SettledSceneNotice> pending = new List<SettledSceneNotice>();
        private static int sceneChangesAhead;

        // Starts the poster coroutine unless it runs. Null before the addon is up and in the
        // unit tests, where the queue is only read.
        private static Action startPoster;

        /// <summary>Called once by the addon that runs the poster coroutine.</summary>
        internal static void InstallPoster(Action start) => startPoster = start;

        internal static int PendingCount => pending.Count;

        internal static void Enqueue(SettledSceneNotice notice)
        {
            if (notice != null && !string.IsNullOrEmpty(notice.Text))
                pending.Add(notice);
        }

        /// <summary>Returns and clears the queue.</summary>
        internal static List<SettledSceneNotice> TakePending()
        {
            var taken = new List<SettledSceneNotice>(pending);
            pending.Clear();
            return taken;
        }

        internal static void Clear() => pending.Clear();

        /// <summary>
        /// Held around work after which the caller loads another scene in the same call (the merge
        /// on the way out of a flight): stock still accepts a post then, and removes it at the load
        /// request a moment later, so every <see cref="Post"/> inside waits.
        /// </summary>
        internal static IDisposable SceneChangeFollows(bool follows = true) =>
            follows ? new SceneChangeScope() : null;

        private sealed class SceneChangeScope : IDisposable
        {
            private bool disposed;

            internal SceneChangeScope()
            {
                sceneChangesAhead++;
            }

            public void Dispose()
            {
                if (disposed)
                    return;
                disposed = true;
                sceneChangesAhead--;
            }
        }

        /// <summary>
        /// Shows <paramref name="text"/> now for <paramref name="secondsNow"/> when no scene load
        /// runs or follows, else once the next scene has settled, for
        /// <see cref="AfterLoadSeconds"/>. <paramref name="shown"/> runs when stock accepted it;
        /// <paramref name="stillWanted"/> is asked only of a message that waited.
        /// </summary>
        internal static void Post(string text, float secondsNow,
            Func<GameScenes, bool> stillWanted = null, Action shown = null)
        {
            if (string.IsNullOrEmpty(text))
                return;
            bool follows = sceneChangesAhead > 0;
            if (!follows && ParsekLog.TryScreenMessage(text, secondsNow))
            {
                shown?.Invoke();
                return;
            }
            Wait(text, follows ? "scene-change-follows" : "stock-dropped-it", stillWanted, shown);
        }

        /// <summary>For work inside a load: the message always waits for the scene that load opens.</summary>
        internal static void PostAfterLoad(string text)
        {
            if (!string.IsNullOrEmpty(text))
                Wait(text, "load-runs", null, null);
        }

        private static void Wait(string text, string reason, Func<GameScenes, bool> stillWanted, Action shown)
        {
            Enqueue(new SettledSceneNotice(text, AfterLoadSeconds, stillWanted, shown));
            startPoster?.Invoke();
            ParsekLog.Info("Init", string.Format(CultureInfo.InvariantCulture,
                "Message waits for the next settled scene reason={0} pending={1}: {2}",
                reason, pending.Count, text));
        }
    }
}
