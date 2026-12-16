using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Compares two live ghosts of one recording: first what they show (the object trees with
    /// their renderers, colours, lamps, particles and sounds), then every field their states and
    /// part infos hold, walked by reflection so that a field added later is compared too.
    /// Differences read "where this / the other".
    /// </summary>
    internal static class GhostLookComparer
    {
        private const float PositionTolerance = 0.002f;
        private const float AngleToleranceDegrees = 0.1f;
        private const float ColorTolerance = 0.02f;
        private const int MaxDifferences = 400;
        private const int MaxDepth = 8;

        private static readonly string[] ColorProperties =
        {
            "_Color", "_EmissiveColor", "_BurnColor", "_TintColor", "_RimColor", "_TemperatureColor", "_EmissionColor",
        };

        // The same thing under another number, or a word for the log.
        private static readonly HashSet<string> NotCompared = new HashSet<string>(StringComparer.Ordinal)
        {
            "engineAirSerial", "thrustAirSerial", "lastDecoupleBurstFrame",
            "followerReposeLogged", "rotorSpinLogged", "interpolationLogged",
            // A hand-over keeps the live entry glow and the dust in the air on purpose.
            "reentryFxInfo", "reentryFxPendingBuild", "reentryMpb", "launchDustInfo",
            // The last heading with a usable speed; the test ghosts have none.
            "lastValidHorizonForward",
        };

        internal static void Compare(GhostPlaybackState x, GhostPlaybackState y, string when, List<string> differences)
        {
            if (x?.ghost == null || y?.ghost == null)
            {
                differences.Add(when + ": ghost " + (x?.ghost == null ? "missing" : "present") + " / "
                    + (y?.ghost == null ? "missing" : "present"));
                return;
            }
            CompareTransforms(x.ghost.transform, y.ghost.transform, when + ":", true, differences);
            CompareManaged(x, y, when + ":state", typeof(GhostPlaybackState),
                new HashSet<object>(ReferenceComparer.Instance), 0, differences);
        }

        private static void CompareTransforms(Transform x, Transform y, string path, bool root, List<string> differences)
        {
            if (x.gameObject.activeSelf != y.gameObject.activeSelf)
            {
                differences.Add(path + " shown " + x.gameObject.activeSelf + " / " + y.gameObject.activeSelf);
                return;
            }
            if (!root)
            {
                if ((x.localPosition - y.localPosition).magnitude > PositionTolerance)
                    differences.Add(path + " position " + x.localPosition.ToString("F4") + " / " + y.localPosition.ToString("F4"));
                if (Quaternion.Angle(x.localRotation, y.localRotation) > AngleToleranceDegrees)
                    differences.Add(path + " rotation " + x.localRotation.eulerAngles.ToString("F2") + " / "
                        + y.localRotation.eulerAngles.ToString("F2"));
                if ((x.localScale - y.localScale).magnitude > PositionTolerance)
                    differences.Add(path + " scale " + x.localScale.ToString("F4") + " / " + y.localScale.ToString("F4"));
            }
            // What is hidden in both is compared no further here; its numbers are, in the state.
            if (!x.gameObject.activeSelf) return;
            CompareComponents(x.gameObject, y.gameObject, path, differences);

            Dictionary<string, Transform> xs = ChildrenByName(x), ys = ChildrenByName(y);
            foreach (KeyValuePair<string, Transform> kvp in xs)
            {
                if (ys.TryGetValue(kvp.Key, out Transform other))
                    CompareTransforms(kvp.Value, other, path + "/" + kvp.Key, false, differences);
                else if (kvp.Value.gameObject.activeSelf)
                    differences.Add(path + "/" + kvp.Key + " present / missing");
            }
            foreach (KeyValuePair<string, Transform> kvp in ys)
                if (!xs.ContainsKey(kvp.Key) && kvp.Value.gameObject.activeSelf)
                    differences.Add(path + "/" + kvp.Key + " missing / present");
        }

        private static Dictionary<string, Transform> ChildrenByName(Transform t)
        {
            var children = new Dictionary<string, Transform>(StringComparer.Ordinal);
            for (int i = 0; i < t.childCount; i++)
            {
                Transform child = t.GetChild(i);
                int n = 0;
                string key = child.name;
                while (children.ContainsKey(key))
                    key = child.name + "#" + (++n).ToString(CultureInfo.InvariantCulture);
                children[key] = child;
            }
            return children;
        }

        private static void CompareComponents(GameObject x, GameObject y, string path, List<string> differences)
        {
            ParticleSystem px = x.GetComponent<ParticleSystem>(), py = y.GetComponent<ParticleSystem>();
            KSPParticleEmitter kx = x.GetComponent<KSPParticleEmitter>(), ky = y.GetComponent<KSPParticleEmitter>();

            // A particle renderer is switched with its emission, which is compared below.
            Renderer rx = x.GetComponent<Renderer>(), ry = y.GetComponent<Renderer>();
            if (rx != null && ry != null && px == null && kx == null)
            {
                if (rx.enabled != ry.enabled) differences.Add(path + " renderer " + rx.enabled + " / " + ry.enabled);
                else if (rx.enabled) CompareMaterials(rx.sharedMaterials, ry.sharedMaterials, path, differences);
            }

            Light lx = x.GetComponent<Light>(), ly = y.GetComponent<Light>();
            if (lx != null && ly != null)
            {
                if (lx.enabled != ly.enabled) differences.Add(path + " light " + lx.enabled + " / " + ly.enabled);
                else if (lx.enabled) CompareNumber(lx.intensity, ly.intensity, path + " light intensity", differences, 0.02);
            }

            if (px != null && py != null)
            {
                bool ex = px.isEmitting && px.emission.enabled, ey = py.isEmitting && py.emission.enabled;
                if (ex != ey) differences.Add(path + " particles emit " + ex + " / " + ey);
                else if (ex)
                {
                    CompareNumber(px.emission.rateOverTimeMultiplier, py.emission.rateOverTimeMultiplier, path + " particle rate", differences);
                    CompareNumber(px.main.startSpeedMultiplier, py.main.startSpeedMultiplier, path + " particle speed", differences);
                    CompareNumber(px.main.startSizeMultiplier, py.main.startSizeMultiplier, path + " particle size", differences);
                }
            }

            if (kx != null && ky != null)
            {
                bool ex = kx.enabled && kx.emit, ey = ky.enabled && ky.emit;
                if (ex != ey) differences.Add(path + " emitter emits " + ex + " / " + ey);
                else if (ex)
                {
                    CompareNumber(kx.minEmission, ky.minEmission, path + " emitter min", differences);
                    CompareNumber(kx.maxEmission, ky.maxEmission, path + " emitter max", differences);
                    CompareNumber(kx.localVelocity.magnitude, ky.localVelocity.magnitude, path + " emitter speed", differences, 0.02);
                }
            }

            AudioSource[] ax = x.GetComponents<AudioSource>(), ay = y.GetComponents<AudioSource>();
            if (ax.Length != ay.Length) differences.Add(path + " sounds " + ax.Length + " / " + ay.Length);
            for (int i = 0; i < ax.Length && i < ay.Length; i++)
            {
                if (ax[i].isPlaying != ay[i].isPlaying)
                {
                    differences.Add(path + " sound plays " + ax[i].isPlaying + " / " + ay[i].isPlaying);
                    continue;
                }
                if (!ax[i].isPlaying) continue;
                CompareNumber(ax[i].volume, ay[i].volume, path + " sound volume", differences, 0.05);
                CompareNumber(ax[i].pitch, ay[i].pitch, path + " sound pitch", differences, 0.05);
            }
        }

        private static void CompareMaterials(Material[] xs, Material[] ys, string path, List<string> differences)
        {
            if (xs.Length != ys.Length)
            {
                differences.Add(path + " materials " + xs.Length + " / " + ys.Length);
                return;
            }
            for (int m = 0; m < xs.Length; m++)
            {
                if (xs[m] == null || ys[m] == null)
                {
                    if ((xs[m] == null) != (ys[m] == null))
                        differences.Add(path + " material " + m + " missing on one");
                    continue;
                }
                foreach (string property in ColorProperties)
                {
                    if (!xs[m].HasProperty(property) || !ys[m].HasProperty(property)) continue;
                    Color cx = xs[m].GetColor(property), cy = ys[m].GetColor(property);
                    if (Mathf.Abs(cx.r - cy.r) > ColorTolerance || Mathf.Abs(cx.g - cy.g) > ColorTolerance
                        || Mathf.Abs(cx.b - cy.b) > ColorTolerance || Mathf.Abs(cx.a - cy.a) > ColorTolerance)
                        differences.Add(path + " " + property + " " + cx + " / " + cy);
                }
            }
        }

        private static void CompareNumber(double x, double y, string path, List<string> differences, double tolerance = 1e-3)
        {
            if ((double.IsNaN(x) && double.IsNaN(y)) || x == y) return;
            if (Math.Abs(x - y) <= tolerance * Math.Max(1.0, Math.Abs(y))) return;
            differences.Add(path + " " + x.ToString("R", CultureInfo.InvariantCulture)
                + " / " + y.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void CompareManaged(
            object x, object y, string path, Type type, HashSet<object> seen, int depth, List<string> differences)
        {
            if (differences.Count > MaxDifferences || depth > MaxDepth) return;
            if (typeof(UnityEngine.Object).IsAssignableFrom(type))
            {
                // What the object shows is compared in the tree; here only whether there is one.
                bool hasX = (x as UnityEngine.Object) != null, hasY = (y as UnityEngine.Object) != null;
                if (hasX != hasY) differences.Add(path + " " + (hasX ? "set" : "null") + " / " + (hasY ? "set" : "null"));
                return;
            }
            if (x == null || y == null)
            {
                if (!ReferenceEquals(x, y))
                    differences.Add(path + " " + (x == null ? "null" : "set") + " / " + (y == null ? "null" : "set"));
                return;
            }
            if (type.IsEnum || type == typeof(bool) || type == typeof(string))
            {
                if (!x.Equals(y)) differences.Add(path + " " + x + " / " + y);
                return;
            }
            if (type.IsPrimitive)
            {
                CompareNumber(Convert.ToDouble(x, CultureInfo.InvariantCulture),
                    Convert.ToDouble(y, CultureInfo.InvariantCulture), path, differences);
                return;
            }
            if (x is Quaternion qx)
            {
                if (Quaternion.Angle(qx, (Quaternion)y) > AngleToleranceDegrees) differences.Add(path + " " + x + " / " + y);
                return;
            }
            if (!type.IsValueType && !seen.Add(x)) return;
            if (x is IDictionary dx && y is IDictionary dy)
            {
                CompareDictionaries(dx, dy, path, seen, depth, differences);
                return;
            }
            if (x is IList ix && y is IList iy)
            {
                if (ix.Count != iy.Count)
                {
                    differences.Add(path + " count " + ix.Count + " / " + iy.Count);
                    return;
                }
                for (int i = 0; i < ix.Count; i++)
                    CompareManaged(ix[i], iy[i], path + "[" + i + "]", TypeOf(ix[i], iy[i]), seen, depth + 1, differences);
                return;
            }
            if (x is HashSet<uint> hx)
            {
                if (!hx.SetEquals((HashSet<uint>)y))
                    differences.Add(path + " set of " + hx.Count + " / " + ((HashSet<uint>)y).Count);
                return;
            }
            // Beyond the ghost's own types only plain vectors and colours are walked.
            bool own = type.Namespace != null && type.Namespace.StartsWith("Parsek", StringComparison.Ordinal)
                && !typeof(IPlaybackTrajectory).IsAssignableFrom(type);
            if (!own && !(type.IsValueType && type.Namespace == "UnityEngine")) return;
            foreach (FieldInfo f in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (NotCompared.Contains(f.Name)) continue;
                CompareManaged(f.GetValue(x), f.GetValue(y), path + "." + f.Name, f.FieldType, seen, depth + 1, differences);
            }
        }

        private static void CompareDictionaries(
            IDictionary x, IDictionary y, string path, HashSet<object> seen, int depth, List<string> differences)
        {
            if (x.Count != y.Count) differences.Add(path + " count " + x.Count + " / " + y.Count);
            foreach (DictionaryEntry entry in x)
            {
                string at = path + "[" + entry.Key + "]";
                if (!y.Contains(entry.Key))
                {
                    differences.Add(at + " present / missing");
                    continue;
                }
                object other = y[entry.Key];
                CompareManaged(entry.Value, other, at, TypeOf(entry.Value, other), seen, depth + 1, differences);
            }
        }

        private static Type TypeOf(object x, object y) => x?.GetType() ?? y?.GetType() ?? typeof(object);

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();
            bool IEqualityComparer<object>.Equals(object x, object y) => ReferenceEquals(x, y);
            int IEqualityComparer<object>.GetHashCode(object obj)
                => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }
    }
}
