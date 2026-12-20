from __future__ import annotations

from typing import Any

from app.modules.foundation import DocTemplateContract, register_doc_contract

_gl_contracts_registered = False

_JV_PRINT_HTML = """<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>记账凭证 {{ doc.voucher_no or ('#' ~ doc.id) }}</title>
<style>
  body { font-family: "Noto Sans CJK SC", -apple-system, "PingFang SC", "Microsoft YaHei", sans-serif; font-size: 12px; color: #1f2937; }
  .header { text-align: center; margin-bottom: 12px; }
  .header h1 { margin: 0; font-size: 18px; letter-spacing: 2px; }
  .company { font-size: 13px; color: #4b5563; margin-top: 4px; }
  .meta { width: 100%; margin-bottom: 8px; border-collapse: collapse; }
  .meta td { padding: 3px 4px; }
  table.lines { width: 100%; border-collapse: collapse; }
  table.lines th, table.lines td { border: 1px solid #374151; padding: 6px 8px; }
  table.lines th { background: #f3f4f6; text-align: left; }
  .num { text-align: right; font-variant-numeric: tabular-nums; }
  .sigs { width: 100%; margin-top: 20px; }
  .sigs td { width: 25%; padding-top: 8px; }
  .comments { margin-top: 10px; font-size: 11px; color: #4b5563; }
</style>
</head>
<body>
  <div class="header">
    <h1>记 账 凭 证</h1>
    {% if company.display_name %}<div class="company">{{ company.display_name }}{% if company.tax_id %} · 税号: {{ company.tax_id }}{% endif %}</div>{% endif %}
  </div>
  <table class="meta">
    <tr>
      <td><strong>凭证号：</strong>{{ doc.voucher_no or ('草稿 #' ~ doc.id) }}</td>
      <td><strong>过账日期：</strong>{{ doc.posting_date }}</td>
      <td><strong>状态：</strong>{{ doc.status }}</td>
    </tr>
    <tr>
      <td colspan="2"><strong>摘要：</strong>{{ doc.description }}</td>
      <td><strong>本位币：</strong>{{ doc.currency_code }}</td>
    </tr>
  </table>
  <table class="lines">
    <thead>
      <tr>
        <th style="width:12%">科目代码</th>
        <th style="width:22%">科目名称</th>
        <th style="width:24%">摘要</th>
        <th class="num" style="width:16%">原币金额</th>
        <th class="num" style="width:13%">借方</th>
        <th class="num" style="width:13%">贷方</th>
      </tr>
    </thead>
    <tbody>
      {% for line in doc.lines %}
      <tr>
        <td>{{ line.account_code }}</td>
        <td>{{ line.account_name }}</td>
        <td>{{ line.description }}</td>
        <td class="num">{% if line.source_currency_code %}{{ line.source_currency_code }} {{ line.source_amount }}{% else %}-{% endif %}</td>
        <td class="num">{{ line.debit }}</td>
        <td class="num">{{ line.credit }}</td>
      </tr>
      {% endfor %}
      <tr>
        <td colspan="4"><strong>合 计</strong></td>
        <td class="num"><strong>{{ doc.total_debit }}</strong></td>
        <td class="num"><strong>{{ doc.total_credit }}</strong></td>
      </tr>
    </tbody>
  </table>
  {% if comments %}
  <div class="comments">
    <strong>单据备注：</strong>
    {% for c in comments %}<div>- {{ c.content }} ({{ c.author }})</div>{% endfor %}
  </div>
  {% endif %}
  <table class="sigs">
    <tr>
      <td>制单：{{ doc.posted_by or '________' }}</td>
      <td>审核：________</td>
      <td>记账：________</td>
      <td>出纳：________</td>
    </tr>
  </table>
</body>
</html>"""

