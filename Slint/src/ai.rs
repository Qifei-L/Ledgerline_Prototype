// AI assistant: provider-neutral conversation, a Provider trait (Anthropic today), read-only tools over the prototype API,
// and the agent loop (stream -> tool calls -> tool results -> stream ...). Runs on a worker thread.

use std::io::{BufRead, BufReader, Read};
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Duration;

use serde::{Deserialize, Serialize};
use serde_json::{json, Value};

use crate::http;
use crate::num;

// ---------- conversation ----------

#[derive(Clone, Debug, Serialize, Deserialize)]
pub enum Part {
    Text(String),
    ToolUse { id: String, name: String, input: Value },
    ToolResult { id: String, content: String, is_error: bool },
}

#[derive(Clone, Copy, Debug, PartialEq, Serialize, Deserialize)]
pub enum Role {
    User,
    Assistant,
}

#[derive(Clone, Debug, Serialize, Deserialize)]
pub struct Msg {
    pub role: Role,
    pub parts: Vec<Part>,
}

/// A table the chat shows under a tool call.
#[derive(Clone, Debug, Default, Serialize, Deserialize)]
pub struct ToolTable {
    pub columns: Vec<(String, bool)>,
    pub rows: Vec<Vec<String>>,
    pub note: String,
}

/// What the worker tells the UI while a turn runs.
pub enum Event {
    Text(String),
    ToolStart(String),
    ToolDone { label: String, table: ToolTable, error: bool },
    Error(String),
    Finished(Vec<Msg>),
}

pub struct ToolSpec {
    pub name: &'static str,
    pub description: &'static str,
    pub schema: Value,
}

// ---------- configuration (key only from env or %APPDATA%\Ledgerline\config.toml) ----------

#[derive(Clone)]
pub struct Config {
    pub key: Option<String>,
    pub model: String,
    pub base_url: String,
    pub source: String,
}

pub const DEFAULT_MODEL: &str = "claude-sonnet-5-5";

pub fn config_path() -> Option<std::path::PathBuf> {
    std::env::var_os("APPDATA").map(|a| std::path::PathBuf::from(a).join("Ledgerline").join("config.toml"))
}

pub fn load_config(model_arg: Option<String>) -> Config {
    let file: Option<toml::Table> = config_path().and_then(|p| std::fs::read_to_string(p).ok()).and_then(|s| s.parse::<toml::Table>().ok());
    let from_file = |k: &str| file.as_ref().and_then(|t| t.get(k)).and_then(|v| v.as_str()).map(|s| s.trim().to_string()).filter(|s| !s.is_empty());
    let env = |k: &str| std::env::var(k).ok().map(|s| s.trim().to_string()).filter(|s| !s.is_empty());
    let (key, source) = match env("ANTHROPIC_API_KEY") {
        Some(k) => (Some(k), "环境变量 ANTHROPIC_API_KEY".to_string()),
        None => match from_file("anthropic_api_key") {
            Some(k) => (Some(k), "config.toml".to_string()),
            None => (None, String::new()),
        },
    };
    Config {
        key,
        model: model_arg.or_else(|| env("LEDGERLINE_AI_MODEL")).or_else(|| from_file("model")).unwrap_or_else(|| DEFAULT_MODEL.into()),
        base_url: env("ANTHROPIC_BASE_URL").or_else(|| from_file("anthropic_base_url")).unwrap_or_else(|| "https://api.anthropic.com".into()),
        source,
    }
}

pub fn missing_key_text() -> String {
    let path = config_path().map(|p| p.display().to_string()).unwrap_or_else(|| "%APPDATA%\\Ledgerline\\config.toml".into());
    format!(
        "还没有配置 Anthropic API 密钥，AI 助手暂时不能用（其他页面不受影响）。\n\n\
         任选一种方式配置，然后重新打开本程序：\n\
         1. 设置环境变量 ANTHROPIC_API_KEY；\n\
         2. 或者新建文件 {}，写一行：\n   anthropic_api_key = \"你的密钥\"\n   （可选）model = \"{}\"\n\n\
         密钥只保存在本机，不会写进代码仓库，也不会写进日志。",
        path, DEFAULT_MODEL
    )
}

