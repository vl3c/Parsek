#!/usr/bin/env python3
"""Run one shard of a unittest discovery, for CI jobs that split a slow suite.

Usage (from the directory the suite is normally discovered from):
    python3 ../scripts/ci_unittest_shard.py -s lib --shard 2/3 [-q]

The suite is discovered exactly as `python3 -m unittest discover -s <dir>` does,
then split by TEST CLASS (module.Class), never inside a class, so setUpClass and
class fixtures stay in one process. Each class goes to exactly one shard, so the
union of the N shards is the whole suite: heaviest first by the measured seconds
in the `--weights` file, each to the shard with the least so far. A class the
file does not name weighs its `default`, a name it holds for a class that is gone
is ignored, and without a file every class weighs the same: the weights only
move how even the shards are, never which tests run. A module that fails to
import shows up as unittest's own failed-test class and lands in a shard like
any other, so it still reds.

Exit code: 0 when the shard passed, 1 when it failed, 2 on a bad argument or an
empty shard (an empty shard means N is larger than the class count, which would
hide nothing but is never intended).

`--list` prints the shard's classes and test counts instead of running them.

`--write-weights FILE` runs the shard and writes the weights it measured; refresh
the committed file from the whole suite (from harness/):
    python3 ../scripts/ci_unittest_shard.py -s lib --shard 1/1 -q \\
        --write-weights ../scripts/harness-shard-weights.txt
"""

import argparse
import os
import sys
import time
import unittest


def iter_tests(suite):
    for item in suite:
        if isinstance(item, unittest.TestSuite):
            yield from iter_tests(item)
        else:
            yield item


def class_key(test):
    cls = type(test)
    return cls.__module__ + "." + cls.__qualname__


def parse_weights(text):
    """(seconds by class name, default seconds, extra seconds by shard index) of a weights file.

    A line is `<class name> <seconds>`, `default <seconds>`, or
    `shard <index> <seconds>`: time the CI job gives that shard besides this
    suite. `#` comments and blank lines are ignored."""
    weights, default, extra = {}, 1.0, {}
    for line in text.splitlines():
        words = line.split("#", 1)[0].split()
        if not words:
            continue
        if words[0] == "shard" and len(words) == 3:
            extra[int(words[1])] = float(words[2])
        elif len(words) != 2:
            raise ValueError("not a weights line: %r" % line)
        elif words[0] == "default":
            default = float(words[1])
        else:
            weights[words[0]] = float(words[1])
    return weights, default, extra


def shard_classes(class_names, index, count, weights=None, default=1.0, extra=None):
    """The class names shard `index` (1-based) of `count` runs, in name order."""
    weights, extra = weights or {}, extra or {}
    load = [extra.get(shard, 0.0) for shard in range(1, count + 1)]
    chosen = []
    for name in sorted(set(class_names), key=lambda n: (-weights.get(n, default), n)):
        lightest = load.index(min(load))
        load[lightest] += weights.get(name, default)
        if lightest == index - 1:
            chosen.append(name)
    return sorted(chosen)


class TimedResult(unittest.TextTestResult):
    """Seconds per test class; a class's setUpClass counts with its first test."""

    def startTestRun(self):
        super().startTestRun()
        self.seconds = {}
        self._mark = time.perf_counter()

    def stopTest(self, test):
        super().stopTest(test)
        now = time.perf_counter()
        key = class_key(test)
        self.seconds[key] = self.seconds.get(key, 0.0) + now - self._mark
        self._mark = now


def render_weights(seconds, extra, least=0.5):
    """A weights file for measured class seconds; classes under `least` share the default."""
    light = [value for value in seconds.values() if value < least]
    lines = [
        "# Measured seconds per harness/lib test class, for the CI shards of",
        "# scripts/ci_unittest_shard.py, whose header has the command that rewrites this",
        "# file. Classes under %g s are left out and weigh `default`, their mean." % least,
        "# `shard <index> <seconds>` is what the CI job runs in that shard besides them",
        "# (kept as it is by a rewrite). Weights move only how even the shards are.",
        "default %.3f" % (sum(light) / len(light) if light else 1.0),
    ]
    lines += ["shard %d %g" % item for item in sorted(extra.items())]
    lines += ["%s %.1f" % (name, value) for name, value in sorted(seconds.items()) if value >= least]
    return "\n".join(lines) + "\n"


def parse_shard(text):
    try:
        index_text, count_text = text.split("/")
        index, count = int(index_text), int(count_text)
    except ValueError:
        raise argparse.ArgumentTypeError("--shard must look like I/N, e.g. 2/3")
    if count < 1 or not 1 <= index <= count:
        raise argparse.ArgumentTypeError("--shard I/N needs 1 <= I <= N")
    return index, count


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("-s", "--start-directory", required=True)
    parser.add_argument("-t", "--top-level-directory", default=None)
    parser.add_argument("-p", "--pattern", default="test*.py")
    parser.add_argument("--shard", required=True, type=parse_shard)
    parser.add_argument("-q", "--quiet", action="store_true")
    parser.add_argument("--list", action="store_true")
    parser.add_argument("--weights", help="the measured class seconds to balance the shards by")
    parser.add_argument("--write-weights", metavar="FILE", help="write the class seconds this run measured")
    args = parser.parse_args(argv)

    index, count = args.shard
    weights = ({}, 1.0, {})
    if args.weights:
        with open(args.weights, encoding="utf-8") as handle:
            weights = parse_weights(handle.read())
    suite = unittest.TestLoader().discover(
        args.start_directory, pattern=args.pattern, top_level_dir=args.top_level_directory)
    tests = list(iter_tests(suite))
    chosen = set(shard_classes([class_key(t) for t in tests], index, count, *weights))
    selected = [t for t in tests if class_key(t) in chosen]
    total_classes = len({class_key(t) for t in tests})
    print("shard %d/%d: %d of %d classes, %d of %d tests (%s)" % (
        index, count, len(chosen), total_classes, len(selected), len(tests), args.start_directory),
        file=sys.stderr)
    if not selected:
        print("shard %d/%d selected no tests" % (index, count), file=sys.stderr)
        return 2
    if args.list:
        for name in sorted(chosen):
            print(name)
        return 0
    runner = unittest.TextTestRunner(verbosity=0 if args.quiet else 1)
    if args.write_weights:
        runner.resultclass = TimedResult
    result = runner.run(unittest.TestSuite(selected))
    if args.write_weights:
        extra = {}
        if os.path.exists(args.write_weights):
            with open(args.write_weights, encoding="utf-8") as handle:
                extra = parse_weights(handle.read())[2]
        with open(args.write_weights, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(render_weights(result.seconds, extra))
    return 0 if result.wasSuccessful() else 1


if __name__ == "__main__":
    sys.exit(main())
