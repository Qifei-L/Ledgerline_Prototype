// 基础页
// 颜色
const SW_BASE = [
  ["背景", "--background", "#ffffff", "页面、卡片、输入框"],
  ["文字", "--foreground", "#0a0a0a", "正文、数字"],
  ["次要文字", "--muted-foreground", "#737373", "标签、说明、表头、只读"],
  ["浅底", "--muted", "#f5f5f5", "表头、合计行、只读格、悬停"],
  ["边框", "--border", "#e5e5e5", "格线、卡片、输入框"],
  ["焦点圈", "--ring", "#a1a1a1", "键盘焦点的外圈"],
  ["顶栏", "--bar-bg", "#0a0a0a", "最上面的深色顶栏"],
];
const SW_SEM = [
  ["主色", "--primary", "#171717", "主按钮（过账、确定）"],
  ["链接 / 选区", "--link", "#0e5caf", "单据号、链接、表格选中框"],
  ["成功", "--success", "#21763c", "已核销、借贷平衡、成功提示"],
  ["警告", "--warning", "#b0741c", "部分核销、没设置、要留意"],
  ["错误", "--danger", "#cc2827", "错误格、逾期、超额"],
  ["危险按钮", "--destructive", "#cc2827", "删除、作废"],
];
function swatches(el, list) {
  el.innerHTML = list.map(([n, v, hex, use]) => `<div class="sw"><div class="swc" style="background:var(${v})"></div>
    <div class="meta"><b>${n}</b><span class="hex">${hex}</span><div><code>${v}</code></div><div>${use}</div></div></div>`).join("");
}
if ($("swBase")) { swatches($("swBase"), SW_BASE); swatches($("swSem"), SW_SEM); }

// 间距
if ($("sizeRows")) $("sizeRows").innerHTML = [
  ["表格行", 26], ["表头 / 合计行", 28], ["输入框、按钮", 28], ["小按钮", 24], ["标签", 20], ["模块栏", 36], ["顶栏", 44],
].map(([n, h]) => `<tr><td>${n}</td><td class="num" style="text-align:left">${h}px</td><td><div style="height:${h}px;width:${h * 6}px;max-width:100%;background:var(--muted);border:1px solid var(--border);border-radius:var(--radius-xs)"></div></td></tr>`).join("");

if ($("toastOk")) {   // 组件页才有下面这些例子
// 提示条
$("toastOk").onclick = () => toast("已过账 3 张收款单，生成凭证 JV-0108 至 JV-0110");
$("toastErr").onclick = () => toast("2 张没过账：第 3 行日期不对，第 4 行账户必填", true);
// 金额输入：离开后格式化
$("amtIn").addEventListener("blur", e => { const n = parseNum(e.target.value); if (n !== null) e.target.value = fmt(n); });
$("amtIn").addEventListener("focus", e => { const n = parseNum(e.target.value); if (n !== null) e.target.value = String(n); });
$("amtIn").dispatchEvent(new Event("blur"));
// 日期：jsuites 日历
jSuites.calendar($("dateIn"), { format: "YYYY-MM-DD", months: ["1月","2月","3月","4月","5月","6月","7月","8月","9月","10月","11月","12月"], weekdays: ["日","一","二","三","四","五","六"], textDone: "完成", textReset: "清空", textUpdate: "确定" });

$("pickBtn").onclick = () => openPicker($("pickBtn"), { valEl: $("pickVal") });
$("pickBtn2").onclick = () => openPicker($("pickBtn2"), { valEl: $("pickVal2"), tabs: ["银行"] });
// 表格示例 + “N 个问题”示例
const g1 = makeGrid({ el: $("g1"), foot: $("g1foot"), seq: 1006, widths: [72, 104, 80, 236, 108, 132, 112, 280], rows: RECEIPTS_DEMO });
function renderIssuesDemo() {
  $("issuesDemo").innerHTML = issuesHtml([
    { x: 1, y: 2, text: "第 3 行 · 过账日期不对" }, { x: 3, y: 3, text: "第 4 行 · 账户必填" }, { x: 5, y: 4, text: "第 5 行 · 核销不对" },
    { x: 3, y: 5, text: "第 6 行 · 账户必填" }, { x: 4, y: 6, text: "第 7 行 · 收款金额必填" },
  ], "g1");
}
renderIssuesDemo();
// 核销弹窗示例
$("applyTplHost").innerHTML = APPLY_HTML; paintIcons($("applyTplHost")); wireApply($("applyTpl"));
$("openApply").onclick = openApply;

}
// 图标（基础页）
if ($("iconGrid")) $("iconGrid").innerHTML = Object.keys(ICONS).map(k => `<div class="ic">${icon(k)}<code>${k}</code></div>`).join("");
paintIcons();
