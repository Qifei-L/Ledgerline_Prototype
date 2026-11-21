// Chat page glue: conversations (the current one on the UI thread, every one on disk), Markdown -> blocks, streaming updates.
// Conversations are kept per company in the client's folder: <config>/chats/<company>/<id>.json (see view::config_dir).

use std::cell::RefCell;
use std::path::PathBuf;
use std::rc::Rc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Arc;
use std::time::Duration;

use pulldown_cmark::{Event as Md, Options, Parser, Tag, TagEnd};
use serde::{Deserialize, Serialize};
use slint::{ComponentHandle, Model, ModelRc, SharedString, StyledText, Timer, VecModel};

use crate::ai::{self, Event, Msg, Part, Role, ToolTable};
use crate::{AppWindow, ChatBlock, ChatConv, ChatMsg, ChatState, ColumnDef, HomeState, TableRow};

/// What one shown message is made of; rebuilt into blocks when it changes.
#[derive(Clone, Serialize, Deserialize)]
enum Seg {
    Text(String),
    Tool { label: String, table: ToolTable, running: bool, error: bool },
}

#[derive(Clone, Serialize, Deserialize)]
struct Shown {
    role: i32,
    segs: Vec<Seg>,
    streaming: bool,
}

/// One conversation: what the model is sent (`history`) and what the page shows (`shown`). `id` "" = new, not saved yet
/// (it is saved, and listed, with its first message).
#[derive(Clone, Default, Serialize, Deserialize)]
struct Conv {
    id: String,
    title: String,
    updated: i64,
    history: Vec<Msg>,
    shown: Vec<Shown>,
}

/// A saved conversation in the list (newest first).
struct Meta {
    id: String,
    title: String,
    updated: i64,
}

struct Chat {
    ui: slint::Weak<AppWindow>,
    config: ai::Config,
    api: Rc<RefCell<String>>,
    dec: Rc<std::cell::Cell<u32>>,
    company: String,
    conv: Conv,
    list: Vec<Meta>,
    model: Rc<VecModel<ChatMsg>>,
    cancel: Option<Arc<AtomicBool>>,
    /// Whether the running turn still belongs to the conversation shown (false once the user switched away).
    live: bool,
    dirty: bool,
}

thread_local! {
    static CHAT: RefCell<Option<Chat>> = const { RefCell::new(None) };
}

fn with<R>(f: impl FnOnce(&mut Chat) -> R) -> Option<R> {
    CHAT.with(|c| c.borrow_mut().as_mut().map(f))
}

pub fn init(ui: &AppWindow, config: ai::Config, api: Rc<RefCell<String>>, dec: Rc<std::cell::Cell<u32>>) {
    let model = Rc::new(VecModel::<ChatMsg>::default());
    let st = ui.global::<ChatState>();
    st.set_messages(ModelRc::from(model.clone()));
    st.set_model(format!("{}（密钥来自{}）", config.model, config.source).into());
    st.set_ready(config.key.is_some());
    let ready = config.key.is_some();
    CHAT.with(|c| {
        *c.borrow_mut() = Some(Chat { ui: ui.as_weak(), config, api, dec, company: String::new(), conv: Conv::default(), list: Vec::new(), model, cancel: None, live: false, dirty: false })
    });
    if !ready {
        notice(ai::missing_key_text(), false);
    }
    st.on_send(|t| send(t.to_string()));
    st.on_stop(|| {
        with(|c| {
            if let Some(f) = &c.cancel {
                f.store(true, Ordering::Relaxed);
            }
        });
    });
    st.on_new_chat(|| show_conv(Conv::default(), false));
    st.on_open_conv(|id| open_conv(id.to_string()));
    st.on_delete_conv(|id| delete_conv(id.to_string()));
    st.on_regenerate(regenerate);
}

fn notice(text: String, error: bool) {
    with(|c| {
        c.conv.shown.push(Shown { role: 2, segs: vec![Seg::Text(text)], streaming: false });
        let i = c.conv.shown.len() - 1;
        let m = render(&c.conv.shown[i], error);
        c.model.push(m);
    });
}

// ---------- conversations ----------

fn chats_dir(company: &str) -> Option<PathBuf> {
    let safe: String = company.chars().map(|ch| if ch.is_alphanumeric() || ch == '-' || ch == '_' { ch } else { '_' }).collect();
    Some(crate::view::config_dir()?.join("chats").join(if safe.is_empty() { "_".into() } else { safe }))
}

