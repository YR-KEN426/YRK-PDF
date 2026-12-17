// Step 0 spike: writes the same Thai sentences three ways.
//   A_pdflib.pdf   pdf-lib drawText (fontkit inside, glyph positions ignored by pdf-lib)
//   B_harfbuzz.pdf HarfBuzz shaping + our own Type0 writer (the PdfTextWriter.cs approach)
//   C_fontkit.pdf  fontkit layout positions + the same writer
// Usage: node make-pdfs.mjs <deps folder> <font.ttf> <out folder>
import { readFileSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { sentences } from "./sentences.mjs";

const [deps, fontPath, outDir] = process.argv.slice(2);
const require = createRequire(deps + "/package.json");
const { PDFDocument, PDFName, PDFString, PDFHexString, StandardFonts, rgb } = require("pdf-lib");
const fontkit = require("@pdf-lib/fontkit");
const hb = await import("file:///" + deps.replace(/\\/g, "/") + "/node_modules/harfbuzzjs/dist/index.mjs");

const fontBytes = readFileSync(fontPath);
const fk = fontkit.create(fontBytes);
const upem = fk.unitsPerEm;
const SIZE = 20;
const MAX_RISE = 0.06; // same as PdfTextWriter.MaxRealTextRise

// ---------- shaping ----------
function shapeHarfBuzz(text) {
  const face = new hb.Face(new hb.Blob(fontBytes));
  const font = new hb.Font(face);
  const buf = new hb.Buffer();
  buf.addText(text);
  buf.guessSegmentProperties();
  hb.shape(font, buf);
  const infos = buf.getGlyphInfos();
  const pos = buf.getGlyphPositions();
  return infos.map((g, i) => ({ id: g.codepoint, cluster: g.cluster, adv: pos[i].xAdvance, dx: pos[i].xOffset, dy: pos[i].yOffset }));
}

function shapeFontkit(text) {
  const run = fk.layout(text);
  // fontkit gives each glyph its code points; rebuild clusters as offsets into the string.
  let offset = 0;
  const out = [];
  let lastCluster = 0;
  for (let i = 0; i < run.glyphs.length; i++) {
    const g = run.glyphs[i];
    const p = run.positions[i];
    const isMark = g.isMark || (g.codePoints.length && /[ัิ-ฺ็-๎]/.test(String.fromCodePoint(g.codePoints[0])));
    const cluster = isMark ? lastCluster : offset;
    if (!isMark) lastCluster = offset;
    offset += g.codePoints.reduce((n, cp) => n + (cp > 0xffff ? 2 : 1), 0);
    out.push({ id: g.id, cluster, adv: p.xAdvance, dx: p.xOffset, dy: p.yOffset });
  }
  return out;
}

// Port of TextShaper.Glyphs: give each glyph the characters it stands for.
function assignText(text, glyphs) {
  const starts = [...new Set(glyphs.map((g) => g.cluster))].sort((a, b) => a - b);
  const glyphStart = (c) => glyphs.findIndex((g) => g.cluster === c);
  for (let k = 0; k < starts.length; k++) {
    const first = glyphStart(starts[k]);
    let end = first;
    while (end < glyphs.length && glyphs[end].cluster === starts[k]) end++;
    const chars = [...text.slice(starts[k], k + 1 < starts.length ? starts[k + 1] : text.length)];
    const used = chars.map(() => false);
    for (let g = first; g < end; g++) {
      const m = chars.findIndex((c, i) => !used[i] && fk.glyphForCodePoint(c.codePointAt(0)).id === glyphs[g].id);
      if (m >= 0) { used[m] = true; glyphs[g].text = chars[m]; }
    }
    const remaining = chars.filter((_, i) => !used[i]);
    const free = [];
    for (let g = first; g < end; g++) if (glyphs[g].text === undefined) free.push(g);
    if (!remaining.length) continue;
    if (!free.length) glyphs[end - 1].text += remaining.join("");
    else if (free.length >= remaining.length) remaining.forEach((c, i) => (glyphs[free[free.length - remaining.length + i]].text = c));
    else {
      const extra = remaining.length - free.length;
      glyphs[free[0]].text = remaining.slice(0, extra + 1).join("");
      for (let i = 1; i < free.length; i++) glyphs[free[i]].text = remaining[extra + i];
    }
  }
  for (const g of glyphs) g.text ??= "";
  return glyphs;
}

// ---------- our Type0 writer ----------
async function writeOwn(name, shape, widthTrick = false) {
  const doc = await PDFDocument.create();
  const helv = await doc.embedFont(StandardFonts.Helvetica);
  const page = doc.addPage([595, 842]);
  page.drawText(`${name}: our Type0 writer`, { x: 40, y: 800, size: 12, font: helv, color: rgb(0.4, 0.4, 0.4) });
  const ctx = doc.context;
  const codes = new Map(); // "gid|text" -> code
  const codeInfo = []; // index = code
  let empty = 0, dropped = 0, kept = 0;
  let content = `BT\n/FY ${SIZE} Tf\n`;
  sentences.forEach((text, line) => {
    const glyphs = assignText(text, shape(text));
    const y = 760 - line * 40;
    content += `1 0 0 1 40 ${y} Tm\n[`;
    for (const g of glyphs) {
      if (Math.abs(g.dy) > MAX_RISE * upem) kept++; else if (g.dy) dropped++;
      if (!g.text) empty++;
      const fontAdv0 = fk.getGlyph(g.id).advanceWidth * 1000 / upem; const dx0 = g.dx * 1000 / upem; const w = widthTrick && dx0 < 0 && fontAdv0 === 0 ? Math.round(-dx0) : Math.round(fontAdv0); const key = `${g.id}|${g.text}|${w}`;
      if (!codes.has(key)) { codes.set(key, codeInfo.length + 1); codeInfo.push({ id: g.id, text: g.text, w }); }
      const fontAdv = w;
      const dx = g.dx * 1000 / upem, adv = g.adv * 1000 / upem;
      if (Math.abs(dx) > 0.01) content += ` ${(-dx).toFixed(2)} `;
      content += `<${codes.get(key).toString(16).padStart(4, "0")}>`;
      const after = adv - dx - fontAdv;
      if (Math.abs(after) > 0.01) content += ` ${(-after).toFixed(2)} `;
    }
    content += "] TJ\n";
  });
  content += "ET\n";

  // CIDToGIDMap: code -> glyph id, 2 bytes each.
  const map = new Uint8Array((codeInfo.length + 1) * 2);
  codeInfo.forEach((c, i) => { map[(i + 1) * 2] = c.id >> 8; map[(i + 1) * 2 + 1] = c.id & 0xff; });
  const widths = codeInfo.map((c, i) => `${i + 1} [${c.w}]`).join(" ");
  const hex16 = (s) => [...s].map((ch) => { const cp = ch.codePointAt(0); return cp.toString(16).padStart(4, "0"); }).join("");
  const bf = codeInfo.map((c, i) => c.text ? `<${(i + 1).toString(16).padStart(4, "0")}> <${hex16(c.text)}>` : null).filter(Boolean);
  const cmap = `/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n${bf.length} beginbfchar\n${bf.join("\n")}\nendbfchar\nendcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n`;

  const fontFile = ctx.register(ctx.flateStream(fontBytes, { Length1: fontBytes.length }));
  const bbox = fk.bbox;
  const descriptor = ctx.register(ctx.obj({
    Type: "FontDescriptor", FontName: "Sarabun-Regular", Flags: 4,
    FontBBox: [bbox.minX, bbox.minY, bbox.maxX, bbox.maxY], ItalicAngle: 0,
    Ascent: fk.ascent, Descent: fk.descent, CapHeight: fk.capHeight || fk.ascent, StemV: 80, FontFile2: fontFile,
  }));
  const cidFont = ctx.register(ctx.obj({
    Type: "Font", Subtype: "CIDFontType2", BaseFont: "Sarabun-Regular",
    CIDSystemInfo: { Registry: PDFString.of("Adobe"), Ordering: PDFString.of("Identity"), Supplement: 0 },
    FontDescriptor: descriptor, CIDToGIDMap: ctx.register(ctx.flateStream(map)),
  }));
  ctx.lookup(cidFont).set(PDFName.of("W"), ctx.obj(widths.split(" ").length ? JSON.parse("[" + widths.replace(/(\d+) \[(\d+)\]/g, "$1,[$2]").replace(/\] (\d)/g, "],$1") + "]") : []));
  const type0 = ctx.register(ctx.obj({
    Type: "Font", Subtype: "Type0", BaseFont: "Sarabun-Regular", Encoding: "Identity-H",
    DescendantFonts: [cidFont], ToUnicode: ctx.register(ctx.flateStream(cmap)),
  }));
  page.node.setFontDictionary(PDFName.of("FY"), type0);
  page.node.addContentStream(ctx.register(ctx.flateStream(content)));
  writeFileSync(`${outDir}/${name}.pdf`, await doc.save({ useObjectStreams: false }));
  console.log(`${name}: ${codeInfo.length} codes, empty-text glyphs ${empty}, y offsets dropped ${dropped}, kept ${kept}`);
}