_TB_PRINT_HTML = """<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>试算平衡表 {{ doc.from_date }} ~ {{ doc.to_date }}</title>
<style>
  body { font-family: "Noto Sans CJK SC", -apple-system, "PingFang SC", "Microsoft YaHei", sans-serif; font-size: 11px; color: #1f2937; }
  h1 { text-align: center; font-size: 16px; margin: 0 0 4px 0; }
  .sub { text-align: center; color: #4b5563; margin-bottom: 12px; }
  table { width: 100%; border-collapse: collapse; }
  th, td { border: 1px solid #374151; padding: 5px 6px; }
  th { background: #f3f4f6; }
  .num { text-align: right; font-variant-numeric: tabular-nums; }
</style>
</head>
<body>
  <h1>试 算 平 衡 表</h1>
  <div class="sub">{{ company.display_name }} · 期间：{{ doc.from_date }} 至 {{ doc.to_date }} · 币种：{{ doc.currency_code }}</div>
  <table>
    <thead>
      <tr>
        <th>科目代码</th><th>科目名称</th>
        <th class="num">期初余额</th><th class="num">本期借方</th>
        <th class="num">本期贷方</th><th class="num">期末余额</th>
      </tr>
    </thead>
    <tbody>
      {% for r in doc.rows %}
      <tr>
        <td>{{ r.account_code }}</td><td>{{ r.account_name }}</td>
        <td class="num">{{ r.opening_balance }}</td><td class="num">{{ r.period_debit }}</td>
        <td class="num">{{ r.period_credit }}</td><td class="num">{{ r.closing_balance }}</td>
      </tr>
      {% endfor %}
    </tbody>
    <tfoot>
      <tr style="font-weight:bold; background:#f3f4f6;">
        <td colspan="2">合计（{% if doc.is_balanced %}借贷平衡{% else %}不平衡{% endif %}）</td>
        <td class="num">{{ doc.total_opening }}</td>
        <td class="num">{{ doc.total_period_debit }}</td>
        <td class="num">{{ doc.total_period_credit }}</td>
        <td class="num">{{ doc.total_closing }}</td>
      </tr>
    </tfoot>
  </table>
</body>
</html>"""

_AL_PRINT_HTML = """<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>科目明细账 {{ doc.account_code }}</title>
<style>
  body { font-family: "Noto Sans CJK SC", -apple-system, "PingFang SC", "Microsoft YaHei", sans-serif; font-size: 11px; color: #1f2937; }
  h1 { text-align: center; font-size: 16px; margin: 0 0 4px 0; }
  .sub { text-align: center; color: #4b5563; margin-bottom: 12px; }
  table { width: 100%; border-collapse: collapse; }
  th, td { border: 1px solid #374151; padding: 5px 6px; }
  th { background: #f3f4f6; }
  .num { text-align: right; font-variant-numeric: tabular-nums; }
</style>
</head>
<body>
  <h1>科 目 明 细 账</h1>
  <div class="sub">{{ company.display_name }} · {{ doc.account_code }} {{ doc.account_name }} · {{ doc.from_date }} 至 {{ doc.to_date }} ({{ doc.currency_code }})</div>
  <table>
    <thead>
      <tr>
        <th>日期</th><th>凭证号</th><th>摘要</th>
        <th class="num">原币金额</th>
        <th class="num">借方</th><th class="num">贷方</th><th class="num">余额</th>
      </tr>
    </thead>
    <tbody>
      <tr style="background:#f9fafb; color:#4b5563;">
        <td>{{ doc.from_date }}</td><td>-</td><td>期初余额</td>
        <td class="num">-</td><td class="num">-</td><td class="num">-</td>
        <td class="num">{{ doc.opening_balance }}</td>
      </tr>
      {% for r in doc.lines %}
      <tr>
        <td>{{ r.posting_date }}</td><td>{{ r.document_no }}</td><td>{{ r.description }}</td>
        <td class="num">{% if r.source_currency_code %}{{ r.source_currency_code }} {{ r.source_amount }}{% else %}-{% endif %}</td>
        <td class="num">{{ r.debit_amount }}</td><td class="num">{{ r.credit_amount }}</td>
        <td class="num">{{ r.running_balance }}</td>
      </tr>
      {% endfor %}
    </tbody>
    <tfoot>
      <tr style="font-weight:bold; background:#f3f4f6;">
        <td colspan="4">本期合计 / 期末余额</td>
        <td class="num">{{ doc.period_debit }}</td>
        <td class="num">{{ doc.period_credit }}</td>
        <td class="num">{{ doc.closing_balance }}</td>
      </tr>
    </tfoot>
  </table>
</body>
</html>"""

