-- 账套库：每个账套一个 schema（book_<小写代码>），这份脚本在每个账套的 schema 里各应用一次，表名不带 schema。
-- 开发阶段没有迁移链：要加表或列就直接改这个文件（已有的库要重建 schema）。所有语句可重复执行。
--
-- 约定：
--   * 一个集合一张表，列和 Domain 里数据类的属性一一对应（列名 = 属性名的下划线写法，程序启动时对不上会直接报错）。
--   * 主键用代码里已有的自然键（Id、No、代码）；没有自然键的表用 pos（列表里的位置）。
--   * pos 记列表顺序，读出来按它排；子表主键 = 父表主键 + pos，外键指向同 schema 的父表，删父表连带删子表。
--   * 枚举列存程序里的代码（没有代码的枚举存成员名）；简单值列表（税码 Id 等）用数组列；
--     只有保存的筛选 / 分析布局这种自由结构用 jsonb。
--   * 数量金额用不限定小数位的 numeric，保证和内存里的小数完全一样；日期用 date，带时刻的用 timestamp，UTC 时刻用 timestamptz。
--   * 总账分录、商品分录等账本分录表主要是追加；索引只建查询用的几个（单据号、科目、往来方、商品、过账日期）。

-- 直连模式（Ledgerline:Store=direct）的设置缓存版本：写入时只要有"设置类"表发生变化（或整本重写），同一个事务里把 setup_version 加一。
-- setup_epoch 在 schema 建好时生成一次（删掉重建、改码后新建都会换），进程内的设置缓存按 (schema, epoch, setup_version) 取用。
-- 这张表不在 BookTables 登记里（不属于账本快照），也不是业务模块表（PostgresBookLifecycle 排除它）。
create table if not exists book_version (
    id             smallint primary key check (id = 1),
    setup_epoch    uuid not null default gen_random_uuid(),
    setup_version  integer not null default 0
);
insert into book_version (id) values (1) on conflict (id) do nothing;

-- 直连模式：号码计数器（单据 id doc_id、交易号 last_txn、各类凭证的流水号 doc_seq:<类型>）上次留下的值。
-- 操作失败回滚后，号码已经用掉的位置不退回（和一直留在内存里的账本一样），所以失败的操作也把它们写进来；成功的操作写它们当前的值。
-- 载入时和从分录算出来的值取较大者。这张表不在 BookTables 登记里，也不是业务模块表（PostgresBookLifecycle 排除它）。
create table if not exists book_counter (
    name   text primary key,
    value  integer not null
);

-- ===================================================================================================
-- 一、单行表：账本的设置（id 固定为 1）
-- ===================================================================================================

create table if not exists book_setting (
    id                      smallint primary key check (id = 1),
    format                  integer,
    allow_from              date,
    allow_to                date,
    closed_months           text[],
    show_reversed           boolean,
    correction_default      boolean,
    notes                   text[],
    next_id_value           integer,
    payment_tolerance_pct   numeric,
    max_payment_tolerance   numeric,
    setups_written          boolean,
    clock                   timestamp,
    deferral_allow_from     date,
    deferral_allow_to       date,
    modules_off             text[],
    module_features_off     text[],
    inv_features_off        text[],
    trade_features_off      text[]
);

create table if not exists company_info (
    id smallint primary key check (id = 1),
    code text, name text, country text, currency text, amount_decimals integer, vat_due_day integer,
    return_currency text, return_currency_decimals integer, return_rate_source text
);

create table if not exists inventory_settings (
    id smallint primary key check (id = 1),
    expected_cost_posting_to_gl boolean, default_location_id integer, average_cost_calc_type text,
    location_mandatory boolean, prevent_negative_inventory boolean, default_costing_method text,
    variant_mandatory_if_exists boolean, transfer_steps integer, in_transit_location_id integer
);

create table if not exists gl_setup (
    id smallint primary key check (id = 1),
    book_id integer, allow_posting_from date, allow_posting_to date, register_time boolean,
    check_gl_account_usage boolean, invoice_rounding_precision numeric, inv_rounding_type text,
    local_currency_code text, unrealized_vat_enabled boolean, vat_rounding_type text, updated_at_utc timestamptz
);

create table if not exists sales_setup (
    id smallint primary key check (id = 1),
    book_id integer, exact_cost_reversing_mandatory boolean, credit_limit_warning boolean, block_over_credit_limit boolean,
    invoice_rounding boolean, default_shipment_on_invoice boolean, allow_direct_credit_memo boolean,
    allow_direct_debit_note boolean, copy_comments_to_invoice boolean, overdue_warning boolean, stockout_warning boolean,
    return_receipt_on_credit_memo boolean, ext_doc_no_mandatory boolean, check_prepmt_when_posting boolean,
    default_qty_to_ship text, updated_at_utc timestamptz
);

create table if not exists purchase_setup (
    id smallint primary key check (id = 1),
    book_id integer, exact_cost_reversing_mandatory boolean, ext_doc_no_mandatory boolean, receipt_on_invoice boolean,
    allow_direct_credit_memo boolean, allow_direct_debit_note boolean, strict_purchase_pricing boolean,
    invoice_rounding boolean, return_shipment_on_credit_memo boolean, copy_comments_to_invoice boolean,
    check_prepmt_when_posting boolean, default_qty_to_receive text, updated_at_utc timestamptz
);

create table if not exists vat_settings (
    id smallint primary key check (id = 1),
    max_vat_difference numeric, use_vat_date boolean, settlement_account_id integer
);

create table if not exists prepayment_setup (
    id smallint primary key check (id = 1),
    sales_prepayment_account_id integer, purchase_prepayment_account_id integer
);

-- ===================================================================================================
-- 二、主数据
-- ===================================================================================================

create table if not exists account (
    id integer primary key, pos integer not null, code text, name text
);
create index if not exists account_code_ix on account (code);

-- 过账组 / 查找代码：一个集合一张表，列一样
create table if not exists gen_bus_group (id integer primary key, pos integer not null, code text, description text);
create table if not exists gen_prod_group (id integer primary key, pos integer not null, code text, description text);
create table if not exists inv_group (id integer primary key, pos integer not null, code text, description text);
create table if not exists source_code (id integer primary key, pos integer not null, code text, description text);
create table if not exists reason_code (id integer primary key, pos integer not null, code text, description text);
create table if not exists vat_statement_template (id integer primary key, pos integer not null, code text, description text);
create table if not exists shipment_method (id integer primary key, pos integer not null, code text, description text);
create table if not exists customer_price_group (id integer primary key, pos integer not null, code text, description text);
create table if not exists customer_disc_group (id integer primary key, pos integer not null, code text, description text);
create table if not exists responsibility_center (id integer primary key, pos integer not null, code text, description text);
create table if not exists language_code (id integer primary key, pos integer not null, code text, description text);
create table if not exists country_code (id integer primary key, pos integer not null, code text, description text);
create table if not exists service_zone (id integer primary key, pos integer not null, code text, description text);
create table if not exists doc_sending_profile (id integer primary key, pos integer not null, code text, description text);
create table if not exists base_calendar (id integer primary key, pos integer not null, code text, description text);

create table if not exists item_category (
    id integer primary key, pos integer not null, code text, description text, parent_id integer, parent text
);

create table if not exists location (
    id integer primary key, pos integer not null, code text, name text, name2 text, address text, address2 text,
    city text, post_code text, county text, country text, contact text, phone text, fax text, email text, home_page text
);

create table if not exists item (
    id integer primary key, pos integer not null, no text, name text, unit text, category_id integer, category text,
    costing text, gen_prod text, inv_group text, sales_tax_ids integer[], purchase_tax_ids integer[], type text,
    standard_cost numeric, indirect_cost_percent numeric, unit_price numeric, profit_percent numeric, price_calc text,
    blocked boolean, sales_blocked boolean, purchase_blocked boolean, tracking text,
    gross_weight numeric, net_weight numeric, unit_volume numeric, barcode text
);
create index if not exists item_no_ix on item (no);

create table if not exists item_charge (
    id integer primary key, pos integer not null, no text, description text, gen_prod text, tax_ids integer[]
);

create table if not exists item_template (
    id integer primary key, pos integer not null, code text, category_id integer, category text, costing text,
    gen_prod text, inv_group text, sales_tax_ids integer[], purchase_tax_ids integer[]
);

create table if not exists contact (
    id integer primary key, pos integer not null, code text, name text, is_customer boolean, is_vendor boolean,
    gen_bus text, fiscal_position_id integer, customer_group text, vendor_group text, vat_reg_no text, country text,
    currency text, payment_terms text, reminder_terms text, fin_charge_terms text, credit_limit numeric,
    apply_to_oldest boolean, name2 text, search_name text, address text, address2 text, city text, post_code text,
    county text, phone text, mobile text, email text, fax text, home_page text, language text, format_region text,
    primary_contact_no text, eori text, gln text, privacy_blocked boolean, last_modified timestamp
);
create index if not exists contact_code_ix on contact (code);

