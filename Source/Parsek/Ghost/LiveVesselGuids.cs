using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The launch guid of every live vessel by pid, held for one synchronous pass that asks it for
    /// many recordings (the flight flags pass). Outside a pass <see cref="GhostPlaybackLogic"/>
    /// walks the vessels for each question, because a vessel can appear or leave between two of
    /// them; inside one nothing creates, removes or re-keys a vessel, so one walk answers all.
    /// The vessels are walked on the first question, so a pass that asks nothing walks nothing.
    /// </summary>
    internal sealed class LiveVesselGuids
    {
        private readonly Action<LiveVesselGuids> walkVessels;
        private readonly Dictionary<uint, string> guidByPid = new Dictionary<uint, string>();
        private bool walked;

        internal LiveVesselGuids(Action<LiveVesselGuids> walkVessels)
        {
            this.walkVessels = walkVessels;
        }

        internal bool IsOpen { get; private set; }

        internal void Open()
        {
            Close();
            IsOpen = true;
        }

        internal void Close()
        {
            IsOpen = false;
            walked = false;
            guidByPid.Clear();
        }

        /// <summary>One vessel of the walk, in list order: the first vessel of a pid answers for
        /// it, and an empty guid reads as unknown (null).</summary>
        internal void Note(uint pid, Guid launchGuid)
        {
            if (!guidByPid.ContainsKey(pid))
                guidByPid.Add(pid, launchGuid != Guid.Empty
                    ? VesselLaunchIdentity.LaunchGuidToText(launchGuid)
                    : null);
        }

        /// <summary>The launch guid of the live vessel with this pid; null when there is none, it is
        /// unknown, or the walk threw before it reached the vessel (headless).</summary>
        internal string Of(uint pid)
        {
            if (!walked)
            {
                walked = true;
                try
                {
                    walkVessels(this);
                }
                catch (Exception)
                {
                    // The guid stays unknown and the caller falls back to the pid, as the
                    // per-question walk does.
                }
            }
            return guidByPid.TryGetValue(pid, out string guid) ? guid : null;
        }
    }
}
