// 日记账页：收款日记账在外框里（顶栏模块、左侧页面栏、信息栏）
// 信息栏跟着选中的行走
function factbox(g) {
  const data = g.ws.getData(), y = g.sel ? g.sel[1] : -1, r = data[y];
  fbAuto(!!g.sel);
  if (!used(r)) { $("fbNo").textContent = "—"; $("fbBody").innerHTML = `<div class="fs muted">选中一行看这张收款单的信息</div>`; return; }
  const a = parseNum(r[C.amt]), list = apps(r), applied = appsTotal(r), left = a === null ? null : Math.max(0, a - applied);
  const acc = accOf(r[C.acc]);
  $("fbNo").textContent = r[C.no];
  $("fbBody").innerHTML = `<div class="fs"><h5>收款</h5><div style="font-size:16px;font-weight:600" class="num" >USD ${a === null ? "—" : fmt(a)}</div><div class="muted">ABA 美元户 · ${r[C.date] || "—"}</div>
      <div class="kv"><span class="muted">核销</span><span class="num">${fmt(applied)}</span></div><div class="kv"><span class="muted">预收款</span><span class="num">${left === null ? "—" : fmt(left)}</span></div></div>
    <div class="fs"><h5>核销到</h5>${list.length ? list.map(p => `<div class="kv"><a class="lk" href="#">${p.inv}</a><span class="num">${fmt(p.amt)}</span></div>`).join("") : `<div class="muted">没有核销</div>`}</div>
    <div class="fs"><h5>银行对账单</h5><span class="badge warning">未对账</span> <span class="muted">还没和 ABA 美元户的流水对上</span></div>
    <div class="fs"><h5>过账预览</h5><table><thead><tr><th>科目</th><th class="num">借方</th><th class="num">贷方</th></tr></thead><tbody>
      <tr><td>1002 银行存款 · ABA</td><td class="num">${a === null ? "" : fmt(a)}</td><td></td></tr>
      ${applied ? `<tr><td>1122 应收账款</td><td></td><td class="num">${fmt(applied)}</td></tr>` : ""}
      ${left ? `<tr><td>2203 预收账款</td><td></td><td class="num">${fmt(left)}</td></tr>` : ""}</tbody></table>
      <div class="muted" style="margin-top:2px">${acc ? acc.name : "—"}</div></div>`;
  const drafts = data.filter(k => used(k) && !k[C.posted]).length;
  $("g2badge").textContent = `草稿 ${drafts} 张`;
}
const g2 = makeGrid({ el: $("g2"), foot: $("g2foot"), seq: 1005, widths: [56, 88, 62, 140, 84, 96, 80, 60], onRow: factbox, rows: RECEIPTS_JOURNAL });