create table if not exists contact_person (
    contact_id integer not null references contact (id) on delete cascade, pos integer not null,
    no text, name text, job_title text, phone text, mobile text, email text,
    primary key (contact_id, pos)
);

create table if not exists contact_dim_rule (
    contact_id integer not null references contact (id) on delete cascade, pos integer not null,
    dimension text, value_posting text,
    primary key (contact_id, pos)
);

-- 客户侧 / 供应商侧（pos 0 = 客户，1 = 供应商）
create table if not exists contact_side (
    contact_id integer not null references contact (id) on delete cascade, pos integer not null,
    no text, blocked text, person_code text, responsibility_center text, bill_pay_to_no text, prices_including_vat boolean,
    prepayment_pct numeric, payment_method text, partner_type text, block_payment_tolerance boolean,
    preferred_bank_account text, location_code text, shipment_method text, base_calendar text, invoice_disc_code text,
    service_zone text, doc_sending_profile text, price_group text, disc_group text, allow_line_disc boolean,
    invoice_copies integer, copy_sell_to_addr text, cash_flow_payment_terms text, print_statements boolean,
    last_statement_no integer, ship_to_code text, combine_shipments boolean, reserve text, shipping_advice text,
    shipping_agent text, shipping_agent_service text, shipping_time text, priority integer, creditor_no text, lead_time text,
    primary key (contact_id, pos)
);

create table if not exists contact_address (
    contact_id integer not null, side_pos integer not null, pos integer not null,
    code text, name text, address text, address2 text, city text, post_code text, county text, country text,
    contact text, phone text, location_code text, shipment_method text,
    primary key (contact_id, side_pos, pos),
    foreign key (contact_id, side_pos) references contact_side (contact_id, pos) on delete cascade
);

create table if not exists contact_bank_account (
    contact_id integer not null, side_pos integer not null, pos integer not null,
    code text, name text, bank_account_no text, iban text, swift_code text, bank_branch_no text, city text, country text, currency text,
    primary key (contact_id, side_pos, pos),
    foreign key (contact_id, side_pos) references contact_side (contact_id, pos) on delete cascade
);

create table if not exists general_setup (
    id integer primary key, pos integer not null, gen_bus text, gen_prod text, sales_account_id integer, cogs_account_id integer,
    purchase_account_id integer, inv_adj_account_id integer, direct_cost_applied_account_id integer,
    overhead_applied_account_id integer, invt_accrual_interim_account_id integer, cogs_interim_account_id integer,
    purchase_variance_account_id integer, inventory_variance_account_id integer, mfg_variance_account_id integer
);

create table if not exists inventory_setup (
    id integer primary key, pos integer not null, location_id integer, location text, inv_group text,
    inventory_account_id integer, interim_account_id integer
);

create table if not exists tax (
    id integer primary key, pos integer not null, code text, name text, scope text, category text, amount_type text,
    rate numeric, price_included boolean, include_base_amount boolean, sequence integer, trigger text,
    unrealized_sales_account_id integer, unrealized_purch_account_id integer, tax_payment_form text, return_form text,
    revenue_type text, clause text, blocked boolean
);

create table if not exists tax_rep (
    tax_id integer not null references tax (id) on delete cascade, pos integer not null,
    use text, doc text, percent numeric, account_id integer, non_deductible boolean, unrealized boolean, tags text[],
    primary key (tax_id, pos)
);

create table if not exists fiscal_position (
    id integer primary key, pos integer not null, code text, name text, description text
);

create table if not exists fiscal_position_tax_map (
    fiscal_position_id integer not null references fiscal_position (id) on delete cascade, pos integer not null,
    source_tax_id integer, source_category text, dest_tax_id integer,
    primary key (fiscal_position_id, pos)
);

create table if not exists customer_group (
    id integer primary key, pos integer not null, code text, description text, alternatives text[], account_id integer, pmt_disc_debit_acc_id integer,
    pmt_disc_credit_acc_id integer, pmt_tol_debit_acc_id integer, pmt_tol_credit_acc_id integer,
    interest_acc_id integer, add_fee_acc_id integer, inv_rounding_acc_id integer
);
create table if not exists vendor_group (
    id integer primary key, pos integer not null, code text, description text, alternatives text[], account_id integer, pmt_disc_debit_acc_id integer,
    pmt_disc_credit_acc_id integer, pmt_tol_debit_acc_id integer, pmt_tol_credit_acc_id integer,
    interest_acc_id integer, add_fee_acc_id integer, inv_rounding_acc_id integer
);
create table if not exists bank_group (
    id integer primary key, pos integer not null, code text, description text, alternatives text[], account_id integer, pmt_disc_debit_acc_id integer,
    pmt_disc_credit_acc_id integer, pmt_tol_debit_acc_id integer, pmt_tol_credit_acc_id integer,
    interest_acc_id integer, add_fee_acc_id integer, inv_rounding_acc_id integer
);

create table if not exists bank_account (
    id integer primary key, pos integer not null, code text, name text, bank_account_no text, currency_id integer,
    currency text, posting_group_id integer, posting_group text, account_id integer, last_statement_no text,
    balance_last_statement numeric
);

create table if not exists currency (
    id integer primary key, pos integer not null, code text, description text, decimals integer,
    unrealized_gains_acc_id integer, realized_gains_acc_id integer, unrealized_losses_acc_id integer, realized_losses_acc_id integer
);

create table if not exists exch_rate (
    pos integer primary key, currency_id integer, currency text, starting_date date, rate numeric, adjustment_rate numeric,
    updated_at_utc timestamptz, source text, provider text, downloaded_rate numeric, manual_rate numeric,
    downloaded_amount numeric, downloaded_relational numeric, manual_amount numeric, manual_relational numeric
);
create index if not exists exch_rate_ix on exch_rate (currency_id, starting_date);

create table if not exists payment_terms (
    id integer primary key, pos integer not null, code text, description text, due_date_calc text,
    discount_date_calc text, discount_pct numeric
);

create table if not exists reminder_terms (
    id integer primary key, pos integer not null, code text, description text, max_reminders integer
);

create table if not exists reminder_level (
    reminder_terms_id integer not null references reminder_terms (id) on delete cascade, pos integer not null,
    no integer, grace_period text, due_date_calc text, additional_fee numeric,
    primary key (reminder_terms_id, pos)
);

create table if not exists fin_charge_terms (
    id integer primary key, pos integer not null, code text, description text, interest_rate_pct numeric,
    interest_period_days integer, grace_period text, additional_fee numeric, minimum_amount numeric, due_date_calc text
);

create table if not exists change_log (
    no integer primary key, pos integer not null, time timestamp, at_utc timestamptz, user_id integer, "user" text,
    channel text, "table" text, record text, field text, old text, new text, type text
);

create index if not exists change_log_table_ix on change_log ("table");

create table if not exists time_register (
    pos integer primary key, "user" text, date date, first_at timestamp, last_at timestamp, postings integer
);

create index if not exists time_register_user_ix on time_register ("user", date);

create table if not exists return_rate (
    pos integer primary key, currency text, date date, rate numeric, source text
);

create table if not exists vat_statement_name (
    pos integer primary key, template text, name text, description text
);

create table if not exists vat_statement_line (
    pos integer primary key, template text, statement text, line_no integer, row_no text, description text, type text,
    account_totaling text, posting_type text, tax_codes text, amount_type text, row_totaling text, tags text,
    formula text, carry_box text, calc_opposite boolean, print boolean, box_no text
);

create table if not exists salesperson (
    id integer primary key, pos integer not null, code text, name text, job_title text, email text, phone text
);

create table if not exists payment_method (
    id integer primary key, pos integer not null, code text, description text, bal_account_type text,
    bal_account_no text, direct_debit boolean
);

create table if not exists shipping_agent (
    id integer primary key, pos integer not null, code text, name text, url text
);

create table if not exists agent_service (
    shipping_agent_id integer not null references shipping_agent (id) on delete cascade, pos integer not null,
    code text, description text, shipping_time text,
    primary key (shipping_agent_id, pos)
);

create table if not exists parallel_currency (
    slot integer primary key, pos integer not null, currency text, decimals integer, source text, date text,
    rounding_gain_account_id integer, rounding_loss_account_id integer
);

