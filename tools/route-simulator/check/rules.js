// Loads the page's own rules, so that a check can use their names: rules() for whole routes, or rules("model.js") for a part.
// Then useSystem("opm") changes to the planets of Outer Planets Mod, "x25" and "jnsq" to larger ones; without it they are the stock ones.
const fs = require("fs"),
  vm = require("vm"),
  path = require("path");
const SRC = path.join(__dirname, "..", "src"),
  read = (f) => fs.readFileSync(path.join(SRC, f), "utf8"),
  data = (name, f) => `const ${name} = ${read(f).trim()};\n`;
// examples.js has a name of its own for a place that numbers.js has too, and the page keeps the two apart as well.
const words = `const { nf, some, dur, km } = (() => {\n${read("numbers.js")}\nreturn { nf, some, dur, km };\n})();\n`;
module.exports = (...files) =>
  vm.runInThisContext(
    [
      data("BODIES", "bodies.json"),
      ...["bodies.js", ...(files.length ? files : ["model.js", "route.js", "today.js", "methods.js", "examples.js", "game.js", "kinds.js", "pace.js"])].map((f) =>
        f == "route.js" ? data("TOURS", "tours.json") + read(f) : f == "game.js" ? data("PLAYED", "game.json") + words + read(f) : read(f),
      ),
    ].join(""),
  );
