// 费用录入 = BC 采购发票（Purchase Invoice，页面 51；行 = Purchase Invoice Subform，页面 55），行类型“总账科目”（G/L Account）。
// 增值税：行的 VAT Prod. Posting Group × 供应商的 VAT Bus. Posting Group → 增值税过账设置（KH：国内 × VAT10 = 10 %；境外 × VAT10 = 反向征收 10 %；个人 × VAT10 = 0 %）。
// 预扣税：行的 WHT Product Posting Group × 供应商的 WHT Business Posting Group → 预扣税过账设置（KH 本地化，BC 亚太版的 WHT 同理）；开票时计提，供应商分录是扣税后的净额（演示账套的做法：付款付净额）。
// 三张样张：?no=PI-0008（境外 IT：反向征收 + 预扣 14 %）、PI-0009（个人房东：没有增值税，预扣 10 %）、PI-0010（EDC 水电：增值税 10 %，不预扣）。
const PIS = {
  "PI-0008": { vend: "V00160", ext: "BCIT-2026-1255", date: "2026-12-08", docDate: "2026-12-06", due: "2027-01-07", pmeth: "银行转账", dim: "记账",
    lines: [{ acc: "660204", desc: "2026 年 12 月云会计软件及 IT 支持", qty: 1, cost: 600, vat: "VAT10", wht: "服务", dept: "记账" },
            { acc: "660204", desc: "新增用户许可 3 个（12 月）", qty: 3, cost: 30, vat: "VAT10", wht: "服务", dept: "审计" }] },
  "PI-0009": { vend: "V00140", ext: "RENT-2026-12", date: "2026-12-08", docDate: "2026-12-01", due: "2026-12-08", pmeth: "银行转账", dim: "",
    lines: [{ acc: "660202", desc: "2026 年 12 月办公室租金（BKK1）", qty: 1, cost: 2000, vat: "VAT10", wht: "租金", dept: "" }] },
  "PI-0010": { vend: "V00120", ext: "EDC-2026-12-05118", date: "2026-12-08", docDate: "2026-12-05", due: "2026-12-08", pmeth: "银行转账", dim: "",
    lines: [{ acc: "660207", desc: "2026 年 11—12 月电费", qty: 1, cost: 318, vat: "VAT10", wht: "", dept: "" },
            { acc: "660207", desc: "2026 年 11—12 月水费", qty: 1, cost: 42, vat: "VAT10", wht: "", dept: "" }] },
};
const NO = PIS[new URLSearchParams(location.search).get("no")] ? new URLSearchParams(location.search).get("no") : "PI-0008", P = PIS[NO], V = VENDS[P.vend];
const vatPct = () => V.vatBus === "个人" ? 0 : 10, reverse = V.vatBus === "境外";
const whtPct = l => l.wht && V.whtBus ? (WHT_PCT[`${V.whtBus}|${l.wht}`] ?? 0) : 0;
const amt = l => l.qty * l.cost;
const sum = f => P.lines.reduce((s, l) => s + f(l), 0);
const r2 = n => Math.round(n * 100) / 100;
const base = sum(amt), vat = reverse ? 0 : r2(base * vatPct() / 100), rcVat = reverse ? r2(base * 0.1) : 0, wht = r2(sum(l => amt(l) * whtPct(l) / 100));
const gross = base + vat, payable = r2(gross - wht);
let lineSel = 0, more = {};
const fld = (label, en, v, opt = {}) => `<div class="dfield" title="${en}"><label>${label}${opt.req ? '<span class="req">*</span>' : ""}</label>${opt.ro ? `<div class="ro ${opt.num ? "num" : ""}">${v}</div>` : opt.pick ? `<button class="field-btn"><span class="v">${v}</span>${icon("down")}</button>` : `<input class="input" value="${v}">`}</div>`;
function render() {
  $("piCrumb").textContent = NO; $("piTitle").innerHTML = `${NO} <small>采购发票</small>`; $("piTitle").title = "Purchase Invoice（页面 51）";
  $("piActs").innerHTML = `<a class="btn outline" href="page-posting-preview.html?src=pi&no=${NO}" title="Preview Posting">预览过账</a>
    <button class="btn outline" data-a="release" title="Release（Ctrl+F9）">发布</button><button class="btn outline" data-a="stats" title="Statistics（F7）">统计</button>
    <button class="btn" data-a="post" title="Post（F9）"><i data-i="check"></i>过账</button>
    <span class="dd"><button class="btn outline icon" data-ddbtn aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden>
      <button data-a="x" title="Send Approval Request">发送审批</button><button data-a="x" title="Copy Document">复制单据</button><button data-a="x" title="Incoming Document">收到的单据</button><button data-a="x" title="Test Report（报表 402）">测试报表</button><hr><button class="dangerous" data-a="x">删除</button></div></span>`;
  const gen = [fld("供应商", "Vendor No. / Vendor Name", `${P.vend} ${V.name}`, { req: true, pick: true }), fld("供应商发票编号", "Vendor Invoice No.（BC 必填）", P.ext, { req: true }),
    fld("过账日期", "Posting Date", P.date, { req: true }), fld("单据日期", "Document Date", P.docDate), fld("到期日", "Due Date（单据日期 + 付款条件）", P.due),
    fld("部门", "Shortcut Dimension 1 Code（部门）", P.dim || "—", { pick: true }), fld("采购员", "Purchaser Code", "Sokha Chan", { pick: true }), fld("状态", "Status", "未发布", { ro: true })];
  const det = [fld("币种", "Currency Code（空 = 本币 USD）", "USD", { pick: true }), fld("价格含税", "Prices Including VAT", `<label class="tgl"><input type="checkbox"><span></span></label>`, { ro: true }),
    fld("付款条件", "Payment Terms Code", V.terms, { pick: true }), fld("付款方式", "Payment Method Code", P.pmeth, { pick: true }),
    fld("增值税业务组", "VAT Bus. Posting Group（从供应商卡片带来）", V.vatBus, { ro: true }), fld("预扣税业务组", "WHT Business Posting Group（从供应商卡片带来）", V.whtBus || "—", { ro: true })];
  $("piHead").innerHTML = `<section class="ftab"><div class="fh2"><span title="General">常规</span></div><div class="dform">${gen.join("")}</div></section>
    <section class="ftab ${more.det ? "" : "closed"}"><div class="fh2" data-gt="det" role="button">${icon("down")}<span title="Invoice Details">发票明细</span><span class="fsum">USD · ${V.terms} · ${P.pmeth} · 增值税 ${V.vatBus} · 预扣税 ${V.whtBus || "—"}</span></div><div class="dform">${det.join("")}</div></section>`;
  const cols = [
    { t: "类型", en: "Type", w: 76, fmt: () => "总账科目" },
    { t: "编号", en: "No.", w: 76, cls: "edit", fmt: l => `<input class="input" value="${l.acc}" title="${GL[l.acc]}">` },
    { t: "说明", en: "Description", cls: "edit", fmt: l => `<input class="input" value="${l.desc}">` },
    { t: "数量", en: "Quantity", num: true, w: 52, cls: "edit", fmt: l => `<input class="input num" value="${l.qty}">` },
    { t: "直接单位成本", en: "Direct Unit Cost Excl. VAT", num: true, w: 96, cls: "edit", fmt: l => `<input class="input num" value="${fmt(l.cost)}">` },
    { t: "增值税产品组", en: "VAT Prod. Posting Group", w: 112, fmt: l => `${l.vat} <span class="muted">${reverse ? "反向 10%" : vatPct() + "%"}</span>` },
    { t: "预扣税产品组", en: "WHT Product Posting Group", w: 104, fmt: l => l.wht ? `${l.wht} <span class="muted">${whtPct(l)}%</span>` : `<span class="muted">—</span>` },
    { t: "部门", en: "Shortcut Dimension 1 Code", w: 56, fmt: l => l.dept || "" },
    { t: "行金额", en: "Line Amount Excl. VAT", num: true, w: 92, fmt: l => fmt(amt(l)) },
  ];
  $("piLines").innerHTML = ltab(cols, [...P.lines, {}], { rn: true, attr: (l, i) => l.acc ? `data-pick="${i}" class="${i === lineSel ? "picked" : ""}"` : `class="blank"` })
    .replace(/<tr class="blank"><td class="rn">(\d+)<\/td>.*?<\/tr>/, (m, n) => `<tr><td class="rn">${n}</td>${cols.map(() => "<td></td>").join("")}</tr>`);
  $("piTotals").innerHTML = `<span title="Total Excl. VAT">合计（不含税）</span><span class="num">${fmt(base)}</span>
    <span title="Total VAT">增值税</span><span class="num">${fmt(vat)}</span>
    ${reverse ? `<span class="muted xs" title="Reverse Charge VAT：自行计税，进项和应交同时记，不付给供应商">其中反向征收（自行计税）</span><span class="num muted xs">${fmt(rcVat)}</span>` : ""}
    <span class="strong" title="Total Incl. VAT">含税合计</span><span class="num strong">${fmt(gross)} USD</span>
    ${wht ? `<span title="WHT Amount：开票时计提，付款时少付">预扣税</span><span class="num">(${fmt(wht)})</span><span class="strong" title="Remaining Amount（供应商分录）">应付供应商</span><span class="num strong">${fmt(payable)} USD</span>` : ""}`;
  $("piFoot").innerHTML = `<span>${P.lines.length} 行</span><span>含税合计<b>${fmt(gross)}</b> USD</span>${wht ? `<span>应付供应商<b>${fmt(payable)}</b> USD</span>` : ""}<span class="grow"></span><span class="issues ok"><span class="cnt">${icon("ok")}没有问题</span></span>`;
  renderFb(); paintIcons();
}
function renderFb() {
  const l = P.lines[lineSel], kv = (k, v) => `<div class="kv"><span class="muted">${k}</span><span class="num">${v}</span></div>`;
  const vb = P.vend === "V00110" ? 495 : 0;
  $("piFbBody").innerHTML = `<div class="fs"><h5 title="Incoming Document Files">附件</h5><a class="lk" href="#">${P.ext}.pdf</a></div>
    <div class="fs"><h5 title="Vendor Statistics FactBox">供应商统计 · ${P.vend}</h5><div class="kv"><span>${V.name}</span></div>${kv("余额（本币）", fmt(vb))}${kv("未结发票（本币）", fmt(vb))}${kv("逾期金额（本币）", "0.00")}${kv("本张发票（本币）", fmt(payable))}<hr class="fshr">${kv("合计（本币）", `<b>${fmt(vb + payable)}</b>`)}</div>
    <div class="fs"><h5 title="Vendor Hist. Buy-from FactBox">供应商购买历史</h5>${kv("进行中的采购发票", `<a class="lk" href="#">1</a>`)}${kv("已过账采购发票", `<a class="lk" href="page-navigate.html?doc=PPI-0003">${P.vend === "V00140" ? 1 : 1}</a>`)}${kv("已过账采购贷项通知单", "0")}</div>
    <div class="fs"><h5 title="Purchase Line FactBox">这一行 · ${lineSel + 1}</h5><div class="kv"><span>${l.acc}</span><span>${GL[l.acc]}</span></div>
      ${kv("行金额", fmt(amt(l)))}${kv("增值税", reverse ? `反向征收 ${fmt(r2(amt(l) * 0.1))}` : fmt(r2(amt(l) * vatPct() / 100)))}${kv("预扣税", l.wht ? `${whtPct(l)}% · ${fmt(r2(amt(l) * whtPct(l) / 100))}` : "—")}
      ${l.wht ? kv("预扣税科目", V.whtBus === "非居民" ? "222122" : "222121") : ""}${kv("维度", l.dept ? "部门 " + l.dept : "—")}</div>`;
}
$("piNote").innerHTML = `<b>设计说明 · 后台要什么</b>（只在设计稿里）<ul>
  <li>页面 = BC 51 Purchase Invoice + 55 Purchase Invoice Subform（后台已有页面 51 / 55，表头分组照它：常规、发票明细、维度）。行类型“总账科目”，编号选科目，带出科目卡片上的一般产品组、增值税产品组。</li>
  <li><b>缺</b>：页面 55 的行上没有 <code>wht_prod</code>（预扣税产品过账组）—— 引擎的单据行已经有这个字段（<code>DocLine.wht_prod</code>，物品行从物品卡片带），要把它加到页面 55 的 repeater 里，并让科目行也能填（现在演示账套只能用物品行带预扣税）。</li>
  <li>合计框里的“预扣税 / 应付供应商”要后台算（现在的 <code>amount_including_vat</code> 不含预扣税）：建议页面描述加 FlowField 或读预览接口 <code>effects.wht_entries</code>。反向征收的“自行计税”金额同理（<code>effects.vat_entries</code>）。</li>
  <li>动作照页面 51 的 actions：<code>PreviewPosting</code> / <code>Post</code>（<code>purch_post</code>）、<code>TestReport</code>（报表 402）、<code>CopyDocument</code>；发布 / 取消发布 = <code>release_purchase_document</code> / <code>reopen_purchase_document</code>。</li>
  <li>编号：未过账 PI-，已过账 PPI-（照销售的 SI- / PSI-）；后台现在已过账的叫 PI-，待统一（同 HANDOVER 里销售编号的问题）。</li></ul>`;
