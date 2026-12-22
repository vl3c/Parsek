using Xunit;

namespace Parsek.Tests
{
    /// <summary>What a scenery copy of the space center keeps (multiplayer R2-06, design 7.3).</summary>
    public class SceneryStripPolicyTests
    {
        [Theory]
        [InlineData("Transform")]
        [InlineData("MeshFilter")]
        [InlineData("MeshRenderer")]
        [InlineData("SkinnedMeshRenderer")]
        [InlineData("LODGroup")]
        [InlineData("BoxCollider")]
        [InlineData("MeshCollider")]
        [InlineData("SphereCollider")]
        [InlineData("CapsuleCollider")]
        public void ShapesStay(string type) => Assert.True(SceneryStripPolicy.Keeps(type, false));

        [Theory]
        [InlineData("BoxCollider")]
        [InlineData("MeshCollider")]
        [InlineData("SphereCollider")]
        [InlineData("CapsuleCollider")]
        public void ATriggerGoes(string type) => Assert.False(SceneryStripPolicy.Keeps(type, true));

        [Theory]
        [InlineData("UpgradeableFacility")]
        [InlineData("UpgradeableObject")]
        [InlineData("DestructibleBuilding")]
        [InlineData("SpaceCenterBuilding")]
        [InlineData("SpaceCenterBuildingCollider")]
        [InlineData("SpaceCenter")]
        [InlineData("SpaceCenterSurfaceObject")]
        [InlineData("CommNetHome")]
        [InlineData("PQSCity")]
        [InlineData("CrashObjectName")]
        [InlineData("Light")]
        [InlineData("ParticleSystem")]
        [InlineData("AudioSource")]
        [InlineData("Rigidbody")]
        [InlineData("WheelCollider")]
        [InlineData("SomeModsBehaviour")]
        [InlineData("")]
        [InlineData(null)]
        public void EverythingElseGoes(string type) => Assert.False(SceneryStripPolicy.Keeps(type, false));
    }
}
