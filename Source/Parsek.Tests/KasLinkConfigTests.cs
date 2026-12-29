using Xunit;

namespace Parsek.Tests
{
    public class KasLinkConfigTests
    {
        private static ConfigNode Part(string module, params string[] values)
        {
            var part = new ConfigNode("PART");
            part.AddNode("MODULE").AddValue("name", "KASJointCableBase");
            ConfigNode renderer = part.AddNode("MODULE");
            renderer.AddValue("name", module);
            for (int i = 0; i < values.Length; i += 2) renderer.AddValue(values[i], values[i + 1]);
            return part;
        }

        [Fact]
        public void Hose_ReadsAsKasDrawsIt()
        {
            ConfigNode part = Part("KASRendererPipe", "rendererName", "mediumCableRenderer", "pipeTextureRescaleMode", "TileFromTarget",
                "pipeDiameter", "0.07", "pipeTexturePath", "KAS/Textures/hose-d70-1kn", "pipeNormalsTexturePath", "KAS/Textures/hose-d70-1knNRM",
                "pipeTextureSamplesPerMeter", "3", "materialColor", "1,0.5,0,1");
            part.GetNodes("MODULE")[1].AddNode("sourceJoint").AddValue("sphereOffset", "-0.1490");

            KasLinkConfig c = KasLinkConfig.Read(part, "mediumCableRenderer");

            Assert.False(c.telescope);
            Assert.Equal(0.07f, c.diameter, 0.0001f);
            Assert.Equal("KAS/Textures/hose-d70-1kn", c.texture);
            Assert.Equal("KAS/Textures/hose-d70-1knNRM", c.normals);
            Assert.True(c.fromTarget);
            Assert.Equal(3f, c.TilesPerMeter(12f), 0.0001f);
            Assert.Equal(-0.149f, c.sourceOffset, 0.0001f);
            Assert.Equal(0f, c.targetOffset);
            Assert.Equal(0.5f, c.color.g, 0.0001f);
        }

        [Fact]
        public void StretchedTexture_RepeatsTheSameNumberOfTimesAtAnyLength()
        {
            KasLinkConfig c = KasLinkConfig.Read(Part("KASRendererPipe", "rendererName", "cableRenderer", "pipeTextureSamplesPerMeter", "40"), "cableRenderer");

            Assert.True(c.stretch);
            Assert.Equal(40f, c.TilesPerMeter(2f) * 2f, 0.001f);
            Assert.Equal(40f, c.TilesPerMeter(5f) * 5f, 0.001f);
            Assert.Equal(0.7f, c.diameter, 0.0001f);
            Assert.Equal("KSP/Bumped Specular", c.shader);
        }

        [Fact]
        public void OnlyTheRendererOfThatNameIsRead()
        {
            ConfigNode pipe = Part(KasLinkConfig.TelescopeModule, "rendererName", "telescopicPipe");

            Assert.True(KasLinkConfig.Read(pipe, "telescopicPipe").telescope);
            Assert.Null(KasLinkConfig.Read(pipe, "other"));
            Assert.Null(KasLinkConfig.Read(null, "telescopicPipe"));
            Assert.Null(KasLinkConfig.Read(Part("ModuleCargoPart", "rendererName", "telescopicPipe"), "telescopicPipe"));
        }
    }
}