// ---------- provider ----------

pub trait Provider: Send + Sync {
    /// Stream one model reply. Text deltas go to `on_text`; returns the reply's parts and the stop reason.
    fn stream(&self, system: &str, tools: &[ToolSpec], msgs: &[Msg], cancel: &AtomicBool, on_text: &mut dyn FnMut(&str)) -> Result<(Vec<Part>, String), String>;
}

pub struct Anthropic {
    pub key: String,
    pub model: String,
    pub base_url: String,
}

impl Anthropic {
    fn body(&self, system: &str, tools: &[ToolSpec], msgs: &[Msg]) -> Value {
        let messages: Vec<Value> = msgs
            .iter()
            .map(|m| {
                let content: Vec<Value> = m
                    .parts
                    .iter()
                    .map(|p| match p {
                        Part::Text(t) => json!({"type": "text", "text": t}),
                        Part::ToolUse { id, name, input } => json!({"type": "tool_use", "id": id, "name": name, "input": input}),
                        Part::ToolResult { id, content, is_error } => json!({"type": "tool_result", "tool_use_id": id, "content": content, "is_error": is_error}),
                    })
                    .collect();
                json!({"role": if m.role == Role::User { "user" } else { "assistant" }, "content": content})
            })
            .collect();
        let tools: Vec<Value> = tools.iter().map(|t| json!({"name": t.name, "description": t.description, "input_schema": t.schema})).collect();
        json!({"model": self.model, "max_tokens": 4096, "stream": true, "system": system, "tools": tools, "messages": messages})
    }
}

impl Provider for Anthropic {
    fn stream(&self, system: &str, tools: &[ToolSpec], msgs: &[Msg], cancel: &AtomicBool, on_text: &mut dyn FnMut(&str)) -> Result<(Vec<Part>, String), String> {
        // 1. Request (the key goes only into the header).
        let url = format!("{}/v1/messages", self.base_url.trim_end_matches('/'));
        let agent = ureq::AgentBuilder::new().timeout_connect(Duration::from_secs(15)).timeout_read(Duration::from_secs(180)).build();
        let res = agent
            .post(&url)
            .set("x-api-key", &self.key)
            .set("anthropic-version", "2023-06-01")
            .set("content-type", "application/json")
            .set("accept", "text/event-stream")
            .send_string(&self.body(system, tools, msgs).to_string());
        let resp = match res {
            Ok(r) => r,
            Err(ureq::Error::Status(code, r)) => {
                let mut s = String::new();
                let _ = r.into_reader().take(64 * 1024).read_to_string(&mut s);
                let msg = serde_json::from_str::<Value>(&s).ok().and_then(|v| v.pointer("/error/message").and_then(|m| m.as_str()).map(|m| m.to_string())).unwrap_or(s);
                return Err(format!("模型服务返回 HTTP {}：{}", code, msg));
            }
            Err(e) => return Err(format!("连不上模型服务：{}", e)),
        };

        // 2. Server-sent events: assemble text and tool_use blocks.
        let mut parts: Vec<Part> = Vec::new();
        let mut json_buf: Vec<String> = Vec::new();
        let mut stop = String::new();
        let reader = BufReader::new(resp.into_reader());
        for line in reader.lines() {
            if cancel.load(Ordering::Relaxed) {
                stop = "cancelled".into();
                break;
            }
            let line = line.map_err(|e| format!("读取模型回复失败：{}", e))?;
            let Some(data) = line.strip_prefix("data:") else { continue };
            let Ok(ev) = serde_json::from_str::<Value>(data.trim()) else { continue };
            match ev.get("type").and_then(|t| t.as_str()).unwrap_or("") {
                "content_block_start" => {
                    let b = &ev["content_block"];
                    match b["type"].as_str().unwrap_or("") {
                        "tool_use" => parts.push(Part::ToolUse { id: b["id"].as_str().unwrap_or("").into(), name: b["name"].as_str().unwrap_or("").into(), input: json!({}) }),
                        _ => parts.push(Part::Text(String::new())),
                    }
                    json_buf.push(String::new());
                }
                "content_block_delta" => {
                    let d = &ev["delta"];
                    match d["type"].as_str().unwrap_or("") {
                        "text_delta" => {
                            let t = d["text"].as_str().unwrap_or("");
                            if let Some(Part::Text(s)) = parts.last_mut() {
                                s.push_str(t);
                            }
                            on_text(t);
                        }
                        "input_json_delta" => {
                            if let Some(b) = json_buf.last_mut() {
                                b.push_str(d["partial_json"].as_str().unwrap_or(""));
                            }
                        }
                        _ => {}
                    }
                }
                "content_block_stop" => {
                    if let (Some(Part::ToolUse { input, .. }), Some(b)) = (parts.last_mut(), json_buf.last()) {
                        *input = if b.trim().is_empty() { json!({}) } else { serde_json::from_str(b).unwrap_or(json!({})) };
                    }
                }
                "message_delta" => {
                    if let Some(s) = ev.pointer("/delta/stop_reason").and_then(|s| s.as_str()) {
                        stop = s.to_string();
                    }
                }
                "error" => {
                    return Err(format!("模型服务出错：{}", ev.pointer("/error/message").and_then(|m| m.as_str()).unwrap_or("未知错误")));
                }
                _ => {}
            }
        }
        parts.retain(|p| !matches!(p, Part::Text(t) if t.is_empty()));
        Ok((parts, stop))
    }
}