fn conv_file(company: &str, id: &str) -> Option<PathBuf> {
    Some(chats_dir(company)?.join(format!("{}.json", id)))
}

fn read_conv(company: &str, id: &str) -> Option<Conv> {
    let text = std::fs::read_to_string(conv_file(company, id)?).ok()?;
    serde_json::from_str(&text).ok()
}

/// The saved conversations of a company, newest first.
fn read_list(company: &str) -> Vec<Meta> {
    let Some(dir) = chats_dir(company) else { return Vec::new() };
    let Ok(rd) = std::fs::read_dir(dir) else { return Vec::new() };
    let mut out: Vec<Meta> = rd
        .filter_map(|e| e.ok())
        .filter(|e| e.path().extension().map(|x| x == "json").unwrap_or(false))
        .filter_map(|e| std::fs::read_to_string(e.path()).ok())
        .filter_map(|t| serde_json::from_str::<Conv>(&t).ok())
        .filter(|c| !c.id.is_empty())
        .map(|c| Meta { id: c.id, title: c.title, updated: c.updated })
        .collect();
    out.sort_by(|a, b| b.updated.cmp(&a.updated).then(b.id.cmp(&a.id)));
    out
}

/// The title: the first user message, first line, cut to 40 characters.
fn title_of(conv: &Conv) -> String {
    let first = conv.shown.iter().find(|s| s.role == 0).map(raw_text).unwrap_or_default();
    let line = first.lines().map(str::trim).find(|l| !l.is_empty()).unwrap_or("新对话");
    if line.chars().count() > 40 {
        format!("{}…", line.chars().take(40).collect::<String>())
    } else {
        line.to_string()
    }
}

/// Save the current conversation (once it has a user message) and put it first in the list.
fn save(c: &mut Chat) {
    if !c.conv.shown.iter().any(|s| s.role == 0) {
        return;
    }
    let now = chrono::Local::now();
    if c.conv.id.is_empty() {
        c.conv.id = now.format("%Y%m%d-%H%M%S-%3f").to_string();
    }
    c.conv.title = title_of(&c.conv);
    c.conv.updated = now.timestamp();
    // Notices (the missing key) are not part of the conversation.
    let mut disk = c.conv.clone();
    disk.shown.retain(|s| s.role != 2);
    if let Some(f) = conv_file(&c.company, &c.conv.id) {
        if let Some(d) = f.parent() {
            let _ = std::fs::create_dir_all(d);
        }
        if let Err(e) = std::fs::write(&f, serde_json::to_string(&disk).unwrap_or_default()) {
            crate::log_line(&format!("chat not saved: {}", e));
        }
    }
    c.list.retain(|m| m.id != c.conv.id);
    c.list.insert(0, Meta { id: c.conv.id.clone(), title: c.conv.title.clone(), updated: c.conv.updated });
    push_list(c);
}

/// The list on the page: grouped 今天 / 昨天 / 更早 by last change; `group` is set on the first of each group.
fn push_list(c: &Chat) {
    let Some(ui) = c.ui.upgrade() else { return };
    let today = chrono::Local::now().date_naive();
    let mut last = "";
    let rows: Vec<ChatConv> = c
        .list
        .iter()
        .map(|m| {
            let day = chrono::DateTime::from_timestamp(m.updated, 0).map(|d| d.with_timezone(&chrono::Local).date_naive()).unwrap_or(today);
            let g = match (today - day).num_days() {
                d if d <= 0 => "今天",
                1 => "昨天",
                _ => "更早",
            };
            let group = if g != last { g } else { "" };
            last = g;
            ChatConv { id: m.id.clone().into(), title: m.title.clone().into(), group: group.into() }
        })
        .collect();
    let st = ui.global::<ChatState>();
    st.set_conversations(ModelRc::new(VecModel::from(rows)));
    st.set_current_id(c.conv.id.clone().into());
    st.set_current_title(c.conv.title.clone().into());
}

/// Leave the running turn (if any) to finish on its own: it is stopped and its late events no longer touch the page.
fn detach(c: &mut Chat) {
    if let Some(f) = &c.cancel {
        f.store(true, Ordering::Relaxed);
        if c.live {
            if let Some(s) = c.conv.shown.last_mut() {
                s.streaming = false;
                s.segs.push(Seg::Text("\n\n（已停止）".into()));
            }
            save(c);
        }
    }
    c.live = false;
    if let Some(ui) = c.ui.upgrade() {
        ui.global::<ChatState>().set_streaming(false);
    }
}

