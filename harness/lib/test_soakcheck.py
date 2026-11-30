"""Tests for soakcheck.py, the pure judge behind the soak row.

Every log here is synthetic ``memprobe`` text built by ``_log`` from a per-cycle
value function, so each case states exactly the one thing it changes.
"""

import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import soakcheck  # noqa: E402


def _line(label, metrics, elapsed="2.1"):
    body = " ".join("%s=%d" % kv for kv in metrics.items())
    return ("[LOG 12:00:00.000] [Parsek][INFO][TestCommands] memprobe label=%s collect=true "
            "%s elapsed=%ss" % (label, body, elapsed))


def _metrics(n, gc=None, rec=None, save=None):
    return {
        "gcBytes": 400_000_000 if gc is None else gc(n),
        "recordings": 120 if rec is None else rec(n),
        "vessels": 3,
        "saveBytesNet": 50_000_000 if save is None else save(n),
    }


def _log(cycles=10, prefix="rff8-cycle", skip=(), extra=(), **kw):
    lines = ["[LOG 12:00:00.000] [Parsek][INFO][TestCommands] memoryprobe armed label=x",
             _line("rff8-base", _metrics(0))]
    for n in range(1, cycles + 1):
        if n in skip:
            continue
        lines.append("[LOG 12:00:01.000] [Parsek][INFO][Rewind] unrelated line n=%d" % n)
        lines.append(_line("%s%d" % (prefix, n), _metrics(n, **kw)))
    lines.extend(extra)
    return "\n".join(lines) + "\n"


def _block(**over):
    block = {
        "gating": True,
        "probes": "rff8-cycle",
        "warmup": 2,
        "counts": ["recordings", "vessels"],
        "growth": {"gcBytes": 8_000_000, "saveBytesNet": 65536},
        "minProbes": 8,
    }
    block.update(over)
    return block


def _eval(log, **over):
    return soakcheck.evaluate_soak({"soak": _block(**over)}, log)


class ParseTests(unittest.TestCase):

    def test_parses_integer_metrics_and_skips_the_rest(self):
        probes = soakcheck.parse_probes(_line("a1", {"gcBytes": 5, "vessels": -1}) + "\nnoise\n")
        self.assertEqual(1, len(probes))
        self.assertEqual("a1", probes[0].label)
        self.assertEqual({"gcBytes": 5, "vessels": -1}, probes[0].metrics)
        self.assertEqual(1, probes[0].line)

    def test_none_and_empty_logs_have_no_probes(self):
        self.assertEqual([], soakcheck.parse_probes(None))
        self.assertEqual([], soakcheck.parse_probes(""))

    def test_cycle_number(self):
        self.assertEqual(10, soakcheck.cycle_number("rff8-cycle10", "rff8-cycle"))
        self.assertIsNone(soakcheck.cycle_number("rff8-base", "rff8-cycle"))
        self.assertIsNone(soakcheck.cycle_number("rff8-cycle1a", "rff8-cycle"))
        self.assertIsNone(soakcheck.cycle_number("rff8-cycle", "rff8-cycle"))
        self.assertIsNone(soakcheck.cycle_number("x1", ""))

    def test_probes_are_ordered_by_number_not_log_order(self):
        log = "\n".join(_line("c%d" % n, {"gcBytes": n}) for n in (10, 2, 1))
        series, repeated = soakcheck.select_cycle_probes(soakcheck.parse_probes(log), "c")
        self.assertEqual([1, 2, 10], [n for n, _ in series])
        self.assertEqual([], repeated)

    def test_slope(self):
        self.assertAlmostEqual(2.0, soakcheck.least_squares_slope([1, 2, 3], [1, 3, 5]))
        self.assertEqual(0.0, soakcheck.least_squares_slope([1], [5]))
        self.assertEqual(0.0, soakcheck.least_squares_slope([2, 2], [1, 9]))