-- 递延（BC: Deferrals）：模板、科目的默认模板、已过账单据的递延计划（每期一行）。
create table if not exists deferral_template (
    id integer primary key, pos integer not null, code text, description text, account_id integer, periods integer, start text
);
create table if not exists account_deferral (
    account_id integer primary key, pos integer not null, template_code text
);
create table if not exists deferral_schedule (
    id integer primary key, pos integer not null, doc_no text, doc_id integer, source_table text, source_no text, line_no integer,
    contact_id integer, description text, template_code text, deferral_account_id integer, account_id integer,
    posting_date date, start_date date, amount numeric, entry_nos integer[], reversed boolean
);
create index if not exists deferral_schedule_doc_ix on deferral_schedule (doc_no);
create table if not exists deferral_schedule_period (
    schedule_id integer not null references deferral_schedule (id) on delete cascade, pos integer not null,
    date date, amount numeric,
    primary key (schedule_id, pos)
);

-- ===================================================================================================
-- 三、财务报表定义、保存的视图
-- ===================================================================================================

create table if not exists fin_row_def (name text primary key, pos integer not null, description text);
create table if not exists fin_row_line (
    row_def_name text not null references fin_row_def (name) on delete cascade, pos integer not null,
    row_no text, description text, totaling_type text, totaling text, row_type text, amount_type text, show text,
    show_opposite_sign boolean, bold boolean, italic boolean, underline boolean, double_underline boolean,
    new_page boolean, indentation integer, dim1_totaling text, dim2_totaling text,
    primary key (row_def_name, pos)
);

create table if not exists fin_col_def (name text primary key, pos integer not null, description text);
create table if not exists fin_col_line (
    col_def_name text not null references fin_col_def (name) on delete cascade, pos integer not null,
    column_no text, header text, column_type text, ledger_entry_type text, amount_type text, formula text,
    show_opposite_sign boolean, comparison_date_formula text, comparison_period_formula text, show text,
    rounding_factor text, dim1_totaling text, dim2_totaling text,
    primary key (col_def_name, pos)
);

create table if not exists fin_report (
    name text primary key, pos integer not null, description text, row_definition text, column_definition text,
    date_filter text, dept_filter text, project_filter text
);

create table if not exists saved_view (
    page text not null, name text not null, pos integer not null,
    filters jsonb,      -- 页面存的筛选条件，键值各页面不同
    primary key (page, name)
);

create table if not exists saved_analysis (
    page text not null, name text not null, pos integer not null,
    layout jsonb,       -- 分析布局：行、列、取值、筛选，结构自由
    primary key (page, name)
);

create table if not exists column_pref (page text primary key, pos integer not null, columns text[]);

create table if not exists acc_info (
    account_id integer primary key, pos integer not null, type text, kind text, totaling text, income_statement boolean,
    dept text, project text, blocked boolean, direct_posting boolean, fx_valuation_account_id integer
);

create table if not exists item_dim (item_id integer primary key, pos integer not null, dept text, project text);
create table if not exists contact_dim (contact_id integer primary key, pos integer not null, dept text, project text);

create table if not exists budget_entry (
    pos integer primary key, account_id integer, month date, amount numeric, dept text
);

-- ===================================================================================================
-- 四、单据（过账用的 GlDoc）及其行
-- ===================================================================================================

create table if not exists gl_doc (
    id integer primary key, pos integer not null, no text, kind text, date date, contact_id integer,
    location_id integer, to_location_id integer, posted boolean, posted_at_utc timestamptz, posted_by_user_id integer,
    posted_by text, applies_to_doc_id integer, register_no integer, dept text, project text, origin text, reason_code text,
    correction boolean, vat_date date, document_date date, currency text, rate numeric, entered_rate numeric,
    prices_include_tax boolean, salesperson text, ship_to jsonb, bill_to jsonb, payment_terms text, due_date date,
    pmt_disc_date date, pmt_disc_pct numeric, ext_doc_no text, original_doc_no text, comment text,
    parallel_rates jsonb,   -- 单据上手填的平行币种汇率：{币种: 汇率}，没有 = 空
    gen_bus text, party_group text   -- 单据上改的一般业务过账组、客户 / 供应商过账组（空 = 往来方卡片上的）
);
create index if not exists gl_doc_no_ix on gl_doc (no);
create index if not exists gl_doc_date_ix on gl_doc (date);
create index if not exists gl_doc_contact_ix on gl_doc (contact_id);

create table if not exists gl_line (
    doc_id integer not null references gl_doc (id) on delete cascade, pos integer not null,
    item_id integer, qty numeric, price numeric, line_discount_pct numeric, tax_ids integer[], account_id integer,
    debit numeric, credit numeric, memo text, dept text, project text, reason_code text, lot_no text, serial_no text,
    expiry date, orig_line integer, bank_account_id integer, bank_code text, bank_amount numeric, acc_type text,
    acc_no text, vat_posting_type text, vat_base_on_line numeric, amount_fcy numeric, net_amount numeric, ile_no integer,
    sales_account_id integer, cogs_account_id integer, sales_source text, cogs_source text, charge_id integer,
    charge_no text, assign_method text, charge_account_id integer, direct_cost_applied_id integer, receipt_ile_no integer,
    shipment_ile_no integer, return_receipt_ile_no integer, return_shipment_ile_no integer, apply_from_ile_no integer,
    unit_of_measure text, variant_code text, source_ile_nos integer[], source_share numeric,
    offset_account_override_id integer, vat_base numeric, cost_amount numeric,
    primary key (doc_id, pos)
);

create index if not exists gl_line_receipt_ile_ix on gl_line (receipt_ile_no) where receipt_ile_no is not null;
create index if not exists gl_line_shipment_ile_ix on gl_line (shipment_ile_no) where shipment_ile_no is not null;
create index if not exists gl_line_return_receipt_ile_ix on gl_line (return_receipt_ile_no) where return_receipt_ile_no is not null;
create index if not exists gl_line_return_shipment_ile_ix on gl_line (return_shipment_ile_no) where return_shipment_ile_no is not null;

create table if not exists gl_line_charge_assign (
    doc_id integer not null, line_pos integer not null, pos integer not null,
    ile_no integer, qty numeric, amount numeric,
    primary key (doc_id, line_pos, pos),
    foreign key (doc_id, line_pos) references gl_line (doc_id, pos) on delete cascade
);
create index if not exists gl_line_charge_assign_ile_ix on gl_line_charge_assign (ile_no);

-- ===================================================================================================
-- 五、分录和登记（追加为主）
-- ===================================================================================================

create table if not exists gl_entry (
    no integer primary key, pos integer not null, date date, doc_id integer, doc_no text, account_id integer,
    debit numeric, credit numeric, contact_id integer, location_id integer, memo text, source text, register_no integer,
    dept text, project text, transaction_no integer, reversed boolean, reversed_by_no integer, reversal_of_no integer,
    closing boolean, source_code text, reason_code text, correction boolean, gen_posting_type text, tax_code text,
    vat_amount numeric, currency text, amount_fcy numeric, parallel_only boolean
);
create index if not exists gl_entry_account_ix on gl_entry (account_id, date);
create index if not exists gl_entry_doc_ix on gl_entry (doc_id);
create index if not exists gl_entry_contact_ix on gl_entry (contact_id);
create index if not exists gl_entry_date_ix on gl_entry (date);
create index if not exists gl_entry_txn_ix on gl_entry (transaction_no);
create index if not exists gl_entry_register_ix on gl_entry (register_no);
create index if not exists gl_entry_docno_ix on gl_entry (doc_no);
create index if not exists gl_entry_docno_lower_ix on gl_entry (lower(doc_no));
create index if not exists gl_entry_source_ix on gl_entry (source_code);
create index if not exists gl_entry_reason_ix on gl_entry (reason_code) where reason_code is not null;
create index if not exists gl_entry_dept_ix on gl_entry (dept) where dept is not null;
create index if not exists gl_entry_project_ix on gl_entry (project) where project is not null;
create index if not exists gl_entry_closing_ix on gl_entry (date) where closing;
create index if not exists gl_entry_nodoc_ix on gl_entry (no) where doc_id = 0;

-- 平行币种金额：每个平行币种槽位一行
create table if not exists gl_entry_parallel (
    entry_no integer not null references gl_entry (no) on delete cascade, slot integer not null, pos integer not null,
    amount numeric,
    primary key (entry_no, slot)
);

create table if not exists gl_register (
    no integer primary key, pos integer not null, what text, "from" integer, "to" integer, source_code text,
    posted_at_utc timestamptz, posted_by_user_id integer, posted_by text
);

create index if not exists gl_register_source_ix on gl_register (source_code);

create table if not exists ile (
    no integer primary key, pos integer not null, date date, doc_id integer, doc_no text, item_id integer,
    location_id integer, qty numeric, fixed_amount numeric, apply_from_ile integer, inv_account_id integer,
    offset_account_id integer, source_code text, lot_no text, serial_no text, expiry date, from_receipt boolean,
    from_shipment boolean, from_return_receipt boolean, from_return_shipment boolean, interim_account_id integer,
    accrual_account_id integer, variant_code text, source_ile_nos integer[], source_share numeric, extra_output_cost numeric
);
create index if not exists ile_item_ix on ile (item_id, date);
create index if not exists ile_doc_ix on ile (doc_id);
create index if not exists ile_docno_ix on ile (doc_no);
create index if not exists ile_apply_ix on ile (apply_from_ile);
create index if not exists ile_loc_ix on ile (location_id, date);

