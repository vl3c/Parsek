// The page's own rules as text, for a check to eval into its scope: eval(rules()) for whole routes, or eval(rules("model.js")).
const fs = require("fs"),
  path = require("path");
const SRC = path.join(__dirname, "..", "src"),
  read = (f) => fs.readFileSync(path.join(SRC, f), "utf8");
module.exports = (...files) =>
  ["const TOURS = " + read("tours.json").trim() + ";\n"]
    .concat((files.length ? files : ["model.js", "route.js", "today.js", "methods.js", "examples.js"]).map(read))
    .join("")
    .replace(/^(const|let) /gm, "var ");
