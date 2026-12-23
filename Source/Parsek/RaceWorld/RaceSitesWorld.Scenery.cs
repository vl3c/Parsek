using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// This file: the space centers at the sites where the working one does not stand, as scenery
    /// (<see cref="RaceScenery"/>). They hang under Kerbin's terrain like the real one, so they last
    /// across scenes.
    /// </summary>
    internal sealed partial class RaceSitesWorld
    {
        private readonly List<GameObject> copies = new List<GameObject>();

        public string BuildCopies(SiteRow home, IReadOnlyList<SiteRow> sites)
        {
            CelestialBody world = FlightGlobals.GetHomeBody();
            PQSCity found = FindCity(world != null ? world.pqsController : null);
            if (found == null)
                return "no-space-center";
            foreach (SiteRow site in sites)
            {
                GameObject copy = RaceScenery.Build(found, home, site);
                copies.Add(copy);
                // Unity copies no tint along, so the copy of a tinted space center starts without one.
                LogTinted(copy, site, TintGrass(copy, site));
            }
            return null;
        }

        public void DestroyCopies()
        {
            var all = copies.ToArray();
            copies.Clear();
            foreach (GameObject copy in all)
                RaceScenery.Destroy(copy);
        }
    }
}