create table if not exists value_entry (
    no integer primary key, pos integer not null, ile_no integer, date date, doc_no text, item_id integer, amount numeric,
    inv_account_id integer, offset_account_id integer, is_adjustment boolean, entry_type text, reval_unit_cost numeric,
    valuation_date date, source_code text, expected_amount numeric, expected_cost boolean, expected_posted_to_gl numeric,
    ile_qty numeric, invoiced_qty numeric, charge_no text
);
create index if not exists value_entry_ile_ix on value_entry (ile_no);
create index if not exists value_entry_item_ix on value_entry (item_id, date);
create index if not exists value_entry_docno_ix on value_entry (doc_no);
create index if not exists value_entry_charge_ix on value_entry (charge_no);

create table if not exists vat_entry (
    no integer primary key, pos integer not null, posting_date date, vat_date date, doc_id integer, doc_no text,
    doc_type text, type text, base numeric, amount numeric, non_deductible numeric, tax_id integer, tax_code text,
    tax_name text, amount_type text, rep_index integer, tags text[], contact_id integer, vat_reg_no text, account_id integer,
    transaction_no integer, register_no integer, unrealized_base numeric, unrealized_amount numeric,
    remaining_unrealized_base numeric, remaining_unrealized_amount numeric, real_account_id integer,
    real_non_deductible boolean, unrealized_entry_no integer, paid_with text, cv_application_no integer, closed boolean,
    closed_by_no integer, reversed boolean, reversed_by_no integer, reversal_of_no integer,
    currency text, base_fcy numeric, amount_fcy numeric, non_deductible_fcy numeric,
    par_base jsonb, par_amount jsonb, par_non_deductible jsonb   -- 平行币种金额：{槽位: 金额}，没有 = 空
);
create index if not exists vat_entry_date_ix on vat_entry (posting_date);
create index if not exists vat_entry_doc_ix on vat_entry (doc_no);
create index if not exists vat_entry_tax_ix on vat_entry (tax_id);

create table if not exists vat_return_period (
    no text primary key, pos integer not null, start date, "end" date, due date, status text, return_no text
);

create table if not exists vat_return (
    no text primary key, pos integer not null, period_no text, start date, "end" date, template text, statement text,
    selection text, status text, suggested_at timestamp, released_at timestamp, submitted_at timestamp, currency text,
    rate numeric, rate_date date, rate_source text
);

create table if not exists vat_return_line (
    return_no text not null references vat_return (no) on delete cascade, pos integer not null,
    box_no text, row_no text, description text, amount numeric, amount_lcy numeric,
    primary key (return_no, pos)
);

create table if not exists wht_entry (
    no integer primary key, pos integer not null, date date, doc_no text, invoice_no text, type text, contact_id integer,
    vat_reg_no text, tax_id integer, tax_code text, revenue_type text, return_form text, base numeric, percent numeric,
    amount numeric, account_id integer, rep_index integer, tags text[], certificate_no text, transaction_no integer
);
create index if not exists wht_entry_date_ix on wht_entry (date);

create table if not exists cv_entry (
    no integer not null, pos integer not null, side text not null, contact_id integer, date date, document_date date,
    salesperson text, doc_type text, doc_no text, doc_id integer, ext_doc_no text, description text, currency text,
    rate numeric, adjusted_rate numeric, amount numeric, amount_lcy numeric, remaining numeric, remaining_lcy numeric,
    due_date date, payment_terms text, pmt_disc_date date, orig_pmt_disc_possible numeric, rem_pmt_disc_possible numeric,
    max_payment_tolerance numeric, open boolean, closed_by_no integer, closed_at timestamp, closed_by_amount numeric,
    account_id integer, posting_group text, transaction_no integer, register_no integer, last_reminder_level integer,
    last_reminder_due date, last_fin_charge_date date, reversed boolean, reversal_of_no integer,
    primary key (side, no)      -- 客户和供应商各自从 1 编号，所以键带上 side
);
create index if not exists cv_entry_contact_ix on cv_entry (contact_id, side);
create index if not exists cv_entry_doc_ix on cv_entry (doc_no);
create index if not exists cv_entry_open_ix on cv_entry (contact_id) where open;
create unique index if not exists cv_entry_pos_ix on cv_entry (pos);
create index if not exists cv_entry_side_ix on cv_entry (side, pos);
create index if not exists cv_entry_txn_ix on cv_entry (transaction_no);

create table if not exists dtl_entry (
    no integer not null, pos integer not null, side text not null, entry_no integer, type text, date date, doc_type text,
    doc_no text, currency text, amount numeric, amount_lcy numeric, contact_id integer, applied_entry_no integer,
    application_no integer, transaction_no integer, register_no integer, unapplied boolean, unapplied_by_no integer,
    initial_due_date date, initial_doc_type text, control_account_id integer, offset_account_id integer,
    rem_pmt_disc_before numeric,
    primary key (side, no)
);
create index if not exists dtl_entry_entry_ix on dtl_entry (side, entry_no);
create index if not exists dtl_entry_application_ix on dtl_entry (application_no);
create unique index if not exists dtl_entry_no_ix on dtl_entry (no);
create index if not exists dtl_entry_party_ix on dtl_entry (side, contact_id);

create table if not exists dtl_entry_parallel (
    side text not null, entry_no integer not null, slot integer not null, pos integer not null,
    amount numeric,
    primary key (side, entry_no, slot),
    foreign key (side, entry_no) references dtl_entry (side, no) on delete cascade
);

create index if not exists dtl_entry_parallel_entry_ix on dtl_entry_parallel (entry_no);

create table if not exists bank_entry (
    no integer primary key, pos integer not null, bank_account_id integer, bank text, date date, doc_type text,
    doc_no text, doc_id integer, description text, currency text, amount numeric, amount_lcy numeric, open boolean,
    statement_status text, statement_no text, statement_line_no integer, contact_id integer, transaction_no integer,
    register_no integer, reversed boolean, reversal_of_no integer
);
create index if not exists bank_entry_account_ix on bank_entry (bank_account_id, date);

create table if not exists bank_rec (
    pos integer primary key, type text, bank_account_id integer, bank text, statement_no text, statement_date date,
    balance_last_statement numeric, ending_balance numeric, posted boolean, register_no integer
);

create table if not exists bank_rec_line (
    rec_pos integer not null references bank_rec (pos) on delete cascade, pos integer not null,
    line_no integer, date date, description text, amount numeric, reference text, name text, bank_entry_nos integer[],
    account_type text, account_no text, applies_to integer[], confidence text, match_rule text,
    primary key (rec_pos, pos)
);

-- 催款单、财务费用通知单：同一个类，两个集合，各一对表
create table if not exists reminder_doc (
    no text primary key, pos integer not null, fin_charge boolean, contact_id integer, currency text, posting_date date,
    document_date date, due_date date, terms text, level integer, issued boolean, issued_no text, entry_no integer
);
create table if not exists reminder_line (
    reminder_no text not null references reminder_doc (no) on delete cascade, pos integer not null,
    type text, entry_no integer, doc_no text, doc_type text, due_date date, original_amount numeric,
    remaining_amount numeric, amount numeric, days integer, description text,
    primary key (reminder_no, pos)
);
create table if not exists fin_charge_memo (
    no text primary key, pos integer not null, fin_charge boolean, contact_id integer, currency text, posting_date date,
    document_date date, due_date date, terms text, level integer, issued boolean, issued_no text, entry_no integer
);
create table if not exists fin_charge_memo_line (
    memo_no text not null references fin_charge_memo (no) on delete cascade, pos integer not null,
    type text, entry_no integer, doc_no text, doc_type text, due_date date, original_amount numeric,
    remaining_amount numeric, amount numeric, days integer, description text,
    primary key (memo_no, pos)
);

create table if not exists exch_adj_register (
    no integer primary key, pos integer not null, posting_date date, end_date date, doc_no text, account_type text,
    "group" text, currency text, rate numeric, adjusted_base numeric, adjusted_base_lcy numeric, adjusted_amount numeric,
    entries integer, register_no integer, account_id integer, change numeric, reversal_date date,
    reversal_register_no integer, slot integer, valued_in text
);

-- ===================================================================================================
-- 六、业务单据和草稿
-- ===================================================================================================

create table if not exists application_doc (
    id integer primary key, pos integer not null, no text, side text, contact_id integer, date date, memo text,
    entry_no integer, status text, application_no integer, unapplied_date date, corrects_doc_no text,
    version integer not null default 1
);
create table if not exists application_doc_line (
    doc_id integer not null references application_doc (id) on delete cascade, pos integer not null,
    line_no integer, entry_no integer, amount numeric,
    primary key (doc_id, pos)
);

