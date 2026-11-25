// 报表渲染器：读任何一个报表描述（原型的 type = Report 格式，见 reports/report.schema.json），
// (a) 请求页面（filters）→ (b) 网页预览（我们的表格样式）→ (c) 打印 / 另存为 PDF（Paged.js 分页：A4、每页重复表头、页眉页脚、页码）→ (d) 导出 Excel（ExcelJS：排好版的表 + 平表“数据”）。
// 数据来自 js/datasources.js（模拟后端）。用法：Report.open("reports/xxx.json", { preset })
const PAGEDJS = "https://cdn.jsdelivr.net/npm/pagedjs@0.4.3/dist/paged.polyfill.min.js";
// 打印版在 iframe / 新标签页里，没有 tokens.css：把打印用的颜色从 tokens.css（本页已加载）读出来写进去
const PRINT_TOKENS = ["--print-ink", "--print-ink-2", "--print-ink-3", "--print-ink-4", "--print-rule", "--print-rule-2", "--print-rule-3",
  "--print-head-bg", "--print-group-bg", "--print-desk", "--print-paper", "--print-shadow", "--sp-4"];
const printTokens = () => { const cs = getComputedStyle(document.documentElement); return PRINT_TOKENS.map(n => `${n}: ${cs.getPropertyValue(n).trim()};`).join(" "); };
const EXCELJS = "https://cdn.jsdelivr.net/npm/exceljs@4.4.0/dist/exceljs.min.js";
const Report = (() => {
  const COMPANY = "Mekong Trading", USER = "SOKHA.CHAN";
  // 描述里的页面编号 → 样张里的页面
  const PAGE_MAP = { "sales.invoice": p => `page-document.html?no=${encodeURIComponent(p.no)}`,
    "ar.entries": p => `page-cust-ledger.html?cust=${encodeURIComponent(CUSTOMERS.find(c => c.no === p.customer)?.name || "")}` };
  let D = null, params = {}, result = null, cols = [];
  const esc = s => String(s ?? "").replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
  const GLOBAL = () => ({ company: COMPANY, today: TODAY, user: USER });
  const fill = (t, row = {}) => String(t).replace(/\{([\w.]+)\}/g, (_, k) => k.startsWith("record.") ? (result?.record?.[k.slice(7)] ?? "") : (row[k] ?? GLOBAL()[k] ?? ""));
  const PERIOD = { 本月: ["2026-11-01", "2026-11-30"], 上月: ["2026-10-01", "2026-10-31"], 今年: ["2026-01-01", "2026-12-31"] };
  // ---------- 取数 ----------
  function run(source, extra = {}) {
    const p = { ...params, ...(source.params || {}), ...extra }, ds = DATASOURCES[source.name];
    if (!ds) throw new Error("没有这个数据源：" + source.name);
    return ds(p);
  }
  // ---------- (a) 请求页面 ----------
  function requestPage(preset = {}) {
    const ov = $("rpReq"), f = D.filters;
    const ctl = x => {
      const v = preset[x.key] ?? params[x.key] ?? x.default ?? "";
      if (x.kind === "toggle") return `<label class="tgl"><input type="checkbox" data-rq="${x.key}" ${v ? "checked" : ""}><span></span><em>${esc(x.title)}</em></label>`;
      if (x.kind === "period") { const cur = params._period || v || "本月";
        return `<div class="rqper"><select class="input" data-rq="${x.key}">${[...Object.keys(PERIOD), "全部", "自定义"].map(o => `<option ${o === cur ? "selected" : ""}>${o}</option>`).join("")}</select>
          <span class="rqrange" ${cur === "自定义" ? "" : "hidden"}><input class="input" data-rqf="from" value="${esc(params.from || "")}" placeholder="2026-11-01"> 至 <input class="input" data-rqf="to" value="${esc(params.to || "")}" placeholder="2026-11-30"></span></div>`; }
      if (x.kind === "lookup") { const rows = DATASOURCES[x.lookup.source]().rows;
        return `<select class="input" data-rq="${x.key}"><option value="">${esc(x.placeholder || "全部")}</option>${rows.map(r => `<option value="${esc(r[x.lookup.value])}" ${r[x.lookup.value] === v ? "selected" : ""}>${esc(r[x.lookup.value] === r[x.lookup.label] ? r[x.lookup.label] : r[x.lookup.value] + " " + r[x.lookup.label])}</option>`).join("")}</select>`; }
      if (x.kind === "choice") return `<select class="input" data-rq="${x.key}">${x.options.map(o => `<option value="${esc(o.value)}" ${o.value === v ? "selected" : ""}>${esc(o.label)}</option>`).join("")}</select>`;
      return `<input class="input" data-rq="${x.key}" value="${esc(v)}" placeholder="${esc(x.placeholder || "")}">`;
    };
    const fl = f.filter(x => x.kind !== "toggle"), op = f.filter(x => x.kind === "toggle");
    ov.innerHTML = `<div class="dialog rqdlg" role="dialog" aria-modal="true"><div><h4>${esc(D.title)}</h4><div class="desc">BC 报表 ${D.bcObject?.id ?? ""} ${esc(D.bcName)} · 请求页面</div></div>
      <div class="rqsec"><h6>筛选：客户</h6>${fl.map(x => `<div class="rqrow" title="${esc(x.hint || "")}"><label>${esc(x.title)}</label>${ctl(x)}</div>`).join("")}</div>
      <div class="rqsec"><h6>选项</h6>${op.map(x => `<div class="rqrow opt" title="${esc(x.hint || "")}">${ctl(x)}</div>`).join("")}</div>
      <div class="foot"><button class="btn outline" data-rqa="cancel">取消</button><button class="btn" data-rqa="ok">预览</button></div></div>`;
    ov.hidden = false; paintIcons(ov);
    ov.onchange = e => { const s = e.target.closest("select[data-rq]"); if (s && f.find(x => x.key === s.dataset.rq)?.kind === "period") ov.querySelector(".rqrange").hidden = s.value !== "自定义"; };
    return new Promise(res => { ov.onclick = e => {
      const b = e.target.closest("[data-rqa]"); if (!b && e.target !== ov) return;
      if (b?.dataset.rqa === "ok") {
        const np = {};
        f.forEach(x => { const el = ov.querySelector(`[data-rq="${x.key}"]`); if (!el) return;
          if (x.kind === "toggle") np[x.key] = el.checked;
          else if (x.kind === "period") { np._period = el.value; const r = el.value === "自定义" ? [ov.querySelector('[data-rqf="from"]').value.trim(), ov.querySelector('[data-rqf="to"]').value.trim()] : el.value === "全部" ? ["", ""] : PERIOD[el.value]; np.from = r[0]; np.to = r[1]; }
          else np[x.key] = el.value.trim(); });
        params = np; ov.hidden = true; res(true);
      } else { ov.hidden = true; res(false); }
    }; });
  }
  // ---------- 列和格式 ----------
  const places = (c, row) => c.decimals ?? (c.kind === "amount" ? ((row[c.currency] || "") === "KHR" ? 0 : 2) : c.kind === "money" ? 2 : 0);
  const isNum = c => ["money", "amount", "int", "qty", "rate"].includes(c.kind);
  function cellText(c, row) {
    const v = row[c.key];
    if (v === null || v === undefined || v === "") return c.blankText || "";
    if (isNum(c)) { if (c.blankZero && +v === 0) return ""; const n = c.sign === "negate" ? -v : +v; if (c.kind === "int") return String(n);
      const pl = places(c, row), t = (n < 0 ? "-" : "") + fmt(Math.abs(n), pl);   // 负数写减号（同 BC）
      return pl === 0 && c.kind === "amount" ? t + "\u2007\u2007\u2007" : t; }   // 没有小数的（KHR）补三个数字宽的空格，让小数点对齐
    return String(v);
  }
  function visibleCols(rows) {
    return D.columns.filter(c => c.importance !== "additional" && !(c.hideIfEmpty && rows.every(r => r[c.key] === null || r[c.key] === undefined || r[c.key] === "")))
      .map(c => ({ ...c, title: c.titleFrom && result.record?.[c.titleFrom] ? result.record[c.titleFrom] : c.title }));
  }
  const linkOf = (l, row) => { if (!l) return null; const page = fill(l.page, row), mk = PAGE_MAP[page]; if (!mk) return null; return mk(Object.fromEntries(Object.entries(l.params || {}).map(([k, v]) => [k, fill(v, row)]))); };
  // ---------- (b) 网页预览 ----------
  function tableHtml(rows, forPrint) {
    const rs = D.rowStyle || {}, ic = rs.indentColumn, np = D.print?.newPageBefore, W = forPrint ? D.print?.columnWidths || {} : {};
    const head = `<thead><tr>${cols.map(c => `<th class="${isNum(c) ? "num" : ""}" ${W[c.key] ? `style="width:${W[c.key]}mm"` : ""}>${esc(c.title)}</th>`).join("")}</tr></thead>`;
    const totals = rows.map((r, i) => r.rowType === "total" ? i : -1).filter(i => i >= 0);
    const body = rows.map((r, i) => {
      const cls = [r.rowType || "", rs.bold && r[rs.bold] ? "b" : "", i === totals[0] ? "first" : "", i === totals[totals.length - 1] ? "last" : "",
        forPrint && np && r.rowType === np.rowType && i > 0 && (!np.toggle || params[np.toggle]) ? "pb" : ""].join(" ");
      // 标题、期初、合计这类行：说明列的文字向左右占用空着的文字列（同 BC 版式里客户名称跨几列）
      let span = null;
      if (r.rowType && r.rowType !== "entry" && ic) { const at = cols.findIndex(c => c.key === ic), empty = c => !isNum(c) && (r[c.key] === null || r[c.key] === undefined || r[c.key] === "");
        let a = at, z = at; while (a > 0 && empty(cols[a - 1])) a--; while (z < cols.length - 1 && empty(cols[z + 1])) z++; span = { a, z }; }
      return `<tr class="${cls}" data-i="${i}">${cols.map((c, ci) => {
        if (span && ci >= span.a && ci <= span.z && ci !== span.a) return "";
        if (span && ci === span.a) c = cols.find(x => x.key === ic);
        let t = esc(cellText(c, r)); const href = !forPrint && c.link && (!c.linkIf || r[c.linkIf]) && linkOf(c.link, r);
        if (href) t = `<a class="lk" href="${href}">${t}</a>`;
        if (c.subKey && r[c.subKey]) t += `<span class="sub">${esc(r[c.subKey])}</span>`;
        if (c.key === ic && rs.note && r[rs.note]) t += `<span class="note">${esc(r[rs.note])}</span>`;
        const ind = c.key === ic && rs.indent && r[rs.indent] && !span ? `style="padding-left:${forPrint ? (1.2 + r[rs.indent] * 3) + "mm" : (8 + r[rs.indent] * 14) + "px"}"` : "";
        const cs = span && c.key === ic ? `colspan="${span.z - span.a + 1}"` : "";
        return `<td class="${isNum(c) ? "num" : ""} ${c.kind === "date" ? "dt" : ""} ${c.key === ic ? "lbl" : ""}" ${cs} ${ind}>${t}</td>`; }).join("")}</tr>`;
    }).join("");
    return `<table class="${forPrint ? "pt" : "dl rp"}">${head}<tbody>${body}</tbody></table>`;
  }
  function render() {
    result = run(D.source); cols = visibleCols(result.rows);
    $("rpTitle").textContent = D.title;
    $("rpSub").textContent = [result.record?.period && `期间：${result.record.period}`, result.record?.allLcy].filter(Boolean).join(" · ");
    const hdr = (D.print?.reportHeader || []).map(t => fill(t.text)).filter(s => s.trim() && !/：$/.test(s.trim()));
    $("rpBody").innerHTML = (hdr.length ? `<div class="rphdr">${hdr.map(s => `<div>${esc(s)}</div>`).join("")}</div>` : "")
      + (result.rows.length ? tableHtml(result.rows, false) : `<div class="empty-state"><b>${esc(D.empty)}</b><div class="xs">换个期间或筛选：点“${esc(D.actions?.[0]?.title || "更改筛选")}”</div></div>`);
    $("rpFoot").innerHTML = `<span><b>${result.rows.filter(r => r.rowType === "heading").length}</b> 个客户</span><span>本期净变动（本币） <b>${fmt(result.totals?.netChangeLcy || 0)}</b></span><span>期末余额合计（本币） <b>${fmt(result.totals?.balanceLcy || 0)}</b></span><span class="grow"></span><span class="muted">${esc(D.bcName)}（BC 报表 ${D.bcObject?.id ?? ""}）</span>`;
  }
  // ---------- (c) 打印 / PDF：Paged.js 在 iframe 里分页，用浏览器打印那个分页后的页面 ----------
  function printHtml() {
    const P = D.print || {}, pg = P.page || {}, txt = t => fill(t.text), keep = x => x.trim() && !/：$/.test(x.trim());
    const title = (P.header || []).find(t => t.style === "title"), side = al => (P.header || []).filter(t => t !== title && (t.align || "left") === al).map(txt).filter(keep);
    const rh = (P.reportHeader || []).map(txt).filter(keep), l0 = side("left");
    const left = [...l0.slice(0, 1), ...rh.slice(0, 1), ...l0.slice(1), ...rh.slice(1)];   // 左：期间、客户筛选、“所有金额…”、其它说明
    // 页脚文字 → CSS content（{page} {pages} 换成页码计数器）
    const foot = al => { const t = (P.footer || []).find(f => (f.align || "left") === al); if (!t) return "none";
      const parts = t.text.split(/(\{pages?\})/).map(x => x === "{page}" ? "counter(page)" : x === "{pages}" ? "counter(pages)" : JSON.stringify(fill(x))).filter(x => x !== '""');
      return parts.join(" ") || "none"; };
    return `<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><title>${esc(D.title)}</title>
<style>
:root { ${printTokens()} }
@page { size: ${pg.size || "A4"} ${pg.orientation || "portrait"}; margin: ${pg.margins || "15mm"};
  @top-left { content: element(rt); vertical-align: bottom; padding-bottom: 3mm; }
  @bottom-left { content: ${foot("left")}; } @bottom-center { content: ${foot("center")}; } @bottom-right { content: ${foot("right")}; } }
@page :first { @top-left { content: none; } }
.pagedjs_margin-bottom-left, .pagedjs_margin-bottom-center, .pagedjs_margin-bottom-right { font: 8pt system-ui, "Segoe UI", "Microsoft YaHei", sans-serif; color: var(--print-ink-4); }
html { font: 9pt/1.35 system-ui, "Segoe UI", "Microsoft YaHei", "PingFang SC", "Noto Sans SC", sans-serif; color: var(--print-ink); font-variant-numeric: tabular-nums; }
body { margin: 0; }
.rhd { padding-bottom: 3mm; margin-bottom: 4mm; border-bottom: .5pt solid var(--print-rule-2); }
.rhd h1 { font-size: 14pt; font-weight: 600; margin: 0 0 2mm; letter-spacing: .01em; }
.rt { position: running(rt); font: 8pt system-ui, "Segoe UI", "Microsoft YaHei", sans-serif; color: var(--print-ink-4); }   /* 第 2 页起的页眉：报表名 · 期间 */
.facts { display: grid; grid-template-columns: 1fr auto; column-gap: 12mm; color: var(--print-ink-3); font-size: 8.5pt; line-height: 1.55; }
.facts .r { text-align: right; }
table.pt { width: 100%; border-collapse: collapse; table-layout: fixed; }
.pt th { font-size: 8pt; font-weight: 500; color: var(--print-ink-2); background: var(--print-head-bg); text-align: left; padding: 1.5mm 1.2mm; border-bottom: .5pt solid var(--print-rule);
  white-space: nowrap; overflow: hidden; text-overflow: ellipsis; letter-spacing: .03em; }
.pt th.num { text-align: right; }
.pt td { padding: 1.05mm 1.2mm; vertical-align: top; border-bottom: .25pt solid var(--print-rule-3); }
.pt .num { text-align: right; white-space: nowrap; } .pt .dt { white-space: nowrap; }
.pt .sub { display: block; color: var(--print-ink-4); font-size: 7.5pt; line-height: 1.2; }
.pt .note { color: var(--print-ink-4); font-weight: 400; margin-left: 2.5mm; font-size: 8pt; }
.pt tr.heading td { background: var(--print-group-bg); font-weight: 600; border-bottom: 0; border-top: 2.5mm solid var(--print-paper); padding-top: 1.4mm; padding-bottom: 1.4mm; }
.pt tbody tr.heading:first-child td { border-top: 0; }
.pt tr.opening td { color: var(--print-ink-3); } .pt tr.opening td.lbl { font-style: italic; }
.pt tr.closing td { font-weight: 600; border-top: .5pt solid var(--print-ink-4); border-bottom: 0; }
.pt tr.total td { font-weight: 600; border-bottom: 0; }
.pt tr.total.first td { border-top: 1pt solid var(--print-ink); padding-top: 1.8mm; }
.pt tr.total.last td { border-bottom: 2.4pt double var(--print-ink); }
.pt tr.pb { break-before: page; } .pt tr.closing, .pt tr.opening { break-before: avoid; } .pt tr.heading { break-after: avoid; } .pt tr { break-inside: avoid; }
.pagedjs_area { height: calc(100% - 7mm) !important; }
@media screen { body { background: var(--print-desk); } .pagedjs_pages { padding: var(--sp-4) 0; } .pagedjs_page { background: var(--print-paper); margin: 0 auto var(--sp-4); box-shadow: var(--print-shadow); } }
</style>
<script>window.PagedConfig = { auto: true, after: f => parent.postMessage({ paged: f.total }, "*") };</script>
<script src="${PAGEDJS}"></script>
<script>
// 每页重复表头：被分到下一页的表格补上原来的 thead（Paged.js 不自动重复）；上面给 .pagedjs_area 预留了表头的高度
class RepeatTableHeader extends Paged.Handler {
  afterPageLayout(pageEl, page, breakToken, chunker) {
    pageEl.querySelectorAll("table[data-split-from]").forEach(t => { if (t.querySelector("thead")) return;
      const src = chunker.source.querySelector("[data-ref='" + t.dataset.ref + "']"), h = src && src.querySelector("thead"); if (h) t.insertBefore(h.cloneNode(true), t.firstChild); });
  }
}
Paged.registerHandlers(RepeatTableHeader);
</script></head><body>
<div class="rt">${esc(title ? fill(title.text) : D.title)}${result.record?.period ? "  ·  期间：" + esc(result.record.period) : ""}</div>
<div class="rhd"><h1>${esc(title ? fill(title.text) : D.title)}</h1>
  <div class="facts"><div>${left.map(x => `<div>${esc(x)}</div>`).join("")}</div><div class="r">${side("right").map(x => `<div>${esc(x)}</div>`).join("")}</div></div></div>
${tableHtml(result.rows, true)}
</body></html>`;
  }
  function printPreview() {
    const ov = $("rpPrint");
    ov.innerHTML = `<div class="ppbar"><b>打印预览</b><span class="muted" id="ppInfo">正在分页…</span><span class="grow"></span>
      <button class="btn outline" data-pp="tab">在新标签页打开打印版</button><button class="btn" data-pp="print" disabled>${icon("printer")}打印 / 另存为 PDF</button><button class="btn outline" data-pp="close">关闭</button></div><iframe id="ppFrame" title="打印预览"></iframe>`;
    ov.hidden = false; paintIcons(ov);
    const fr = $("ppFrame"), html = printHtml(); fr.srcdoc = html;
    const onMsg = e => { if (e.source !== fr.contentWindow || !e.data?.paged) return; $("ppInfo").textContent = `A4 · 共 ${e.data.paged} 页`; ov.querySelector('[data-pp="print"]').disabled = false; removeEventListener("message", onMsg); };
    addEventListener("message", onMsg);
    ov.onclick = e => { const b = e.target.closest("[data-pp]"); if (!b) return; if (b.dataset.pp === "close") { ov.hidden = true; ov.innerHTML = ""; }
      else if (b.dataset.pp === "tab") window.open(URL.createObjectURL(new Blob([html], { type: "text/html" })), "_blank");   // iframe 里打印不稳时用：打印版在自己的标签页里分页，再 Ctrl+P
      else fr.contentWindow.print(); };
  }
  // ---------- (d) Excel：ExcelJS 生成真的 .xlsx ----------
  let xlLoading = null;
  const loadExcelJS = () => window.ExcelJS ? Promise.resolve() : (xlLoading ||= new Promise((ok, no) => { const s = document.createElement("script"); s.src = EXCELJS; s.onload = ok; s.onerror = () => no(new Error("ExcelJS 没加载上")); document.head.appendChild(s); }));
  const xlDate = v => { const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(v || ""); return m ? new Date(Date.UTC(+m[1], +m[2] - 1, +m[3])) : null; };
  const numFmt = (c, row) => c.kind === "int" ? "0" : places(c, row) ? "#,##0.00;-#,##0.00" : "#,##0;-#,##0";
  function putCell(cell, c, row) {
    const v = row[c.key];
    if (v === null || v === undefined || v === "") return;
    if (c.kind === "date") { const d = xlDate(v); if (d) { cell.value = d; cell.numFmt = "yyyy-mm-dd"; } else cell.value = v; return; }
    if (isNum(c)) { if (c.blankZero && +v === 0) return; cell.value = c.sign === "negate" ? -v : +v; cell.numFmt = numFmt(c, row); return; }
    cell.value = String(v);
  }
  async function buildWorkbook() {
    await loadExcelJS();
    const wb = new ExcelJS.Workbook(); wb.creator = "Ledgerline"; wb.created = new Date();
    // 排好版的表：标题、期间、表头，然后和屏幕一样的行（加粗、缩进）
    const ws = wb.addWorksheet((D.excel?.sheetName || D.title).slice(0, 31), { views: [{ state: "frozen", ySplit: 4 }], pageSetup: { paperSize: 9, orientation: D.print?.page?.orientation || "portrait", fitToPage: true, fitToWidth: 1, fitToHeight: 0 } });
    ws.addRow([D.title]).font = { bold: true, size: 14 };
    ws.addRow([[result.record?.period && `期间：${result.record.period}`, result.record?.allLcy, COMPANY].filter(Boolean).join("    ")]);
    ws.addRow([]);
    const hr = ws.addRow(cols.map(c => c.title)); hr.font = { bold: true }; hr.eachCell(c => { c.border = { bottom: { style: "thin" } }; });
    cols.forEach((c, i) => { if (isNum(c)) hr.getCell(i + 1).alignment = { horizontal: "right" }; ws.getColumn(i + 1).width = Math.max(8, Math.round((D.print?.columnWidths?.[c.key] || 18) / 1.6)); });
    const rs = D.rowStyle || {};
    result.rows.forEach(r => {
      const row = ws.addRow([]); cols.forEach((c, i) => { const cell = row.getCell(i + 1); putCell(cell, c, r);
        if (c.key === rs.indentColumn && r[rs.indent]) cell.alignment = { indent: r[rs.indent] };
        if (c.subKey && r[c.subKey]) cell.value = `${cell.value ?? ""} / ${r[c.subKey]}`; });
      if (rs.bold && r[rs.bold]) row.font = { bold: true };
      if (r.rowType === "closing" || r.rowType === "total") row.eachCell({ includeEmpty: true }, c => { c.border = { top: { style: "thin" } }; });
    });
    // 平表：一行一条，数字是数字、日期是日期；表头加自动筛选，给数据透视表用
    const X = D.excel?.data;
    if (X) {
      const flat = run(X.source || D.source).rows, wd = wb.addWorksheet(X.sheetName, { views: [{ state: "frozen", ySplit: 1 }] });
      wd.columns = X.columns.map(c => ({ header: c.title, key: c.key, width: c.kind === "text" ? 24 : c.kind === "date" ? 12 : 14 }));
      wd.getRow(1).font = { bold: true };
      flat.forEach(r => { const row = wd.addRow([]); X.columns.forEach((c, i) => putCell(row.getCell(i + 1), { ...c, blankZero: false }, r)); });
      wd.autoFilter = { from: { row: 1, column: 1 }, to: { row: 1, column: X.columns.length } };
    }
    return wb;
  }
  async function exportExcel() {
    try {
      const wb = await buildWorkbook(), buf = await wb.xlsx.writeBuffer();
      window.__lastXlsx = buf;   // 样张里检查文件用
      const a = document.createElement("a"); a.href = URL.createObjectURL(new Blob([buf], { type: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" }));
      a.download = `${D.title}${params.from ? " " + params.from + "_" + params.to : ""}.xlsx`; document.body.appendChild(a); a.click(); a.remove();
      toast(`已导出 ${a.download}（两个工作表：${D.excel?.sheetName || D.title}、${D.excel?.data?.sheetName || ""}）`);
    } catch (e) { toast("导出失败：" + e.message, true); }
  }
  // ---------- 入口 ----------
  async function open(url, opts = {}) {
    try { D = await (await fetch(url, { cache: "no-cache" })).json(); }
    catch (_) { $("rpBody").innerHTML = `<div class="empty-state"><b>读不到报表描述 ${esc(url)}</b><div class="xs">要用本地网页服务器打开（例如 python -m http.server），直接双击打开文件时浏览器不让读 JSON。</div></div>`; return; }
    document.title = D.title + " · Ledgerline";
    $("rpActs").innerHTML = (D.actions || []).map((a, i) => `<button class="btn ${i === 0 ? "outline" : "outline"}" data-rpa="${a.key}" title="${esc(a.bcName || "")}">${a.key === "print" ? icon("printer") : a.key === "sendExcel" ? icon("download") : icon("sliders")}${esc(a.title)}</button>`).join("");
    paintIcons($("rpActs"));
    $("rpActs").onclick = async e => { const b = e.target.closest("[data-rpa]"); if (!b) return;
      if (b.dataset.rpa === "requestPage") { if (await requestPage()) render(); }
      else if (b.dataset.rpa === "print") printPreview(); else if (b.dataset.rpa === "sendExcel") exportExcel(); };
    $("rpBody").ondblclick = e => { const tr = e.target.closest("tr[data-i]"); if (!tr || !D.open) return; const r = result.rows[+tr.dataset.i]; if (D.open.if && !r[D.open.if]) return; const href = linkOf(D.open, r); if (href) location.href = href; };
    D.filters.forEach(f => { if (f.kind === "period") { params._period = f.default || "本月"; [params.from, params.to] = PERIOD[params._period] || ["", ""]; } else if (f.kind === "toggle") params[f.key] = !!f.default; });
    if (await requestPage(opts.preset || {})) render();
    else { result = { rows: [], record: {} }; $("rpBody").innerHTML = `<div class="empty-state"><b>还没有设置筛选和选项</b><div class="xs">点“${esc(D.actions?.[0]?.title || "更改筛选")}”</div></div>`; }
  }
  return { open, buildWorkbook, get desc() { return D; }, get result() { return result; } };
})();
