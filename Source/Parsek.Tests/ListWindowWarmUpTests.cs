using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The code behind the Recordings and Missions tabs is compiled at the main menu
    /// (<see cref="ListWindowWarmUp"/>, todo RECORDINGS-TAB-FIRST-PASSES-DRAW-EVERY-ROW).</summary>
    [Collection("Sequential")]
    public class ListWindowWarmUpTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public ListWindowWarmUpTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private abstract class Sample
        {
            internal static bool Ran;
            internal Sample() { Ran = true; }
            internal void Plain() { Ran = true; }
            internal abstract void Bodiless();
            internal T Generic<T>() => default;
            internal static Func<int> Lambda(int n) => () => n;
            internal sealed class Inner { internal void Deep() { Ran = true; } }
            internal sealed class Open<T> { internal void Never() { } }
        }

        [Fact]
        public void EveryMethodWithABody_IsCompiled_AndNoneIsCalled()
        {
            string[] names = ListWindowWarmUp.MethodsOf(typeof(Sample)).Select(m => m.Name).ToArray();
            Assert.Contains("Plain", names);
            Assert.Contains("Deep", names);
            Assert.Contains(".ctor", names);
            Assert.Contains(names, n => n.StartsWith("<Lambda>")); // the lambda's own body
            Assert.DoesNotContain("Bodiless", names);
            Assert.DoesNotContain("Generic", names);
            Assert.DoesNotContain("Never", names);

            (int compiled, int failed) = ListWindowWarmUp.Run(new[] { typeof(Sample) });
            Assert.Equal(names.Length, compiled);
            Assert.Equal(0, failed);
            Assert.False(Sample.Ran);
            Assert.Contains(logLines, l => l.Contains("[UI]")
                && l.Contains("List windows compiled ahead: methods=" + names.Length + " failed=0 ms="));
        }

        // catches: a type named here that has become generic or empty, which would be passed over in silence.
        [Fact]
        public void EveryListedType_HasMethodsToCompile_AndTheTwoTabsAreListed()
        {
            Assert.Contains(typeof(RecordingsTableUI), ListWindowWarmUp.Types);
            Assert.Contains(typeof(MissionsWindowUI), ListWindowWarmUp.Types);
            Assert.Equal(ListWindowWarmUp.Types.Length, ListWindowWarmUp.Types.Distinct().Count());
            foreach (Type type in ListWindowWarmUp.Types)
                Assert.True(ListWindowWarmUp.MethodsOf(type).Any(), type.Name);
        }
    }
}
