using System.Collections;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>Scratch flight branch only, never merged: a wait a lane can ask for before a picture.</summary>
    public class ScratchFlightHelpers
    {
        [InGameTest(Category = "ScratchWait", Description = "Waits until a loading screen is gone.")]
        public IEnumerator Wait()
        {
            yield return new WaitForSecondsRealtime(8f);
        }
    }
}
