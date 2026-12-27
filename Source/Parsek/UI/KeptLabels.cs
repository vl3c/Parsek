using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The labels one kind of row draws, kept by their place in the pass: the third label asked for
    /// gets back what the third one of the last pass was, and makes its text again only when a value
    /// it is made of differs. A scrolled list gives a place to another row, which reads as changed
    /// values and is made again. Each kind of row needs its own list, or two kinds with the same
    /// values would hand each other their text.
    /// </summary>
    internal sealed class KeptLabels
    {
        internal sealed class Label
        {
            /// <summary>Begun; the caller puts in every value the text is made of, then asks
            /// <see cref="InputSnapshot.End"/>.</summary>
            internal readonly InputSnapshot Inputs = new InputSnapshot(8, 8);
            internal GUIContent Content;
        }

        private readonly List<Label> labels = new List<Label>();
        private int next;

        internal void BeginPass() => next = 0;

        internal Label Next()
        {
            if (next == labels.Count) labels.Add(new Label());
            Label label = labels[next++];
            label.Inputs.Begin();
            return label;
        }
    }
}
