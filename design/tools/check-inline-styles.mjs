// 检查 design/*.html 和 design/js/*.js 里写在样式里的值：颜色、字号、间距必须用 css/tokens.css 的变量。
// 查的地方：style="…" 属性、<style> 块、.style.xxx = "…"、cssText、setProperty()。
// 不通过就退出码 1（npm run lint:style 的第二步；第一步是 stylelint 查 css/*.css）。
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const files = [
  ...fs.readdirSync(ROOT).filter(f => f.endsWith(".html")),
  ...fs.readdirSync(path.join(ROOT, "js")).filter(f => f.endsWith(".js")).map(f => "js/" + f),
];

const HEX = /#[0-9a-f]{3,8}\b/i;
const COLOR_FN = /\b(rgba?|hsla?|hwb|oklch|oklab|lab|lch)\(/i;
const NAMED = /(^|[\s,(])(white|black|red|green|blue|gray|grey|orange|yellow|purple|pink|silver)(?=$|[\s,)!;])/i;
const PX = /(^|[\s,(])-?\d*\.?\d+px\b/;
const isColorProp = p => /(^|-)color$|^(background|border(-(top|right|bottom|left))?|outline|fill|stroke|box-shadow|text-shadow|text-decoration)$/.test(p);
const isSizeProp = p => p === "font-size" || p === "font";
const isSpaceProp = p => /^(padding|margin)(-[a-z-]+)?$|^(row-|column-)?gap$/.test(p);

// 一段 CSS 声明（"a: b; c: d"）里的违规
function checkDecls(text) {
  const out = [];
  for (const m of text.matchAll(/(?:^|[;{\s])(-?-?[a-z][a-z-]*)\s*:\s*([^;{}]*)/gi)) {
    const prop = m[1].toLowerCase(), val = m[2].replace(/\$\{[^}]*\}/g, "x");   // 模板里的 ${…} 不算
    if (prop.startsWith("--")) { out.push(`自己定义变量 ${prop}（变量只放在 css/tokens.css）`); continue; }
    if (HEX.test(val) || COLOR_FN.test(val)) out.push(`${prop}: ${val.trim()} —— 颜色要用 var(--…)`);
    else if (isColorProp(prop) && NAMED.test(val)) out.push(`${prop}: ${val.trim()} —— 颜色名要用 var(--…)`);
    if (isSizeProp(prop) && PX.test(val)) out.push(`${prop}: ${val.trim()} —— 字号要用 var(--fs-…)`);
    if (isSpaceProp(prop) && PX.test(val)) out.push(`${prop}: ${val.trim()} —— 间距要用 var(--sp-…)`);
  }
  return out;
}

// JS 里的 el.style.color = "…" / el.style.fontSize = "…"
const JS_PROP = { color: "color", backgroundColor: "background-color", borderColor: "border-color", background: "background",
  fontSize: "font-size", padding: "padding", margin: "margin", gap: "gap" };

let bad = 0;
for (const f of files) {
  const src = fs.readFileSync(path.join(ROOT, f), "utf8");
  const lineOf = i => src.slice(0, i).split("\n").length;
  const report = (i, msgs) => msgs.forEach(msg => { bad++; console.log(`${f}:${lineOf(i)}  ${msg}`); });
  // style="…" / style='…' / style=\"…\"
  for (const m of src.matchAll(/\bstyle=(\\?["'])([\s\S]*?)\1/g)) report(m.index, checkDecls(m[2]));
  // <style> … </style>（页面里或 JS 模板里）
  for (const m of src.matchAll(/<style[^>]*>([\s\S]*?)<\/style>/g)) {
    const body = m[1].replace(/\/\*[\s\S]*?\*\//g, "");
    for (const b of body.matchAll(/\{([^{}]*)\}/g)) report(m.index, checkDecls(b[1]));
  }
  if (f.endsWith(".js")) {
    for (const m of src.matchAll(/\.style\.([a-zA-Z]+)\s*=\s*([^;\n]+)/g)) {
      const p = JS_PROP[m[1]]; if (p) report(m.index, checkDecls(`${p}: ${m[2].replace(/["'`]/g, " ")}`).concat(
        /var\(--/.test(m[2]) && /color/i.test(m[1]) ? [`.style.${m[1]} 写颜色 —— 用 components.css 里的类（如 .neg）`] : []));
    }
    for (const m of src.matchAll(/cssText\s*[+]?=\s*([`"'])([\s\S]*?)\1/g)) report(m.index, checkDecls(m[2]));
    for (const m of src.matchAll(/setProperty\(\s*["']([a-z-]+)["']\s*,\s*([^)]*)\)/g)) report(m.index, checkDecls(`${m[1]}: ${m[2]}`));
  }
}
if (bad) { console.log(`\n${bad} 处样式没有用 tokens.css 的变量`); process.exit(1); }
console.log(`inline styles OK（${files.length} 个文件）`);
