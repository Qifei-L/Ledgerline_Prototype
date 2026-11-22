// 核销弹窗：基础页的示例和日记账的“核销”列共用一个模板
const APPLY_HTML = "<div class=\"dialog\" id=\"applyTpl\" style=\"box-shadow:var(--shadow-md)\">\n            <button class=\"btn ghost icon sm x\" aria-label=\"关闭\"><i data-i=\"x\"></i></button>\n            <div><h4>核销 · RC-0012</h4><div class=\"desc\">Angkor Build Co., Ltd. · 收款 7,150.00 USD · 在“本次核销”填金额，空着就是不核销</div></div>\n            <div class=\"tools\"><button class=\"btn outline sm\" data-auto><i data-i=\"wand\"></i>按到期日自动分配</button><button class=\"btn ghost sm\" data-clear>全部清空</button></div>\n            <div class=\"tablebox\">\n              <table class=\"tbl\">\n                <thead><tr><th>发票</th><th>到期日</th><th class=\"num\">未收</th><th class=\"num\">本次核销</th></tr></thead>\n                <tbody>\n                  <tr><td><a href=\"#\">INV-0288</a></td><td>2026-10-15 <span class=\"badge danger\">逾期</span></td><td class=\"num\">3,200.00</td><td><input class=\"input num\" data-due=\"3200\" value=\"3,200.00\"></td></tr>\n                  <tr><td><a href=\"#\">INV-0301</a></td><td>2026-11-01 <span class=\"badge danger\">逾期</span></td><td class=\"num\">2,450.00</td><td><input class=\"input num\" data-due=\"2450\" value=\"2,450.00\"></td></tr>\n                  <tr><td><a href=\"#\">INV-0311</a></td><td>2026-12-01</td><td class=\"num\">4,000.00</td><td><input class=\"input num\" data-due=\"4000\" value=\"1,000.00\"></td></tr>\n                </tbody>\n              </table>\n            </div>\n            <div class=\"totals\" data-totals></div>\n            <div class=\"foot\"><button class=\"btn outline\">取消</button><button class=\"btn\">确定</button></div>\n          </div>";
function applyTemplate() { const t = $("applyTpl"); if (t) return t; const w = document.createElement("div"); w.innerHTML = APPLY_HTML; paintIcons(w); return w.firstElementChild; }
function wireApply(box) {
  const ins = [...box.querySelectorAll("input[data-due]")], tot = box.querySelector("[data-totals]"), ok = box.querySelector(".foot .btn:not(.outline)");
  const pay = 7150;
  const upd = () => {
    const s = ins.reduce((a, i) => a + (parseNum(i.value) || 0), 0), left = pay - s;
    tot.innerHTML = `<span>收款金额</span><span class="num">${fmt(pay)}</span><span>本次核销</span><span class="num">${fmt(s)}</span>
      <span class="strong ${left < 0 ? "over" : ""}">${left < 0 ? "超出收款" : "剩余（作预收）"}</span><span class="num strong ${left < 0 ? "over" : ""}">${fmt(left)}</span>`;
    ok.disabled = left < 0;
    ins.forEach(i => { const v = parseNum(i.value); i.classList.toggle("missing", v !== null && v > +i.dataset.due); });
  };
  ins.forEach(i => { i.addEventListener("input", upd); i.addEventListener("blur", () => { const n = parseNum(i.value); if (n !== null) i.value = fmt(n); }); });
  box.querySelector("[data-auto]").onclick = () => { let left = pay; ins.forEach(i => { const a = Math.min(+i.dataset.due, left); left -= a; i.value = a ? fmt(a) : ""; }); upd(); };
  box.querySelector("[data-clear]").onclick = () => { ins.forEach(i => i.value = ""); upd(); };
  upd();
  return box;
}
function openApply() {
  const v = $("applyView"); v.innerHTML = ""; const d = applyTemplate().cloneNode(true); d.removeAttribute("id"); d.style.boxShadow = "";
  v.appendChild(wireApply(d)); v.hidden = false;
  d.querySelectorAll(".x, .foot .btn").forEach(b => b.onclick = () => { v.hidden = true; if (b.classList.contains("btn") && !b.classList.contains("outline")) toast("核销已保存"); });
  d.querySelector("input").focus();
}
$("applyView").addEventListener("mousedown", e => { if (e.target === $("applyView")) $("applyView").hidden = true; });
document.addEventListener("keydown", e => { if (e.key === "Escape") { $("applyView").hidden = true; } });

