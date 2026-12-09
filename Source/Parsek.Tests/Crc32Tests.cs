using System.Text;
using Xunit;

namespace Parsek.Tests
{
    public class Crc32Tests
    {
        [Fact]
        public void Compute_StandardCheckValue()
        {
            // The CRC-32/ISO-HDLC check value: zlib, gzip and PNG all produce it for "123456789".
            Assert.Equal(0xCBF43926u, Crc32.Compute(Encoding.ASCII.GetBytes("123456789")));
        }

        [Fact]
        public void Compute_EmptyAndNull_AreZero()
        {
            Assert.Equal(0u, Crc32.Compute(new byte[0]));
            Assert.Equal(0u, Crc32.Compute(null));
        }

        [Fact]
        public void Compute_Range_MatchesWholeArrayOfTheSlice()
        {
            byte[] padded = Encoding.ASCII.GetBytes("xx123456789yy");
            Assert.Equal(0xCBF43926u, Crc32.Compute(padded, 2, 9));
        }
    }
}