// ---------- tools (read-only) ----------

pub const SYSTEM_PROMPT: &str = "你是 Ledgerline 的会计助手。Ledgerline 是一个仿照 Microsoft Dynamics 365 Business Central 的会计系统原型，\
数据来自本机的原型 API（总账分录、科目表、试算平衡、商品、增值税）。\n\
规则：\n\
1. 一律用中文回答，用会计人员熟悉的说法（借方、贷方、科目、期间、过账）。\n\
2. 任何数字（余额、金额、数量、笔数）都必须先调用工具查询，不要猜，也不要凭记忆。查不到就直说查不到。\n\
3. 你只能查询，不能过账、修改或删除任何数据。用户要求修改时，说明需要在相应页面由会计本人操作。\n\
4. 回答简洁：先给结论，再列关键数字；数字多时用 Markdown 表格。金额保留公司的小数位，并写明币种。\n\
5. 日期用 yyyy-mm-dd。用户说“本月”“上月”等时，按今天的日期换算，并在回答里写出具体起止日期。";

pub fn tools() -> Vec<ToolSpec> {
    let date = json!({"type": "string", "description": "日期 yyyy-mm-dd"});
    vec![
        ToolSpec { name: "list_companies", description: "列出所有公司（账簿）及当前打开的是哪一家、币种和金额小数位。", schema: json!({"type": "object", "properties": {}}) },
        ToolSpec {
            name: "trial_balance",
            description: "试算平衡：截至某日各科目的借方/贷方余额和合计。as_of 省略表示全部日期。",
            schema: json!({"type": "object", "properties": {"as_of": date}}),
        },
        ToolSpec {
            name: "gl_entries",
            description: "查询总账分录（可按期间、科目编号或范围如 1000..1999、单据号、关键字筛选），返回前 limit 条以及全部符合条件分录的笔数和借贷合计。",
            schema: json!({"type": "object", "properties": {
                "from": date, "to": date,
                "account": {"type": "string", "description": "科目编号，或范围 1000..1999，或 1001|1002"},
                "doc": {"type": "string", "description": "单据号"},
                "search": {"type": "string", "description": "在说明、科目、单据号里搜索"},
                "limit": {"type": "integer", "description": "最多返回几条，默认 50，最大 200"}
            }}),
        },
        ToolSpec {
            name: "chart_of_accounts",
            description: "科目表：每个科目的编号、名称、类型、合计范围，以及期间净变动和期末余额。",
            schema: json!({"type": "object", "properties": {"from": date, "to": date}}),
        },
        ToolSpec {
            name: "search_items",
            description: "搜索商品（按编号或名称关键字、类型 库存/服务/非库存），返回编号、名称、分类、单价、库存数量和库存价值。",
            schema: json!({"type": "object", "properties": {
                "search": {"type": "string"}, "type": {"type": "string", "enum": ["库存", "服务", "非库存"]},
                "limit": {"type": "integer", "description": "默认 20，最大 100"}
            }}),
        },
        ToolSpec {
            name: "item_card",
            description: "商品卡片：一个商品（编号或名称）的全部设置、单位成本、库存数量、库存价值和按科目的库存价值。",
            schema: json!({"type": "object", "properties": {"item": {"type": "string"}}, "required": ["item"]}),
        },
        ToolSpec {
            name: "vat_return_figures",
            description: "增值税申报数字：按增值税报表计算某期间各行（申报栏）的金额；同时列出已有的增值税申报单。",
            schema: json!({"type": "object", "properties": {"from": date, "to": date}, "required": ["from", "to"]}),
        },
    ]
}

