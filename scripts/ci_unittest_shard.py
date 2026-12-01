#!/usr/bin/env python3
"""Run one shard of a unittest discovery, for CI jobs that split a slow suite.

Usage (from the directory the suite is normally discovered from):
    python3 ../scripts/ci_unittest_shard.py -s lib --shard 2/3 [-q]

The suite is discovered exactly as `python3 -m unittest discover -s <dir>` does,
then split by TEST CLASS (module.Class), never inside a class, so setUpClass and
class fixtures stay in one process. Classes are sorted by name and dealt
round-robin, so every class lands in exactly one shard and the union of the N
shards is the whole suite. A module that fails to import shows up as unittest's
own failed-test class and lands in a shard like any other, so it still reds.

Exit code: 0 when the shard passed, 1 when it failed, 2 on a bad argument or an
empty shard (an empty shard means N is larger than the class count, which would
hide nothing but is never intended).

`--list` prints the shard's classes and test counts instead of running them.
"""

import argparse
import sys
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


def shard_classes(class_names, index, count):
    """The class names shard `index` (1-based) of `count` runs."""
    ordered = sorted(set(class_names))
    return [name for position, name in enumerate(ordered) if position % count == index - 1]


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
    args = parser.parse_args(argv)

    index, count = args.shard
    suite = unittest.TestLoader().discover(
        args.start_directory, pattern=args.pattern, top_level_dir=args.top_level_directory)
    tests = list(iter_tests(suite))
    chosen = set(shard_classes([class_key(t) for t in tests], index, count))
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
    result = runner.run(unittest.TestSuite(selected))
    return 0 if result.wasSuccessful() else 1


if __name__ == "__main__":
    sys.exit(main())
