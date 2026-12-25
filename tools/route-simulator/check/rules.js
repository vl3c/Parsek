// Loads the page's own rules, so that a check can use their names: rules() for whole routes, or rules("model.js") for a part.
// Then useSystem("opm") changes to the planets of Outer Planets Mod; without it they are the stock ones.
const fs = require("fs"),
  vm = require("vm"),
  path = require("path");
const SRC = path.join(__dirname, "..", "src"),
  read = (f) => fs.readFileSync(path.join(SRC, f), "utf8"),
  data = (name, f) => `const ${name} = ${read(f).trim()};\n`;
module.exports = (...files) =>
  vm.runInThisContext(
    [
      data("BODIES", "bodies.json"),
      ...["bodies.js", ...(files.length ? files : ["model.js", "route.js", "today.js", "methods.js", "examples.js", "game.js"])].map((f) =>
        f == "route.js" ? data("TOURS", "tours.json") + read(f) : f == "game.js" ? data("PLAYED", "game.json") + read(f) : read(f),
      ),
    ].join(""),
  );
