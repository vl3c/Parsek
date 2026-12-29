// The page itself without a browser: runs the script of index.html on stand-ins for its elements, so that a check can read what the pictures
// really show (marks()) and run Play picture by picture (play()).
const fs = require("fs"),
  vm = require("vm"),
  path = require("path");
module.exports = (file = path.join(__dirname, "..", "index.html")) => {
  const html = fs.readFileSync(file, "utf8"),
    code = /<script[^>]*>([\s\S]*?)<\/script>/.exec(html)[1],
    els = {},
    heard = {},
    next = [];
  let now = 0;
  const element = () => {
    const at = {};
    return {
      style: {}, dataset: {}, value: "", innerHTML: "", textContent: "", hidden: false, clientWidth: 1160, clientHeight: 200, selectedIndex: 0,
      classList: { toggle() {}, add() {}, remove() {}, contains: () => false },
      setAttribute: (k, v) => void (at[k] = String(v)),
      getAttribute: (k) => (k in at ? at[k] : null),
      removeAttribute: (k) => void delete at[k],
      addEventListener() {}, scrollIntoView() {}, focus() {}, click() {}, append() {},
      getBoundingClientRect: () => ({ left: 0, top: 0, width: 1160, height: 200, bottom: 200, right: 1160 }),
      querySelector: () => element(), querySelectorAll: () => [], closest: () => null,
      get parentNode() { return (this.up = this.up || element()); },
      get previousElementSibling() { return (this.before = this.before || element()); },
      get nextElementSibling() { return (this.after = this.after || element()); },
    };
  };
  const page = {
    console, Math, Date, innerWidth: 1400, scrollY: 0, scrollTo() {},
    document: { getElementById: (i) => (els[i] = els[i] || element()), querySelectorAll: () => [], querySelector: () => element(), createElement: element, documentElement: element(), body: element() },
    location: { hash: "", href: "" },
    history: { state: null, replaceState() {}, pushState() {} },
    navigator: {},
    matchMedia: () => ({ matches: false, addEventListener() {} }),
    addEventListener: (k, f) => (heard[k] = heard[k] || []).push(f),
    setTimeout: () => 0, clearTimeout() {},
    performance: { now: () => now },
    requestAnimationFrame: (f) => void next.push(f),
  };
  page.window = page;
  vm.createContext(page);
  vm.runInContext(code, page);
  const get = (i) => page.document.getElementById(i),
    run = (s) => vm.runInContext(s, page);
  return {
    get, run,
    RT: page.RT,
    // an address of the page: #59&loop&today
    go(hash) {
      page.location.hash = hash;
      heard.hashchange.forEach((f) => f());
    },
    // one picture more of Play, s seconds later; false when it has stopped
    play(s = 1 / 60) {
      now += 1000 * s;
      const f = next.splice(0);
      f.forEach((f) => f(now));
      return next.length > 0;
    },
    press: (i) => get(i).onclick({}),
    // the marks of a drawn picture: { name: [x, y, radius] }
    marks(svg) {
      const o = {};
      for (const [, x, y, r, name] of svg.matchAll(/<g transform="translate\((\S+) (\S+)\)"><circle r="(\S+)"[^>]*><text[^>]*>([^<]*)<\/text><\/g>/g)) o[name] = [+x, +y, +r];
      return o;
    },
  };
};