_JV_XLSX_SPEC: dict[str, Any] = {
    "sheet_name": "Journal Voucher",
    "title": "记账凭证 {{ doc.voucher_no or ('#' ~ doc.id) }}",
    "show_company_header": True,
    "header_fields": [
        {"label": "凭证号", "field": "voucher_no"},
        {"label": "过账日期", "field": "posting_date"},
        {"label": "摘要", "field": "description"},
    ],
    "rows_field": "lines",
    "columns": [
        {"field": "account_code", "label": "科目代码", "width": 16, "align": "left"},
        {"field": "account_name", "label": "科目名称", "width": 24, "align": "left"},
        {"field": "description", "label": "摘要", "width": 32, "align": "left"},
        {"field": "debit", "label": "借方", "width": 16, "align": "right", "number_format": "#,##0.00", "sum": True},
        {"field": "credit", "label": "贷方", "width": 16, "align": "right", "number_format": "#,##0.00", "sum": True},
    ],
    "show_totals": True,
    "total_label": "合计",
    "freeze_panes": True,
}

_TB_XLSX_SPEC: dict[str, Any] = {
    "sheet_name": "Trial Balance",
    "title": "试算平衡表 ({{ doc.from_date }} ~ {{ doc.to_date }} / {{ doc.currency_code }})",
    "show_company_header": True,
    "rows_field": "rows",
    "columns": [
        {"field": "account_code", "label": "科目代码", "width": 16, "align": "left"},
        {"field": "account_name", "label": "科目名称", "width": 26, "align": "left"},
        {"field": "opening_balance", "label": "期初余额", "width": 16, "align": "right", "number_format": "#,##0.00", "sum": True},
        {"field": "period_debit", "label": "本期借方", "width": 16, "align": "right", "number_format": "#,##0.00", "sum": True},
        {"field": "period_credit", "label": "本期贷方", "width": 16, "align": "right", "number_format": "#,##0.00", "sum": True},
        {"field": "closing_balance", "label": "期末余额", "width": 16, "align": "right", "number_format": "#,##0.00", "sum": True},
    ],
    "show_totals": True,
    "total_label": "合计",
    "freeze_panes": True,
}

_AL_XLSX_SPEC: dict[str, Any] = {
    "sheet_name": "Account Ledger",
    "title": "科目明细账 {{ doc.account_code }} {{ doc.account_name }} ({{ doc.currency_code }})",
    "show_company_header": True,
    "header_fields": [
        {"label": "期间", "field": "period_range"},
        {"label": "期初余额", "field": "opening_balance"},
    ],
    "rows_field": "entries",
    "columns": [
        {"field": "posting_date", "label": "日期", "width": 14, "align": "center"},
        {"field": "document_no", "label": "凭证号", "width": 18, "align": "left"},
        {"field": "description", "label": "摘要", "width": 32, "align": "left"},
        {"field": "debit_amount", "label": "借方", "width": 16, "align": "right", "number_format": "#,##0.00", "sum": True},
        {"field": "credit_amount", "label": "贷方", "width": 16, "align": "right", "number_format": "#,##0.00", "sum": True},
        {"field": "running_balance", "label": "余额", "width": 16, "align": "right", "number_format": "#,##0.00"},
    ],
    "show_totals": True,
    "total_label": "本期合计",
    "freeze_panes": True,
}



