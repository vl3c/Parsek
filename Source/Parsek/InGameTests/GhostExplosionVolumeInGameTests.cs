using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The Ghost audio setting on the explosions stock's own <c>FXMonger</c> plays for a ghost in flight
    /// (<see cref="GhostExplosionVolume"/>). Lane <c>H30</c>.
    /// </summary>
    public class GhostExplosionVolumeInGameTests
    {
        private const float Setting = 0.25f;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // catches: a ghost's explosion as loud as a real one; a real one turned down, alone or when a ghost's joins it.
        [InGameTest(Category = "GhostAudio", Scene = GameScenes.FLIGHT,
            Description = "A ghost's explosion follows the Ghost audio setting; a real one, and one a ghost's joins, do not")]
        public IEnumerator GhostExplosion_FollowsTheSetting_ARealOneDoesNot()
        {
            Part real = RealPart();
            float before = ParsekSettings.Current.ghostAudioVolume;
            try
            {
                ParsekSettings.Current.ghostAudioVolume = Setting;
                HashSet<FXObject> known = Known();
                Vector3[] places = Places(5);
                Real(real, places[0]);
                Ghost(places[1]);
                Real(real, places[2]);
                Ghost(places[2]);
                Ghost(places[3]);
                Real(real, places[3]);
                Ghost(places[4]);
                Ghost(places[4]);
                yield return null;

                float[] volumes = NewVolumes(known, places);
                float stock = volumes[0];
                InGameAssert.IsTrue(stock > 0f, "stock's own source is silent");
                InGameAssert.ApproxEqual(stock * Setting, volumes[1], 0.001f, "a ghost's blast");
                InGameAssert.ApproxEqual(stock, volumes[2], 0.001f, "a real blast a ghost's joined");
                InGameAssert.ApproxEqual(stock, volumes[3], 0.001f, "a ghost's blast a real one joined");
                InGameAssert.ApproxEqual(stock * Setting, volumes[4], 0.001f, "two ghosts' blasts in one");
                ParsekLog.Info("TestRunner", "Ghost explosion volumes: " + string.Join(" ", volumes.Select(v => v.ToString("F3", IC)).ToArray()));
            }
            finally
            {
                ParsekSettings.Current.ghostAudioVolume = before;
            }
        }

        // catches: a muted ghost's explosion that is heard.
        [InGameTest(Category = "GhostAudio", Scene = GameScenes.FLIGHT,
            Description = "At 0% Ghost audio a ghost's explosion is drawn and makes no sound")]
        public IEnumerator GhostExplosion_AtZero_IsSilent()
        {
            RealPart();
            float before = ParsekSettings.Current.ghostAudioVolume;
            try
            {
                ParsekSettings.Current.ghostAudioVolume = 0f;
                HashSet<FXObject> known = Known();
                Vector3[] places = Places(1);
                Ghost(places[0]);
                yield return null;
                float[] volumes = NewVolumes(known, places);
                InGameAssert.ApproxEqual(0f, volumes[0], 0.0001f, "a muted ghost's blast");
            }
            finally
            {
                ParsekSettings.Current.ghostAudioVolume = before;
            }
        }

        // Unity's manual does not say it: the volume set after PlayOneShot also counts for the clip that plays already.
        // catches: a volume that reads right on the source while the explosion is as loud as before.
        [InGameTest(Category = "GhostAudio", Scene = GameScenes.FLIGHT,
            Description = "A sound started by PlayOneShot follows a volume set on its source afterwards")]
        public IEnumerator OneShotUnderWay_FollowsTheVolumeSetAfterIt()
        {
            // Compared as a ratio: whether GetOutputData counts the listener's volume is not documented.
            const float Heard = 0.001f;
            const int rate = 44100;
            var tone = new float[2 * rate];
            for (int i = 0; i < tone.Length; i++)
                tone[i] = 0.5f * Mathf.Sin(2f * Mathf.PI * 440f * i / rate);
            AudioClip clip = AudioClip.Create("ParsekTest_Tone", tone.Length, 1, rate, false);
            clip.SetData(tone, 0);
            var go = new GameObject("ParsekTest_OneShotVolume");
            float listener = AudioListener.volume;
            try
            {
                AudioSource source = go.AddComponent<AudioSource>();
                source.spatialBlend = 0f;
                // The engine may drop a voice nobody can hear, a test install is muted, and stock's VolumeNormalizer
                // pulls the listener back to MASTER_VOLUME in every Update: so set in every frame.
                AudioListener.volume = 0.01f;
                source.PlayOneShot(clip, 1f);
                double clock = AudioSettings.dspTime;
                float loud = 0f;
                for (float t0 = Time.realtimeSinceStartup; loud < Heard && Time.realtimeSinceStartup - t0 < 1f;)
                {
                    yield return null;
                    AudioListener.volume = 0.01f;
                    loud = Loudness(source);
                }
                if (loud < Heard)
                    InGameAssert.Skip("this machine gives no audio output to measure: " +
                        $"peak={loud.ToString("R", IC)} soundClock=+{(AudioSettings.dspTime - clock).ToString("F2", IC)}s " +
                        $"playing={source.isPlaying} virtual={source.isVirtual} listenerPaused={AudioListener.pause} " +
                        $"voices={AudioSettings.GetConfiguration().numRealVoices.ToString(IC)}");
                // The first samples may be part silence: let the tone run before its peak is read.
                for (float t0 = Time.realtimeSinceStartup; Time.realtimeSinceStartup - t0 < 0.2f;)
                {
                    yield return null;
                    AudioListener.volume = 0.01f;
                }
                loud = Loudness(source);
                source.volume = Setting;
                for (float t0 = Time.realtimeSinceStartup; Time.realtimeSinceStartup - t0 < 0.3f;)
                {
                    yield return null;
                    AudioListener.volume = 0.01f;
                }
                float quiet = Loudness(source);
                ParsekLog.Info("TestRunner", $"One-shot under way: peak {loud.ToString("F5", IC)} -> {quiet.ToString("F5", IC)} at volume {Setting.ToString("F2", IC)}");
                InGameAssert.IsTrue(quiet > 0f && quiet < 0.5f * loud,
                    $"peak {loud.ToString("F5", IC)} -> {quiet.ToString("F5", IC)}");
            }
            finally
            {
                AudioListener.volume = listener;
                UnityEngine.Object.Destroy(go);
                UnityEngine.Object.Destroy(clip);
            }
        }

        private static float Loudness(AudioSource source)
        {
            var samples = new float[1024];
            source.GetOutputData(samples, 0);
            return samples.Max(s => Math.Abs(s));
        }

        private static Part RealPart()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || v.rootPart == null || !GhostVisualBuilder.IsFxMongerLive())
                InGameAssert.Skip("needs an active vessel and a live FXMonger");
            return v.rootPart;
        }

        // Places 100 m apart, a kilometre over the ship: stock joins blasts within 10 m.
        private static Vector3[] Places(int count)
        {
            Vector3 up = ((Vector3)FlightGlobals.upAxis).normalized;
            Vector3 side = Vector3.Cross(up, Math.Abs(up.x) < 0.9f ? Vector3.right : Vector3.forward).normalized;
            Vector3 first = FlightGlobals.ActiveVessel.transform.position + 1000f * up;
            return Enumerable.Range(0, count).Select(i => first + 100f * i * side).ToArray();
        }

        private static void Real(Part part, Vector3 place) => FXMonger.Explode(part, place, 0.5);

        private static void Ghost(Vector3 place) => InGameAssert.IsTrue(
            GhostVisualBuilder.TryTriggerStockExplosionFx(place, 0.5, out string failure), failure);

        private static HashSet<FXObject> Known() => new HashSet<FXObject>(GhostVisualBuilder.ResolveFxMongerExplosionObjects());

        // The volume of the one new effect at each place. The replays the batch flies among may blow up in the same frame.
        private static float[] NewVolumes(HashSet<FXObject> known, Vector3[] places)
        {
            FXObject[] added = GhostVisualBuilder.ResolveFxMongerExplosionObjects()
                .Where(o => !known.Contains(o) && o.effectObj != null).ToArray();
            return places.Select((place, i) =>
            {
                FXObject[] here = added.Where(o => (o.effectObj.transform.position - place).magnitude < 40f).ToArray();
                InGameAssert.AreEqual(1, here.Length, "effects at place " + i.ToString(IC));
                return here[0].effectObj.GetComponent<AudioSource>().volume;
            }).ToArray();
        }
    }
}
