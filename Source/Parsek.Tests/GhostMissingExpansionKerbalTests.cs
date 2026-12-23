using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A recorded spacewalk in a Making History or Breaking Ground suit, replayed after that
    /// expansion was removed: stock still lists the kerbal's part with a prefab it never set up, and
    /// the ghost build's module search on it threw. The part lookup must count it as absent.
    /// </summary>
    [Collection("Sequential")]
    public class GhostMissingExpansionKerbalTests : IDisposable
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly FieldInfo InstanceField =
            typeof(PartLoader).GetField("<Instance>k__BackingField", Any);

        private readonly object savedInstance = InstanceField.GetValue(null);
        private readonly List<string> logLines = new List<string>();

        public GhostMissingExpansionKerbalTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            InstanceField.SetValue(null, savedInstance);
            ParsekLog.ResetTestOverrides();
        }

        // Unity's null check reads the object as alive; no constructor and no Awake ran.
        private static T NeverAwoken<T>() where T : UnityEngine.Object
        {
            var o = (T)FormatterServices.GetUninitializedObject(typeof(T));
            typeof(UnityEngine.Object).GetField("m_CachedPtr", Any).SetValue(o, new IntPtr(1));
            return o;
        }

        private static AvailablePart Listed(string name, bool setUp)
        {
            Part prefab = NeverAwoken<Part>();
            if (setUp)
            {
                FieldInfo attributes = Array.Find(typeof(Part).GetFields(Any),
                    f => f.FieldType == typeof(Part).GetProperty("PartAttributes", Any).PropertyType);
                attributes.SetValue(prefab, FormatterServices.GetUninitializedObject(attributes.FieldType));
            }
            var ap = (AvailablePart)FormatterServices.GetUninitializedObject(typeof(AvailablePart));
            ap.name = name;
            ap.partPrefab = prefab;
            return ap;
        }

        private static void Install(params AvailablePart[] parts)
        {
            PartLoader loader = NeverAwoken<PartLoader>();
            var byName = new Dictionary<string, AvailablePart>();
            foreach (AvailablePart ap in parts)
                byName[ap.name] = ap;
            typeof(PartLoader).GetField("APFinderByName", Any).SetValue(loader, byName);
            typeof(PartLoader).GetField("loadedParts", Any).SetValue(loader, new List<AvailablePart>(parts));
            FieldInfo replacements = typeof(PartLoader).GetField("PartReplacements", Any);
            replacements.SetValue(replacements.IsStatic ? null : loader, new Dictionary<string, string>());
            InstanceField.SetValue(null, loader);
        }

        [Fact]
        public void KerbalOfARemovedExpansion_CountsAsAbsent()
        {
            Install(Listed("kerbalEVA", setUp: true), Listed("kerbalEVAVintage", setUp: false));

            Assert.Null(GhostVisualBuilder.ResolveAvailablePart("kerbalEVAVintage"));
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]")
                && l.Contains("ResolveAvailablePart failed for 'kerbalEVAVintage'"));
            Assert.NotNull(GhostVisualBuilder.ResolveAvailablePart("kerbalEVA"));
        }
    }
}
