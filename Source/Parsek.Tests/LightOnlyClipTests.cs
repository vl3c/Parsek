using System;
using UnityEngine;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Which clip an event of the recorder is about, and what counts as moving, for the read of a lamp
    /// clip from the part's model (<see cref="LightOnlyClips"/>, todo ANIMATED-LIGHT-COUNTS-AS-AN-ACTION).
    /// The read itself needs Unity: in-game category LightOnlyClips.
    /// </summary>
    [Collection("Sequential")]
    public class LightOnlyClipTests : IDisposable
    {
        public LightOnlyClipTests()
        {
            LightOnlyClips.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        public void Dispose()
        {
            LightOnlyClips.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static ModuleAnimateGeneric Clip(string name)
        {
            var clip = Module<ModuleAnimateGeneric>("ModuleAnimateGeneric");
            clip.animationName = name;
            return clip;
        }

        private static ModuleCargoBay Bay(int door)
        {
            var bay = Module<ModuleCargoBay>("ModuleCargoBay");
            bay.DeployModuleIndex = door;
            return bay;
        }

        private static string FindName(Part part, int index) => LightOnlyClips.FindClip(part, index)?.animationName;

        // catches: a deploy of another module of the part judged by the lamp's clip.
        [Fact]
        public void AnEventIsAboutTheClipTheRecorderReadsForIt()
        {
            Part lab = MakeVessel("lab", Module<ModuleScienceLab>("ModuleScienceLab"), Clip("lights")).parts[0];
            Assert.Equal("lights", FindName(lab, 1));
            Assert.Null(FindName(lab, 0));
            Assert.Null(FindName(lab, 9));
            Assert.Null(FindName(lab, LightOnlyClips.BayClip));

            Part bay = MakeVessel("bay", Clip("lights"), Clip("doors"), Bay(0)).parts[0];
            Assert.Equal("lights", FindName(bay, LightOnlyClips.BayClip));
            Assert.Null(FindName(bay, 0));
            Assert.Equal("doors", FindName(bay, 1));

            // A panel writes its deploy at index 0, whatever stands there.
            Part panel = MakeVessel("panel", Clip("lights"), Module<ModuleDeployableSolarPanel>("ModuleDeployableSolarPanel")).parts[0];
            Assert.Null(FindName(panel, 0));
        }

        // catches: a small or slow turn read as none (Quaternion.Angle does below 0.16 degrees), and a
        // rotation written with the other sign read as a turn.
        [Fact]
        public void AMillimetreOrATenthOfADegree_IsAMove()
        {
            var at = (pos: new Vector3(1f, 2f, 3f), rot: new Quaternion(0f, 0.6f, 0f, 0.8f), scale: Vector3.one);
            Assert.True(GhostVisualBuilder.StandsStill(at, at));
            Assert.True(GhostVisualBuilder.StandsStill(at, (at.pos, new Quaternion(0f, -0.6f, 0f, -0.8f), at.scale)));
            Assert.True(GhostVisualBuilder.StandsStill(at, (new Vector3(1.000001f, 2f, 3f), at.rot, at.scale)));
            Assert.False(GhostVisualBuilder.StandsStill(at, (new Vector3(1.001f, 2f, 3f), at.rot, at.scale)));
            Assert.False(GhostVisualBuilder.StandsStill(at, (at.pos, at.rot, new Vector3(1f, 1f, 0.999f))));
            float half = (float)(Math.Asin(0.6) + 0.05 * Math.PI / 180.0);
            Assert.False(GhostVisualBuilder.StandsStill(at,
                (at.pos, new Quaternion(0f, (float)Math.Sin(half), 0f, (float)Math.Cos(half)), at.scale)));
        }

        // catches: a part that is not installed, or no game at all, taken for a lamp.
        [Fact]
        public void WhatCannotBeRead_CountsAsAPartThatUnfolds()
        {
            var vessel = new ConfigNode("VESSEL");
            ConfigNode part = vessel.AddNode("PART");
            part.AddValue("name", "gone");
            part.AddNode("MODULE").AddValue("name", "ModuleAnimateGeneric");
            var rec = new Recording { GhostVisualSnapshot = vessel };
            Assert.False(LightOnlyClips.IsLightEvent(
                new PartEvent { partName = "gone", eventType = PartEventType.DeployableExtended }, rec));
            Assert.False(LightOnlyClips.IsLightEvent(
                new PartEvent { partName = "gone", eventType = PartEventType.CargoBayOpened }, rec));
        }
    }
}
