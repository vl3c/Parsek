using System.Collections.Generic;
using Parsek.TestCommands;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The sweep's Waterfall probe (todo GHOST-WATERFALL-LEGACY-SPOTLIGHT2-UNBUILT) reads
    /// ModuleWaterfallFX by reflection, by the decompiled member names and access levels. These
    /// fakes carry the same names and access levels, so a cell reds if the reader misses one.
    /// </summary>
    public class PartParityWaterfallProbeTests
    {
#pragma warning disable 0414, 0649, 0169
        private sealed class FakeTemplate
        {
            public string templateName;
            public string overrideParentTransform;
        }

        private sealed class FakeEffect
        {
            public string name = "";
            public string parentName = "";
            protected readonly List<Transform> effectTransforms = new List<Transform>();
            private readonly ConfigNode saved;
            public ConfigNode SavedNode => saved;
            public FakeEffect(string name, string parent, ConfigNode shared)
            {
                this.name = name;
                parentName = parent;
                saved = shared;
            }
        }

        private class FakeModuleBase
        {
            public string moduleID = "";
            protected bool started;
            protected ConfigNode config;
            protected readonly List<FakeEffect> allFX = new List<FakeEffect>();
            protected readonly List<FakeEffect> activeFX = new List<FakeEffect>();
            protected readonly List<FakeTemplate> allTemplates = new List<FakeTemplate>();
            private bool isAwake;

            public void Fill(bool awake, bool start, bool activeFirst, string sharedParent)
            {
                moduleID = "lightFX";
                started = start;
                isAwake = awake;
                config = new ConfigNode("MODULE");
                var shared = new ConfigNode("EFFECT");
                shared.AddValue("parentName", sharedParent);
                allTemplates.Add(new FakeTemplate { templateName = "waterfall-floodlight-1" });
                allTemplates.Add(new FakeTemplate { templateName = "t2", overrideParentTransform = "Spot" });
                allFX.Add(new FakeEffect("lightFx", sharedParent, shared));
                allFX.Add(new FakeEffect("flare", sharedParent, shared));
                if (activeFirst) activeFX.Add(allFX[0]);
            }
        }

        // The runtime type is a subclass, as a probe through GetType() sees it: the private
        // isAwake lives on the base and must still be read.
        private sealed class FakeModule : FakeModuleBase { }
#pragma warning restore 0414, 0649, 0169

        [Fact]
        public void Describe_ReadsEveryDecompiledMember()
        {
            var m = new FakeModule();
            m.Fill(awake: true, start: true, activeFirst: true, sharedParent: "Spot");
            string line = PartParityWaterfallProbe.Describe(m, p => "found=1 active=1");
            Assert.Equal(
                "moduleID='lightFX' started=true isAwake=true config=set allFX=2 activeFX=1 " +
                "templates=[waterfall-floodlight-1 override=-; t2 override='Spot'] " +
                "effects=[lightFx parent='Spot' transforms=0 active=true sharedParent='Spot' found=1 active=1; " +
                "flare parent='Spot' transforms=0 active=false sharedParent='Spot' found=1 active=1]",
                line);
        }

        [Fact]
        public void Describe_TheSpotlight2Shape_ShowsTheRewrittenParent()
        {
            var m = new FakeModule();
            m.Fill(awake: false, start: true, activeFirst: false, sharedParent: "spotlight");
            string line = PartParityWaterfallProbe.Describe(m, null);
            Assert.Contains("isAwake=false", line);
            Assert.Contains("activeFX=0", line);
            Assert.Contains("lightFx parent='spotlight' transforms=0 active=false sharedParent='spotlight';", line);
            Assert.DoesNotContain("found=", line);
        }

        [Fact]
        public void Describe_UnknownShape_ReadsQuestionMarks()
        {
            Assert.Equal("module=null", PartParityWaterfallProbe.Describe(null, null));
            Assert.Equal(
                "moduleID='' started=? isAwake=? config=null allFX=? activeFX=? templates=[] effects=[]",
                PartParityWaterfallProbe.Describe(new object(), null));
        }
    }
}
