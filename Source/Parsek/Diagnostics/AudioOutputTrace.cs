using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// DIAGNOSTIC BRANCH ONLY (todo REWATCH-EVA-BLEEP), armed by PARSEK_AUDIO_TRACE=1.
    /// Records the mixed output KSP plays (parsek-audio-trace.f32 in the KSP root, mono,
    /// float32) and logs every play call, every playing-set
    /// change and every volume step, each stamped with the recorded sample index.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class AudioOutputTrace : MonoBehaviour
    {
        private const string Tag = "AudioTrace";
        private const float ListenerVolume = 0.02f;
        private struct Level { public float Vol; public float Pitch; public bool Mute; public int Samples; public string Name; }

        private static AudioOutputTrace instance;
        private readonly Dictionary<int, Level> last = new Dictionary<int, Level>();
        private AudioTraceTap tap;
        private FileStream file;
        private long flushed;
        private float nextMark;
        private string lastListeners = "";
        private bool dumped;

        private void Awake()
        {
            if (Environment.GetEnvironmentVariable("PARSEK_AUDIO_TRACE") != "1")
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            DontDestroyOnLoad(gameObject);
            file = new FileStream(Path.Combine(KSPUtil.ApplicationRootPath, "parsek-audio-trace.f32"),
                FileMode.Create, FileAccess.Write, FileShare.Read);
            var h = new Harmony("parsek.audiotrace");
            var pre = new HarmonyMethod(typeof(AudioOutputTrace).GetMethod(nameof(OnPlay), BindingFlags.NonPublic | BindingFlags.Static));
            var preClip = new HarmonyMethod(typeof(AudioOutputTrace).GetMethod(nameof(OnPlayClip), BindingFlags.NonPublic | BindingFlags.Static));
            int patched = 0;
            foreach (MethodInfo m in typeof(AudioSource).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                bool clip = m.Name == "PlayOneShot" || m.Name == "PlayClipAtPoint";
                if (!clip && m.Name != "Play" && m.Name != "PlayDelayed" && m.Name != "PlayScheduled") continue;
                try { h.Patch(m, prefix: clip ? preClip : pre); patched++; }
                catch (Exception ex) { ParsekLog.Info(Tag, "patch failed " + m + ": " + ex.Message); }
            }
            var post = new HarmonyMethod(typeof(AudioOutputTrace).GetMethod(nameof(OnInstantiated), BindingFlags.NonPublic | BindingFlags.Static));
            foreach (MethodInfo m in typeof(UnityEngine.Object).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (m.Name != "Instantiate" || m.IsGenericMethodDefinition) continue;
                try { h.Patch(m, postfix: post); patched++; }
                catch (Exception ex) { ParsekLog.Info(Tag, "patch failed " + m + ": " + ex.Message); }
            }
            ParsekLog.Info(Tag, "armed rate=" + AudioSettings.outputSampleRate + " patched=" + patched
                + " volumes master=" + F(GameSettings.MASTER_VOLUME) + " ship=" + F(GameSettings.SHIP_VOLUME)
                + " ui=" + F(GameSettings.UI_VOLUME) + " ambience=" + F(GameSettings.AMBIENCE_VOLUME));
        }

        private static string F(float v) { return v.ToString("F3", CultureInfo.InvariantCulture); }

        private static void OnPlay(AudioSource __instance, MethodBase __originalMethod) { LogCall(__instance, null, __originalMethod); }
        private static void OnPlayClip(MethodBase __originalMethod, object[] __args)
        {
            AudioClip c = null;
            foreach (object a in __args) if (a is AudioClip x) c = x;
            LogCall(null, c, __originalMethod);
        }

        private static void LogCall(AudioSource s, AudioClip c, MethodBase m)
        {
            try
            {
                var sb = new StringBuilder("call=").Append(m.Name);
                if (s != null) sb.Append(" source='").Append(PathOf(s.transform)).Append("' clip='")
                    .Append(s.clip != null ? s.clip.name : "<none>").Append("' vol=").Append(F(s.volume)).Append(" mute=").Append(s.mute);
                if (c != null) sb.Append(" oneShot='").Append(c.name).Append('\'');
                sb.Append(" from=");
                StackFrame[] frames = new StackTrace(2, false).GetFrames();
                for (int i = 0; frames != null && i < frames.Length && i < 7; i++)
                {
                    MethodBase f = frames[i].GetMethod();
                    if (f != null) sb.Append(f.DeclaringType != null ? f.DeclaringType.Name : "?").Append('.').Append(f.Name).Append('<');
                }
                Say(sb.ToString());
            }
            catch (Exception ex) { ParsekLog.Info(Tag, "call log failed " + ex.Message); }
        }

        // A copied AudioSource with playOnAwake sounds from the copy to its destroy, even inside
        // one frame, and no managed Play call or per-frame scan sees it.
        private static void OnInstantiated(UnityEngine.Object __result)
        {
            try
            {
                var go = __result as GameObject;
                if (go == null && __result is Component comp) go = comp.gameObject;
                if (go == null) return;
                foreach (AudioSource s in go.GetComponentsInChildren<AudioSource>(true))
                {
                    if (!s.isPlaying && !(s.playOnAwake && s.clip != null)) continue;
                    var sb = new StringBuilder("copied source='").Append(PathOf(s.transform)).Append("' clip='")
                        .Append(s.clip != null ? s.clip.name : "<none>").Append("' playing=").Append(s.isPlaying)
                        .Append(" onAwake=").Append(s.playOnAwake).Append(" vol=").Append(F(s.volume)).Append(" mute=").Append(s.mute)
                        .Append(" blend=").Append(F(s.spatialBlend)).Append(" pos=").Append(s.transform.position).Append(" from=");
                    StackFrame[] frames = new StackTrace(2, false).GetFrames();
                    for (int i = 0; frames != null && i < frames.Length && i < 7; i++)
                    {
                        MethodBase f = frames[i].GetMethod();
                        if (f != null) sb.Append(f.DeclaringType != null ? f.DeclaringType.Name : "?").Append('.').Append(f.Name).Append('<');
                    }
                    Say(sb.ToString());
                }
            }
            catch (Exception ex) { ParsekLog.Info(Tag, "copy log failed " + ex.Message); }
        }

        private static void Say(string text)
        {
            ParsekLog.Info(Tag, text + " sample=" + (instance != null && instance.tap != null ? instance.flushed + instance.tap.Pending : -1)
                + " frame=" + Time.frameCount);
        }

        private static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (int g = 0; t != null && g < 12; g++, t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        private void LateUpdate()
        {
            if (file == null) return;
            // The harness copy is muted by its settings; Vlad hears the game at his own levels.
            GameSettings.UI_VOLUME = 1f; GameSettings.AMBIENCE_VOLUME = 0.5f; GameSettings.SHIP_VOLUME = 1f;
            GameSettings.VOICE_VOLUME = 1f; GameSettings.MUSIC_VOLUME = 0f;
            AudioListener.volume = ListenerVolume;
            AudioListener listener = null;
            string listeners = "";
            foreach (AudioListener l in FindObjectsOfType<AudioListener>())
            {
                if (!l.isActiveAndEnabled) continue;
                listener = l;
                listeners += PathOf(l.transform) + ";";
            }
            if (listeners != lastListeners)
            {
                Say("listeners enabled='" + listeners + "' map=" + MapView.MapIsEnabled);
                lastListeners = listeners;
            }
            if (listener != null && (tap == null || tap.gameObject != listener.gameObject))
            {
                Flush();
                if (tap != null) Destroy(tap);
                tap = listener.gameObject.AddComponent<AudioTraceTap>();
                Say("tap on listener '" + PathOf(listener.transform) + "'");
            }
            if (!dumped && HighLogic.LoadedSceneIsFlight)
            {
                dumped = true;
                foreach (AudioSource s in Resources.FindObjectsOfTypeAll<AudioSource>())
                    if (s.playOnAwake && s.clip != null && !s.gameObject.scene.IsValid())
                        Say("prefab source='" + PathOf(s.transform) + "' clip='" + s.clip.name + "' vol=" + F(s.volume) + " mute=" + s.mute);
            }
            Flush();
            if (Time.unscaledTime >= nextMark)
            {
                nextMark = Time.unscaledTime + 5f;
                Say("mark scene=" + HighLogic.LoadedScene);
            }
            Scan();
        }

        private void Scan()
        {
            // Unlike FindObjectsOfType, this returns HideFlags.DontSave objects too.
            AudioSource[] all = Resources.FindObjectsOfTypeAll<AudioSource>();
            var seen = new HashSet<int>();
            for (int i = 0; i < all.Length; i++)
            {
                AudioSource s = all[i];
                if (s == null || !s.isPlaying) continue;
                int id = s.GetInstanceID();
                seen.Add(id);
                var now = new Level { Vol = s.volume, Pitch = s.pitch, Mute = s.mute, Samples = s.timeSamples };
                Level was;
                if (!last.TryGetValue(id, out was))
                {
                    now.Name = "'" + PathOf(s.transform) + "' clip='" + (s.clip != null ? s.clip.name : "<none>") + "'";
                    Say("started " + now.Name + Describe(now) + " loop=" + s.loop + " blend=" + F(s.spatialBlend)
                        + " hide=" + s.gameObject.hideFlags);
                    last[id] = now;
                    continue;
                }
                now.Name = was.Name;
                float a = was.Mute ? 0f : was.Vol, b = now.Mute ? 0f : now.Vol;
                if (Mathf.Abs(a - b) >= 0.03f || Mathf.Abs(now.Pitch - was.Pitch) >= 0.2f && b > 0f)
                    Say("level " + now.Name + " was" + Describe(was) + " now" + Describe(now));
                else { now.Vol = was.Vol; now.Pitch = was.Pitch; now.Mute = was.Mute; }
                last[id] = now;
            }
            var gone = new List<int>();
            foreach (KeyValuePair<int, Level> kv in last) if (!seen.Contains(kv.Key)) gone.Add(kv.Key);
            foreach (int id in gone) { Say("stopped " + last[id].Name + Describe(last[id])); last.Remove(id); }
        }

        private static string Describe(Level l) { return " vol=" + F(l.Vol) + " mute=" + l.Mute + " pitch=" + F(l.Pitch); }

        private void Flush()
        {
            if (tap == null) return;
            byte[] data = tap.Take();
            if (data == null) return;
            file.Write(data, 0, data.Length);
            flushed += data.Length / 4;
        }

        private void OnApplicationQuit()
        {
            if (file == null) return;
            Flush();
            file.Dispose();
            file = null;
        }
    }

    /// <summary>The audio-thread side: the listener's mix, mono float32, handed over under a lock.</summary>
    public sealed class AudioTraceTap : MonoBehaviour
    {
        private readonly object gate = new object();
        private byte[] buffer = new byte[1 << 23];
        private readonly float[] one = new float[1];
        private int used;

        internal long Pending { get { lock (gate) return used / 4; } }

        internal byte[] Take()
        {
            lock (gate)
            {
                if (used == 0) return null;
                var copy = new byte[used];
                Buffer.BlockCopy(buffer, 0, copy, 0, used);
                used = 0;
                return copy;
            }
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            lock (gate)
            {
                for (int i = 0; i + channels <= data.Length; i += channels)
                {
                    if (used + 4 > buffer.Length) return;
                    float sum = 0f;
                    for (int c = 0; c < channels; c++) sum += data[i + c];
                    one[0] = sum / channels;
                    Buffer.BlockCopy(one, 0, buffer, used, 4);
                    used += 4;
                }
            }
        }
    }
}
