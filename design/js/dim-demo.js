// 组件页 · 维度：用 js/dimensions.js 画全部状态。部门 = 演示账套的维度（data/firm.js）；项目（PROJECT）是示例维度，只在这一节。
const DEMO_DIMS = {
  dims: {
    DEPARTMENT: FIRM_DIMS.dims.DEPARTMENT,
    PROJECT: { name: "项目", values: [["ANGKOR", "Riverside 酒店年审"], ["SIAM", "Siam Retail 集团报表包"], ["GOLDEN", "Golden Rice 常年顾问"], ["Y2025", "2025 年审（已结束）", { blocked: true }]] },
  },
  globals: ["DEPARTMENT", "PROJECT"],
  shortcuts: ["DEPARTMENT", "PROJECT", "", "", "", "", "", ""],
  defaults: [
    { t: "vend", no: "V00150", dim: "DEPARTMENT", val: "AUDIT", vp: "" },          // 外聘审计助理 → 审计
    { t: "gl", no: "660203", dim: "DEPARTMENT", val: "", vp: "mandatory" },        // 专业服务费必须分部门
    { t: "job", no: "J00010", dim: "PROJECT", val: "ANGKOR", vp: "same" },         // 项目卡片：只能记到自己的项目
    { t: "gl", no: "660201", dim: "PROJECT", val: "", vp: "nocode" },              // 招待费不分项目
  ],
  combos: [{ d1: "DEPARTMENT", d2: "PROJECT", r: "limited" }],
  valueCombos: [{ d1: "DEPARTMENT", v1: "TAX", d2: "PROJECT", v2: "ANGKOR" }],    // 税务部不做年审项目
};
dimUse(DEMO_DIMS);
const DX = { vend: "V00150", vname: "Sophea Lim（外聘审计助理）" };
const DVSRC = [{ t: "vend", no: DX.vend }];
DX.hd = dimDefaults(DVSRC);
DX.lines = [
  { acc: "660203", job: "J00010", desc: "Riverside 酒店年审外勤（12 月）", amt: 900 },
  { acc: "660203", job: "J00010", desc: "年审税务底稿复核", amt: 300, set: { DEPARTMENT: "TAX" } },
  { acc: "660203", job: "", desc: "外勤交通", amt: 45, drop: ["DEPARTMENT"] },
];
const dlsrc = l => [{ t: "gl", no: l.acc }, ...(l.job ? [{ t: "job", no: l.job }] : [])];
DX.lines.forEach(l => {
  let s = dimDefaults(dlsrc(l), DX.hd);
  Object.entries(l.set || {}).forEach(([c, v]) => { s = s.filter(e => e.dim !== c); s.push({ dim: c, val: v, src: null }); });
  (l.drop || []).forEach(c => { s = s.filter(e => e.dim !== c); });
  l.ds = dimSort(s);
});
let dSel = 1;
const dErrs = l => dimCheck(l.ds, dlsrc(l));
const dAll = () => DX.lines.flatMap((l, i) => dErrs(l).map(e => ({ ...e, line: i + 1 })));

