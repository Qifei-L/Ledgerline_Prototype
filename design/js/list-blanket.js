// 列表配置：框架销售订单（BC 页面 9303 Blanket Sales Orders）。没有已过账的对应单据，所以没有开关。
// 数据在 data/documents-A.js（BLANKETS）；共用动作 js/list-sales-A.js；信息栏 js/factbox-A.js；引擎 js/list.js 最后加载。
// 默认显示的列 = BC 9303 默认可见的列（只有 7 列，没有日期、金额）；单据日期、金额放列设置（spec.md 偏离 2）。
const LIST = {
  key: "框架销售订单", unit: "张",
  chips: [["cust", "客户"], ["cur", "币种"], ["st", "状态"]],   // BC 9303 没有日期列，不放日期筛选
  searchKeys: ["no", "custNo", "cust", "ref", "memo"],
  open: no => { location.href = "page-document.html?no=" + encodeURIComponent(no); },
  emptyFb: "选中一张框架订单，看这个客户的情况",
  pages: {
  all: { label: "全部", rows: BLANKETS, st: A_ST, stFilter: A_ST_FILTER,
    cols: [{ k: "st", title: "状态", width: 64, lock: true }, { k: "no", title: "编号", width: 76, lock: true },
      { k: "custNo", title: "客户编号", width: 64 }, { k: "cust", title: "客户名称", width: 140 }, { k: "ref", title: "外部单据编号", width: 90 },
      { k: "location", title: "地点代码", width: 70 }, { k: "assignee", title: "指派用户", width: 80 },
      // BC 里默认不显示的列；单据日期、金额、含税金额 BC 9303 上没有，放这里
      { k: "contact", title: "联系人", width: 76, hide: true }, { k: "salesperson", title: "销售员代码", width: 80, hide: true }, { k: "cur", title: "币种代码", width: 60, hide: true },
      { k: "docDate", title: "单据日期", width: 82, hide: true }, { k: "amt", title: "金额", width: 110, num: true, hide: true }, { k: "gross", title: "含税金额", width: 110, num: true, hide: true },
      { k: "memo", title: "描述", width: 180, hide: true }],
    acts: `<button class="btn outline" data-ls="makeorder">生成订单</button><button class="btn outline" data-ls="release">发布</button><button class="btn outline" data-ls="print"><i data-i="printer"></i>打印</button><button class="btn" data-ls="new"><i data-i="plus"></i>新建</button>`,
    more: [["reopen", "取消发布"], ["stats", "统计"], ["copy", "复制单据"], ["archive", "归档单据"], ["approve", "发送审批"], ["delete", "删除", true]],
    bulk: [["release", "发布"], ["reopen", "取消发布"], ["print", "打印"], ["delete", "删除", true]], sums: [] },
  },
  actText: { makeorder: "生成订单", release: "发布", reopen: "取消发布", print: "打印", new: "新建框架订单", stats: "统计", copy: "复制单据", archive: "归档单据", approve: "发送审批" },
  bulkFilter: (a, picked) => (a !== "release" || picked.some(i => i.st === "open")) && (a !== "reopen" || picked.some(i => i.st === "released")),
  factbox: b => ({ title: "客户 · " + b.cust, html: aCustStats(b.custNo) + aCustDetails(b.custNo) }),   // BC 9303：Customer Statistics + Customer Details
  onAct(act) {
    if (act === "new") { location.href = "page-document.html?new=blanket"; return true; }
    if (act === "release" || act === "reopen") { aRelease(act, "框架订单"); return true; }
    if (act === "delete") { aDelete(BLANKETS, "框架订单"); return true; }
    if (act === "makeorder") { const p = aPicked(); if (p.length !== 1) { toast("先选中一张框架订单", true); return true; }
      // BC codeunit 87：只把“本次发货数量”不为 0 的行生成订单；都为 0 时 BC 报“没有可生成的内容”。清单上没有行，所以一句话 + 打开单据
      if (aPendingBlock(p[0], "生成订单")) return true;
      aNotice(p[0].no, "行上的本次发货数量都是 0，先在单据里填要发的数量", "open", "打开单据");
      $("lsDlg").querySelector('[data-dlg="open"]').onclick = () => { location.href = `page-document.html?no=${encodeURIComponent(p[0].no)}`; };
      return true; }
  },
};
