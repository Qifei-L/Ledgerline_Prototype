// 预览过账 = BC Posting Preview（G/L Posting Preview，页面 115）：右侧信息栏是这次过账会写的表和分录数（Related Entries / No. of Entries），
// 点一张表看它的分录；客户 / 供应商分类账分录点一行 → 看它的明细分录。数据就是后台预览接口返回的 effects（每个分类账一组）。
// BC 的预览页没有“过账”按钮；这里放了来源单据的“过账”（同一个操作，不带 preview），过账后回到来源页。
// ?src=rc 收款日记账 · py 付款日记账 · pi 采购发票（&no=PI-0008 / PI-0009 / PI-0010）
const q = new URLSearchParams(location.search), SRC = q.get("src") || "pi", PNO = q.get("no") || "PI-0008";
const D = "2026-12-08";
const g = (no, acc, desc, dr, cr, dt = "付款") => ({ date: D, dt, no, acc, desc, dr, cr });
const SC = {
  rc: { title: "收款日记账 · 默认批", back: "page-cash-journal.html", nav: "现金管理/收款日记账", srcLabel: "收款日记账",
    gl: [g("RC-0008", "1002", "收款 PSI-0004、PSI-0008（支票 ACL-30087）", 1264.5, 0), g("RC-0008", "1122", "收款 PSI-0004、PSI-0008（支票 ACL-30087）", 0, 1265), g("RC-0008", "660306", "付款容差", 0.5, 0),
         g("RC-0009", "1002", "收款 PSI-0007", 1320, 0), g("RC-0009", "1122", "收款 PSI-0007", 0, 1320)],
    cle: [{ e: 11, no: "RC-0008", dt: "付款", party: "C00140", desc: "收款 PSI-0004、PSI-0008", amt: -1264.5, rem: 0, due: D, open: false },
          { e: 12, no: "RC-0009", dt: "付款", party: "C00170", desc: "收款 PSI-0007", amt: -1320, rem: 0, due: D, open: false }],
    cleCh: [{ e: 4, no: "PSI-0004", dt: "发票", party: "C00140", desc: "2026 年 11 月记账服务", amt: 880, rem: 0, due: "2026-12-05", open: false },
            { e: 8, no: "PSI-0008", dt: "发票", party: "C00140", desc: "税务登记信息变更", amt: 385, rem: 0, due: "2026-12-24", open: false },
            { e: 7, no: "PSI-0007", dt: "发票", party: "C00170", desc: "常年顾问：2026 年 11 月", amt: 1320, rem: 0, due: "2026-12-05", open: false }],
    dtl: [{ e: 31, typ: "初始分录", no: "RC-0008", party: "C00140", amt: -1264.5, le: 11 }, { e: 32, typ: "付款容差", no: "RC-0008", party: "C00140", amt: -0.5, le: 11 },
          { e: 33, typ: "核销", no: "RC-0008", party: "C00140", amt: 1265, le: 11 }, { e: 34, typ: "核销", no: "RC-0008", party: "C00140", amt: -880, le: 4 },
          { e: 35, typ: "核销", no: "RC-0008", party: "C00140", amt: -385, le: 8 }, { e: 36, typ: "初始分录", no: "RC-0009", party: "C00170", amt: -1320, le: 12 },
          { e: 37, typ: "核销", no: "RC-0009", party: "C00170", amt: 1320, le: 12 }, { e: 38, typ: "核销", no: "RC-0009", party: "C00170", amt: -1320, le: 7 }],
    bank: [{ e: 20, no: "RC-0008", desc: "收款 PSI-0004、PSI-0008（支票 ACL-30087）", amt: 1264.5 }, { e: 21, no: "RC-0009", desc: "收款 PSI-0007", amt: 1320 }] },
  py: { title: "付款日记账 · 默认批", back: "page-cash-journal.html?j=payment", nav: "现金管理/付款日记账", srcLabel: "付款日记账",
    gl: [g("PY-0006", "2202", "文具 PPI-0007", 495, 0), g("PY-0006", "660304", "付款折扣 PPI-0007", 0, 9.9), g("PY-0006", "1002", "文具 PPI-0007", 0, 485.1),
      ...[["222103", "缴 2026 年 11 月增值税", 752.5], ["222121", "缴 11 月预扣税（居民）", 335], ["222122", "缴 11 月预扣税（非居民）", 84], ["222107", "缴 11 月工资薪金税", 305], ["222106", "缴 11 月预缴利润税（1%）", 149.26]]
        .flatMap(([a, d, v]) => [g("PY-0007", a, d, v, 0), g("PY-0007", "1002", d, 0, v)]), g("PY-0008", "224103", "缴 11 月 NSSF", 109.1, 0), g("PY-0008", "1002", "缴 11 月 NSSF", 0, 109.1)],
    vle: [{ e: 8, no: "PY-0006", dt: "付款", party: "V00110", desc: "文具 PPI-0007", amt: 485.1, rem: 0, due: D, open: false }],
    vleCh: [{ e: 7, no: "PPI-0007", dt: "发票", party: "V00110", desc: "文具、打印纸、档案柜", amt: -495, rem: 0, due: "2027-01-02", open: false }],
    vdtl: [{ e: 21, typ: "初始分录", no: "PY-0006", party: "V00110", amt: 485.1, le: 8 }, { e: 22, typ: "付款折扣", no: "PY-0006", party: "V00110", amt: 9.9, le: 8 },
           { e: 23, typ: "核销", no: "PY-0006", party: "V00110", amt: -495, le: 8 }, { e: 24, typ: "核销", no: "PY-0006", party: "V00110", amt: 495, le: 7 }],
    bank: [["PY-0006", "文具 PPI-0007", -485.1], ["PY-0007", "缴 2026 年 11 月增值税", -752.5], ["PY-0007", "缴 11 月预扣税（居民）", -335], ["PY-0007", "缴 11 月预扣税（非居民）", -84],
           ["PY-0007", "缴 11 月工资薪金税", -305], ["PY-0007", "缴 11 月预缴利润税（1%）", -149.26], ["PY-0008", "缴 11 月 NSSF", -109.1]].map(([no, desc, amt], i) => ({ e: 20 + i, no, desc, amt })) },
};
const PIX = {   // 采购发票（与 js/page-purch-invoice.js 的样张一致）
  "PI-0008": { vend: "V00160", desc: "BCIT-2026-1255", gl: [["660204", 690, 0], ["222102", 69, 0], ["222104", 0, 69], ["222122", 0, 96.6], ["2202", 0, 593.4]],
    vat: [{ typ: "采购", calc: "反向征收增值税", bus: "境外", prod: "VAT10", base: 690, amt: 69 }], wht: [{ bus: "非居民", prod: "服务", pct: 14, base: 690, amt: 96.6, acc: "222122" }], vamt: -593.4, due: "2027-01-07" },
  "PI-0009": { vend: "V00140", desc: "RENT-2026-12", gl: [["660202", 2000, 0], ["222121", 0, 200], ["2202", 0, 1800]],
    vat: [{ typ: "采购", calc: "一般增值税", bus: "个人", prod: "VAT10", base: 2000, amt: 0 }], wht: [{ bus: "居民个人", prod: "租金", pct: 10, base: 2000, amt: 200, acc: "222121" }], vamt: -1800, due: "2026-12-08" },
  "PI-0010": { vend: "V00120", desc: "EDC-2026-12-05118", gl: [["660207", 360, 0], ["222102", 36, 0], ["2202", 0, 396]],
    vat: [{ typ: "采购", calc: "一般增值税", bus: "国内", prod: "VAT10", base: 360, amt: 36 }], wht: [], vamt: -396, due: "2026-12-08" },
};
if (SRC === "pi") {
  const x = PIX[PNO] || PIX["PI-0008"], doc = "PPI-0008";
  SC.pi = { title: `采购发票 ${PNO}（过账后编号 ${doc}）`, back: `page-purch-invoice.html?no=${PNO}`, nav: "采购/采购发票", srcLabel: `采购发票 › ${PNO}`,
    gl: x.gl.map(([a, dr, cr]) => g(doc, a, `${VENDS[x.vend].name.split("（")[0]} ${x.desc}`, dr, cr, "发票")),
    vle: [{ e: 9, no: doc, dt: "发票", party: x.vend, desc: x.desc, amt: x.vamt, rem: x.vamt, due: x.due, open: true }],
    vdtl: [{ e: 25, typ: "初始分录", no: doc, party: x.vend, amt: x.vamt, le: 9 }],
    vat: x.vat.map((v, i) => ({ e: 40 + i, no: doc, ...v })), wht: x.wht.map((w, i) => ({ e: 12 + i, no: doc, ...w })) };
}
const S = SC[SRC] || SC.pi;
document.querySelector(".frame").dataset.nav = S.nav;
const [nm, np] = S.nav.split("/"); document.querySelector(".subnav .sh .t").textContent = nm; document.querySelector(".subnav .groups").innerHTML = navGroupsHtml(nm, S.nav);
document.querySelector(".app-bar .mods").innerHTML = navModsHtml(nm);
const party = p => (CUSTS[p] || VENDS[p] || {}).name || p;
const sumOf = (a, f) => a.reduce((s, x) => s + f(x), 0);
const TD = (t, en, k, num, w, f) => ({ t, en, k, num, w, fmt: f });
// 每张表：BC 表名（中文 + 英文）、BC 表号、列
const TABLES = [
  { k: "gl", t: "总账分录", en: "G/L Entry", id: 17, cols: [TD("过账日期", "Posting Date", "date", 0, 94), TD("单据类型", "Document Type", "dt", 0, 64), TD("单据编号", "Document No.", "no", 0, 78),
      TD("科目编号", "G/L Account No.", "acc", 0, 66), TD("科目名称", "G/L Account Name", null, 0, 0, r => GL[r.acc]), TD("说明", "Description", "desc", 0, 0),
      TD("借方金额", "Debit Amount", null, 1, 88, r => r.dr ? fmt(r.dr) : ""), TD("贷方金额", "Credit Amount", null, 1, 88, r => r.cr ? fmt(r.cr) : "")] },
  { k: "cle", t: "客户分类账分录", en: "Cust. Ledger Entry", id: 21, drill: "dtl", cols: cvCols("客户编号", "Customer No.") },
  { k: "cleCh", t: "客户分类账分录（核销后结清）", en: "Cust. Ledger Entry（被核销改动的已有分录）", id: 21, ours: 1, drill: "dtl", cols: cvCols("客户编号", "Customer No.") },
  { k: "dtl", t: "客户明细分录", en: "Detailed Cust. Ledg. Entry", id: 379, cols: dtlCols("客户编号", "Cust. Ledger Entry No.") },
  { k: "vle", t: "供应商分类账分录", en: "Vendor Ledger Entry", id: 25, drill: "vdtl", cols: cvCols("供应商编号", "Vendor No.") },
  { k: "vleCh", t: "供应商分类账分录（核销后结清）", en: "Vendor Ledger Entry（被核销改动的已有分录）", id: 25, ours: 1, drill: "vdtl", cols: cvCols("供应商编号", "Vendor No.") },
  { k: "vdtl", t: "供应商明细分录", en: "Detailed Vendor Ledg. Entry", id: 380, cols: dtlCols("供应商编号", "Vendor Ledger Entry No.") },
  { k: "vat", t: "增值税分录", en: "VAT Entry", id: 254, cols: [TD("过账日期", "Posting Date", null, 0, 94, () => D), TD("单据编号", "Document No.", "no", 0, 78), TD("类型", "Type", "typ", 0, 50),
      TD("增值税计算类型", "VAT Calculation Type", "calc", 0, 120), TD("业务组", "VAT Bus. Posting Group", "bus", 0, 60), TD("产品组", "VAT Prod. Posting Group", "prod", 0, 60),
      TD("基数", "Base", null, 1, 90, r => fmt(r.base)), TD("金额", "Amount", null, 1, 90, r => fmt(r.amt))] },
  { k: "wht", t: "预扣税分录", en: "WHT Entry（KH 本地化）", id: 50110, cols: [TD("单据编号", "Document No.", "no", 0, 78), TD("业务组", "WHT Business Posting Group", "bus", 0, 76), TD("产品组", "WHT Product Posting Group", "prod", 0, 64),
      TD("%", "WHT %", null, 1, 44, r => r.pct), TD("基数", "Base", null, 1, 90, r => fmt(r.base)), TD("金额", "Amount", null, 1, 90, r => fmt(r.amt)), TD("科目", "Payable Account", null, 0, 0, r => glName(r.acc))] },
  { k: "bank", t: "银行账户分类账分录", en: "Bank Account Ledger Entry", id: 271, cols: [TD("过账日期", "Posting Date", null, 0, 94, () => D), TD("单据编号", "Document No.", "no", 0, 78),
      TD("银行账户", "Bank Account No.", null, 0, 76, () => "ABA Bank"), TD("说明", "Description", "desc", 0, 0), TD("金额", "Amount", null, 1, 96, r => fmt(r.amt)), TD("未结", "Open", null, 0, 50, () => "是")] },
  { k: "item", t: "物品分类账分录", en: "Item Ledger Entry", id: 32 }, { k: "value", t: "价值分录", en: "Value Entry", id: 5802 },
];
function cvCols(pt, pen) { return [TD("过账日期", "Posting Date", null, 0, 94, r => r.date || D), TD("单据类型", "Document Type", "dt", 0, 60), TD("单据编号", "Document No.", "no", 0, 78),
  TD(pt, pen, null, 0, 0, r => `${r.party} ${party(r.party)}`), TD("说明", "Description", "desc", 0, 0), TD("金额", "Amount", null, 1, 88, r => fmt(r.amt)),
  TD("剩余金额", "Remaining Amount", null, 1, 88, r => fmt(r.rem)), TD("到期日", "Due Date", "due", 0, 94), TD("未结", "Open", null, 0, 44, r => r.open ? "是" : "否")]; }