_BS_PRINT_HTML = """<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>资产负债表 {{ doc.as_of_date }}</title>
<style>
  body { font-family: "Noto Sans CJK SC", -apple-system, "PingFang SC", "Microsoft YaHei", sans-serif; font-size: 11px; color: #1f2937; }
  h1 { text-align: center; font-size: 16px; margin: 0 0 4px 0; }
  .sub { text-align: center; color: #4b5563; margin-bottom: 12px; }
  h2 { font-size: 13px; margin: 12px 0 4px 0; border-bottom: 1px solid #374151; padding-bottom: 2px; }
  table { width: 100%; border-collapse: collapse; margin-bottom: 8px; }
  th, td { border: 1px solid #d1d5db; padding: 5px 6px; }
  th { background: #f3f4f6; text-align: left; }
  .num { text-align: right; font-variant-numeric: tabular-nums; }
  .tot td { background: #f9fafb; font-weight: 700; border-top: 2px solid #374151; }
</style>
</head>
<body>
  <h1>资 产 负 债 表 (Balance Sheet)</h1>
  <div class="sub">{{ company.display_name }} · 截止日期：{{ doc.as_of_date }} · 币种：{{ doc.currency_code }} · 平衡校验：{% if doc.is_balanced %}已平衡{% else %}不平衡(差额 {{ doc.difference }}){% endif %}</div>
  <h2>一、资产 (Assets)</h2>
  <table>
    <thead><tr><th style="width:18%">科目代码</th><th>科目名称</th><th class="num" style="width:24%">期末余额</th></tr></thead>
    <tbody>
      {% for r in doc.assets %}<tr><td>{{ r.account_code }}</td><td>{{ r.account_name }}</td><td class="num">{{ r.amount }}</td></tr>{% endfor %}
      <tr class="tot"><td colspan="2">资产总计 (Total Assets)</td><td class="num">{{ doc.total_assets }}</td></tr>
    </tbody>
  </table>
  <h2>二、负债 (Liabilities)</h2>
  <table>
    <thead><tr><th style="width:18%">科目代码</th><th>科目名称</th><th class="num" style="width:24%">期末余额</th></tr></thead>
    <tbody>
      {% for r in doc.liabilities %}<tr><td>{{ r.account_code }}</td><td>{{ r.account_name }}</td><td class="num">{{ r.amount }}</td></tr>{% endfor %}
      <tr class="tot"><td colspan="2">负债合计 (Total Liabilities)</td><td class="num">{{ doc.total_liabilities }}</td></tr>
    </tbody>
  </table>
  <h2>三、所有者权益 (Equity)</h2>
  <table>
    <thead><tr><th style="width:18%">科目代码</th><th>科目名称</th><th class="num" style="width:24%">期末余额</th></tr></thead>
    <tbody>
      {% for r in doc.equity %}<tr><td>{{ r.account_code }}</td><td>{{ r.account_name }}</td><td class="num">{{ r.amount }}</td></tr>{% endfor %}
      <tr class="tot"><td colspan="2">所有者权益合计 (Total Equity)</td><td class="num">{{ doc.total_equity }}</td></tr>
      <tr class="tot"><td colspan="2">负债和所有者权益总计 (Total Liabilities & Equity)</td><td class="num">{{ doc.total_liabilities_and_equity }}</td></tr>
    </tbody>
  </table>
</body>
</html>"""

_IS_PRINT_HTML = """<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>利润表 {{ doc.from_date }} ~ {{ doc.to_date }}</title>
<style>
  body { font-family: "Noto Sans CJK SC", -apple-system, "PingFang SC", "Microsoft YaHei", sans-serif; font-size: 11px; color: #1f2937; }
  h1 { text-align: center; font-size: 16px; margin: 0 0 4px 0; }
  .sub { text-align: center; color: #4b5563; margin-bottom: 12px; }
  table { width: 100%; border-collapse: collapse; }
  th, td { border: 1px solid #d1d5db; padding: 5px 6px; }
  th { background: #f3f4f6; text-align: left; }
  .num { text-align: right; font-variant-numeric: tabular-nums; }
  .tot td { background: #f9fafb; font-weight: 700; border-top: 2px solid #374151; }
</style>
</head>
<body>
  <h1>利 润 表 (Income Statement)</h1>
  <div class="sub">{{ company.display_name }} · 期间：{{ doc.from_date }} 至 {{ doc.to_date }} · 币种：{{ doc.currency_code }}</div>
  <table>
    <thead><tr><th style="width:22%">分类</th><th style="width:16%">科目代码</th><th>科目名称</th><th class="num" style="width:22%">本期金额</th></tr></thead>
    <tbody>
      {% for r in doc.income %}<tr><td>{{ r.section }}</td><td>{{ r.account_code }}</td><td>{{ r.account_name }}</td><td class="num">{{ r.amount }}</td></tr>{% endfor %}
      <tr class="tot"><td colspan="3">营业收入合计 (Total Income)</td><td class="num">{{ doc.total_income }}</td></tr>
      {% for r in doc.cost_of_goods_sold %}<tr><td>{{ r.section }}</td><td>{{ r.account_code }}</td><td>{{ r.account_name }}</td><td class="num">{{ r.amount }}</td></tr>{% endfor %}
      <tr class="tot"><td colspan="3">毛利 (Gross Profit)</td><td class="num">{{ doc.gross_profit }}</td></tr>
      {% for r in doc.expenses %}<tr><td>{{ r.section }}</td><td>{{ r.account_code }}</td><td>{{ r.account_name }}</td><td class="num">{{ r.amount }}</td></tr>{% endfor %}
      <tr class="tot"><td colspan="3">期间费用合计 (Total Expenses)</td><td class="num">{{ doc.total_expenses }}</td></tr>
      <tr class="tot"><td colspan="3">净利润 (Net Income)</td><td class="num">{{ doc.net_income }}</td></tr>
    </tbody>
  </table>
</body>
</html>"""

