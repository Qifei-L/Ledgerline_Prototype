from __future__ import annotations

from typing import Any

from app.modules.foundation import DocTemplateContract, register_doc_contract

_reporting_contracts_registered = False

_FIN_REPORT_PRINT_HTML = """<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<style>
  body { font-family: "Noto Sans SC", "PingFang SC", sans-serif; font-size: 11px; color: #111827; margin: 18px; }
  h1 { text-align: center; font-size: 18px; margin: 0 0 4px 0; }
  .sub { text-align: center; color: #4b5563; font-size: 11px; margin-bottom: 14px; }
  table { width: 100%; border-collapse: collapse; }
  th, td { border: 1px solid #d1d5db; padding: 5px 8px; }
  th { background: #f3f4f6; text-align: left; }
  .num { text-align: right; font-variant-numeric: tabular-nums; }
  .heading td { background: #eef2ff; font-weight: bold; }
  .bold td { font-weight: bold; background: #f9fafb; }
  .indent { padding-left: 22px; }
</style>
</head>
<body>
  <h1>{{ doc.name }}</h1>
  <div class="sub">{{ company.display_name }} · 期间: {{ doc.from_date }} ~ {{ doc.to_date }} · 币种: {{ doc.currency_code }}</div>
  <table>
    <thead>
      <tr>
        <th style="width:14%">科目/行号</th>
        <th>项目</th>
        {% for col in doc.columns %}
        <th class="num">{{ col.label }}</th>
        {% endfor %}
      </tr>
    </thead>
    <tbody>
      {% for r in doc.rows %}
      <tr class="{% if r.row_type == 'heading' %}heading{% elif r.bold %}bold{% endif %}">
        <td>{{ r.account_code or r.row_no }}</td>
        <td class="{% if r.indent %}indent{% endif %}">{{ r.label }}</td>
        {% for col in doc.columns %}
        <td class="num">{% if r.row_type != 'heading' %}{{ r['values'].get(col.col_no, '') }}{% endif %}</td>
        {% endfor %}
      </tr>
      {% endfor %}
    </tbody>
  </table>
</body>
</html>"""

_FIN_REPORT_XLSX_SPEC: dict[str, Any] = {
    "sheet_name": "Financial Report",
    "title": "{{ doc.name }} ({{ doc.from_date }} ~ {{ doc.to_date }} / {{ doc.currency_code }})",
    "show_company_header": True,
    "rows_field": "rows",
    "columns": [
        {"field": "row_no", "label": "行号", "width": 16, "align": "left"},
        {"field": "account_code", "label": "科目代码", "width": 14, "align": "left"},
        {"field": "label", "label": "项目名称", "width": 38, "align": "left"},
        {"field": "primary_amount", "label": "本期/主列金额", "width": 18, "align": "right", "number_format": "#,##0.00"},
    ],
    "show_totals": False,
    "freeze_panes": True,
}



_DATASET_PRINT_HTML = """<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<style>
  body { font-family: "Noto Sans SC", "PingFang SC", sans-serif; font-size: 10px; color: #111827; margin: 16px; }
  h1 { text-align: center; font-size: 16px; margin: 0 0 4px 0; }
  .sub { text-align: center; color: #4b5563; font-size: 10px; margin-bottom: 12px; }
  table { width: 100%; border-collapse: collapse; }
  th, td { border: 1px solid #d1d5db; padding: 4px 6px; }
  th { background: #f3f4f6; text-align: left; }
  .num { text-align: right; font-variant-numeric: tabular-nums; }
</style>
</head>
<body>
  <h1>{{ doc.name }}</h1>
  <div class="sub">{{ company.display_name }} · 数据集: {{ doc.code }} · 总行数: {{ doc.total }}</div>
  <table>
    <thead>
      <tr>
        {% for col in doc.columns %}
        <th class="{% if col.align == 'right' %}num{% endif %}">{{ col.label }}</th>
        {% endfor %}
      </tr>
    </thead>
    <tbody>
      {% for r in doc.rows %}
      <tr>
        {% for col in doc.columns %}
        <td class="{% if col.align == 'right' %}num{% endif %}">{{ r.get(col.field, '') if r.get(col.field) is not none else '' }}</td>
        {% endfor %}
      </tr>
      {% endfor %}
    </tbody>
  </table>
</body>
</html>"""

def register_reporting_template_contracts() -> None:
    """L5 reporting 向 L1 foundation 单向注册通用可配置报表打印/导出契约。"""
    global _reporting_contracts_registered
    if _reporting_contracts_registered:
        return
    register_doc_contract(
        DocTemplateContract(
            doc_type="financial_report",
            label="通用财务报表（预定义/自定义）",
            description="适用于 STD-BS / STD-IS / STD-CF 及所有用户自定义行列报表的打印与导出",
            variables_schema={
                "company": ["legal_name", "display_name", "tax_id"],
                "doc": ["code", "name", "from_date", "to_date", "currency_code", "columns", "rows"],
            },
            sample_data={
                "code": "STD-IS",
                "name": "利润表 (Income Statement)",
                "from_date": "2026-01-01",
                "to_date": "2026-06-30",
                "currency_code": "USD",
                "columns": [{"col_no": "C1", "label": "本期金额"}],
                "rows": [
                    {"row_no": "INCOME", "account_code": "", "label": "营业收入合计", "row_type": "subtotal", "bold": True, "indent": 0, "values": {"C1": "50000.00"}, "primary_amount": "50000.00"},
                ],
            },
            default_print_code="FIN-RPT-PRINT-DEFAULT",
            default_print_name="标准 A4 财务报表",
            default_print_html=_FIN_REPORT_PRINT_HTML,
            default_print_orientation="portrait",
            default_xlsx_code="FIN-RPT-XLSX-DEFAULT",
            default_xlsx_name="通用财务报表 Excel 导出",
            default_xlsx_spec=_FIN_REPORT_XLSX_SPEC,
        )
    )
    register_doc_contract(
        DocTemplateContract(
            doc_type="dataset_table",
            label="通用只读数据集报表（跨模块明细/分组）",
            description="适用于所有注册到 reporting 数据集底座的业务表打印与导出",
            variables_schema={
                "company": ["legal_name", "display_name", "tax_id"],
                "doc": ["code", "name", "total", "columns", "rows"],
            },
            sample_data={
                "code": "ar_ledger",
                "name": "客户应收台账 (AR Ledger)",
                "total": 1,
                "columns": [{"field": "customer_code", "label": "客户代码", "align": "left"}],
                "rows": [{"customer_code": "C001"}],
            },
            default_print_code="DATASET-PRINT-DEFAULT",
            default_print_name="标准横向 A4 数据集报表",
            default_print_html=_DATASET_PRINT_HTML,
            default_print_orientation="landscape",
            default_xlsx_code="DATASET-XLSX-DEFAULT",
            default_xlsx_name="通用数据集 Excel 导出",
            default_xlsx_spec={
                "sheet_name": "Dataset",
                "title": "{{ doc.name }}",
                "show_company_header": True,
                "rows_field": "rows",
                "columns": [{"field": "customer_code", "label": "字段", "width": 20, "align": "left"}],
            },
        )
    )
    _reporting_contracts_registered = True
