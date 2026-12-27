using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>What a row of a matrix is held to.</summary>
    internal enum RowCheck
    {
        /// <summary>The flight breaks only the rules its row names (<see cref="MatrixTests.Check(MatrixRow)"/>).</summary>
        Rules,
        /// <summary>Every ship is drawn until the launch is over (<see cref="AlwaysDrawnTests"/>).</summary>
        Drawn,
        /// <summary>The map's plain marker stands with the ship (<see cref="MarkerMatrixTests"/>).</summary>
        Marker,
        /// <summary>After a jump of the clock the map draws no orbit the ship has left (<see cref="MarkerMatrixTests"/>).</summary>
        NoOrbitLeft,
    }

    /// <summary>
    /// The rows of one matrix class and what each is held to. Making a flight and finding its launches takes far longer than
    /// most of the checks, so a row is loaded once: the first test that asks for it runs every check of that row on the one
    /// flight and keeps what each said, and the test of each check reports its own. A check only reads the flight; what it throws
    /// is thrown again by its own test and by no other.
    /// </summary>
    internal sealed class RowChecks
    {
        private struct Said
        {
            internal List<string> Lines;
            internal ExceptionDispatchInfo Failure;
        }

        private readonly Func<IEnumerable<MatrixRow>> rows;
        private readonly Func<LoopWorld> world;
        private readonly RowCheck[] checks;
        private readonly Func<MatrixRow, RowCheck, bool> leavesOut;
        private readonly Dictionary<string, Dictionary<RowCheck, Said>> said = new Dictionary<string, Dictionary<RowCheck, Said>>();

        /// <param name="leavesOut">The rows a check is not asked of. A flight the product makes no route of is held to the rules
        /// alone, without being named here.</param>
        internal RowChecks(Func<IEnumerable<MatrixRow>> rows, Func<LoopWorld> world, Func<MatrixRow, RowCheck, bool> leavesOut, params RowCheck[] checks)
        {
            this.rows = rows;
            this.world = world;
            this.leavesOut = leavesOut;
            this.checks = checks;
        }

        private IEnumerable<RowCheck> Of(MatrixRow row)
            => checks.Where(c => (c == RowCheck.Rules || row.Refusal == null) && leavesOut?.Invoke(row, c) != true);

        /// <summary>The rows <paramref name="check"/> is asked of, as the data of its theory.</summary>
        internal IEnumerable<object[]> Keys(RowCheck check)
            => rows().Where(r => Of(r).Contains(check)).Select(r => new object[] { r.Key });

        internal void Hold(string key, RowCheck check, ITestOutputHelper output)
        {
            if (!said.TryGetValue(key, out Dictionary<RowCheck, Said> all))
                said[key] = all = LookAt(rows().Single(r => r.Key == key));
            Said its = all[check];
            foreach (string line in its.Lines)
                output.WriteLine(line);
            its.Failure?.Throw();
        }

        private Dictionary<RowCheck, Said> LookAt(MatrixRow row)
        {
            using (LoopWorld at = world())
            {
                LoopFlight f = null;
                Said load = Run(_ => f = row.Load(at));
                return Of(row).ToDictionary(c => c, c => load.Failure != null ? load : Run(say => Ask(c, row, at, f, say)));
            }
        }

        private static Said Run(Action<Action<string>> what)
        {
            var its = new Said { Lines = new List<string>() };
            try { what(its.Lines.Add); }
            catch (Exception ex) { its.Failure = ExceptionDispatchInfo.Capture(ex); }
            return its;
        }

        private static void Ask(RowCheck check, MatrixRow row, LoopWorld world, LoopFlight f, Action<string> say)
        {
            if (check == RowCheck.Rules)
            {
                MatrixTests.Check(row, f, MatrixTests.Launches, say);
                return;
            }
            Assert.True(f.Refusal == null, row.Key + ": " + f.Refusal);
            if (check == RowCheck.Drawn)
                AlwaysDrawnTests.EveryShipIsDrawn(f);
            else if (check == RowCheck.Marker)
                MarkerMatrixTests.TheMarkerStandsWithTheShip(world, f);
            else
                MarkerMatrixTests.NoOrbitTheShipHasLeft(world, f);
        }
    }
}