// ---------- A: plain pdf-lib ----------
async function writePdfLib() {
  const doc = await PDFDocument.create();
  doc.registerFontkit(fontkit);
  const font = await doc.embedFont(fontBytes, { subset: false });
  const helv = await doc.embedFont(StandardFonts.Helvetica);
  const page = doc.addPage([595, 842]);
  page.drawText("A_pdflib: pdf-lib drawText", { x: 40, y: 800, size: 12, font: helv, color: rgb(0.4, 0.4, 0.4) });
  sentences.forEach((text, line) => page.drawText(text, { x: 40, y: 760 - line * 40, size: SIZE, font }));
  writeFileSync(`${outDir}/A_pdflib.pdf`, await doc.save({ useObjectStreams: false }));
  console.log("A_pdflib written");
}

// ---------- reference: the browser's own shaping ----------
function writeHtml() {
  const lines = sentences.map((s) => `<p>${s}</p>`).join("\n");
  writeFileSync(`${outDir}/reference.html`, `<!doctype html><meta charset="utf-8"><title>Reference</title>
<style>@font-face{font-family:S;src:url(Sarabun-Regular.ttf)}body{font:20pt S;margin:40px;line-height:40pt}p{margin:0}h1{font:12pt sans-serif;color:#666}</style>
<h1>Reference: browser shaping (Chrome)</h1>\n${lines}\n`);
}

await writePdfLib();
await writeOwn("B_harfbuzz", shapeHarfBuzz);
await writeOwn("C_fontkit", shapeFontkit);
await writeOwn("D_harfbuzz_width", shapeHarfBuzz, true);
writeHtml();