_CF_PRINT_HTML = """<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>现金流量表 {{ doc.from_date }} ~ {{ doc.to_date }}</title>
<style>
  body { font-family: "Noto Sans CJK SC", -apple-system, "PingFang SC", "Microsoft YaHei", sans-serif; font-size: 11px; color: #1f2937; }
  h1 { text-align: center; font-size: 16px; margin: 0 0 4px 0; }
  .sub { text-align: center; color: #4b5563; margin-bottom: 12px; }
  table { width: 100%; border-collapse: collapse; }
  th, td { border: 1px solid #d1d5db; padding: 5px 6px; }
  th { background: #f3f4f6; text-align: left; }
  .num { text-align: right; font-variant-numeric: tabular-nums; }
  .tot td { background: #f9fafb; font-weight: 700; border-top: 2px solid #374151; }
</style>
</head>
<body>
  <h1>现 金 流 量 表 (Cash Flow Statement - Indirect)</h1>
  <div class="sub">{{ company.display_name }} · 期间：{{ doc.from_date }} 至 {{ doc.to_date }} · 币种：{{ doc.currency_code }} · 勾稽：{% if doc.is_reconciled %}已勾稽{% else %}差额 {{ doc.difference }}{% endif %}</div>
  <table>
    <thead><tr><th style="width:28%">活动分类</th><th style="width:14%">科目代码</th><th>项目</th><th class="num" style="width:22%">现金流金额</th></tr></thead>
    <tbody>
      {% for r in doc.operating_activities %}<tr><td>{{ r.section }}</td><td>{{ r.account_code }}</td><td>{{ r.label }}</td><td class="num">{{ r.amount }}</td></tr>{% endfor %}
      <tr class="tot"><td colspan="3">经营活动现金流净额 (Operating Cash Flow)</td><td class="num">{{ doc.operating_total }}</td></tr>
      {% for r in doc.investing_activities %}<tr><td>{{ r.section }}</td><td>{{ r.account_code }}</td><td>{{ r.label }}</td><td class="num">{{ r.amount }}</td></tr>{% endfor %}
      <tr class="tot"><td colspan="3">投资活动现金流净额 (Investing Cash Flow)</td><td class="num">{{ doc.investing_total }}</td></tr>
      {% for r in doc.financing_activities %}<tr><td>{{ r.section }}</td><td>{{ r.account_code }}</td><td>{{ r.label }}</td><td class="num">{{ r.amount }}</td></tr>{% endfor %}
      <tr class="tot"><td colspan="3">筹资活动现金流净额 (Financing Cash Flow)</td><td class="num">{{ doc.financing_total }}</td></tr>
      <tr class="tot"><td colspan="3">现金及现金等价物净增加额</td><td class="num">{{ doc.net_cash_change }}</td></tr>
      <tr><td colspan="3">期初现金余额 (Opening Cash)</td><td class="num">{{ doc.opening_cash }}</td></tr>
      <tr class="tot"><td colspan="3">期末现金余额 (Closing Cash)</td><td class="num">{{ doc.closing_cash }}</td></tr>
    </tbody>
  </table>
</body>
</html>"""