create table if not exists payment_doc (
    id integer primary key, pos integer not null, no text, direction text, date date, document_date date,
    bank_account_id integer, currency text, currency_rate numeric, description text, ext_doc_no text, reason_code text,
    status text, posted_doc_no text, corrects_doc_no text, contact_id integer, amount numeric, dept text, project text,
    posted_entry_no integer,
    version integer not null default 1
);
create table if not exists payment_line (
    doc_id integer not null references payment_doc (id) on delete cascade, pos integer not null,
    line_no integer, kind text, contact_id integer, account_id integer, description text, amount numeric, dept text,
    project text, posted_entry_no integer,
    deferral_code text, deferral_start date, deferral_periods integer,
    primary key (doc_id, pos)
);
create table if not exists payment_line_apply (
    doc_id integer not null, line_pos integer not null, pos integer not null,
    entry_no integer, amount numeric,
    primary key (doc_id, line_pos, pos),
    foreign key (doc_id, line_pos) references payment_line (doc_id, pos) on delete cascade
);

create table if not exists bank_transfer_doc (
    id integer primary key, pos integer not null, no text, date date, document_date date, from_bank_account_id integer,
    to_bank_account_id integer, amount numeric, amount_in numeric, description text, reason_code text, dept text,
    project text, status text, posted_doc_no text, corrects_doc_no text,
    version integer not null default 1
);

create table if not exists voucher_doc (
    id integer primary key, pos integer not null, no text, date date, document_date date, reason_code text, memo text,
    status text, posted_doc_no text, corrects_doc_no text, vat_date date, dept text, project text,
    version integer not null default 1
);
create table if not exists voucher_line (
    doc_id integer not null references voucher_doc (id) on delete cascade, pos integer not null,
    line_no integer, account_id integer, bank_account_id integer, description text, debit numeric, credit numeric,
    dept text, project text, tax_type text, tax_ids integer[], vat_base_amount numeric,
    primary key (doc_id, pos)
);
create table if not exists voucher_alloc (
    doc_id integer not null, line_pos integer not null, pos integer not null,
    account_id integer, percent numeric, dept text, project text,
    primary key (doc_id, line_pos, pos),
    foreign key (doc_id, line_pos) references voucher_line (doc_id, pos) on delete cascade
);

create table if not exists inv_doc (
    id integer primary key, pos integer not null, no text, kind text, date date, document_date date, location_id integer,
    gen_bus text, reason_code text, memo text, dept text, project text, status text, posted_doc_no text, corrects_doc_no text,
    version integer not null default 1
);
create table if not exists inv_doc_line (
    doc_id integer not null references inv_doc (id) on delete cascade, pos integer not null,
    line_no integer, item_id integer, qty numeric, unit_cost numeric, lot_no text, serial_no text, expiry date,
    dept text, project text,
    primary key (doc_id, pos)
);

create table if not exists warehouse_transfer (
    id integer primary key, pos integer not null, no text, date date, receipt_date date, document_date date,
    from_location_id integer, to_location_id integer, in_transit_location_id integer, memo text, reason_code text,
    dept text, project text, status text, ship_doc_no text, receive_doc_no text, corrects_doc_no text,
    version integer not null default 1
);
create table if not exists warehouse_transfer_line (
    transfer_id integer not null references warehouse_transfer (id) on delete cascade, pos integer not null,
    line_no integer, item_id integer, qty numeric, lot_no text, serial_no text, dept text, project text,
    primary key (transfer_id, pos)
);

create table if not exists reval_draft (
    id integer primary key, pos integer not null, no text, date date, location_id integer, reason_code text,
    variance_account text, reason text, dept text, project text, update_standard_cost boolean, status text,
    posted_doc_nos text[],
    version integer not null default 1
);
create table if not exists reval_draft_line (
    draft_id integer not null references reval_draft (id) on delete cascade, pos integer not null,
    line_no integer, item_id integer, new_unit_cost numeric, apply_to_ile_no integer,
    primary key (draft_id, pos)
);

create table if not exists phys_count (
    id integer primary key, pos integer not null, no text, date date, location_id integer, status text,
    posted_doc_no text, reason_code text, dept text, project text, offset_account_id integer,
    version integer not null default 1
);
create table if not exists phys_count_line (
    count_id integer not null references phys_count (id) on delete cascade, pos integer not null,
    line_no integer, item_id integer, lot_no text, serial_no text, qty_calculated numeric, qty_counted numeric, unit_cost numeric,
    primary key (count_id, pos)
);

create table if not exists bom (id integer primary key, pos integer not null, parent_item_id integer);
create table if not exists bom_line (
    bom_id integer not null references bom (id) on delete cascade, pos integer not null,
    item_id integer, qty_per numeric,
    primary key (bom_id, pos)
);

create table if not exists assembly_record (
    id integer primary key, pos integer not null, no text, date date, item_id integer, qty numeric, location_id integer,
    consumption_doc_no text, output_doc_no text, cost numeric
);

create table if not exists item_planning (
    item_id integer primary key, pos integer not null, policy text, reorder_point numeric, reorder_qty numeric,
    max_inventory numeric, vendor_id integer, lead_time_days integer, safety_stock numeric
);

create table if not exists invoice_draft (
    id integer primary key, pos integer not null, no text, side text, contact_id integer, date date, document_date date,
    due_date date, currency_rate numeric, prices_include_tax boolean, salesperson text, ship_to jsonb, bill_to jsonb,
    location_id integer, currency text, ext_doc_no text, comment text, reason_code text, vat_date date, payment_terms text,
    dept text, project text, status text, posted_doc_no text, corrects_doc_no text, parallel_rates jsonb,
    payment_method text, shipment_method text, shipping_agent text, package_tracking_no text, invoice_discount_pct numeric,
    gen_bus text, party_group text,
    version integer not null default 1
);
create table if not exists invoice_draft_line (
    draft_id integer not null references invoice_draft (id) on delete cascade, pos integer not null,
    line_no integer, line_type text, item_id integer, account_id integer, charge_no text, assign_to_docs text[],
    assign_method text, description text, qty numeric, unit_price numeric, line_discount_pct numeric, amount numeric,
    tax_ids integer[], lot_no text, serial_no text, expiry date, dept text, project text, vat_base_amount numeric,
    source_doc_no text, source_line_no integer,
    deferral_code text, deferral_start date, deferral_periods integer,
    primary key (draft_id, pos)
);
create table if not exists invoice_draft_assign_req (
    draft_id integer not null, line_pos integer not null, pos integer not null,
    entry integer, qty numeric,
    primary key (draft_id, line_pos, pos),
    foreign key (draft_id, line_pos) references invoice_draft_line (draft_id, pos) on delete cascade
);

create table if not exists note_draft (
    id integer primary key, pos integer not null, no text, kind text, contact_id integer, date date, document_date date,
    location_id integer, currency text, currency_rate numeric, prices_include_tax boolean, salesperson text, ship_to jsonb,
    bill_to jsonb, ext_doc_no text, applies_to_doc_no text, reason_code text, exact_cost_reversing boolean, dept text,
    project text, vat_date date, comment text, due_date date, status text, posted_doc_no text, corrects_doc_no text, parallel_rates jsonb,
    version integer not null default 1
);
create table if not exists note_draft_line (
    draft_id integer not null references note_draft (id) on delete cascade, pos integer not null,
    line_no integer, line_type text, item_id integer, account_id integer, charge_no text, description text, qty numeric,
    unit_price numeric, line_discount_pct numeric, amount numeric, tax_ids integer[], lot_no text, serial_no text,
    expiry date, unit_of_measure text, variant_code text, assign_to_docs text[], assign_method text, orig_line integer,
    orig_ile_no integer, dept text, project text,
    primary key (draft_id, pos)
);

create table if not exists return_order (
    id integer primary key, pos integer not null, no text, side text, contact_id integer, date date, document_date date,
    location_id integer, currency text, currency_rate numeric, prices_include_tax boolean, salesperson text, ship_to jsonb,
    bill_to jsonb, ext_doc_no text, orig_invoice_no text, reason_code text, exact_cost_reversing boolean, dept text,
    project text, vat_date date, comment text, status text, posted_docs text[],
    version integer not null default 1
);
create table if not exists return_order_line (
    order_id integer not null references return_order (id) on delete cascade, pos integer not null,
    line_no integer, item_id integer, qty numeric, unit_price numeric, line_discount_pct numeric, tax_ids integer[],
    qty_returned numeric, qty_credited numeric, orig_ile_no integer, orig_line integer, lot_no text, serial_no text,
    expiry date, unit_of_measure text, variant_code text,
    primary key (order_id, pos)
);
create table if not exists return_fulfillment_ref (
    order_id integer not null, line_pos integer not null, pos integer not null,
    doc_no text, line_no integer, ile_no integer, qty numeric, qty_credited numeric, qty_undone numeric,
    primary key (order_id, line_pos, pos),
    foreign key (order_id, line_pos) references return_order_line (order_id, pos) on delete cascade
);

