using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// ResearchBodies' finds and research for <see cref="ModProgressKeeper"/>
    /// (docs/dev/mod-compatibility-notes.md, "ResearchBodies"). A subject is a planet or moon,
    /// its state a <see cref="ResearchBodiesProgress"/>. No flight owns a find: its science stays
    /// on the timeline when a Re-Fly replaces the flight that made it, so the find stays too.
    /// </summary>
    internal sealed class ResearchBodiesProgressAdapter : IModProgressAdapter
    {
        internal static readonly ResearchBodiesProgressAdapter Instance = new ResearchBodiesProgressAdapter();

        internal const string Id = "ResearchBodies";

        // The mod's types are looked up once: that lookup walks every loaded assembly.
        private readonly Lazy<ResearchBodiesLive> live;

        private ResearchBodiesProgressAdapter() : this(ResearchBodiesLive.TryBind) { }

        internal ResearchBodiesProgressAdapter(Func<ResearchBodiesLive> bind)
        {
            live = new Lazy<ResearchBodiesLive>(bind);
        }

        public string ModId => Id;

        public bool TryReadLive(out Dictionary<string, object> state)
        {
            state = null;
            Dictionary<string, ResearchBodiesProgress> read;
            if (live.Value == null || !live.Value.TryRead(out read))
                return false;
            state = new Dictionary<string, object>(read.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, ResearchBodiesProgress> kv in read)
                state[kv.Key] = kv.Value;
            return true;
        }

        public object Diff(string subject, object known, object live, bool everything)
        {
            return ResearchBodiesProgress.Diff(Of(known), Of(live));
        }

        public bool IsCleared(string subject, object known, object live)
        {
            return ResearchBodiesProgress.IsCleared(Of(known), Of(live));
        }

        public object Merge(object a, object b) => ResearchBodiesProgress.Merge(Of(a), Of(b));

        public string Encode(object state) => Of(state).Encode();

        public bool TryDecode(string text, out object state)
        {
            ResearchBodiesProgress value;
            bool ok = ResearchBodiesProgress.TryDecode(text, out value);
            state = ok ? (object)value : null;
            return ok;
        }

        public int MergeIntoLive(IDictionary<string, object> states)
        {
            if (live.Value == null)
                return 0;
            var known = new Dictionary<string, ResearchBodiesProgress>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, object> kv in states)
                known[kv.Key] = Of(kv.Value);
            return live.Value.RaiseTo(known);
        }

        public ModProgressOwner Owner(string subject, object delta) => ModProgressOwner.NoFlight;

        public string Label(string subject, object delta) => Of(delta).Label(subject);

        private static ResearchBodiesProgress Of(object state)
        {
            return state == null ? default(ResearchBodiesProgress) : (ResearchBodiesProgress)state;
        }
    }
}