/// Show a conversation in the chat pane (a new one when `conv.id` is ""). Unless `force`, asking for a new one while
/// the pane already shows a new, empty one changes nothing.
fn show_conv(conv: Conv, force: bool) {
    let ready = with(|c| {
        if !force && conv.id.is_empty() && c.conv.id.is_empty() && !c.conv.shown.iter().any(|s| s.role == 0) {
            return None; // already on a new, empty conversation
        }
        detach(c);
        c.conv = conv;
        let shown: Vec<ChatMsg> = c.conv.shown.iter().map(|s| render(s, false)).collect();
        c.model.set_vec(shown);
        push_list(c);
        Some(c.config.key.is_some())
    })
    .flatten();
    if ready == Some(false) {
        notice(ai::missing_key_text(), false);
    }
}

fn open_conv(id: String) {
    let Some((company, same)) = with(|c| (c.company.clone(), c.conv.id == id)) else { return };
    if same {
        return;
    }
    match read_conv(&company, &id) {
        Some(conv) => show_conv(conv, false),
        None => crate::status("这个对话读不出来（文件不在或已损坏）".to_string(), true),
    }
}

fn delete_conv(id: String) {
    let Some((company, current)) = with(|c| (c.company.clone(), c.conv.id == id)) else { return };
    if let Some(f) = conv_file(&company, &id) {
        let _ = std::fs::remove_file(f);
    }
    with(|c| c.list.retain(|m| m.id != id));
    if current {
        show_conv(Conv::default(), true);
    } else {
        with(|c| push_list(c));
    }
}

/// The open company: its conversations, the newest one shown; with none, the home page selects its role center
/// (and the chat behind it is a new one).
pub fn set_company(code: String) {
    let Some(same) = with(|c| c.company == code) else { return };
    if same {
        return;
    }
    let list = read_list(&code);
    let latest = list.first().and_then(|m| read_conv(&code, &m.id));
    let none = latest.is_none();
    with(|c| {
        detach(c);
        c.company = code;
        c.list = list;
        if let Some(ui) = c.ui.upgrade() {
            ui.global::<HomeState>().set_role_center(none);
        }
    });
    show_conv(latest.unwrap_or_default(), true);
}

// ---------- sending ----------

fn send(text: String) {
    let text = text.trim().to_string();
    if text.is_empty() {
        return;
    }
    let ok = with(|c| {
        if c.cancel.is_some() || c.config.key.is_none() {
            return false;
        }
        // Keep roles alternating: a user turn after an interrupted tool round joins the previous user message.
        match c.conv.history.last_mut() {
            Some(m) if m.role == Role::User => m.parts.push(Part::Text(text.clone())),
            _ => c.conv.history.push(Msg { role: Role::User, parts: vec![Part::Text(text.clone())] }),
        }
        c.conv.shown.push(Shown { role: 0, segs: vec![Seg::Text(text.clone())], streaming: false });
        let m = render(c.conv.shown.last().unwrap_or(&Shown { role: 0, segs: vec![], streaming: false }), false);
        c.model.push(m);
        save(c);
        true
    })
    .unwrap_or(false);
    if ok {
        start_turn();
    }
}

fn regenerate() {
    let ok = with(|c| {
        if c.cancel.is_some() {
            return false;
        }
        // Drop everything after the last user text message, in history and on screen.
        let Some(hi) = c.conv.history.iter().rposition(|m| m.role == Role::User && m.parts.iter().any(|p| matches!(p, Part::Text(_)))) else { return false };
        c.conv.history.truncate(hi + 1);
        let Some(si) = c.conv.shown.iter().rposition(|s| s.role == 0) else { return false };
        c.conv.shown.truncate(si + 1);
        while c.model.row_count() > si + 1 {
            c.model.remove(c.model.row_count() - 1);
        }
        true
    })
    .unwrap_or(false);
    if ok {
        start_turn();
    }
}

