namespace Parsek
{
    /// <summary>
    /// CRC-32 (IEEE 802.3, reflected polynomial 0xEDB88320, initial value and final xor
    /// 0xFFFFFFFF): the checksum zlib, gzip and PNG use. Shared by every Parsek file container
    /// that carries one (the PSN0 snapshot sidecar and the compressed rewind files), so all of
    /// them agree with any standard tool.
    /// </summary>
    internal static class Crc32
    {
        private static readonly uint[] Table = BuildTable();

        internal static uint Compute(byte[] data)
        {
            return data == null ? Compute(new byte[0], 0, 0) : Compute(data, 0, data.Length);
        }

        internal static uint Compute(byte[] data, int offset, int count)
        {
            uint crc = 0xFFFFFFFFu;
            int end = offset + count;
            for (int i = offset; i < end; i++)
                crc = (crc >> 8) ^ Table[(crc ^ data[i]) & 0xFF];
            return ~crc;
        }

        private static uint[] BuildTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint value = i;
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((value & 1u) != 0)
                        value = 0xEDB88320u ^ (value >> 1);
                    else
                        value >>= 1;
                }

                table[i] = value;
            }

            return table;
        }
    }
}