_BS_XLSX_SPEC: dict[str, Any] = {
    "sheet_name": "资产负债表",
    "title": "资产负债表 ({{ doc.as_of_date }} / {{ doc.currency_code }})",
    "show_company_header": True,
    "rows_field": "rows",
    "columns": [
        {"field": "section", "label": "分类", "width": 24, "align": "left"},
        {"field": "account_code", "label": "科目代码", "width": 14, "align": "left"},
        {"field": "account_name", "label": "科目名称", "width": 34, "align": "left"},
        {"field": "amount", "label": "期末余额", "width": 18, "align": "right", "number_format": "#,##0.00"},
    ],
    "show_totals": False,
    "freeze_panes": True,
}

_IS_XLSX_SPEC: dict[str, Any] = {
    "sheet_name": "利润表",
    "title": "利润表 ({{ doc.from_date }} ~ {{ doc.to_date }} / {{ doc.currency_code }})",
    "show_company_header": True,
    "rows_field": "rows",
    "columns": [
        {"field": "section", "label": "分类", "width": 24, "align": "left"},
        {"field": "account_code", "label": "科目代码", "width": 14, "align": "left"},
        {"field": "account_name", "label": "科目名称", "width": 34, "align": "left"},
        {"field": "amount", "label": "本期金额", "width": 18, "align": "right", "number_format": "#,##0.00"},
    ],
    "show_totals": False,
    "freeze_panes": True,
}

_CF_XLSX_SPEC: dict[str, Any] = {
    "sheet_name": "现金流量表",
    "title": "现金流量表 ({{ doc.from_date }} ~ {{ doc.to_date }} / {{ doc.currency_code }})",
    "show_company_header": True,
    "rows_field": "rows",
    "columns": [
        {"field": "section", "label": "活动分类", "width": 26, "align": "left"},
        {"field": "account_code", "label": "科目代码", "width": 14, "align": "left"},
        {"field": "label", "label": "项目", "width": 34, "align": "left"},
        {"field": "amount", "label": "现金流金额", "width": 18, "align": "right", "number_format": "#,##0.00"},
    ],
    "show_totals": False,
    "freeze_panes": True,
}

