What the interactive graph page needs, for `GraphPageWriter.cs`, which puts all of it inside each page.

- `d3-graphviz.min.js` is the unchanged `build/d3-graphviz.min.js` of [d3-graphviz](https://www.npmjs.com/package/d3-graphviz) 5.6.0. It has Graphviz inside it, from `@hpcc-js/wasm` 2.20.0, so the page doesn't need the newer copy in `wasm-graphviz`.
- `d3.min.js` is the unchanged `dist/d3.min.js` of [d3](https://www.npmjs.com/package/d3) 7.9.0.
- `LICENSES.txt` has the licences of both, and of what is inside them.

To update them, replace both scripts, and check whether the licences have changed. None of the files can have `</script` in them.
