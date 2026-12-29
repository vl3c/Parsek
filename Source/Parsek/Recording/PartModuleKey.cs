namespace Parsek
{
    /// <summary>One module of one part as a key: the part's persistent id and a module number, 0 to 255.</summary>
    internal static class PartModuleKey
    {
        internal static ulong Encode(uint partPersistentId, int moduleIndex)
            => ((ulong)partPersistentId << 8) | (uint)moduleIndex;

        internal static void Decode(ulong key, out uint partPersistentId, out int moduleIndex)
        {
            partPersistentId = (uint)(key >> 8);
            moduleIndex = (int)(key & 0xFF);
        }
    }
}
