using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The pure half of the <c>Alarms</c> seam verb.</summary>
    public class TestCommandAlarmsTests
    {
        [Theory]
        [InlineData(null, "a", "1", null, null, "alarms-op-arg-missing")]
        [InlineData("Add", "a", "1", null, null, "alarms-op-arg-invalid")]
        [InlineData("add", null, "1", null, null, "alarms-title-arg-missing")]
        [InlineData("delete", "", null, null, null, "alarms-title-arg-missing")]
        [InlineData("add", "a", null, null, null, "alarms-dt-arg-invalid")]
        [InlineData("add", "a", "0", null, null, "alarms-dt-arg-invalid")]
        [InlineData("add", "a", "NaN", null, null, "alarms-dt-arg-invalid")]
        [InlineData("add", "a", "1,5", null, null, "alarms-dt-arg-invalid")]
        [InlineData("add", "a", "1", "soi", null, "alarms-type-arg-invalid")]
        [InlineData("add", "a", "1", "raw", "all", "alarms-ship-arg-invalid")]
        [InlineData("add", "a", "1", "maneuver", "none", "alarms-ship-arg-invalid")]
        public void Parse_RefusesAMalformedStep(
            string op, string title, string dt, string type, string ship, string expected)
        {
            Assert.Equal(expected, TestCommandAlarms.Parse(op, title, dt, type, ship, null, out _));
            Assert.Contains(expected, TestCommandAlarms.Reasons);
        }

        [Theory]
        [InlineData(null, null, false, false)]
        [InlineData("raw", "none", false, false)]
        [InlineData("raw", "active", false, true)]
        [InlineData("maneuver", null, true, true)]
        [InlineData("maneuver", "active", true, true)]
        public void Parse_Add_ReadsTheTypeAndTheShip(string type, string ship, bool maneuver, bool onActive)
        {
            Assert.Null(TestCommandAlarms.Parse("add", "a", "1500.5", type, ship, null, out TestCommandAlarms.Request r));
            Assert.Equal(AlarmsOp.Add, r.Op);
            Assert.Equal("a", r.Title);
            Assert.Equal(1500.5, r.Dt);
            Assert.Equal(maneuver, r.Maneuver);
            Assert.Equal(onActive, r.OnActiveShip);
        }

        [Fact]
        public void Parse_List_NeedsNoTitle()
        {
            Assert.Null(TestCommandAlarms.Parse("list", null, null, null, null, null, out TestCommandAlarms.Request r));
            Assert.Equal(AlarmsOp.List, r.Op);
            Assert.Null(r.Title);
        }

        [Fact]
        public void Parse_ReadsTheClock_AndTheModsAlarmsAreRawOnly()
        {
            Assert.Null(TestCommandAlarms.Parse("list", null, null, null, null, "stock", out TestCommandAlarms.Request stock));
            Assert.False(stock.Kac);
            Assert.Null(TestCommandAlarms.Parse("add", "a", "5", "raw", "active", "kac", out TestCommandAlarms.Request kac));
            Assert.True(kac.Kac && kac.OnActiveShip);
            Assert.Equal("alarms-clock-arg-invalid", TestCommandAlarms.Parse("list", null, null, null, null, "KAC", out _));
            Assert.Equal("alarms-type-arg-invalid", TestCommandAlarms.Parse("add", "a", "5", "maneuver", null, "kac", out _));
        }

        [Theory]
        [InlineData(false, false, "none")]
        [InlineData(true, false, "missing")]
        [InlineData(true, true, "here")]
        public void ShipToken_TellsAWaitingAlarmFromALostOne(bool named, bool inTheWorld, string expected)
        {
            Assert.Equal(expected, TestCommandAlarms.ShipToken(named, inTheWorld));
        }

        [Fact]
        public void Entry_FormatsInWireOrder()
        {
            Assert.Equal("alarmId=7 type=AlarmTypeRaw ut=1865.0 pid=42 ship=here node=false triggered=true",
                TestCommandAlarms.Format(TestCommandAlarms.Entry("7", "AlarmTypeRaw", 1865.0, 42u, "here", false, true)));
        }
    }
}