function dtlCols(pt, len) { return [TD("过账日期", "Posting Date", null, 0, 94, () => D), TD("分录类型", "Entry Type", "typ", 0, 76), TD("单据编号", "Document No.", "no", 0, 78),
  TD(pt, pt.includes("客户") ? "Customer No." : "Vendor No.", null, 0, 0, r => `${r.party} ${party(r.party)}`), TD("金额", "Amount", null, 1, 90, r => fmt(r.amt)), TD("分类账分录号", len, "le", 1, 96)]; }
let cur = "gl", filt = null;
function render() {
  $("ppCrumbs").innerHTML = `<a class="lk" href="${S.back}">${S.srcLabel}</a><span class="sep">›</span><span class="here">预览过账</span>`;
  $("ppSrc").textContent = `${S.title} · 过账日期 ${D}`;
  $("ppActs").innerHTML = `<a class="btn outline" href="${S.back}">返回</a><button class="btn outline" data-a="xl" title="Export to Excel"><i data-i="download"></i>导出</button><button class="btn" data-a="post" title="Post（来源单据的过账，不是预览）"><i data-i="check"></i>过账</button>`;
  const have = TABLES.filter(t => (S[t.k] || []).length), none = TABLES.filter(t => !(S[t.k] || []).length && !t.ours);
  $("ppTbls").innerHTML = `<div class="th"><span title="Table Name">相关分录</span><span title="No. of Entries">分录数</span></div>` + have.map(t => `<button data-t="${t.k}" class="${t.k === cur ? "on" : ""}" title="${t.en}（表 ${t.id}）">${t.t}${t.ours ? ' <span class="c">我们加的</span>' : ""}<span class="n">${S[t.k].length}</span></button>`).join("");
  $("ppNone").textContent = `这次过账不写：${none.map(t => t.t).join("、")}。`;
  const T = TABLES.find(t => t.k === cur);
  let rows = S[cur]; if (filt && T.k.endsWith("dtl")) rows = rows.filter(r => r.le === filt);
  let foot = "", bal = "";
  if (cur === "gl") {
    const dr = sumOf(rows, r => r.dr), cr = sumOf(rows, r => r.cr), ok = Math.abs(dr - cr) < 0.005;
    foot = `<td colspan="6">合计</td><td class="num">${fmt(dr)}</td><td class="num">${fmt(cr)}</td>`;
    bal = `<span class="balok ${ok ? "" : "bad"}">${icon(ok ? "ok" : "alert")}${ok ? "借贷平衡" : "借贷不平"}</span>`;
  } else if (cur === "bank") foot = `<td colspan="4">合计</td><td class="num">${fmt(sumOf(rows, r => r.amt))}</td><td></td>`;
  else if (cur.endsWith("dtl")) foot = `<td colspan="4">合计</td><td class="num">${fmt(sumOf(rows, r => r.amt))}</td><td></td>`;
  $("ppDet").innerHTML = `<h3 title="${T.en}（表 ${T.id}）">${T.t}<small>${T.en} · ${rows.length} 条</small>${bal}${filt && T.k.endsWith("dtl") ? `<span class="chip set"><span class="cl">分类账分录号：</span><span class="cv">${filt}</span><span class="x" data-unf>${icon("x")}</span></span>` : ""}</h3>`
    + ltab(T.cols, rows, { rn: true, foot, attr: r => T.drill ? `data-drill="${r.e}" title="点开看它的明细分录"` : "" })
    + (T.drill ? `<p class="xs muted" style="margin:var(--sp-1_5) var(--sp-0_5)">点一行看它的${T.k.startsWith("c") ? "客户" : "供应商"}明细分录（初始分录、核销、付款折扣、付款容差、汇兑损益）。</p>` : "");
  paintIcons();
}
document.addEventListener("click", e => {
  const t = e.target.closest("[data-t]"); if (t) { cur = t.dataset.t; filt = null; render(); return; }
  const d = e.target.closest("[data-drill]"); if (d) { const T = TABLES.find(x => x.k === cur); filt = +d.dataset.drill; cur = T.drill; render(); return; }
  if (e.target.closest("[data-unf]")) { filt = null; render(); return; }
  const a = e.target.closest("[data-a]"); if (!a) return;
  if (a.dataset.a === "post") toast(`已过账（${S.title}）· 样张不改数据`); else toast("导出 Excel：每张表一个工作表（样张不做事）");
});
$("ppNote").innerHTML = `<b>设计说明 · 后台要什么</b>（只在设计稿里）<ul>
  <li>数据 = 预览接口：<code>POST /api/v1/books/{book}/pages/{page}/actions/PreviewPosting</code>（= 过账操作加 <code>?preview=true</code>）返回的 <code>effects</code>：<code>gl</code>（带科目名称）、<code>total_debit / total_credit</code>、<code>cust_ledger_entries</code>、<code>detailed_cust_entries</code>、<code>vendor_ledger_entries</code>、<code>detailed_vendor_entries</code>、<code>vat_entries</code>、<code>wht_entries</code>、<code>bank_entries</code>、<code>item_ledger_entries</code>、<code>value_entries</code>，以及 <code>*_changed</code>（被核销改动的已有分录）。右侧信息栏的表 = 非空的那几组；表名和列名要从表注册表（<code>/ui/tables/{table}</code>）拿 caption。</li>
  <li>BC 的预览只列新写的分录；“核销后结清”这两组来自 <code>*_changed</code>，是我们加的（让会计看到哪几张发票被结清）。待定：要不要留。</li>
  <li>失败的预览：后台回 422 <code>errors</code>（全部问题一次给）→ 这一页不出表，只列问题，点一条回到来源页那一格。</li>
  <li>“过账”= 同一个动作不带 preview；BC 的预览页没有这个按钮（BC 要关掉预览再点过账）。待定。</li></ul>`;
// 右侧信息栏可以收起（同采购发票的信息栏按钮）；每页记住开 / 收（同日记账页的做法）
try { if (localStorage.getItem("ll.fb.posting-preview") === "closed") setFb($("ppFb"), false); } catch (_) {}
$("ppFb").querySelector("[data-fbtoggle]").addEventListener("click", () => { try { localStorage.setItem("ll.fb.posting-preview", $("ppFb").classList.contains("closed") ? "closed" : "open"); } catch (_) {} });
render();