create table if not exists trade_order (
    id integer primary key, pos integer not null, no text, side text, contact_id integer, date date, document_date date,
    location_id integer, currency text, currency_rate numeric, prices_include_tax boolean, salesperson text, ship_to jsonb,
    bill_to jsonb, ext_doc_no text, prepayment_pct numeric, comment text, reason_code text, payment_terms text,
    due_date date, vat_date date, dept text, project text, status text, posted_docs text[],
    version integer not null default 1
);
create index if not exists trade_order_no_ix on trade_order (no);
create table if not exists order_line (
    order_id integer not null references trade_order (id) on delete cascade, pos integer not null,
    line_no integer, item_id integer, qty numeric, price numeric, line_discount_pct numeric, tax_ids integer[],
    dept text, project text, qty_delivered numeric, qty_invoiced numeric, prepaid_gross numeric, prepaid_deducted numeric,
    prepaid_tax_ids integer[],
    primary key (order_id, pos)
);
create table if not exists order_receipt (
    order_id integer not null, line_pos integer not null, pos integer not null,
    doc_no text, line_no integer, qty numeric, qty_invoiced numeric,
    primary key (order_id, line_pos, pos),
    foreign key (order_id, line_pos) references order_line (order_id, pos) on delete cascade
);
create table if not exists order_shipment (
    order_id integer not null, line_pos integer not null, pos integer not null,
    doc_no text, line_no integer, qty numeric, qty_invoiced numeric,
    primary key (order_id, line_pos, pos),
    foreign key (order_id, line_pos) references order_line (order_id, pos) on delete cascade
);

create table if not exists price_line (
    id integer primary key, pos integer not null, side text, item_id integer, contact_id integer, currency text,
    min_qty numeric, unit_price numeric, start_date date, end_date date
);

-- 行表（单据、草稿、订单）的查询形状用的索引（直连模式）
create index if not exists gl_doc_nolower_ix on gl_doc (lower(no));
create index if not exists gl_doc_posted_ix on gl_doc (kind, date) where posted;
create index if not exists gl_doc_applies_ix on gl_doc (applies_to_doc_id) where applies_to_doc_id <> 0;
create index if not exists vat_return_status_ix on vat_return (status);
create index if not exists bank_rec_statement_ix on bank_rec (bank_account_id, statement_no);
create index if not exists reminder_doc_contact_ix on reminder_doc (contact_id);
create index if not exists reminder_doc_issued_ix on reminder_doc (issued_no) where issued;
create index if not exists fin_charge_memo_contact_ix on fin_charge_memo (contact_id);
create index if not exists fin_charge_memo_issued_ix on fin_charge_memo (issued_no) where issued;
create index if not exists application_doc_no_ix on application_doc (no);
create index if not exists payment_doc_no_ix on payment_doc (no);
create index if not exists bank_transfer_doc_no_ix on bank_transfer_doc (no);
create index if not exists voucher_doc_no_ix on voucher_doc (no);
create index if not exists inv_doc_no_ix on inv_doc (no);
create index if not exists warehouse_transfer_no_ix on warehouse_transfer (no);
create index if not exists reval_draft_no_ix on reval_draft (no);
create index if not exists phys_count_no_ix on phys_count (no);
create index if not exists assembly_record_no_ix on assembly_record (no);
create index if not exists invoice_draft_no_ix on invoice_draft (no);
create index if not exists note_draft_no_ix on note_draft (no);
create index if not exists return_order_no_ix on return_order (no);
create index if not exists trade_order_status_ix on trade_order (status, side);
create index if not exists item_name_ix on item (name);
create index if not exists item_namelower_ix on item (lower(name));
create index if not exists item_nolower_ix on item (lower(no));
create index if not exists item_barcode_ix on item (barcode) where barcode <> '';
create index if not exists item_category_ix on item (category_id);
create index if not exists item_type_ix on item (type);
create index if not exists contact_name_ix on contact (name);
create index if not exists contact_code_ix on contact (code);
create index if not exists contact_codelower_ix on contact (lower(code));
create index if not exists contact_namelower_ix on contact (lower(name));
create index if not exists contact_customer_ix on contact (pos) where is_customer;
create index if not exists contact_vendor_ix on contact (pos) where is_vendor;
create index if not exists exch_rate_cur_ix on exch_rate (currency, starting_date);
create index if not exists bom_parent_ix on bom (parent_item_id);
create index if not exists price_line_item_ix on price_line (item_id);
create index if not exists trade_order_posted_ix on trade_order using gin (posted_docs);
create index if not exists order_receipt_doc_ix on order_receipt (doc_no);
create index if not exists order_shipment_doc_ix on order_shipment (doc_no);
create index if not exists return_fulfillment_doc_ix on return_fulfillment_ref (doc_no);


-- ===================================================================================================
-- 二、业务模块表（原来各 InMemory*Store 里的数据）：银行对账、文件、固定资产、编号与审批、生产、售后、项目与资源、高级购销、仓库。
-- 这些表的 id 是全库唯一的（计数器在 mgmt.module_counter 里），所以"只给 id、不给账套"的查找可以逐个账套 schema 找。
-- 每个对象一行，带 book_id（账套登记里的 id）；子列表在子表里，主键 = 父表主键 + pos，删父行连带删子行。
-- ===================================================================================================

-- ---------- 银行对账单导入、自动配款 ----------

create table if not exists bank_import_batch (
    id integer primary key, book_id integer not null, bank_account_code text, format text, file_name text,
    imported_at_utc timestamptz, imported_by_user_id integer, total_lines integer, duplicate_skipped integer,
    opening_balance numeric, closing_balance numeric
);
create index if not exists bank_import_batch_book_ix on bank_import_batch (book_id, bank_account_code);

create table if not exists bank_import_line (
    batch_id integer not null references bank_import_batch (id) on delete cascade, pos integer not null,
    id integer not null, book_id integer not null, bank_account_code text,
    booking_date timestamp, value_date timestamp, amount numeric, currency text, reference text, counterparty text,
    description text, external_id text, fingerprint_sha256 text, is_matched boolean, matched_doc_no text, matched_cv_entry_no integer,
    primary key (batch_id, pos)
);
create index if not exists bank_import_line_id_ix on bank_import_line (id);
create index if not exists bank_import_line_book_ix on bank_import_line (book_id, bank_account_code);

create table if not exists payment_match_rule (
    id integer primary key, book_id integer not null, priority integer, name text, direction text,
    keyword_contains text, counterparty_contains text, min_amount numeric, max_amount numeric,
    target_account_code text, target_tax_code text, memo_template text, active boolean
);
create index if not exists payment_match_rule_book_ix on payment_match_rule (book_id);

create table if not exists payment_match_session (
    id integer primary key, book_id integer not null, bank_account_code text, created_at_utc timestamptz
);
create index if not exists payment_match_session_book_ix on payment_match_session (book_id);

create table if not exists payment_match_proposal (
    session_id integer not null references payment_match_session (id) on delete cascade, pos integer not null,
    line_id integer, line_date timestamp, amount numeric, counterparty text, reference text, confidence text, score integer,
    match_kind text, suggested_contact_name text, suggested_doc_no text, suggested_cv_entry_no integer,
    suggested_account_code text, suggested_tax_code text, rule_id integer, reason text, applied boolean,
    primary key (session_id, pos)
);

-- ---------- 文件中心、单据历史 ----------

create table if not exists file_attachment (
    id integer primary key, book_id integer not null, file_name text, content_type text, size_bytes bigint, sha256 text,
    entity_type text, entity_id integer, entity_code text, tags text[], uploaded_by_user_id integer,
    uploaded_at_utc timestamptz, storage_key text
);
create index if not exists file_attachment_book_ix on file_attachment (book_id, sha256);
create index if not exists file_attachment_key_ix on file_attachment (storage_key);

-- 文件内容（键 = book-<账套 id>/<sha256>）
create table if not exists file_blob (
    storage_key text primary key, content bytea not null
);

-- snapshot_json 存程序给的原文（不动键序和空白），所以用 text，不用 jsonb。
create table if not exists document_archive (
    id integer primary key, book_id integer not null, doc_type text, doc_no text, version integer, snapshot_json text,
    archived_by_user_id integer, archived_by_name text, archived_at_utc timestamptz, reason text
);
create index if not exists document_archive_book_ix on document_archive (book_id, doc_type, doc_no);

-- ---------- 固定资产 ----------

create table if not exists fa_asset (
    id integer primary key, book_id integer not null, code text, name text, class_code text, subclass_code text,
    location_code text, serial_no text, responsible_employee text, status text, blocked boolean, notes text,
    created_at_utc timestamptz
);
create index if not exists fa_asset_book_ix on fa_asset (book_id, code);

