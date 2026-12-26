using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <c>List.Sort(Comparison)</c> does not move the list's change counter in the game's mscorlib
    /// or in .NET Framework, so what a recording keeps about its lists
    /// (<see cref="TrajectoryBoundsMemo"/>) would not see such a sort. The mono of the cloud tests
    /// moves it, so no behaviour test here can catch one: this reads the built assembly.
    /// </summary>
    public class ListSortGateTests
    {
        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly Type[] CountedItems =
        {
            typeof(TrajectoryPoint), typeof(OrbitSegment), typeof(TrackSection),
        };

        private static bool IsUncountedSort(MethodBase called)
        {
            Type list = called.DeclaringType;
            if (called.Name != "Sort" || list == null || !list.IsGenericType
                || list.GetGenericTypeDefinition() != typeof(List<>)
                || !CountedItems.Contains(list.GetGenericArguments()[0]))
                return false;
            ParameterInfo[] parameters = called.GetParameters();
            return parameters.Length == 1 && parameters[0].ParameterType.IsGenericType
                && parameters[0].ParameterType.GetGenericTypeDefinition() == typeof(Comparison<>);
        }

        private static List<string> UncountedSorts(IEnumerable<Type> types, out int methods)
        {
            var found = new List<string>();
            methods = 0;
            foreach (Type type in types)
                foreach (MethodBase m in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
                {
                    methods++;
                    if (IlFieldWriteWalk.NamedMethods(m).Any(IsUncountedSort))
                        found.Add(type.FullName + "::" + m.Name);
                }
            return found;
        }

        private static Type[] SafeTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null).ToArray(); }
        }

        [Fact]
        public void ParsekSortsPointsSegmentsAndSectionsOnlyThroughSortCounted()
        {
            List<string> found = UncountedSorts(SafeTypes(typeof(Recording).Assembly), out int methods);
            Assert.True(methods > 10000, "methods read: " + methods);
            Assert.True(found.Count == 0,
                "use ListVersion.SortCounted, List.Sort(Comparison) hides the change from TrajectoryBoundsMemo: "
                + string.Join(", ", found));
        }

        private static class PlainSort
        {
            internal static void OfPoints(List<TrajectoryPoint> list) => list.Sort((a, b) => a.ut.CompareTo(b.ut));

            internal static void OfNumbers(List<double> list) => list.Sort((a, b) => a.CompareTo(b));
        }

        [Fact]
        public void TheGate_SeesAPlainSortOfPointsAndNoOther()
        {
            Assert.Equal(new[] { typeof(PlainSort).FullName + "::OfPoints" },
                UncountedSorts(new[] { typeof(PlainSort) }, out _));
        }

        /// <summary>The write that moves the counter where Sort does not: a mono run cannot miss it.</summary>
        [Fact]
        public void SortCounted_WritesAnItemAfterTheSort()
        {
            MethodBase sort = typeof(ListVersion).GetMethod("SortCounted", Declared);
            string[] named = IlFieldWriteWalk.NamedMethods(sort).Select(m => m.Name).ToArray();
            Assert.True(Array.IndexOf(named, "Sort") >= 0, string.Join(",", named));
            Assert.True(Array.IndexOf(named, "set_Item") > Array.IndexOf(named, "Sort"), string.Join(",", named));
        }

        [Fact]
        public void SortCounted_SortsAndTakesAnEmptyList()
        {
            var list = new List<OrbitSegment> { new OrbitSegment { startUT = 2 }, new OrbitSegment { startUT = 1 } };
            list.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            Assert.Equal(new[] { 1.0, 2.0 }, list.Select(s => s.startUT));
            new List<OrbitSegment>().SortCounted((a, b) => 0);
        }
    }
}