fn arg(input: &Value, k: &str) -> String {
    match input.get(k) {
        Some(Value::String(s)) => s.trim().to_string(),
        Some(Value::Number(n)) => n.to_string(),
        _ => String::new(),
    }
}

fn qs(params: &[(&str, String)]) -> String {
    params.iter().filter(|(_, v)| !v.is_empty()).map(|(k, v)| format!("{}={}", k, http::enc(v))).collect::<Vec<_>>().join("&")
}

pub fn tool_label(name: &str, input: &Value) -> String {
    let period = |f: String, t: String| if f.is_empty() && t.is_empty() { "全部日期".to_string() } else { format!("{}～{}", if f.is_empty() { "…".into() } else { f }, if t.is_empty() { "…".into() } else { t }) };
    match name {
        "list_companies" => "查询：公司列表".into(),
        "trial_balance" => format!("查询：试算平衡 截至 {}", { let a = arg(input, "as_of"); if a.is_empty() { "全部日期".into() } else { a } }),
        "gl_entries" => {
            let mut s = format!("查询：总账分录 {}", period(arg(input, "from"), arg(input, "to")));
            for (k, l) in [("account", "科目"), ("doc", "单据"), ("search", "关键字")] {
                let v = arg(input, k);
                if !v.is_empty() {
                    s.push_str(&format!(" {} {}", l, v));
                }
            }
            s
        }
        "chart_of_accounts" => format!("查询：科目表 {}", period(arg(input, "from"), arg(input, "to"))),
        "search_items" => format!("查询：商品 “{}”", arg(input, "search")),
        "item_card" => format!("查询：商品卡片 {}", arg(input, "item")),
        "vat_return_figures" => format!("查询：增值税申报 {}", period(arg(input, "from"), arg(input, "to"))),
        _ => format!("查询：{}", name),
    }
}

fn cell(v: &Value) -> String {
    match v {
        Value::String(s) => s.clone(),
        Value::Number(n) => n.to_string(),
        Value::Bool(b) => if *b { "是".into() } else { "否".into() },
        Value::Null => String::new(),
        other => other.to_string(),
    }
}

/// Build a table from an array of objects, taking the listed (key, title, numeric) columns.
fn table(rows: &[Value], cols: &[(&str, &str, bool)], dec: u32) -> ToolTable {
    ToolTable {
        columns: cols.iter().map(|(_, t, n)| (t.to_string(), *n)).collect(),
        rows: rows
            .iter()
            .map(|r| cols.iter().map(|(k, _, n)| if *n { r.get(*k).map(|v| num::fmt(num::of(v), dec)).unwrap_or_default() } else { r.get(*k).map(cell).unwrap_or_default() }).collect())
            .collect(),
        note: String::new(),
    }
}

/// The rows of an /api/ui/data list ({ total, rows, totals }).
fn rows(v: &Value) -> &[Value] {
    v.get("rows").and_then(|a| a.as_array()).map(|a| a.as_slice()).unwrap_or(&[])
}