create table if not exists fa_book_definition (
    id integer primary key, book_id integer not null, code text, name text, gl_integrated boolean,
    default_method text, rounding_precision integer
);
create index if not exists fa_book_definition_book_ix on fa_book_definition (book_id, code);

create table if not exists fa_asset_book (
    asset_id integer not null, book_code text not null, acquisition_date date, depreciation_start_date date,
    useful_life_months integer, salvage_value numeric, annual_declining_pct numeric, method text,
    cost_account_code text, accum_dep_account_code text, dep_expense_account_code text, gain_loss_account_code text,
    last_depreciated_to date, disposed_pct numeric,
    primary key (asset_id, book_code)
);

create table if not exists fa_ledger_entry (
    id integer primary key, book_id integer not null, asset_id integer, book_code text, posting_date date,
    entry_type text, amount numeric, gl_doc_no text, description text, reversed boolean
);
create index if not exists fa_ledger_entry_book_ix on fa_ledger_entry (book_id, asset_id);

create table if not exists fa_insurance_policy (
    id integer primary key, book_id integer not null, policy_no text, insurer text, asset_ids integer[],
    coverage_amount numeric, annual_premium numeric, effective_date date, expiry_date date, active boolean
);
create index if not exists fa_insurance_policy_book_ix on fa_insurance_policy (book_id, policy_no);

-- ---------- 编号规则 ----------

create table if not exists no_series (
    id integer primary key, book_id integer not null, code text, name text, default_nos boolean, manual_nos boolean
);
create index if not exists no_series_book_ix on no_series (book_id, code);

create table if not exists no_series_line (
    series_id integer not null references no_series (id) on delete cascade, pos integer not null,
    id integer, starting_date date, prefix text, starting_no text, ending_no text, warning_no text, increment_by integer,
    last_date_used date, last_no_used text, reset_policy text, "open" boolean,
    primary key (series_id, pos)
);

-- 已用过的编号（series_code 存大写；同一系列里编号不分大小写，重复的忽略）
create table if not exists no_series_used_number (
    book_id integer not null, series_code text not null, number text not null,
    primary key (book_id, series_code, number)
);
create unique index if not exists no_series_used_number_ci_uq on no_series_used_number (book_id, series_code, lower(number));

-- ---------- 审批 ----------

create table if not exists approval_rule (
    id integer primary key, book_id integer not null, name text, doc_type text, min_amount numeric, max_amount numeric,
    currency text, approver_user_id integer, substitute_user_id integer, due_hours integer, "sequence" integer, active boolean
);
create index if not exists approval_rule_book_ix on approval_rule (book_id);

create table if not exists approval_delegate (
    id integer primary key, book_id integer not null, user_id integer, substitute_user_id integer,
    from_date date, to_date date, active boolean
);
create index if not exists approval_delegate_book_ix on approval_delegate (book_id);

create table if not exists approval_request (
    id integer primary key, book_id integer not null, doc_type text, doc_no text, amount numeric, currency text,
    requester_user_id integer, status text, current_step integer, created_at_utc timestamptz, completed_at_utc timestamptz,
    comment text
);
create index if not exists approval_request_book_ix on approval_request (book_id, doc_type, doc_no);

create table if not exists approval_entry (
    request_id integer not null references approval_request (id) on delete cascade, pos integer not null,
    step integer, rule_id integer, approver_user_id integer, effective_approver_user_id integer, status text,
    due_at_utc timestamptz, decided_at_utc timestamptz, decided_by_user_id integer, comment text,
    primary key (request_id, pos)
);

-- ---------- 生产（BOM、工作中心、工艺路线、生产订单、委外） ----------

create table if not exists production_bom (
    id integer primary key, book_id integer not null, code text, version text, parent_item_code text, status text,
    effective_from date
);
create index if not exists production_bom_book_ix on production_bom (book_id, code);

create table if not exists production_bom_line (
    bom_id integer not null references production_bom (id) on delete cascade, pos integer not null,
    component_item_code text, qty_per numeric, scrap_pct numeric,
    primary key (bom_id, pos)
);

create table if not exists work_center (
    id integer primary key, book_id integer not null, code text, name text, capacity_minutes_per_day numeric,
    direct_cost_per_minute numeric, overhead_rate_pct numeric, blocked boolean
);
create index if not exists work_center_book_ix on work_center (book_id, code);

create table if not exists routing (
    id integer primary key, book_id integer not null, code text, version text, status text
);
create index if not exists routing_book_ix on routing (book_id, code);

create table if not exists routing_operation (
    routing_id integer not null references routing (id) on delete cascade, pos integer not null,
    op_no integer, work_center_code text, description text, setup_minutes numeric, run_minutes_per_unit numeric,
    is_subcontracted boolean, subcontract_unit_fee numeric,
    primary key (routing_id, pos)
);

create table if not exists production_order (
    id integer primary key, book_id integer not null, no text, status text, item_code text, bom_code text, routing_code text,
    location_code text, quantity numeric, qty_completed numeric, qty_scrapped numeric, due_date date, standard_unit_cost numeric,
    actual_material_cost numeric, actual_capacity_cost numeric, subcontract_cost numeric, total_variance numeric,
    consumed_ile_nos integer[], consumption_doc_nos text[], output_doc_no text, finished_gl_doc_no text, created_at_utc timestamptz
);
create index if not exists production_order_book_ix on production_order (book_id, no);

create table if not exists subcontract_order (
    id integer primary key, book_id integer not null, no text, production_order_id integer, vendor_code text, operation_no integer,
    qty_sent numeric, qty_received numeric, unit_fee numeric, total_fee numeric, settled_gl_doc_no text, status text
);
create index if not exists subcontract_order_book_ix on subcontract_order (book_id, no);

-- ---------- 售后服务 ----------

create table if not exists service_item (
    id integer primary key, book_id integer not null, code text, name text, serial_no text, item_code text, customer_code text,
    install_date date, warranty_parts_until date, warranty_labor_until date, status text
);
create index if not exists service_item_book_ix on service_item (book_id, code);

create table if not exists loaner_item (
    id integer primary key, book_id integer not null, code text, name text, serial_no text,
    currently_lent_to_order_id integer, status text
);
create index if not exists loaner_item_book_ix on loaner_item (book_id, code);

create table if not exists service_contract (
    id integer primary key, book_id integer not null, no text, customer_code text, start_date date, end_date date,
    annual_amount numeric, billing_months integer, status text
);
create index if not exists service_contract_book_ix on service_contract (book_id, no);

create table if not exists service_deferral (
    contract_id integer not null references service_contract (id) on delete cascade, pos integer not null,
    period_date date, amount numeric, recognized boolean, gl_doc_no text,
    primary key (contract_id, pos)
);

create table if not exists service_order (
    id integer primary key, book_id integer not null, no text, customer_code text, service_item_id integer, priority text,
    sla_response_hours numeric, sla_resolve_hours numeric, created_at_utc timestamptz, responded_at_utc timestamptz,
    resolved_at_utc timestamptz, assigned_technician text, loaner_item_id integer, status text, invoiced_gl_doc_no text
);
create index if not exists service_order_book_ix on service_order (book_id, no);

create table if not exists service_order_line (
    order_id integer not null references service_order (id) on delete cascade, pos integer not null,
    kind text, description text, qty numeric, unit_price numeric, covered_by_warranty boolean,
    primary key (order_id, pos)
);

-- ---------- 项目与资源 ----------

create table if not exists resource_master (
    id integer primary key, book_id integer not null, code text, name text, type text, base_uom text, direct_unit_cost numeric,
    indirect_cost_pct numeric, unit_cost numeric, unit_price numeric, blocked boolean, created_at_utc timestamptz
);
create index if not exists resource_master_book_ix on resource_master (book_id, code);

create table if not exists resource_ledger_entry (
    id integer primary key, book_id integer not null, resource_id integer, posting_date date, entry_type text, quantity numeric,
    unit_cost numeric, total_cost numeric, unit_price numeric, total_price numeric, project_id integer, task_code text,
    description text, gl_doc_no text
);
create index if not exists resource_ledger_entry_book_ix on resource_ledger_entry (book_id, resource_id);

create table if not exists project_master (
    id integer primary key, book_id integer not null, code text, name text, customer_code text, status text, wip_method text,
    starting_date date, ending_date date, wip_asset_account_code text, wip_cost_account_code text, wip_sales_account_code text,
    created_at_utc timestamptz
);
create index if not exists project_master_book_ix on project_master (book_id, code);

create table if not exists project_task (
    project_id integer not null references project_master (id) on delete cascade, pos integer not null,
    task_code text, parent_task_code text, name text, budget_cost numeric, budget_billable numeric, status text,
    primary key (project_id, pos)
);