function renderDimDemo() {
  const cols = [
    { t: "编号", en: "No.", w: 70, k: "acc" },
    { t: "说明", en: "Description", fmt: l => l.desc || "" },
    { t: "项目编号", en: "Job No.（项目，BC 表 167）", w: 76, fmt: l => l.job || (l.acc ? '<span class="muted">—</span>' : "") },
    ...dimCols(l => l.ds, { w: 150, getErrs: l => l.ds ? dErrs(l) : [] }),
    { t: "行金额", en: "Line Amount Excl. VAT", num: true, w: 84, fmt: l => l.acc ? fmt(l.amt) : "" },
    { t: "", w: 40, cls: "ctr", fmt: (l, i) => l.acc ? `<button class="btn ghost icon sm" data-dxmore="${i}" aria-label="第 ${i + 1} 行：维度">${icon("more")}</button>` : "" },
  ];
  const es = dAll(), l = DX.lines[dSel];
  $("dimDemoDoc").innerHTML = `<div class="dhead"><b>采购发票</b><span class="exmark" title="项目维度、项目 J00010、这张单据都是示例，演示账套里没有">示例</span><span class="muted xs">${DX.vend} ${DX.vname}</span><span style="flex:1"></span><button class="btn outline sm" data-dxa="head" title="Dimensions（Alt+D）：表头的维度">维度</button></div>
    <div class="dform">${dimField(1, DX.hd)}${dimField(2, DX.hd)}</div>
    ${ltab(cols, [...DX.lines, {}], { rn: true, attr: (r, i) => r.acc ? `data-dxpick="${i}" class="${i === dSel ? "picked" : ""} ${dErrs(r).length ? "err" : ""}"` : `class="blank"` })}
    <div class="dfoot"><span>${DX.lines.length} 行</span><span style="flex:1"></span>${es.length ? `<span class="issues"><span class="cnt">${icon("alert")}${es.length} 个问题</span>${es.map(e => `<button class="it" data-dxiss="${e.line}" title="${e.text}">第 ${e.line} 行 · ${e.kind === "comb" ? "维度组合" : dimName(e.dim) + (e.miss ? "必须填写" : "不对")}</button>`).join('<span class="sep"> · </span>')}</span>` : `<span class="issues ok"><span class="cnt">${icon("ok")}没有问题</span></span>`}<button class="btn sm" data-dxa="post">${icon("check")}过账</button></div>`;
  $("dimDemoFb").innerHTML = `<div class="fh"><span class="t">信息</span></div>${dimFactBox(l.ds, { title: `维度 · 第 ${dSel + 1} 行`, errs: dErrs(l) })}<div class="fs dimfb"><h5>维度 · 没有维度时</h5><div class="muted">没有维度</div></div>`;
  paintIcons($("dimDemo"));
}
// 不弹出的几种状态
function renderDimStatic() {
  $("dimDlgStatic").innerHTML = `<div class="dialog dimdlg static"><div class="dimbody">${dimEditHtml({ title: "维度", desc: `采购发票（示例）· 第 2 行 · 660203 ${GL["660203"]} · 项目 J00010`, set: DX.lines[1].ds, sources: dlsrc(DX.lines[1]), armed: -1 })}</div></div>`;
  $("dimDlgRo").innerHTML = `<div class="dialog dimdlg static"><div class="dimbody">${dimEditHtml({ title: "维度", desc: "已过账采购发票 PPI-0007 · 第 1 行 · Dimension Set Entries（页面 479，只读）", set: [{ dim: "DEPARTMENT", val: "BOOKKEEPING", src: null }], readOnly: true })}</div></div>`;
  $("dimLkVal").innerHTML = dimLookupStatic({ dim: "PROJECT", cur: "ANGKOR", hover: 2, clear: true });
  $("dimLkDim").innerHTML = dimLookupStatic({ skip: ["DEPARTMENT"] });
  $("dimConfirmStatic").innerHTML = `<div class="dialog static" style="max-width:460px;box-shadow:var(--shadow-md)"><div><h4>是否更新行上的维度？</h4><div class="desc">表头的维度改了，单据上已经有 3 行</div></div>
    <p class="dimq">表头的 <b>部门</b> 从 <b>审计</b> 改成 <b>记账</b>。<br>更新行：3 行的部门都改成 记账，行上别的维度不动。<br>只改表头：行不变，以后新加的行才用新值。</p>
    <div class="foot"><button class="btn outline" tabindex="-1">只改表头</button><button class="btn" tabindex="-1">更新 3 行</button></div></div>`;
  const ex = (src, rule) => `${dimSrcTag(src)} ${dimVpTag(rule)}`;
  $("dimMarks").innerHTML = `<table class="spec"><thead><tr><th style="width:150px">标记</th><th>意思（BC）</th></tr></thead><tbody>
    <tr><td>${dimSrcTag({ t: "vend", no: "V00150" })} ${dimSrcTag({ t: "cust", no: "C00110" })}</td><td>默认维度来自往来方卡片（Vendor / Customer 的 Default Dimension）；表头从它带来。</td></tr>
    <tr><td>${dimSrcTag({ t: "gl", no: "660203" })} ${dimSrcTag({ t: "item", no: "" })}</td><td>默认维度来自行的编号：总账科目 / 物品卡片。</td></tr>
    <tr><td>${dimSrcTag({ t: "job", no: "J00010" })}</td><td>默认维度来自行上的项目编号（Job No.）。</td></tr>
    <tr><td>${dimSrcTag({ t: "head", from: { t: "vend", no: "V00150" } })}</td><td>从表头带到行（行继承表头的维度集）。两个来源给了同一个维度时，按“默认维度优先级”（Default Dimension Priority，页面 543，按来源代码）取数字小的。</td></tr>
    <tr><td><span class="muted">没有标记</span></td><td>手工填的，或改过默认值。</td></tr>
    <tr><td>${dimGlobalTag("DEPARTMENT")} ${dimGlobalTag("PROJECT")}</td><td>总账设置的全局维度 1 / 2：分录上直接带这一列，清单和报表能按它筛选（客户清单的“部门筛选（全局维度 1）”）。</td></tr>
    <tr><td>${ex(null, { vp: "mandatory", t: "gl", no: "660203" })}</td><td>取值规则 Value Posting = Code Mandatory：过账时这个维度必须有值。</td></tr>
    <tr><td>${ex(null, { vp: "same", t: "job", no: "J00010", val: "ANGKOR" })}</td><td>Same Code：值必须和默认维度一样（默认值为空时，这个维度必须为空）。</td></tr>
    <tr><td>${ex(null, { vp: "nocode", t: "gl", no: "660201" })}</td><td>No Code：这个维度必须为空（例：招待费不分项目）。</td></tr></tbody></table>`;
  const sc = DEMO_DIMS.shortcuts.map((c, i) => `<tr><td>快捷维度 ${i + 1}</td><td>${c ? `${dimName(c)} <span class="muted xs">${c}</span> ${dimGlobalTag(c)}` : '<span class="muted">没设：不出这个字段</span>'}</td><td class="xs muted">Shortcut Dimension ${i + 1} Code${i < 2 ? "（= Global Dimension " + (i + 1) + "）" : ""}</td></tr>`).join("");
  $("dimShortcuts").innerHTML = `<table class="spec"><thead><tr><th style="width:96px">总账设置</th><th>维度</th><th>BC 字段</th></tr></thead><tbody>${sc}</tbody></table>`;
  $("dimPostErrs").innerHTML = `<div class="dimerrs">${dAll().map(e => `<div>${icon("alert")}<span>${dimPostErr("采购发票（示例）", e.line, e)}</span></div>`).join("")}</div>`;
  $("dimCombos").innerHTML = `<table class="spec"><thead><tr><th>维度 1</th><th>维度 2</th><th>组合限制</th><th>结果</th></tr></thead><tbody>
    <tr><td>部门</td><td>项目</td><td>受限（Limited）：部门 TAX × 项目 ANGKOR 冻结</td><td class="xs">第 2 行：${dimCheck([{ dim: "DEPARTMENT", val: "TAX" }, { dim: "PROJECT", val: "ANGKOR" }]).find(x => x.kind === "comb").text}</td></tr>
    <tr><td>部门</td><td>项目</td><td>冻结（Blocked）：两个维度不能同时有值</td><td class="xs">维度 部门 和 项目 不能同时使用。</td></tr></tbody></table>`;
  paintIcons($("cDim"));
}
async function dxHead() {
  const s = await dimEdit({ title: "维度", desc: `采购发票（示例）· 表头（${DX.vname}）`, set: DX.hd, sources: DVSRC });
  if (s) dxSetHead(s);
}
async function dxSetHead(nw) {
  const old = DX.hd, ch = [...new Set([...old, ...nw].map(e => e.dim))].filter(c => dimGet(old, c)?.val !== dimGet(nw, c)?.val);
  if (!ch.length) return;
  DX.hd = nw; renderDimDemo();
  if (await dimConfirmLines({ dim: ch[0], from: dimGet(old, ch[0])?.val, to: dimGet(nw, ch[0])?.val, lines: DX.lines.length })) DX.lines.forEach(l => { l.ds = dimDelta(l.ds, old, nw); });
  renderDimDemo();
}
async function dxLine(i) {
  const l = DX.lines[i]; dSel = i; renderDimDemo();
  const s = await dimEdit({ title: "维度", desc: `采购发票（示例）· 第 ${i + 1} 行 · ${l.acc} ${GL[l.acc]}${l.job ? " · 项目 " + l.job : ""}`, set: l.ds, sources: dlsrc(l) });
  if (s) { l.ds = s; renderDimDemo(); }
}
document.addEventListener("click", async e => {
  if (!e.target.closest("#cDim")) return;
  const t = e.target.closest("[data-dxa],[data-dxmore],[data-dimfld],[data-dimcell],[data-dxiss],[data-dxpick],[data-dxopen]"); if (!t) return;
  const d = t.dataset;
  if (d.dxa === "head") return dxHead();
  if (d.dxa === "post") { const es = dAll(); return es.length ? toast(dimPostErr("采购发票（示例）", es[0].line, es[0]), true) : toast("已过账（样张不改数据）"); }
  if (d.dxopen) { if (d.dxopen === "head") return dxHead(); if (d.dxopen === "ro") return dimEdit({ title: "维度", desc: "已过账采购发票 PPI-0007 · 第 1 行 · Dimension Set Entries（页面 479，只读）", set: [{ dim: "DEPARTMENT", val: "BOOKKEEPING", src: null }], readOnly: true }); return dxLine(+d.dxopen); }
  if (d.dxmore != null) return dxLine(+d.dxmore);
  if (d.dxiss) { dSel = +d.dxiss - 1; return renderDimDemo(); }
  if (d.dimfld) { const c = DEMO_DIMS.shortcuts[+d.dimfld - 1], v = await dimLookup(t, { dim: c, cur: dimGet(DX.hd, c)?.val, clear: true });
    if (v !== null) dxSetHead(dimSort([...DX.hd.filter(x => x.dim !== c), ...(v ? [{ dim: c, val: v, src: null }] : [])])); return; }
  if (d.dimcell) { const i = +d.row, l = DX.lines[i], c = DEMO_DIMS.shortcuts[+d.dimcell - 1];
    if (dSel !== i) { dSel = i; renderDimDemo(); }
    const v = await dimLookup(document.querySelector(`#cDim [data-dimcell="${d.dimcell}"][data-row="${i}"]`), { dim: c, cur: dimGet(l.ds, c)?.val, clear: true });
    if (v !== null) { l.ds = dimSort([...l.ds.filter(x => x.dim !== c), ...(v ? [{ dim: c, val: v, src: null }] : [])]); renderDimDemo(); } return; }
  if (d.dxpick != null) { dSel = +d.dxpick; renderDimDemo(); }
});
renderDimDemo(); renderDimStatic();
