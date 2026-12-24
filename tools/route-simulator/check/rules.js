// The page's own rules as text, for a check to eval into its scope: eval(rules()) for whole routes, or eval(rules("model.js")).
// Then useSystem("opm") changes to the planets of Outer Planets Mod; without it they are the stock ones.
const fs = require("fs"),
  path = require("path");
const SRC = path.join(__dirname, "..", "src"),
  read = (f) => fs.readFileSync(path.join(SRC, f), "utf8"),
  data = (name, f) => `const ${name} = ${read(f).trim()};\n`;
module.exports = (...files) =>
  [
    data("BODIES", "bodies.json"),
    ...["bodies.js", ...(files.length ? files : ["model.js", "route.js", "today.js", "methods.js", "examples.js"])].map((f) =>
      f == "route.js" ? data("TOURS", "tours.json") + read(f) : read(f),
    ),
  ]
    .join("")
    .replace(/^(const|let) /gm, "var ");
