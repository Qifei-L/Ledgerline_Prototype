// 数据源（模拟后端）：报表 JSON 的 source.name 对应这里的函数，返回 { rows, record, totals }（同原型 UiData 的 List 结果）。
// 会计计算都在这里做（期初余额、期初余额调整、本币累计余额…），报表 JSON 只选列、写标题、定行的样式。数据在 data/ledger.js、data/customers.js
const SETUP = { showAmounts: "debitCredit" };   // BC 总账设置 Show Amounts（Amount Only / Debit/Credit Only / All Amounts）—— 报表 104 用它决定借方 / 贷方两列
const DATASOURCES = {
  // 查找：客户、客户过账组（请求页面的 lookup 用）
  customers: () => ({ rows: CUSTOMERS.map(c => ({ no: c.no, name: c.name })) }),
  "customer-posting-groups": () => ({ rows: [...new Set(CUSTOMERS.map(c => c.custPg))].map(code => ({ code, label: code })) }),
  // 客户 - 明细试算表（BC 报表 104 Customer - Detail Trial Bal.）
  // 参数：from、to（日期筛选）、customer（编号）、custPostingGroup、searchName、amountsInLcy、excludeBalanceOnly、flat（Excel 平表）
  // 每个客户：标题行（名称，编号灰字）→ 期初余额行（期间前余额 StartBalanceLCY；BC 印在标题行上）→ 期间里过账的每条客户分类账分录（金额 = 期间里的 Amount (LCY) 或原币金额；
  // 余额（本币）从 StartBalanceLCY + StartBalAdjLCY 起逐笔累计，同 BC）→ 合计行（借方 / 贷方合计、期末余额）；
  // 最后两行：期间前合计（本币）、合计（本币）（本期净变动、各客户期末余额合计）。
  "customer-detail-trial-bal": p => {
    const from = p.from || "0000-00-00", to = p.to || "9999-12-31", lcy = !!p.amountsInLcy, dc = SETUP.showAmounts === "debitCredit";
    const sumBy = (a, f) => r2(a.reduce((s, x) => s + f(x), 0));
    const custs = CUSTOMERS.filter(c => (!p.customer || c.no === p.customer) && (!p.custPostingGroup || c.custPg === p.custPostingGroup)
      && (!p.searchName || c.searchName.includes(String(p.searchName).toUpperCase())));
    const rows = [], flat = []; let startSum = 0, endSum = 0;
    custs.forEach(c => {
      const ents = CLE.filter(e => e.cust === c.name).sort((a, b) => a.date < b.date ? -1 : a.date > b.date ? 1 : a.entryNo - b.entryNo);
      const start = r2(ents.reduce((s, e) => s + e.details.filter(d => d.date < from).reduce((t, d) => t + d.lcy, 0), 0));   // Net Change (LCY) 到期间前一天
      const inPer = ents.filter(e => e.date >= from && e.date <= to);
      const adj = r2(ents.reduce((s, e) => s + cleNetIn(e, from, to), 0) - inPer.reduce((s, e) => s + cleLcyIn(e, from, to), 0));   // StartBalAdjLCY
      if (!inPer.length && (start === 0 || p.excludeBalanceOnly)) return;   // BC：PrintOnlyIfDetail := ExcludeBalanceOnly or (StartBalanceLCY = 0)
      let bal = r2(start + adj), tDr = 0, tCr = 0;
      rows.push({ rowType: "heading", bold: true, indent: 0, custNo: c.no, description: c.name, note: c.no });
      rows.push({ rowType: "opening", bold: false, indent: 1, custNo: c.no, description: "期初余额", balanceLcy: start });   // BC 印在标题行的 StartBalanceLCY
      flat.push({ custNo: c.no, custName: c.name, custPg: c.custPg, postingDate: from === "0000-00-00" ? "" : from, documentType: "期初余额", description: "期间前的余额（本币）", amountLcy: start });
      if (adj) flat.push({ custNo: c.no, custName: c.name, custPg: c.custPg, postingDate: from === "0000-00-00" ? "" : from, documentType: "期初余额调整", description: "期间里记在期间前分录上的明细（如汇兑损益）", amountLcy: adj });
      inPer.forEach(e => {
        const aLcy = cleLcyIn(e, from, to), amt = lcy ? aLcy : e.orig, rem = cleRemAt(e, to, lcy);
        bal = r2(bal + aLcy); const dr = amt > 0 ? amt : 0, cr = amt < 0 ? -amt : 0; tDr += dr; tCr += cr;
        const due = e.type === "收付款" || e.type === "退款" ? "" : e.due;
        rows.push({ rowType: "entry", bold: false, indent: 1, custNo: c.no, entryNo: e.entryNo, postingDate: e.date, documentType: e.type, documentNo: e.no, externalDocNo: e.ext || "",
          docPage: e.type === "发票" ? "sales.invoice" : "", description: e.memo || "", currency: lcy ? "" : e.cur,
          debit: dc ? dr : null, credit: dc ? cr : null, amount: dc ? null : amt, remaining: rem, balanceLcy: bal, dueDate: due });
        flat.push({ custNo: c.no, custName: c.name, custPg: c.custPg, postingDate: e.date, documentType: e.type, documentNo: e.no, externalDocNo: e.ext || "", description: e.memo || "",
          currency: e.cur, amount: e.orig, amountLcy: aLcy, debitLcy: aLcy > 0 ? aLcy : 0, creditLcy: aLcy < 0 ? -aLcy : 0, remaining: cleRemAt(e, to, false), dueDate: due,
          dept: e.dept || "", project: e.project || "", entryNo: e.entryNo });
      });
      const cur = lcy ? "" : c.cur || "";   // 合计行的币种（一个客户一个币种）
      rows.push({ rowType: "closing", bold: true, indent: 0, custNo: c.no, description: "合计", currency: cur,
        debit: dc ? r2(tDr) : null, credit: dc ? r2(tCr) : null, amount: dc ? null : r2(tDr - tCr), balanceLcy: bal });
      startSum += start; endSum += bal;
    });
    if (rows.length) {
      rows.push({ rowType: "total", bold: true, indent: 0, description: "期间前合计（本币）", balanceLcy: r2(startSum) });
      rows.push({ rowType: "total", bold: true, indent: 0, description: "合计（本币）", [dc ? "credit" : "amount"]: r2(endSum - startSum), currency: "", balanceLcy: r2(endSum) });
    }
    const period = from === "0000-00-00" && to === "9999-12-31" ? "" : `${from === "0000-00-00" ? "" : from}..${to === "9999-12-31" ? "" : to}`;
    return { rows: p.flat ? flat : rows,
      record: { period, amountTitle: lcy ? "金额（本币）" : "金额", remainingTitle: lcy ? "剩余金额（本币）" : "剩余金额", allLcy: lcy ? "所有金额均以本币表示" : "",
        balanceOnlyNote: p.excludeBalanceOnly ? "" : "本报表也包括只有余额的客户。", customerFilter: [p.customer && `编号：${p.customer}`, p.searchName && `搜索名称：${p.searchName}`, p.custPostingGroup && `客户过账组：${p.custPostingGroup}`].filter(Boolean).join("，") || "全部客户" },
      totals: { balanceLcy: r2(endSum), netChangeLcy: r2(endSum - startSum) } };
  },
};