fn start_turn() {
    let Some((provider, api, dec, history, cancel, ui)) = with(|c| {
        let cancel = Arc::new(AtomicBool::new(false));
        c.cancel = Some(cancel.clone());
        c.live = true;
        c.conv.shown.push(Shown { role: 1, segs: Vec::new(), streaming: true });
        let m = render(c.conv.shown.last().unwrap_or(&Shown { role: 1, segs: vec![], streaming: true }), false);
        c.model.push(m);
        let provider = ai::Anthropic { key: c.config.key.clone().unwrap_or_default(), model: c.config.model.clone(), base_url: c.config.base_url.clone() };
        (provider, c.api.borrow().clone(), c.dec.get(), c.conv.history.clone(), cancel, c.ui.clone())
    }) else {
        return;
    };
    if let Some(ui) = ui.upgrade() {
        ui.global::<ChatState>().set_streaming(true);
    }
    std::thread::spawn(move || {
        let send = |e: Event| {
            let _ = slint::invoke_from_event_loop(move || on_event(e));
        };
        ai::run_turn(&provider, &api, dec, history, &cancel, &send);
    });
}

// ---------- events from the worker ----------

/// Run `f` on the chat only while the running turn still belongs to the conversation shown.
fn with_live(f: impl FnOnce(&mut Chat)) {
    with(|c| {
        if c.live {
            f(c)
        }
    });
}

fn on_event(e: Event) {
    match e {
        Event::Text(t) => {
            with_live(|c| {
                if let Some(s) = c.conv.shown.last_mut() {
                    match s.segs.last_mut() {
                        Some(Seg::Text(x)) => x.push_str(&t),
                        _ => s.segs.push(Seg::Text(t)),
                    }
                }
            });
            schedule();
        }
        Event::ToolStart(label) => {
            with_live(|c| {
                if let Some(s) = c.conv.shown.last_mut() {
                    s.segs.push(Seg::Tool { label, table: ToolTable::default(), running: true, error: false });
                }
            });
            refresh_last();
        }
        Event::ToolDone { label, table, error } => {
            with_live(|c| {
                if let Some(s) = c.conv.shown.last_mut() {
                    if let Some(Seg::Tool { label: l, table: t, running, error: er }) = s.segs.iter_mut().rev().find(|x| matches!(x, Seg::Tool { running: true, .. })) {
                        *l = label;
                        *t = table;
                        *running = false;
                        *er = error;
                    }
                }
            });
            refresh_last();
        }
        Event::Error(msg) => {
            with_live(|c| {
                if let Some(s) = c.conv.shown.last_mut() {
                    s.segs.push(Seg::Text(format!("\n\n**出错了：** {}", msg)));
                }
            });
            refresh_last();
        }
        Event::Finished(new_msgs) => {
            let ui = with(|c| {
                if c.live {
                    c.conv.history.extend(new_msgs);
                    // A tool call that never got its result (stopped) cannot stay in the history.
                    if let Some(m) = c.conv.history.last() {
                        if m.role == Role::Assistant && m.parts.iter().any(|p| matches!(p, Part::ToolUse { .. })) {
                            c.conv.history.pop();
                        }
                    }
                    let stopped = c.cancel.as_ref().map(|f| f.load(Ordering::Relaxed)).unwrap_or(false);
                    if let Some(s) = c.conv.shown.last_mut() {
                        s.streaming = false;
                        if stopped {
                            s.segs.push(Seg::Text("\n\n（已停止）".into()));
                        }
                    }
                }
                c.cancel = None;
                let live = std::mem::replace(&mut c.live, false);
                (c.ui.clone(), live)
            });
            if let Some((_, true)) = ui {
                refresh_last();
                with(save);
            }
            if let Some(ui) = ui.and_then(|(w, _)| w.upgrade()) {
                ui.global::<ChatState>().set_streaming(false);
            }
        }
    }
}

/// Coalesce streaming deltas: re-render the last message at most every 50 ms.
fn schedule() {
    let start = with(|c| {
        if c.dirty {
            return false;
        }
        c.dirty = true;
        true
    })
    .unwrap_or(false);
    if start {
        Timer::single_shot(Duration::from_millis(50), || {
            with(|c| c.dirty = false);
            refresh_last();
        });
    }
}

fn refresh_last() {
    with(|c| {
        let n = c.conv.shown.len();
        if n == 0 {
            return;
        }
        let m = render(&c.conv.shown[n - 1], false);
        if c.model.row_count() == n {
            c.model.set_row_data(n - 1, m);
        }
    });
}

