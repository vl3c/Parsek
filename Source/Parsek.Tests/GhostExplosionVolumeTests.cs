using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Which of the explosions stock is about to play are a ghost's alone (<see cref="GhostExplosionVolume"/>).
    /// The volume itself is checked in the game (<c>GhostExplosionVolumeInGameTests</c>).</summary>
    public class GhostExplosionVolumeTests
    {
        // Stock's own private queue entry, so that a renamed field fails here.
        private static object Entry(Vector3d position, params Part[] sources)
        {
            System.Type type = typeof(FXMonger).GetNestedType("ProtoExplosion", BindingFlags.NonPublic);
            object entry = FormatterServices.GetUninitializedObject(type);
            type.GetField("position").SetValue(entry, position);
            type.GetField("sources").SetValue(entry, new List<Part>(sources));
            return entry;
        }

        private static Part RealPart() => (Part)FormatterServices.GetUninitializedObject(typeof(Part));

        private static List<bool> Planned(IList queue, params object[] ghosts)
        {
            var planned = new List<bool>();
            GhostExplosionVolume.PlanPlayed(queue, ghosts, planned);
            return planned;
        }

        // catches: a real explosion turned down, alone or with a ghost's in it; another mod's blast without a part taken for a ghost's.
        [Fact]
        public void OnlyABlastOfGhostsAlone_IsTurnedDown()
        {
            object real = Entry(Vector3d.zero, RealPart()), ghost = Entry(Vector3d.zero, null, null),
                joined = Entry(Vector3d.zero, null, RealPart()), otherMod = Entry(Vector3d.zero, (Part)null);
            Assert.Equal(new[] { false, true, false, false }, Planned(new List<object> { real, ghost, joined, otherMod }, ghost, joined));
        }

        // Stock makes no effect object of an entry without a place, so the next one takes its turn.
        // catches: the answer of one explosion put on another.
        [Fact]
        public void AnEntryStockSkips_HasNoAnswer()
        {
            object lost = Entry(new Vector3d(double.NaN, 0, 0)), ghost = Entry(Vector3d.zero, (Part)null);
            Assert.Equal(new[] { true }, Planned(new List<object> { lost, null, ghost }, lost, ghost));
        }

        [Fact]
        public void AnEmptyQueue_HasNone()
        {
            Assert.Empty(Planned(new List<object>(), new object()));
            Assert.Empty(Planned(null, new object()));
        }

        // catches: the fields the fix reads renamed or gone.
        [Fact]
        public void StocksFields_AreThere()
        {
            Assert.NotNull(typeof(FXMonger).GetField("queuedExplosions", BindingFlags.Instance | BindingFlags.NonPublic));
            Assert.NotNull(typeof(FXMonger).GetField("explosionObjects", BindingFlags.Instance | BindingFlags.NonPublic));
            Assert.NotNull(typeof(FXMonger).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic));
        }
    }
}