def register_gl_template_contracts() -> None:
    """总账模块单向向 foundation 注册 3 套单据/报表数据契约与参考模板（零反向引用）。"""
    global _gl_contracts_registered
    if _gl_contracts_registered:
        return

    register_doc_contract(
        DocTemplateContract(
            doc_type="journal_voucher",
            label="记账凭证",
            description="总账手工记账凭证（含表头与借贷分录明细）",
            variables_schema={
                "company": ["legal_name", "display_name", "tax_id", "address", "phone"],
                "doc": [
                    "id", "voucher_no", "posting_date", "status", "description",
                    "posted_by", "total_debit", "total_credit",
                    "lines[].account_code", "lines[].account_name",
                    "lines[].description", "lines[].debit", "lines[].credit",
                ],
                "comments": ["comments[].author", "comments[].content", "comments[].created_at"],
            },
            sample_data={
                "id": 1,
                "voucher_no": "JV-2026-0001",
                "posting_date": "2026-03-31",
                "status": "posted",
                "description": "3 月咨询服务收款",
                "posted_by": "cfo",
                "total_debit": "1000.00",
                "total_credit": "1000.00",
                "lines": [
                    {"account_code": "10100", "account_name": "银行存款", "description": "收款", "debit": "1000.00", "credit": "0.00"},
                    {"account_code": "40100", "account_name": "主营业务收入", "description": "服务费", "debit": "0.00", "credit": "1000.00"},
                ],
            },
            default_print_code="JV-PRINT-DEFAULT",
            default_print_name="标准 A4 记账凭证",
            default_print_html=_JV_PRINT_HTML,
            default_print_orientation="portrait",
            default_xlsx_code="JV-XLSX-DEFAULT",
            default_xlsx_name="记账凭证 Excel 导出",
            default_xlsx_spec=_JV_XLSX_SPEC,
        )
    )

    register_doc_contract(
        DocTemplateContract(
            doc_type="trial_balance",
            label="试算平衡表",
            description="指定期间的科目期初、本期发生额与期末余额汇总",
            variables_schema={
                "company": ["legal_name", "display_name", "tax_id"],
                "doc": [
                    "from_date", "to_date", "currency_view", "currency_code", "is_balanced",
                    "rows[].account_code", "rows[].account_name",
                    "rows[].opening_balance", "rows[].period_debit",
                    "rows[].period_credit", "rows[].closing_balance",
                ],
            },
            sample_data={
                "from_date": "2026-03-01",
                "to_date": "2026-03-31",
                "currency_view": "lcy",
                "currency_code": "USD",
                "is_balanced": True,
                "rows": [
                    {"account_code": "10100", "account_name": "银行存款", "opening_balance": "0.00", "period_debit": "1000.00", "period_credit": "0.00", "closing_balance": "1000.00"},
                    {"account_code": "40100", "account_name": "主营业务收入", "opening_balance": "0.00", "period_debit": "0.00", "period_credit": "1000.00", "closing_balance": "-1000.00"},
                ],
            },
            default_print_code="TB-PRINT-DEFAULT",
            default_print_name="标准横向 A4 试算平衡表",
            default_print_html=_TB_PRINT_HTML,
            default_print_orientation="landscape",
            default_xlsx_code="TB-XLSX-DEFAULT",
            default_xlsx_name="试算平衡表 Excel 导出",
            default_xlsx_spec=_TB_XLSX_SPEC,
        )
    )

    register_doc_contract(
        DocTemplateContract(
            doc_type="account_ledger",
            label="科目明细账",
            description="单个总账科目的逐笔明细与滚动余额",
            variables_schema={
                "company": ["legal_name", "display_name", "tax_id"],
                "doc": [
                    "account_code", "account_name", "from_date", "to_date",
                    "period_range", "currency_code", "opening_balance", "closing_balance",
                    "entries[].posting_date", "entries[].document_no", "entries[].description",
                    "entries[].debit_amount", "entries[].credit_amount", "entries[].running_balance",
                ],
            },
            sample_data={
                "account_code": "10100",
                "account_name": "银行存款",
                "from_date": "2026-03-01",
                "to_date": "2026-03-31",
                "period_range": "2026-03-01 ~ 2026-03-31",
                "currency_code": "USD",
                "opening_balance": "0.00",
                "closing_balance": "1000.00",
                "entries": [
                    {"posting_date": "2026-03-31", "document_no": "JV-2026-0001", "description": "收款", "debit_amount": "1000.00", "credit_amount": "0.00", "running_balance": "1000.00"},
                ],
            },
            default_print_code="AL-PRINT-DEFAULT",
            default_print_name="标准横向 A4 科目明细账",
            default_print_html=_AL_PRINT_HTML,
            default_print_orientation="landscape",
            default_xlsx_code="AL-XLSX-DEFAULT",
            default_xlsx_name="科目明细账 Excel 导出",
            default_xlsx_spec=_AL_XLSX_SPEC,
        )
    )


    register_doc_contract(
        DocTemplateContract(
            doc_type="balance_sheet",
            label="资产负债表",
            description="指定基准日的资产、负债与所有者权益汇总报表（自动计入未结转当期损益）",
            variables_schema={
                "company": ["legal_name", "display_name", "tax_id"],
                "doc": ["as_of_date", "currency_code", "total_assets", "total_liabilities", "total_equity", "is_balanced", "rows[]"],
            },
            sample_data={
                "as_of_date": "2026-06-30", "currency_code": "USD",
                "assets": [{"section": "资产 (Assets)", "account_code": "1010", "account_name": "银行存款", "amount": "1000.00"}],
                "liabilities": [],
                "equity": [{"section": "所有者权益 (Equity)", "account_code": "", "account_name": "当期未结转净利润", "amount": "1000.00"}],
                "total_assets": "1000.00", "total_liabilities": "0.00", "total_equity": "1000.00",
                "total_liabilities_and_equity": "1000.00", "difference": "0.00", "is_balanced": True,
                "rows": [{"section": "资产 (Assets)", "account_code": "1010", "account_name": "银行存款", "amount": "1000.00"}],
            },
            default_print_code="BS-PRINT-DEFAULT",
            default_print_name="标准 A4 资产负债表",
            default_print_html=_BS_PRINT_HTML,
            default_print_orientation="portrait",
            default_xlsx_code="BS-XLSX-DEFAULT",
            default_xlsx_name="资产负债表 Excel/CSV 导出",
            default_xlsx_spec=_BS_XLSX_SPEC,
        )
    )

    register_doc_contract(
        DocTemplateContract(
            doc_type="income_statement",
            label="利润表",
            description="指定期间的营业收入、成本、毛利、期间费用与净利润汇总报表",
            variables_schema={
                "company": ["legal_name", "display_name", "tax_id"],
                "doc": ["from_date", "to_date", "currency_code", "total_income", "total_cogs", "gross_profit", "total_expenses", "net_income", "rows[]"],
            },
            sample_data={
                "from_date": "2026-01-01", "to_date": "2026-06-30", "currency_code": "USD",
                "income": [{"section": "营业收入 (Income)", "account_code": "4010", "account_name": "销售收入", "amount": "2000.00"}],
                "cost_of_goods_sold": [{"section": "主营业务成本 (COGS)", "account_code": "5100", "account_name": "主营成本", "amount": "1200.00"}],
                "expenses": [{"section": "期间费用 (Expenses)", "account_code": "6200", "account_name": "管理费用", "amount": "300.00"}],
                "total_income": "2000.00", "total_cogs": "1200.00", "gross_profit": "800.00",
                "total_expenses": "300.00", "net_income": "500.00",
                "rows": [{"section": "营业收入 (Income)", "account_code": "4010", "account_name": "销售收入", "amount": "2000.00"}],
            },
            default_print_code="IS-PRINT-DEFAULT",
            default_print_name="标准 A4 利润表",
            default_print_html=_IS_PRINT_HTML,
            default_print_orientation="portrait",
            default_xlsx_code="IS-XLSX-DEFAULT",
            default_xlsx_name="利润表 Excel/CSV 导出",
            default_xlsx_spec=_IS_XLSX_SPEC,
        )
    )

    register_doc_contract(
        DocTemplateContract(
            doc_type="cash_flow",
            label="现金流量表",
            description="间接法现金流量表（经营、投资、筹资活动现金净流与期初期末现金勾稽）",
            variables_schema={
                "company": ["legal_name", "display_name", "tax_id"],
                "doc": ["from_date", "to_date", "currency_code", "operating_total", "investing_total", "financing_total", "net_cash_change", "opening_cash", "closing_cash", "is_reconciled", "rows[]"],
            },
            sample_data={
                "from_date": "2026-01-01", "to_date": "2026-06-30", "currency_code": "USD",
                "operating_activities": [{"section": "经营活动现金流 (Operating)", "account_code": "", "label": "当期净利润", "amount": "500.00"}],
                "investing_activities": [], "financing_activities": [],
                "operating_total": "500.00", "investing_total": "0.00", "financing_total": "0.00",
                "net_cash_change": "500.00", "opening_cash": "0.00", "closing_cash": "500.00",
                "difference": "0.00", "is_reconciled": True,
                "rows": [{"section": "经营活动现金流 (Operating)", "account_code": "", "label": "当期净利润", "amount": "500.00"}],
            },
            default_print_code="CF-PRINT-DEFAULT",
            default_print_name="标准 A4 现金流量表",
            default_print_html=_CF_PRINT_HTML,
            default_print_orientation="portrait",
            default_xlsx_code="CF-XLSX-DEFAULT",
            default_xlsx_name="现金流量表 Excel/CSV 导出",
            default_xlsx_spec=_CF_XLSX_SPEC,
        )
    )

    _gl_contracts_registered = True
