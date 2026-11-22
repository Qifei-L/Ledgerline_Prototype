// 样张数据：单据页用的物品、收入科目和三张完整的发票（其它编号从 data/invoices.js 的列表数据临时拼出来）
const ITEMS = [
  { no: "IT-1001", name: "门窗（铝合金）", unit: "套", price: 450, stock: 38 },
  { no: "IT-1002", name: "铝型材", unit: "米", price: 53, stock: 1240 },
  { no: "IT-2001", name: "激光打印机", unit: "台", price: 4300, stock: 6 },
  { no: "IT-3001", name: "冷柜配件", unit: "件", price: 120, stock: 85 },
  { no: "IT-3002", name: "冷柜（双门）", unit: "台", price: 1850, stock: 4 },
];
const REVENUE_ACCOUNTS = [["6001", "主营业务收入", "收入"], ["6051", "其他业务收入（安装、服务）", "收入"]];
// 行：类型, 编号, 描述, 数量, 单位, 单价, 折扣%, 税, 仓库/地点, 部门, 项目, 物品参考号, 递延代码, 本次开票数量（金额、含税金额是算出来的）
const DOC_SAMPLES = {
  // 新草稿，客户还没选（必填）；有一行打 9 折
  "SI-0120": { status: "open", head: { cust: "", docDate: "2026-11-22", postDate: "2026-11-22", due: "2026-12-22", ext: "", yourRef: "", memo: "冷柜配件和安装",
      salesperson: "Sokha Chan", dept: "门店", project: "", contact: "", assignee: "", workDesc: "上门安装冷柜配件",
      terms: "30 天", method: "银行转账", cur: "USD", rate: "", inclVat: "", invDisc: "", vatRegNo: "", bank: "ABA 美元户", payRef: "", promised: "", dispute: "",
      pmtDiscPct: "", pmtDiscDate: "", vatBusGroup: "国内",
      shipTo: "", location: "主仓", billTo: "", billToCust: "", shipMethod: "送货上门", shipDate: "2026-11-22", agent: "", service: "", tracking: "" },
    lines: [["物品", "IT-3001", "冷柜配件", 3, "件", 120, 0, "10%", "主仓", "门店", "", "", "", 3], ["科目", "6051", "安装服务", 1, "次", 200, 10, "10%", "", "门店", "", "", "", 1]] },
  // 已发布的草稿（要改先取消发布）；出口零税率，有整单折扣 0 —— 价格不含税
  "SI-0114": { status: "released", head: { cust: "Bangkok Office Mart", docDate: "2026-11-20", postDate: "2026-11-20", due: "2026-12-20", ext: "BOM-95", yourRef: "Somchai", memo: "打印机",
      salesperson: "Dara Kim", dept: "销售部", project: "", contact: "Somchai P.", assignee: "Dara Kim", workDesc: "",
      terms: "30 天", method: "银行转账", cur: "THB", rate: "35.30", inclVat: "", invDisc: "", vatRegNo: "TH-0105551234567", bank: "Kasikorn 泰铢户", payRef: "", promised: "", dispute: "",
      pmtDiscPct: "2", pmtDiscDate: "2026-11-30", vatBusGroup: "出口（零税率）",
      shipTo: "Bangkok · Sukhumvit Rd. 120", location: "金边二仓", billTo: "Bangkok Office Mart Co., Ltd.", billToCust: "", shipMethod: "快递", shipDate: "2026-11-24", agent: "DHL", service: "陆运", tracking: "" },
    lines: [["物品", "IT-2001", "激光打印机", 2, "台", 4300, 0, "0%", "金边二仓", "销售部", "", "BOM-PRN-2", "", 2]] },
  // 已过账、部分收款（已收 6,150.00，未收 1,715.00）；工程项目
  "PSI-0108": { status: "partial", posted: true, received: 6150, head: { cust: "Angkor Build Co., Ltd.", docDate: "2026-11-02", postDate: "2026-11-02", due: "2026-12-02", ext: "PO-7790", yourRef: "李经理", memo: "11 月工程材料",
      salesperson: "Sokha Chan", dept: "工程部", project: "P-2026-018 金边 B 工地", contact: "李经理", assignee: "", workDesc: "",
      terms: "30 天", method: "银行转账", cur: "USD", rate: "", inclVat: "", invDisc: "", vatRegNo: "K001-901234567", bank: "ABA 美元户", payRef: "", promised: "2026-11-30", dispute: "",
      pmtDiscPct: "", pmtDiscDate: "", vatBusGroup: "国内",
      shipTo: "金边 · 7 月堡区 B 工地", location: "主仓", billTo: "Angkor Build Co., Ltd. · 金边 Norodom 大道 88 号", billToCust: "", shipMethod: "自提", shipDate: "2026-11-03", agent: "自提", service: "", tracking: "" },
    lines: [["物品", "IT-1001", "门窗（铝合金）", 10, "套", 450, 0, "10%", "主仓", "工程部", "P-2026-018 金边 B 工地", "", "", 10],
      ["物品", "IT-1002", "铝型材", 50, "米", 53, 0, "10%", "主仓", "工程部", "P-2026-018 金边 B 工地", "", "", 50]] },
};
