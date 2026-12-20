from __future__ import annotations

import json
from typing import Any

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.modules.reporting.models import ReportDefinition

_DEFAULT_COLUMNS: list[dict[str, Any]] = [
    {"col_no": "C1", "label": "本期金额", "period_type": "current"},
]

_BS_COLUMNS: list[dict[str, Any]] = [
    {"col_no": "C1", "label": "期末余额", "period_type": "current"},
]

SYSTEM_REPORT_SEEDS: list[dict[str, Any]] = [
    {
        "code": "STD-BS",
        "name": "资产负债表 (Balance Sheet)",
        "description": "系统预定义标准资产负债表（含未结转当期净利润，自动校验资产=负债+所有者权益）。可一键克隆修改口径。",
        "category": "balance_sheet",
        "columns": _BS_COLUMNS,
        "rows": [
            {"row_no": "H_ASSETS", "label": "一、资产 (Assets)", "row_type": "heading", "bold": True},
            {
                "row_no": "ASSETS",
                "label": "资产合计 (Total Assets)",
                "row_type": "accounts",
                "categories": ["assets"],
                "calc_mode": "balance",
                "sign": 1,
                "expand_accounts": True,
                "bold": True,
            },
            {"row_no": "H_LIAB", "label": "二、负债 (Liabilities)", "row_type": "heading", "bold": True},
            {
                "row_no": "LIAB",
                "label": "负债合计 (Total Liabilities)",
                "row_type": "accounts",
                "categories": ["liabilities"],
                "calc_mode": "balance",
                "sign": -1,
                "expand_accounts": True,
                "bold": True,
            },
            {"row_no": "H_EQ", "label": "三、所有者权益 (Equity)", "row_type": "heading", "bold": True},
            {
                "row_no": "EQ_BOOK",
                "label": "账面所有者权益 (Recorded Equity)",
                "row_type": "accounts",
                "categories": ["equity"],
                "calc_mode": "balance",
                "sign": -1,
                "expand_accounts": True,
            },
            {
                "row_no": "CURR_NI",
                "label": "未结转当期净利润 (Current Period Net Income)",
                "row_type": "net_income",
                "calc_mode": "balance",
                "sign": 1,
            },
            {
                "row_no": "TOTAL_EQ",
                "label": "所有者权益合计 (Total Equity)",
                "row_type": "formula",
                "formula": "EQ_BOOK + CURR_NI",
                "bold": True,
            },
            {
                "row_no": "TOTAL_LE",
                "label": "负债及所有者权益总计 (Total Liabilities & Equity)",
                "row_type": "formula",
                "formula": "LIAB + TOTAL_EQ",
                "bold": True,
            },
            {
                "row_no": "DIFF",
                "label": "试算平衡差额 (Assets - L&E)",
                "row_type": "formula",
                "formula": "ASSETS - TOTAL_LE",
                "bold": True,
            },
        ],
    },
    {
        "code": "STD-IS",
        "name": "利润表 (Income Statement)",
        "description": "系统预定义标准利润表（收入、成本、毛利、期间费用与净利润）。可一键克隆增加毛利率、部门拆列或同期对比。",
        "category": "income_statement",
        "columns": _DEFAULT_COLUMNS,
        "rows": [
            {"row_no": "H_INC", "label": "一、营业收入 (Operating Income)", "row_type": "heading", "bold": True},
            {
                "row_no": "INCOME",
                "label": "营业收入合计 (Total Income)",
                "row_type": "accounts",
                "categories": ["income"],
                "calc_mode": "net_change",
                "sign": -1,
                "expand_accounts": True,
                "bold": True,
            },
            {"row_no": "H_COGS", "label": "二、营业成本 (Cost of Goods Sold)", "row_type": "heading", "bold": True},
            {
                "row_no": "COGS",
                "label": "营业成本合计 (Total COGS)",
                "row_type": "accounts",
                "categories": ["cost_of_goods_sold"],
                "calc_mode": "net_change",
                "sign": 1,
                "expand_accounts": True,
                "bold": True,
            },
            {
                "row_no": "GP",
                "label": "毛利 (Gross Profit)",
                "row_type": "formula",
                "formula": "INCOME - COGS",
                "bold": True,
            },
            {"row_no": "H_EXP", "label": "三、期间费用 (Operating Expenses)", "row_type": "heading", "bold": True},
            {
                "row_no": "EXP",
                "label": "期间费用合计 (Total Expenses)",
                "row_type": "accounts",
                "categories": ["expense"],
                "calc_mode": "net_change",
                "sign": 1,
                "expand_accounts": True,
                "bold": True,
            },
            {
                "row_no": "NI",
                "label": "净利润 (Net Income)",
                "row_type": "formula",
                "formula": "GP - EXP",
                "bold": True,
            },
        ],
    },
    {
        "code": "STD-CF",
        "name": "现金流量表·间接法 (Cash Flow Statement)",
        "description": "系统预定义间接法现金流量表（净利润 + 营运资金变动 + 投资/筹资活动，自动与期初/期末现金勾稽）。可一键克隆调整科目归类。",
        "category": "cash_flow",
        "columns": _DEFAULT_COLUMNS,
        "rows": [
            {"row_no": "H_OP", "label": "一、经营活动产生的现金流量 (Operating Activities)", "row_type": "heading", "bold": True},
            {
                "row_no": "CF_NI",
                "label": "当期净利润 (Net Income)",
                "row_type": "net_income",
                "calc_mode": "net_change",
                "sign": 1,
            },
            {
                "row_no": "CF_WC_ASSET",
                "label": "经营性流动资产变动 (Working Capital Assets)",
                "row_type": "accounts",
                "categories": ["assets"],
                "exclude_prefixes": ["10", "15", "16", "17", "18"],
                "calc_mode": "net_change",
                "sign": -1,
                "expand_accounts": True,
            },
            {
                "row_no": "CF_WC_LIAB",
                "label": "经营性流动负债变动 (Working Capital Liabilities)",
                "row_type": "accounts",
                "categories": ["liabilities"],
                "exclude_prefixes": ["25", "26", "27", "28"],
                "calc_mode": "net_change",
                "sign": -1,
                "expand_accounts": True,
            },
            {
                "row_no": "OP_TOTAL",
                "label": "经营活动现金流净额 (Net Operating Cash Flow)",
                "row_type": "formula",
                "formula": "CF_NI + CF_WC_ASSET + CF_WC_LIAB",
                "bold": True,
            },
            {"row_no": "H_INV", "label": "二、投资活动产生的现金流量 (Investing Activities)", "row_type": "heading", "bold": True},
            {
                "row_no": "INV_TOTAL",
                "label": "投资活动现金流净额 (Net Investing Cash Flow)",
                "row_type": "accounts",
                "categories": ["assets"],
                "code_prefixes": ["15", "16", "17", "18"],
                "calc_mode": "net_change",
                "sign": -1,
                "expand_accounts": True,
                "bold": True,
            },
            {"row_no": "H_FIN", "label": "三、筹资活动产生的现金流量 (Financing Activities)", "row_type": "heading", "bold": True},
            {
                "row_no": "FIN_LT_LIAB",
                "label": "长期借款与非流动负债变动 (Long-Term Liabilities)",
                "row_type": "accounts",
                "categories": ["liabilities"],
                "code_prefixes": ["25", "26", "27", "28"],
                "calc_mode": "net_change",
                "sign": -1,
                "expand_accounts": True,
            },
            {
                "row_no": "FIN_EQ",
                "label": "所有者权益变动 (Equity Injections / Dividends)",
                "row_type": "accounts",
                "categories": ["equity"],
                "calc_mode": "net_change",
                "sign": -1,
                "expand_accounts": True,
            },
            {
                "row_no": "FIN_TOTAL",
                "label": "筹资活动现金流净额 (Net Financing Cash Flow)",
                "row_type": "formula",
                "formula": "FIN_LT_LIAB + FIN_EQ",
                "bold": True,
            },
            {
                "row_no": "NET_CASH_CHG",
                "label": "现金及现金等价物净增加额 (Net Change in Cash)",
                "row_type": "formula",
                "formula": "OP_TOTAL + INV_TOTAL + FIN_TOTAL",
                "bold": True,
            },
            {
                "row_no": "OPEN_CASH",
                "label": "期初现金及银行余额 (Opening Cash)",
                "row_type": "accounts",
                "categories": ["assets"],
                "code_prefixes": ["10"],
                "calc_mode": "opening",
                "sign": 1,
            },
            {
                "row_no": "CLOSE_CASH",
                "label": "期末现金及银行余额 (Closing Cash)",
                "row_type": "accounts",
                "categories": ["assets"],
                "code_prefixes": ["10"],
                "calc_mode": "balance",
                "sign": 1,
                "bold": True,
            },
            {
                "row_no": "RECON_DIFF",
                "label": "现金勾稽差额 (Opening + Net Change - Closing)",
                "row_type": "formula",
                "formula": "OPEN_CASH + NET_CASH_CHG - CLOSE_CASH",
                "bold": True,
            },
        ],
    },
]


def ensure_system_report_definitions(db: Session) -> None:
    """幂等写入系统预定义的 3 套核心财务报表配置（STD-BS / STD-IS / STD-CF）。"""
    existing = set(
        db.execute(select(ReportDefinition.code).where(ReportDefinition.is_system.is_(True)))
        .scalars()
        .all()
    )
    added = False
    for seed in SYSTEM_REPORT_SEEDS:
        if seed["code"] in existing:
            continue
        db.add(
            ReportDefinition(
                code=seed["code"],
                name=seed["name"],
                description=seed["description"],
                category=seed["category"],
                is_system=True,
                rows_json=json.dumps(seed["rows"], ensure_ascii=False),
                columns_json=json.dumps(seed["columns"], ensure_ascii=False),
            )
        )
        added = True
    if added:
        db.flush()