// ---------- rendering ----------

fn raw_text(s: &Shown) -> String {
    s.segs.iter().filter_map(|x| if let Seg::Text(t) = x { Some(t.as_str()) } else { None }).collect::<Vec<_>>().join("\n\n")
}

fn render(s: &Shown, error: bool) -> ChatMsg {
    let mut blocks = Vec::new();
    for seg in &s.segs {
        match seg {
            Seg::Text(t) if s.role == 0 => blocks.push(block(7, t.clone())),
            Seg::Text(t) if s.role == 2 => {
                let mut b = block(7, t.clone());
                b.error = error;
                blocks.push(b);
            }
            Seg::Text(t) => blocks.extend(markdown(t)),
            Seg::Tool { label, table, running, error } => {
                let mut b = block(5, label.clone());
                b.running = *running;
                b.error = *error;
                b.marker = table.note.clone().into();
                if !table.rows.is_empty() {
                    let (cols, rows, h) = table_model(&table.columns, &table.rows);
                    b.columns = cols;
                    b.rows = rows;
                    b.table_h = h;
                }
                blocks.push(b);
            }
        }
    }
    ChatMsg { role: s.role, blocks: ModelRc::new(VecModel::from(blocks)), raw: raw_text(s).into(), streaming: s.streaming }
}

fn block(kind: i32, text: String) -> ChatBlock {
    ChatBlock { kind, text: text.into(), ..Default::default() }
}

fn styled(md: &str) -> StyledText {
    StyledText::from_markdown(md).unwrap_or_else(|_| StyledText::from_plain_text(md))
}

fn looks_numeric(s: &str) -> bool {
    let t = s.trim();
    !t.is_empty() && t.chars().any(|c| c.is_ascii_digit()) && t.chars().all(|c| c.is_ascii_digit() || ",.-%+ ".contains(c))
}

/// Columns sized from their content (CJK counted double), numeric columns right-aligned.
fn table_model(head: &[(String, bool)], rows: &[Vec<String>]) -> (ModelRc<ColumnDef>, ModelRc<TableRow>, f32) {
    let w = |s: &str| s.chars().map(|c| if c.is_ascii() { 7.5 } else { 13.5 }).sum::<f32>() + 16.0;
    let cols: Vec<ColumnDef> = head
        .iter()
        .enumerate()
        .map(|(i, (t, n))| {
            let numeric = *n || (!rows.is_empty() && rows.iter().all(|r| r.get(i).map(|c| c.is_empty() || looks_numeric(c)).unwrap_or(true)) && rows.iter().any(|r| r.get(i).map(|c| !c.is_empty()).unwrap_or(false)));
            let width = rows.iter().take(200).map(|r| r.get(i).map(|c| w(c)).unwrap_or(0.0)).fold(w(t) + 12.0, f32::max).min(320.0);
            ColumnDef { title: t.clone().into(), width, numeric, sortable: false, link: false, stretch: i == 1 && head.len() > 2, src: i as i32, hint: Default::default() }
        })
        .collect();
    let trows: Vec<TableRow> = rows
        .iter()
        .map(|r| TableRow {
            cells: ModelRc::new(VecModel::from((0..head.len()).map(|i| SharedString::from(r.get(i).cloned().unwrap_or_default())).collect::<Vec<_>>())),
            loaded: true,
            bold: r.first().map(|c| c.contains("合计")).unwrap_or(false),
            muted: false,
            indent: 0,
            selected: false,
            toggle: 0,
            links: Default::default(),
        })
        .collect();
    let h = 34.0 + 26.0 * (trows.len().min(12) as f32);
    (ModelRc::new(VecModel::from(cols)), ModelRc::new(VecModel::from(trows)), h)
}