document.addEventListener("click", e => {
  const g = e.target.closest("[data-gt]"); if (g) { more[g.dataset.gt] = !more[g.dataset.gt]; render(); return; }
  const tr = e.target.closest("tr[data-pick]"); if (tr) { lineSel = +tr.dataset.pick; render(); return; }
  const t = e.target.closest("[data-todo]"); if (t) { e.preventDefault(); toast(`${t.dataset.todo}：还没设计`); return; }
  const a = e.target.closest("[data-a]"); if (!a) return;
  if (a.dataset.a === "post") toast(`已过账为 PPI-0008（样张不改数据）`);
  else if (a.dataset.a === "stats") fdlg(`<div><h4>采购发票统计 · ${NO}</h4><div class="desc">Purchase Invoice Statistics（页面 400）</div></div>
    <div class="stat2"><div class="fs">${[["金额", fmt(base)], ["增值税 %", reverse ? "10（反向征收）" : vatPct()], ["增值税额", fmt(vat)], ["含税金额", fmt(gross)]].map(([k, v]) => `<div class="kv"><span class="muted">${k}</span><span class="num">${v}</span></div>`).join("")}</div>
    <div class="fs">${[["预扣税基数", fmt(base)], ["预扣税额", fmt(wht)], ["应付供应商", fmt(payable)], ["行数", P.lines.length]].map(([k, v]) => `<div class="kv"><span class="muted">${k}</span><span class="num">${v}</span></div>`).join("")}</div></div>
    <div class="foot"><button class="btn" data-cd="ok">关闭</button></div>`, 560);
  else toast(`${a.textContent.trim()}（样张不做事）`);
});
render();