class EvaluateTests(unittest.TestCase):

    def test_flat_series_passes_and_reports_every_metric(self):
        res = _eval(_log())
        self.assertEqual("PASS", res.status, res.problems)
        self.assertEqual(10, len(res.probes))
        self.assertEqual(list(range(3, 11)), res.judged)
        gc = res.metrics["gcBytes"]
        self.assertEqual((400_000_000, 400_000_000, 0.0, 8_000_000),
                         (gc["first"], gc["last"], gc["slope"], gc["limit"]))
        self.assertEqual("count", res.metrics["recordings"]["kind"])
        self.assertIn("status=PASS", soakcheck.format_summary(res))

    def test_linear_memory_leak_reds(self):
        res = _eval(_log(gc=lambda n: 400_000_000 + 20_000_000 * n))
        self.assertEqual("FAIL", res.status)
        self.assertTrue(any(p.startswith("growth gcBytes: slope 20000000.0") for p in res.problems),
                        res.problems)

    def test_a_leak_below_the_limit_passes(self):
        res = _eval(_log(gc=lambda n: 400_000_000 + 1_000_000 * n))
        self.assertEqual("PASS", res.status, res.problems)
        self.assertAlmostEqual(1_000_000, res.metrics["gcBytes"]["slope"])

    def test_storage_leak_reds(self):
        res = _eval(_log(save=lambda n: 50_000_000 + 200_000 * n))
        self.assertEqual("FAIL", res.status)
        self.assertTrue(any(p.startswith("growth saveBytesNet:") for p in res.problems))

    def test_one_off_spike_after_warmup_does_not_red_but_shows_in_max(self):
        res = _eval(_log(gc=lambda n: 400_000_000 + (60_000_000 if n == 6 else 0)))
        self.assertEqual("PASS", res.status, res.problems)
        self.assertEqual(460_000_000, res.metrics["gcBytes"]["max"])
        self.assertLess(abs(res.metrics["gcBytes"]["slope"]), 8_000_000)

    def test_warmup_growth_is_ignored(self):
        res = _eval(_log(gc=lambda n: 300_000_000 + 50_000_000 * min(n, 2),
                         rec=lambda n: 118 + min(n, 2)))
        self.assertEqual("PASS", res.status, res.problems)

    def test_count_change_after_warmup_reds(self):
        res = _eval(_log(rec=lambda n: 120 + (1 if n >= 7 else 0)))
        self.assertEqual("FAIL", res.status)
        self.assertTrue(any(p.startswith("count recordings: changed after warm-up")
                            and "7=121" in p for p in res.problems), res.problems)

    def test_missing_probe_reds(self):
        res = _eval(_log(skip=(5,)))
        self.assertEqual("FAIL", res.status)
        self.assertIn("probe rff8-cycle5 missing (cycles 1..10 logged)", res.problems)

    def test_too_few_probes_red(self):
        res = _eval(_log(cycles=6))
        self.assertEqual("FAIL", res.status)
        self.assertTrue(any("fewer than minProbes=8" in p for p in res.problems))

    def test_no_probes_at_all_reds(self):
        res = _eval("nothing here\n")
        self.assertEqual("FAIL", res.status)
        self.assertEqual([], res.probes)
        self.assertTrue(any("found 0 probe(s)" in p for p in res.problems))

    def test_unread_log_reds(self):
        res = _eval(None)
        self.assertEqual("FAIL", res.status)
        self.assertIn("KSP.log was not read; no probe could be judged", res.problems)

    def test_metric_missing_or_unmeasured_reds(self):
        log = _log().replace("vessels=3 saveBytesNet", "vessels=-1 saveBytesNet")
        res = _eval(log)
        self.assertEqual("FAIL", res.status)
        self.assertTrue(any(p.startswith("count vessels: unmeasured (-1)") for p in res.problems))
        log = _log().replace(" gcBytes=400000000", "")
        res = _eval(log)
        self.assertTrue(any(p.startswith("growth gcBytes: missing from probe(s)")
                            for p in res.problems), res.problems)

    def test_repeated_label_is_a_problem_and_the_last_line_wins(self):
        extra = [_line("rff8-cycle4", _metrics(4, rec=lambda n: 999))]
        res = _eval(_log(extra=extra))
        self.assertTrue(any("rff8-cycle4 logged more than once" in p for p in res.problems))
        self.assertTrue(any("4=999" in p for p in res.problems), res.problems)

    def test_unarmed_block_reports(self):
        res = _eval(_log(gc=lambda n: 20_000_000 * n), gating=False)
        self.assertEqual("REPORT", res.status)
        self.assertFalse(res.gating)
        self.assertTrue(res.problems)

    def test_no_block_reports_nothing(self):
        res = soakcheck.evaluate_soak({}, _log())
        self.assertFalse(res.gating)
        self.assertIsNone(res.declared)


class ValidateTests(unittest.TestCase):

    def test_well_formed_block_is_valid(self):
        self.assertEqual([], soakcheck.validate_soak_expectations(_block()))
        self.assertEqual([], soakcheck.validate_soak_expectations(None))

    def test_errors(self):
        cases = [
            ({"bogus": 1}, "unknown key"),
            ({"gating": "yes"}, "must be a bool"),
            ({"probes": "has space"}, "label prefix"),
            ({"warmup": -1}, "non-negative int"),
            ({"minProbes": 1}, "int >= 2"),
            ({"minProbes": 3, "warmup": 2}, "fewer than 2 probes"),
            ({"counts": ["nope"]}, "not a memprobe metric"),
            ({"counts": ["vessels", "vessels"]}, "listed twice"),
            ({"growth": {"gcBytes": -5}}, "non-negative number"),
            ({"growth": {"recordings": 1}}, "judged one way"),
            ({"counts": [], "growth": {}}, "names no metric"),
        ]
        for over, needle in cases:
            with self.subTest(over=over):
                errs = soakcheck.validate_soak_expectations(_block(**over))
                self.assertTrue(any(needle in e for e in errs), errs)
        self.assertEqual(["expectations.soak: must be a table"],
                         soakcheck.validate_soak_expectations([]))

    def test_warning_when_steps_probe_too_few_cycles(self):
        steps = [{"cmd": "MemoryProbe", "args": {"label": "rff8-cycle%d" % n}} for n in range(1, 4)]
        steps.append({"cmd": "MemoryProbe", "args": {"label": "rff8-base"}})
        warns = soakcheck.soak_expectation_warnings({"soak": _block()}, steps)
        self.assertEqual(1, len(warns))
        self.assertIn("only 3", warns[0])
        steps = [{"cmd": "MemoryProbe", "args": {"label": "rff8-cycle%d" % n}} for n in range(1, 11)]
        self.assertEqual([], soakcheck.soak_expectation_warnings({"soak": _block()}, steps))
        self.assertEqual([], soakcheck.soak_expectation_warnings({}, steps))

    def test_gating_armed(self):
        self.assertTrue(soakcheck.gating_armed({"soak": _block()}))
        self.assertFalse(soakcheck.gating_armed({"soak": _block(gating=False)}))
        self.assertFalse(soakcheck.gating_armed(None))

    def test_metric_keys_are_unique(self):
        self.assertEqual(len(soakcheck.METRIC_KEYS), len(set(soakcheck.METRIC_KEYS)))


if __name__ == "__main__":
    unittest.main()