/// Markdown -> blocks: headings, paragraphs (StyledText), list items, code, tables, rules.
pub fn markdown(src: &str) -> Vec<ChatBlock> {
    let mut out = Vec::new();
    let mut lists: Vec<Option<u64>> = Vec::new();
    let mut heading: Option<(u32, String)> = None;
    let mut code: Option<String> = None;
    let mut table: Option<(Vec<String>, Vec<Vec<String>>, Vec<String>, String)> = None;
    let mut in_head = false;
    let parser = Parser::new_ext(src, Options::ENABLE_TABLES | Options::ENABLE_STRIKETHROUGH).into_offset_iter();
    for (ev, range) in parser {
        match ev {
            Md::Start(Tag::Heading { level, .. }) => heading = Some((level as u32, String::new())),
            Md::End(TagEnd::Heading(_)) => {
                if let Some((l, t)) = heading.take() {
                    let mut b = block(1, t);
                    b.level = l as i32;
                    out.push(b);
                }
            }
            Md::Start(Tag::CodeBlock(_)) => code = Some(String::new()),
            Md::End(TagEnd::CodeBlock) => {
                if let Some(c) = code.take() {
                    out.push(block(3, c.trim_end().to_string()));
                }
            }
            Md::Start(Tag::Table(_)) => table = Some((Vec::new(), Vec::new(), Vec::new(), String::new())),
            Md::Start(Tag::TableHead) => in_head = true,
            Md::End(TagEnd::TableHead) => {
                in_head = false;
                if let Some((h, _, row, _)) = table.as_mut() {
                    if h.is_empty() {
                        *h = std::mem::take(row);
                    }
                }
            }
            Md::Start(Tag::TableCell) => {
                if let Some(t) = table.as_mut() {
                    t.3.clear();
                }
            }
            Md::End(TagEnd::TableCell) => {
                if let Some(t) = table.as_mut() {
                    let c = std::mem::take(&mut t.3);
                    t.2.push(c.trim().to_string());
                }
            }
            Md::End(TagEnd::TableRow) => {
                if let Some(t) = table.as_mut() {
                    let r = std::mem::take(&mut t.2);
                    if !in_head {
                        t.1.push(r);
                    }
                }
            }
            Md::End(TagEnd::Table) => {
                if let Some((h, rows, _, _)) = table.take() {
                    let head: Vec<(String, bool)> = h.into_iter().map(|t| (t, false)).collect();
                    let (cols, trows, height) = table_model(&head, &rows);
                    out.push(ChatBlock { kind: 4, columns: cols, rows: trows, table_h: height, ..Default::default() });
                }
            }
            Md::Start(Tag::List(start)) => lists.push(start),
            Md::End(TagEnd::List(_)) => {
                lists.pop();
            }
            Md::Start(Tag::Item) => {
                // The item's own text: its source up to the first nested list line, without the marker.
                let slice = &src[range.clone()];
                let mut lines = Vec::new();
                for (k, line) in slice.lines().enumerate() {
                    let t = line.trim_start();
                    if k > 0 && (t.starts_with("- ") || t.starts_with("* ") || t.starts_with("+ ") || t.split_once(". ").map(|(n, _)| n.chars().all(|c| c.is_ascii_digit()) && !n.is_empty()).unwrap_or(false)) {
                        break;
                    }
                    lines.push(if k == 0 { strip_marker(t) } else { t.to_string() });
                }
                let depth = lists.len().saturating_sub(1) as i32;
                let marker = match lists.last_mut() {
                    Some(Some(n)) => {
                        let m = format!("{}.", n);
                        *n += 1;
                        m
                    }
                    _ => if depth == 0 { "•".to_string() } else { "◦".to_string() },
                };
                let text = lines.join("\n");
                let mut b = block(2, text.clone());
                b.styled = styled(&text);
                b.level = depth;
                b.marker = marker.into();
                out.push(b);
            }
            Md::Start(Tag::Paragraph) => {
                if lists.is_empty() && table.is_none() {
                    let text = src[range.clone()].trim_end().to_string();
                    let mut b = block(0, text.clone());
                    b.styled = styled(&text);
                    out.push(b);
                }
            }
            Md::Rule => out.push(block(6, String::new())),
            Md::Text(t) | Md::Code(t) => {
                if let Some((_, h)) = heading.as_mut() {
                    h.push_str(&t);
                } else if let Some(c) = code.as_mut() {
                    c.push_str(&t);
                } else if let Some(tb) = table.as_mut() {
                    tb.3.push_str(&t);
                }
            }
            _ => {}
        }
    }
    out
}

fn strip_marker(line: &str) -> String {
    for m in ["- ", "* ", "+ "] {
        if let Some(r) = line.strip_prefix(m) {
            return r.to_string();
        }
    }
    if let Some((n, r)) = line.split_once(". ") {
        if !n.is_empty() && n.chars().all(|c| c.is_ascii_digit()) {
            return r.to_string();
        }
    }
    line.to_string()
}
