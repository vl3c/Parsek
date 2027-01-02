"""Joins src/ into index.html, one file that opens by double click and needs no network.

python build.py          write index.html
python build.py --check  exit 1 when index.html is not what src/ builds
"""
import base64
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
SRC = HERE / "src"


def text(name):
    return (SRC / name).read_text(encoding="utf-8")


def build():
    font = base64.b64encode((SRC / "overpass-latin.woff2").read_bytes()).decode("ascii")
    face = (
        "/* Overpass, (c) Red Hat, SIL Open Font License 1.1, https://openfontlicense.org */\n"
        "@font-face{font-family:Overpass;font-weight:400 800;font-display:swap;"
        "src:url(data:font/woff2;base64," + font + ") format('woff2')}\n"
    )
    script = "\n".join([
        "const BODIES = " + text("bodies.json").strip() + ";",
        text("bodies.js"),
        text("model.js"),
        text("ground.js"),
        "const PAIRS = " + text("pairs.json").strip() + ";",
        text("numbers.js"),
        text("stations-view.js"),
        # The two parts of the page name their own things alike, so the route part gets its own scope.
        "(() => {",
        "const TOURS = " + text("tours.json").strip() + ";",
        text("route.js"),
        text("today.js"),
        text("methods.js"),
        text("examples.js"),
        "const PLAYED = " + text("game.json").strip() + ";",
        text("game.js"),
        text("kinds.js"),
        "const TRIPS = " + text("trips.json").strip() + ";",
        text("trips-view.js"),
        text("pace.js"),
        # A scope of its own again: the pushed station has its own sums and names.
        "const pushed = (() => {",
        text("push.js"),
        text("push-pictures.js"),
        text("push-view.js"),
        "});",
        "const shared = (() => {",
        text("depot.js"),
        text("depot-view.js"),
        "});",
        text("routes-view.js"),
        "})();",
    ])
    page = text("page.html")
    for mark, value in (("/*STYLE*/", face + text("style.css")), ("/*SCRIPT*/", script)):
        if page.count(mark) != 1:
            sys.exit("page.html must hold %s once" % mark)
        page = page.replace(mark, value)
    return page


def main():
    out = HERE / "index.html"
    page = build()
    if "--check" in sys.argv[1:]:
        if not out.exists() or out.read_text(encoding="utf-8") != page:
            sys.exit("index.html is out of date: run python tools/route-simulator/build.py")
        return
    out.write_text(page, encoding="utf-8", newline="\n")
    print("wrote %s (%d KB)" % (out, len(page) // 1024))


if __name__ == "__main__":
    main()
