// Prints what HarfBuzz and fontkit produce for each sentence: glyph names, clusters, offsets.
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { sentences } from "./sentences.mjs";

const deps = process.argv[2];
const fontPath = process.argv[3];
const require = createRequire(deps + "/package.json");
const hb = await import("file:///" + deps.replace(/\\/g, "/") + "/node_modules/harfbuzzjs/dist/index.mjs");
const fontkit = require("@pdf-lib/fontkit");

const bytes = readFileSync(fontPath);
const face = new hb.Face(new hb.Blob(bytes));
const font = new hb.Font(face);
const fk = fontkit.create(bytes);
const upem = fk.unitsPerEm;

for (const text of sentences) {
  const buf = new hb.Buffer();
  buf.addText(text);
  buf.guessSegmentProperties();
  hb.shape(font, buf);
  const infos = buf.getGlyphInfos();
  const pos = buf.getGlyphPositions();
  const hbOut = infos.map((g, i) => {
    const p = pos[i];
    const name = font.glyphName(g.codepoint);
    return `${name}@${g.cluster}${p.xOffset || p.yOffset ? `(${p.xOffset},${p.yOffset})` : ""}`;
  });
  const run = fk.layout(text);
  const fkOut = run.glyphs.map((g, i) => {
    const p = run.positions[i];
    return `${g.name}${p.xOffset || p.yOffset ? `(${p.xOffset},${p.yOffset})` : ""}`;
  });
  const hbY = pos.filter((p) => p.yOffset).length;
  const fkY = run.positions.filter((p) => p.yOffset).length;
  console.log(`\n${text}\n  HB(${infos.length}, yOff ${hbY}): ${hbOut.join(" ")}\n  FK(${run.glyphs.length}, yOff ${fkY}): ${fkOut.join(" ")}`);
}
console.log(`\nupem ${upem}`);