// ---------- 9 模块栏 + 子菜单 ----------
const MODULES = {
  财务: [["总账", ["会计科目", "日记账凭证", "总账分录"]], ["期末", ["结账", "汇兑重估", "期间"]], ["税务", ["税率", "增值税申报"]]],
  现金管理: [["日记账", ["收款日记账", "付款日记账"]], ["银行", ["银行账户", "银行对账", "银行对账单"]], ["设置", ["付款条件"]]],
  销售: [["单据", ["销售报价", "销售发票", "贷项通知"]], ["往来", ["客户", "应收账龄"]], ["设置", ["价格表"]]],
  采购: [["单据", ["采购订单", "采购发票", "费用"]], ["往来", ["供应商", "应付账龄"]]],
  库存: [["物品", ["物品", "库存调整"]], ["查询", ["库存余额", "库存流水"]]],
  报表: [["财务报表", ["资产负债表", "利润表", "试算平衡表"]], ["往来", ["应收账龄", "应付账龄"]]],
  设置: [["公司", ["公司信息", "账套", "用户"]], ["初始化", ["期初余额", "编号规则"]]],
};
let curMod = "现金管理", coOpen = false, book = 0;
const BOOKS = [["Mekong Trading", "2026 账簿", "MT"], ["Mekong Trading", "2025 账簿", "MT"], ["Angkor Build Co., Ltd.", "2026 账簿", "AB"]];
function renderMods() {
  $("modbar").innerHTML = Object.keys(MODULES).map(m => `<button class="mod ${m === curMod ? "here" : ""}" data-m="${m}" aria-pressed="${m === curMod}">${m}</button>`).join("");
  const closed = $("subnav").classList.contains("closed"), [co, yr, ini] = BOOKS[book];
  $("subnav").innerHTML = `<button class="cosw" id="coBtn" title="${co} · ${yr}" aria-haspopup="menu" aria-expanded="${coOpen}"><span class="ini">${ini}</span><span class="nm"><b>${co}</b><span>${yr}</span></span>${icon("down")}</button>`
    + (coOpen ? `<div class="colist"><div class="menu">${BOOKS.map(([c, y], k) => `<button data-book="${k}" class="${k === book ? "on" : ""}"><span>${c}<br><span class="s">${y}</span></span>${icon("check", "ck")}</button>`).join("")}</div></div>` : "")
    + `<div class="sh"><span class="t">${curMod}</span><span class="grow"></span><button class="btn ghost icon sm" id="subToggle" aria-label="${closed ? "展开页面栏" : "收起页面栏"}" title="${closed ? "展开页面栏" : "收起页面栏"}">${icon("panelleft")}</button></div>`
    + `<div class="groups">` + MODULES[curMod].map(([g, pages]) => `<h6>${g}</h6>${pages.map(p => `<a class="${p === "收款日记账" ? "on" : ""}">${p}</a>`).join("")}`).join("") + `</div>`;
}
$("modbar").addEventListener("click", e => { const b = e.target.closest(".mod"); if (b) { curMod = b.dataset.m; renderMods(); } });
$("subnav").addEventListener("click", e => {
  if (e.target.closest("#subToggle")) { $("subnav").classList.toggle("closed"); coOpen = false; renderMods(); return; }
  const bk = e.target.closest("[data-book]");
  if (bk) { book = +bk.dataset.book; coOpen = false; renderMods(); toast(`已切换到 ${BOOKS[book][0]} · ${BOOKS[book][1]}（样张不换数据）`); return; }
  if (e.target.closest("#coBtn")) { e.stopPropagation(); coOpen = !coOpen; renderMods(); }
});
document.addEventListener("click", e => { if (coOpen && !e.target.closest(".colist")) { coOpen = false; renderMods(); } });
renderMods();

// 搜索：只有放大镜，点它或按 Alt+Q 展开成搜索框
function openSearch() { $("srchIn").hidden = false; $("srchBtn").hidden = true; $("srchIn").focus(); }
function closeSearch() { $("srchIn").value = ""; $("srchIn").hidden = true; $("srchBtn").hidden = false; }
$("srchBtn").onclick = openSearch;
$("srchIn").addEventListener("blur", () => { if (!$("srchIn").value.trim()) closeSearch(); });
$("srchIn").addEventListener("keydown", e => { if (e.key === "Escape") { e.stopPropagation(); closeSearch(); } });
document.addEventListener("keydown", e => { if (e.altKey && (e.code === "KeyQ" || e.key === "q" || e.key === "Q")) { e.preventDefault(); openSearch(); } });

// 信息栏自动收放：没选行收起，选中一行展开；手动开 / 关过就记住这个页面的选择
function fbKey() { return "ledgerline.factbox.收款日记账"; }
function fbStored() { try { return localStorage.getItem(fbKey()); } catch (_) { return null; } }
function fbAuto(rowSelected) { const m = fbStored(); $("fbAuto").hidden = !m; setFb($("fb2"), m ? m === "open" : rowSelected); }
function fbRemember(open) { try { localStorage.setItem(fbKey(), open ? "open" : "closed"); } catch (_) {} $("fbAuto").hidden = false; }
$("fbAuto").onclick = () => { try { localStorage.removeItem(fbKey()); } catch (_) {} fbAuto(!!g2.sel); };
function clearG2() { if (!g2.sel) return; try { g2.ws.resetSelection(); } catch (_) {} g2.sel = null; markCur(g2); $("ctip").hidden = true; g2.renderFoot(); factbox(g2); }
document.querySelector("#s9 .frame").addEventListener("mousedown", e => {
  if (e.target.closest("#g2, #fb2, .menu, .split, .dd, .subnav, .app-bar, .gridtop, .page-head")) return;
  clearG2();
});
document.addEventListener("keydown", e => { if (e.key === "Escape" && jspreadsheet.current === g2.ws && !g2.ws.edition && $("applyView").hidden && $("pop").hidden && g2.sel) { e.stopImmediatePropagation(); clearG2(); } }, true);

$("fb2").querySelector("[data-fbtoggle]").addEventListener("click", () => fbRemember(!$("fb2").classList.contains("closed")));

paintIcons();