/// Model-facing text: compact JSON, cut to a sane size.
fn for_model(v: &Value) -> String {
    let s = v.to_string();
    if s.chars().count() > 24_000 {
        let cut: String = s.chars().take(24_000).collect();
        format!("{}…（结果太长，已截断）", cut)
    } else {
        s
    }
}

/// Run one tool against the prototype API. Returns (text for the model, table for the chat).
pub fn run_tool(api: &str, dec: u32, name: &str, input: &Value) -> Result<(String, ToolTable), String> {
    let get = |path: String| http::get(api, &path).map(|r| r.json);
    match name {
        "list_companies" => {
            let v = get("/api/ui/data/companies".into())?;
            let t = table(rows(&v), &[("code", "代码", false), ("name", "名称", false), ("country", "国家", false), ("currency", "币种", false), ("amountDecimals", "小数位", false), ("open", "当前打开", false)], dec);
            Ok((for_model(&v), t))
        }
        "trial_balance" => {
            let mut v = get(format!("/api/ui/data/trial-balance?{}", qs(&[("asOf", arg(input, "as_of"))])))?;
            // 科目 = code and name, as the chat table shows it.
            if let Some(a) = v.get_mut("rows").and_then(|a| a.as_array_mut()) {
                for r in a.iter_mut() {
                    let label = format!("{} {}", cell(&r["code"]), cell(&r["name"])).trim().to_string();
                    r["account"] = Value::String(label);
                }
            }
            let mut t = table(rows(&v), &[("account", "科目", false), ("debit", "借方余额", true), ("credit", "贷方余额", true)], dec);
            t.rows.push(vec!["合计".into(), num::fmt(num::of(&v["totals"]["debit"]), dec), num::fmt(num::of(&v["totals"]["credit"]), dec)]);
            Ok((for_model(&v), t))
        }
        "gl_entries" => {
            let limit = input.get("limit").and_then(|x| x.as_u64()).unwrap_or(50).clamp(1, 200);
            let v = get(format!(
                "/api/ui/gl-entries?{}",
                qs(&[("from", arg(input, "from")), ("to", arg(input, "to")), ("account", arg(input, "account")), ("doc", arg(input, "doc")), ("search", arg(input, "search")), ("pageSize", limit.to_string())])
            ))?;
            let mut t = table(
                v.get("items").and_then(|a| a.as_array()).map(|a| a.as_slice()).unwrap_or(&[]),
                &[("no", "分录号", false), ("date", "日期", false), ("doc", "单据号", false), ("account", "科目", false), ("memo", "说明", false), ("debit", "借方", true), ("credit", "贷方", true)],
                dec,
            );
            t.note = format!("共 {} 条，借方合计 {}，贷方合计 {}", cell(&v["total"]), num::fmt(num::of(&v["totalDebit"]), dec), num::fmt(num::of(&v["totalCredit"]), dec));
            Ok((for_model(&v), t))
        }
        "chart_of_accounts" => {
            let v = get(format!("/api/ui/data/chart?{}", qs(&[("from", arg(input, "from")), ("to", arg(input, "to"))])))?;
            let t = table(rows(&v), &[("code", "编号", false), ("name", "名称", false), ("type", "类型", false), ("netChange", "净变动", true), ("balance", "余额", true)], dec);
            Ok((for_model(&v), t))
        }
        "search_items" => {
            let limit = input.get("limit").and_then(|x| x.as_u64()).unwrap_or(20).clamp(1, 100);
            let v = get(format!("/api/ui/data/items?{}", qs(&[("search", arg(input, "search")), ("type", arg(input, "type")), ("page", "1".into()), ("pageSize", limit.to_string())])))?;
            let mut t = table(
                rows(&v),
                &[("no", "编号", false), ("name", "名称", false), ("category", "分类", false), ("unitPrice", "单价", true), ("inventory", "库存", false), ("value", "库存价值", true)],
                dec,
            );
            t.note = format!("符合条件 {} 个", cell(&v["total"]));
            Ok((for_model(&v), t))
        }
        "item_card" => {
            let item = arg(input, "item");
            let v = get(format!("/api/ui/data/item?{}", qs(&[("no", item)])))?;
            let rec = &v["record"];
            let mut rows = Vec::new();
            for (k, l) in [("name", "名称"), ("type", "类型"), ("category", "分类"), ("baseUnit", "单位"), ("costingMethod", "计价方法"), ("unitCost", "单位成本"), ("unitPrice", "单价"), ("inventory", "库存数量"), ("inventoryValue", "库存价值"), ("blockedYesNo", "已冻结")] {
                rows.push(vec![l.to_string(), cell(&rec[k])]);
            }
            Ok((for_model(&v), ToolTable { columns: vec![("字段".into(), false), ("值".into(), false)], rows, note: String::new() }))
        }
        "vat_return_figures" => {
            let (from, to) = (arg(input, "from"), arg(input, "to"));
            // The first VAT statement (as 增值税报表 opens it), its lines with the period's amounts.
            let mut v = get(format!("/api/ui/data/vat-statement-lines?{}", qs(&[("from", from), ("to", to)])))?;
            if v["record"].is_null() {
                return Err("没有增值税报表".into());
            }
            let (tpl, nm) = (cell(&v["record"]["template"]), cell(&v["record"]["name"]));
            let companies = get("/api/ui/data/companies".into()).unwrap_or(Value::Null);
            let currency = rows(&companies).iter().find(|c| c["open"].as_bool().unwrap_or(false)).map(|c| cell(&c["currency"])).unwrap_or_default();
            v["currency"] = Value::String(currency.clone());
            let returns = get("/api/ui/data/vat-returns".into()).map(|r| r["rows"].clone()).unwrap_or(Value::Null);
            let lines: Vec<Value> = rows(&v).iter().filter(|l| cell(&l["print"]) != "否").cloned().collect();
            let mut t = table(&lines, &[("rowNo", "行", false), ("boxNo", "申报栏", false), ("description", "说明", false), ("amount", "金额", true)], dec);
            t.note = format!("报表 {} / {}，币种 {}", tpl, nm, currency);
            Ok((for_model(&json!({"statement": v, "returns": returns})), t))
        }
        _ => Err(format!("没有这个工具：{}", name)),
    }
}