create table if not exists project_ledger_entry (
    id integer primary key, book_id integer not null, project_id integer, task_code text, posting_date date, entry_type text,
    source_kind text, source_code text, quantity numeric, unit_cost numeric, total_cost numeric, unit_price numeric,
    total_price numeric, billable boolean, invoiced boolean, description text, gl_doc_no text
);
create index if not exists project_ledger_entry_book_ix on project_ledger_entry (book_id, project_id);

create table if not exists project_wip_entry (
    id integer primary key, book_id integer not null, project_id integer, as_of_date date, method text, actual_cost numeric,
    contract_billable numeric, invoiced_sales numeric, recognized_cost numeric, recognized_sales numeric, wip_balance numeric,
    gl_doc_no text, posted_to_gl boolean, created_at_utc timestamptz
);
create index if not exists project_wip_entry_book_ix on project_wip_entry (book_id, project_id);

-- ---------- 高级购销（框架订单、请购、直运、阶梯价、撤销记录） ----------

create table if not exists blanket_order (
    id integer primary key, book_id integer not null, side text, no text, contact_code text, currency text, valid_from date,
    valid_to date, status text, description text, released_order_nos text[], created_by_user_id integer, created_at_utc timestamptz
);
create index if not exists blanket_order_book_ix on blanket_order (book_id, no);

create table if not exists blanket_order_line (
    order_id integer not null references blanket_order (id) on delete cascade, pos integer not null,
    line_no integer, item_code text, description text, qty numeric, qty_released numeric, unit_price numeric,
    discount_pct numeric, released_order_nos text[],
    primary key (order_id, pos)
);

create table if not exists purchase_requisition (
    id integer primary key, book_id integer not null, no text, requester_user_id integer, needed_by_date date, department text,
    status text, notes text, approver_user_id integer, approved_at_utc timestamptz, rejection_reason text,
    converted_po_nos text[], created_at_utc timestamptz
);
create index if not exists purchase_requisition_book_ix on purchase_requisition (book_id, no);

create table if not exists requisition_line (
    requisition_id integer not null references purchase_requisition (id) on delete cascade, pos integer not null,
    line_no integer, item_code text, description text, qty numeric, preferred_vendor_code text, estimated_unit_cost numeric,
    currency text, converted_po_no text,
    primary key (requisition_id, pos)
);

create table if not exists drop_shipment_link (
    id integer primary key, book_id integer not null, sales_order_no text, purchase_order_no text, customer_code text,
    vendor_code text, item_code text, qty numeric, unit_cost numeric, unit_price numeric, currency text, location_code text,
    status text, posted_purchase_doc_no text, posted_sales_doc_no text, created_by_user_id integer, created_at_utc timestamptz,
    fulfilled_at_utc timestamptz
);
create index if not exists drop_shipment_link_book_ix on drop_shipment_link (book_id);

create table if not exists tiered_price_rule (
    id integer primary key, book_id integer not null, side text, item_code text, contact_code text, min_qty numeric,
    unit_price numeric, line_discount_pct numeric, currency text, valid_from date, valid_to date, priority integer,
    active boolean, created_at_utc timestamptz
);
create index if not exists tiered_price_rule_book_ix on tiered_price_rule (book_id);

create table if not exists fulfillment_undo (
    id integer primary key, book_id integer not null, side text, order_no text, line_no integer, item_code text,
    qty_undone numeric, compensating_doc_no text, reason text, undone_at_utc timestamptz, actor_user_id integer
);
create index if not exists fulfillment_undo_book_ix on fulfillment_undo (book_id, order_no);

-- ---------- 仓库（库位、库位内容、作业、调拨单、存货重估） ----------

create table if not exists warehouse_bin (
    id integer primary key, book_id integer not null, location_code text, code text, name text, zone_type text,
    capacity_qty numeric, blocked boolean
);
create index if not exists warehouse_bin_book_ix on warehouse_bin (book_id, location_code, code);

-- lot_key = 批号去空格转大写（没有批号为空串），是内容的唯一键；lot_no 存原样。
create table if not exists bin_content (
    book_id integer not null, location_code text not null, bin_code text not null, item_code text not null,
    lot_key text not null, lot_no text, qty numeric, updated_at_utc timestamptz,
    primary key (book_id, location_code, bin_code, item_code, lot_key)
);

create table if not exists warehouse_activity (
    id integer primary key, book_id integer not null, no text, type text, location_code text, status text,
    source_doc_no text, created_at_utc timestamptz, registered_at_utc timestamptz
);
create index if not exists warehouse_activity_book_ix on warehouse_activity (book_id, no);

create table if not exists warehouse_activity_line (
    activity_id integer not null references warehouse_activity (id) on delete cascade, pos integer not null,
    line_no integer, item_code text, lot_no text, source_bin_code text, dest_bin_code text, qty numeric,
    primary key (activity_id, pos)
);

create table if not exists transfer_order (
    id integer primary key, book_id integer not null, no text, from_location_code text, in_transit_location_code text,
    to_location_code text, shipment_date date, receipt_date date, status text, memo text, created_at_utc timestamptz
);
create index if not exists transfer_order_book_ix on transfer_order (book_id, no);

create table if not exists transfer_order_line (
    order_id integer not null references transfer_order (id) on delete cascade, pos integer not null,
    line_no integer, item_code text, qty numeric, qty_shipped numeric, qty_received numeric, shipped_doc_no text,
    received_doc_no text,
    primary key (order_id, pos)
);

create table if not exists inventory_revaluation (
    id integer primary key, book_id integer not null, posting_date date, item_code text, qty_on_hand numeric,
    old_unit_cost numeric, new_unit_cost numeric, reval_amount numeric, gl_doc_no text, reason text,
    created_by_user_id integer, created_at_utc timestamptz
);
create index if not exists inventory_revaluation_book_ix on inventory_revaluation (book_id, item_code);

-- ---------- 设置类：邮件场景、阶梯价与价格行的对应、BC 设置（维度、过账窗口、计量单位、变体） ----------
-- 这几张表都是"设置"，复制账套不带交易时也要带（见 PostgresBookLifecycle.SetupTables）。

create table if not exists email_scenario (
    book_id integer not null, scenario text not null, account_code text, subject_template text, body_template text,
    active boolean,
    primary key (book_id, scenario)
);

-- 阶梯价规则 → 它同步出来的价格行（账本里 PriceLine 的 Id）；复制账套时 rule_id 跟着阶梯价规则平移。
create table if not exists tiered_price_rule_link (
    rule_id integer primary key, book_id integer not null, price_line_id integer not null
);

-- BC 设置的"用到哪了"：有这一行 = 这个账套的 BC 设置已经初始化过（删光了也不再补种子）；四个 next_* 是各表下一个 id。
create table if not exists bc_config_state (
    book_id integer primary key, next_default_dim_id integer not null, next_combination_id integer not null,
    next_uom_id integer not null, next_variant_id integer not null
);

create table if not exists bc_user_setup (
    book_id integer not null, user_id integer not null, username text, allow_posting_from timestamp, allow_posting_to timestamp,
    register_time boolean, sales_resp_center text, purchase_resp_center text, notes text, updated_at_utc timestamptz,
    primary key (book_id, user_id)
);

create table if not exists bc_dimension (
    book_id integer not null, code text not null, pos integer not null, name text, code_caption text, blocked boolean,
    is_global1 boolean, is_global2 boolean,
    primary key (book_id, code)
);

create table if not exists bc_dimension_value (
    book_id integer not null, dimension_code text not null, pos integer not null, code text, name text, value_type text,
    blocked boolean,
    primary key (book_id, dimension_code, pos),
    foreign key (book_id, dimension_code) references bc_dimension (book_id, code) on delete cascade
);

create table if not exists bc_default_dimension (
    id integer primary key, book_id integer not null, entity_type text, entity_code text, account_id integer, item_id integer,
    contact_id integer, bank_account_id integer, dimension_code text, dimension_value_code text, value_posting text
);

create table if not exists bc_dimension_combination (
    id integer primary key, book_id integer not null, dimension1_code text, dimension2_code text, rule_type text
);

create table if not exists bc_dimension_combination_pair (
    combination_id integer not null references bc_dimension_combination (id) on delete cascade, pos integer not null,
    dim1_value text, dim2_value text,
    primary key (combination_id, pos)
);

create table if not exists bc_item_uom (
    id integer primary key, book_id integer not null, item_id integer, item_code text, code text,
    qty_per_unit_of_measure numeric, is_base boolean, length numeric, width numeric, height numeric, weight numeric
);
create index if not exists bc_item_uom_item_ix on bc_item_uom (item_code);

create table if not exists bc_item_variant (
    id integer primary key, book_id integer not null, item_id integer, item_code text, code text, description text,
    blocked boolean
);
create index if not exists bc_item_variant_item_ix on bc_item_variant (item_code);
