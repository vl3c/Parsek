using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The engine's two per-trajectory sources (multiplayer plan r5-looks, R5-03): how a ghost is
    /// built and how it is told apart. With neither, the player's own engine, a ghost is built and
    /// coloured as it always was. Unity cannot run here, so a build is followed up to its first
    /// Unity call, which throws after the sources were asked.
    /// </summary>
    [Collection("Sequential")]
    public class PlaybackTrajectoryStyleTests : IDisposable
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private readonly List<string> logLines = new List<string>();

        public PlaybackTrajectoryStyleTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class Sources : IGhostBuildOptionsSource, IPlaybackStyleSource
        {
            public GhostBuildOptions Options;
            public readonly List<KeyValuePair<int, IPlaybackTrajectory>> OptionsAsked =
                new List<KeyValuePair<int, IPlaybackTrajectory>>();
            public readonly List<KeyValuePair<int, IPlaybackTrajectory>> StyleAsked =
                new List<KeyValuePair<int, IPlaybackTrajectory>>();

            public GhostBuildOptions OptionsFor(int index, IPlaybackTrajectory traj)
            {
                OptionsAsked.Add(new KeyValuePair<int, IPlaybackTrajectory>(index, traj));
                return Options;
            }

            public PlaybackTrajectoryStyle StyleFor(int index, IPlaybackTrajectory traj)
            {
                StyleAsked.Add(new KeyValuePair<int, IPlaybackTrajectory>(index, traj));
                return null;
            }
        }

        private sealed class AskedDresser : IGhostPartDresser
        {
            public readonly List<string> Asked = new List<string>();

            public string SubstitutePartName(string recordedPartName)
            {
                Asked.Add(recordedPartName);
                return null;
            }

            public Material[] DressMaterials(string partName, Part prefab, Renderer source,
                Material[] materials, GhostAssetOwner owner) => null;
        }

        private static GhostPlaybackEngine EngineWith(IGhostBuildOptionsSource options, IPlaybackStyleSource style)
            => new GhostPlaybackEngine(null, new GlobalGhostPlaybackDiagnosticsSink(), null,
                RecordingPlaybackCatalog.Own, options, style);

        /// <summary>Runs one ghost build up to its first Unity call.</summary>
        private static void Build(GhostPlaybackEngine engine, int index, IPlaybackTrajectory traj, GhostPlaybackState state)
        {
            MethodInfo populate = typeof(GhostPlaybackEngine).GetMethod("TryPopulateGhostVisuals", All);
            Assert.NotNull(populate);
            Assert.Throws<TargetInvocationException>(() =>
                populate.Invoke(engine, new object[] { index, traj, state, false, 0.0, null }));
        }

        private static ConfigNode SnapshotOf(params string[] partNames)
        {
            var snapshot = new ConfigNode("VESSEL");
            foreach (string name in partNames)
                snapshot.AddNode("PART").AddValue("name", name);
            return snapshot;
        }

        private static KeyValuePair<int, IPlaybackTrajectory>[] Once(int index, IPlaybackTrajectory traj)
            => new[] { new KeyValuePair<int, IPlaybackTrajectory>(index, traj) };

        // ------------------------------------------------------------------
        // The style
        // ------------------------------------------------------------------

        [Fact]
        public void NoStyle_KeepsTheSphereColor()
            => Assert.Equal(new Color(0.2f, 1f, 0.4f, 0.8f), GhostPlaybackEngine.ResolveSphereColor(null));

        [Fact]
        public void Style_ColorsTheSphere()
        {
            var color = new Color(0.1f, 0.2f, 0.3f, 0.4f);
            Assert.Equal(color, GhostPlaybackEngine.ResolveSphereColor(new PlaybackTrajectoryStyle(color, "Ana - ")));
        }

        [Fact]
        public void Style_HoldsWhatItWasGiven_AndCannotChange()
        {
            var style = new PlaybackTrajectoryStyle(Color.red, "Ana - ");
            Assert.Equal(Color.red, style.Color);
            Assert.Equal("Ana - ", style.LabelPrefix);
            Assert.All(typeof(PlaybackTrajectoryStyle).GetFields(All), f => Assert.True(f.IsInitOnly, f.Name));
            Assert.True(typeof(PlaybackTrajectoryStyle).IsSealed);
        }

        // ------------------------------------------------------------------
        // When the engine asks
        // ------------------------------------------------------------------

        [Fact]
        public void BuildFromASnapshot_AsksForTheOptionsOfThatTrajectoryOnce()
        {
            var sources = new Sources();
            var traj = new MockTrajectory { GhostVisualSnapshot = SnapshotOf("mk1pod.v2") };

            Build(EngineWith(sources, sources), 7, traj, new GhostPlaybackState());

            Assert.Equal(Once(7, traj), sources.OptionsAsked);
            Assert.Empty(sources.StyleAsked);
        }

        [Fact]
        public void BuildWithNoSnapshot_AsksForTheStyleOfThatTrajectoryOnce()
        {
            var sources = new Sources();
            var traj = new MockTrajectory();

            Build(EngineWith(sources, sources), 3, traj, new GhostPlaybackState());

            Assert.Equal(Once(3, traj), sources.StyleAsked);
            Assert.Empty(sources.OptionsAsked);
        }

        // Fails if: a build that spans frames changes its look half-way because the source's answer
        // changed in between.
        [Fact]
        public void BuildUnderWay_GoesOnWithTheOptionsItBeganWith()
        {
            var began = new AskedDresser();
            var later = new AskedDresser();
            var sources = new Sources { Options = new GhostBuildOptions(later) };
            ConfigNode snapshot = SnapshotOf("firstPart", "secondPart");
            var state = new GhostPlaybackState
            {
                pendingVisualBuild = new PendingGhostVisualBuild
                {
                    rootName = "Parsek_Timeline_0",
                    snapshotNode = snapshot,
                    partNodes = snapshot.GetNodes("PART"),
                    nextPartIndex = 1,
                    buildType = HeaviestSpawnBuildType.VesselSnapshot,
                    options = new GhostBuildOptions(began),
                },
            };

            Build(EngineWith(sources, sources), 0, new MockTrajectory { GhostVisualSnapshot = snapshot }, state);

            Assert.Equal(new[] { "secondPart" }, began.Asked);
            Assert.Empty(later.Asked);
            Assert.Empty(sources.OptionsAsked);
        }

        // Fails if: a source is asked anywhere but where a ghost's visuals are made (a per-frame
        // cost for every ghost), or its answer is asked for and not handed to the build.
        [Fact]
        public void SourcesAreAskedOnlyWhereTheVisualsAreMade()
        {
            var askers = new List<string>();
            int begins = 0;
            foreach (Type t in new[] { typeof(GhostPlaybackEngine) }
                .Concat(typeof(GhostPlaybackEngine).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)))
            {
                foreach (MethodInfo m in t.GetMethods(All))
                {
                    foreach (KeyValuePair<MethodBase, OpCode> call in IlFieldWriteWalk.NamedMethodsWithLastPush(m))
                    {
                        Type owner = call.Key.DeclaringType;
                        if (owner == typeof(IGhostBuildOptionsSource) || owner == typeof(IPlaybackStyleSource))
                            askers.Add(m.Name + " -> " + call.Key.Name);
                        if (call.Key.Name != nameof(GhostVisualBuilder.TryBeginTimelineGhostBuild)) continue;
                        begins++;
                        Assert.NotEqual(OpCodes.Ldnull, call.Value);
                    }
                }
            }
            Assert.Equal(new[] { "TryPopulateGhostVisuals -> OptionsFor", "TryPopulateGhostVisuals -> StyleFor" },
                askers.OrderBy(a => a, StringComparer.Ordinal));
            Assert.Equal(1, begins);
        }

        // ------------------------------------------------------------------
        // Construction
        // ------------------------------------------------------------------

        [Fact]
        public void EngineWithoutSources_SaysNothingNew_EngineWithOneNamesIt()
        {
            new GhostPlaybackEngine(positioner: null);
            Assert.DoesNotContain(logLines, l => l.Contains("asks per ghost"));

            EngineWith(null, new Sources());
            Assert.Contains(logLines, l => l.Contains("[Engine]")
                && l.Contains("GhostPlaybackEngine asks per ghost: buildOptions=False style=True"));
        }
    }
}