// ---------- agent loop ----------

/// One user turn: stream, run any tool calls, feed results back, until the model stops.
pub fn run_turn(provider: &dyn Provider, api: &str, dec: u32, history: Vec<Msg>, cancel: &AtomicBool, send: &dyn Fn(Event)) {
    let specs = tools();
    let mut msgs = history.clone();
    let start = msgs.len();
    for _round in 0..8 {
        let mut on_text = |t: &str| send(Event::Text(t.to_string()));
        let (parts, stop) = match provider.stream(SYSTEM_PROMPT, &specs, &msgs, cancel, &mut on_text) {
            Ok(x) => x,
            Err(e) => {
                send(Event::Error(e));
                break;
            }
        };
        let calls: Vec<(String, String, Value)> = parts.iter().filter_map(|p| match p {
            Part::ToolUse { id, name, input } => Some((id.clone(), name.clone(), input.clone())),
            _ => None,
        }).collect();
        if !parts.is_empty() {
            msgs.push(Msg { role: Role::Assistant, parts });
        }
        if stop == "cancelled" || calls.is_empty() || stop != "tool_use" {
            break;
        }
        let mut results = Vec::new();
        for (id, name, input) in calls {
            let label = tool_label(&name, &input);
            send(Event::ToolStart(label.clone()));
            match run_tool(api, dec, &name, &input) {
                Ok((text, table)) => {
                    send(Event::ToolDone { label, table, error: false });
                    results.push(Part::ToolResult { id, content: text, is_error: false });
                }
                Err(e) => {
                    send(Event::ToolDone { label, table: ToolTable { note: e.clone(), ..Default::default() }, error: true });
                    results.push(Part::ToolResult { id, content: format!("查询失败：{}", e), is_error: true });
                }
            }
        }
        msgs.push(Msg { role: Role::User, parts: results });
        if cancel.load(Ordering::Relaxed) {
            break;
        }
    }
    send(Event::Finished(msgs.split_off(start)));
}
