using System;

namespace Parsek
{
    /// <summary>
    /// The exact inputs a window's kept rows were worked out from. Every pass the window reads its
    /// inputs again through <see cref="Text"/> / <see cref="Number"/> / <see cref="Same"/>, in one
    /// fixed order, and <see cref="End"/> says whether anything differs from the last pass. The old
    /// values are kept and compared one by one (a hash could miss a change and leave a stale label
    /// on screen); a pass with nothing changed allocates nothing. No Unity.
    /// </summary>
    internal sealed class InputSnapshot
    {
        private object[] refs;
        private long[] numbers;
        private int refAt, numberAt, refCount, numberCount;
        private bool changed;
        private bool everEnded;

        /// <summary>Both sizes are where the storage starts; it grows by itself.</summary>
        internal InputSnapshot(int texts = 64, int figures = 64)
        {
            refs = new object[texts];
            numbers = new long[figures];
        }

        internal void Begin()
        {
            // An earlier pass that threw half way leaves `changed` set, so what it had already
            // stored is not taken for unchanged.
            refAt = 0;
            numberAt = 0;
        }

        /// <summary>A text by its characters, so an equal copy of it is no change.</summary>
        internal void Text(string value) => Put(value, byCharacters: true);

        /// <summary>An object by identity: a set, a graph or a list that is replaced, never edited.</summary>
        internal void Same(object value) => Put(value, byCharacters: false);

        internal void Number(double value) => Number(BitConverter.DoubleToInt64Bits(value));

        internal void Number(long value)
        {
            if (numberAt == numbers.Length) Array.Resize(ref numbers, numbers.Length * 2);
            if (numberAt >= numberCount || numbers[numberAt] != value)
            {
                numbers[numberAt] = value;
                changed = true;
            }
            numberAt++;
        }

        internal void Flag(bool value) => Number(value ? 1L : 0L);

        /// <summary>True when an input differs from the last pass (always on the first one).</summary>
        internal bool End()
        {
            bool result = changed || !everEnded || refAt != refCount || numberAt != numberCount;
            refCount = refAt;
            numberCount = numberAt;
            changed = false;
            everEnded = true;
            return result;
        }

        private void Put(object value, bool byCharacters)
        {
            if (refAt == refs.Length) Array.Resize(ref refs, refs.Length * 2);
            // Past the last pass's end the slot may still hold an older, longer pass's value.
            object old = refAt < refCount ? refs[refAt] : null;
            if (refAt >= refCount || !ReferenceEquals(old, value))
            {
                if (!byCharacters || !string.Equals(old as string, value as string, StringComparison.Ordinal))
                    changed = true;
                refs[refAt] = value;
            }
            refAt++;
        }
    }
}
