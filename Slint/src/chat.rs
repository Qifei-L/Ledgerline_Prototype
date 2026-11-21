// Chat page glue: conversation state on the UI thread, Markdown -> blocks, streaming updates.

use std::cell::RefCell;
use std::rc::Rc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Arc;
use std::time::Duration;

use pulldown_cmark::{Event as Md, Options, Parser, Tag, TagEnd};
use slint::{ComponentHandle, Model, ModelRc, SharedString, StyledText, Timer, VecModel};

use crate::ai::{self, Event, Msg, Part, Role, ToolTable};
use crate::{AppWindow, ChatBlock, ChatMsg, ChatState, ColumnDef, TableRow};

/// What one shown message is made of; rebuilt into blocks when it changes.
enum Seg {
    Text(String),
    Tool { label: String, table: ToolTable, running: bool, error: bool },
}

struct Shown {
    role: i32,
    segs: Vec<Seg>,
    streaming: bool,
}

struct Chat {
    ui: slint::Weak<AppWindow>,
    config: ai::Config,
    api: Rc<RefCell<String>>,
    dec: Rc<std::cell::Cell<u32>>,
    history: Vec<Msg>,
    shown: Vec<Shown>,
    model: Rc<VecModel<ChatMsg>>,
    cancel: Option<Arc<AtomicBool>>,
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
        *c.borrow_mut() = Some(Chat { ui: ui.as_weak(), config, api, dec, history: Vec::new(), shown: Vec::new(), model, cancel: None, dirty: false })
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
    st.on_new_chat(|| {
        with(|c| {
            if let Some(f) = &c.cancel {
                f.store(true, Ordering::Relaxed);
            }
            c.history.clear();
            c.shown.clear();
            c.model.set_vec(Vec::new());
        });
        let ready = with(|c| c.config.key.is_some()).unwrap_or(false);
        if !ready {
            notice(ai::missing_key_text(), false);
        }
    });
    st.on_regenerate(regenerate);
}

fn notice(text: String, error: bool) {
    with(|c| {
        c.shown.push(Shown { role: 2, segs: vec![Seg::Text(text)], streaming: false });
        let i = c.shown.len() - 1;
        let m = render(&c.shown[i], error);
        c.model.push(m);
    });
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
        match c.history.last_mut() {
            Some(m) if m.role == Role::User => m.parts.push(Part::Text(text.clone())),
            _ => c.history.push(Msg { role: Role::User, parts: vec![Part::Text(text.clone())] }),
        }
        c.shown.push(Shown { role: 0, segs: vec![Seg::Text(text.clone())], streaming: false });
        let m = render(c.shown.last().unwrap_or(&Shown { role: 0, segs: vec![], streaming: false }), false);
        c.model.push(m);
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
        let Some(hi) = c.history.iter().rposition(|m| m.role == Role::User && m.parts.iter().any(|p| matches!(p, Part::Text(_)))) else { return false };
        c.history.truncate(hi + 1);
        let Some(si) = c.shown.iter().rposition(|s| s.role == 0) else { return false };
        c.shown.truncate(si + 1);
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
        c.shown.push(Shown { role: 1, segs: Vec::new(), streaming: true });
        let m = render(c.shown.last().unwrap_or(&Shown { role: 1, segs: vec![], streaming: true }), false);
        c.model.push(m);
        let provider = ai::Anthropic { key: c.config.key.clone().unwrap_or_default(), model: c.config.model.clone(), base_url: c.config.base_url.clone() };
        (provider, c.api.borrow().clone(), c.dec.get(), c.history.clone(), cancel, c.ui.clone())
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

fn on_event(e: Event) {
    match e {
        Event::Text(t) => {
            with(|c| {
                if let Some(s) = c.shown.last_mut() {
                    match s.segs.last_mut() {
                        Some(Seg::Text(x)) => x.push_str(&t),
                        _ => s.segs.push(Seg::Text(t)),
                    }
                }
            });
            schedule();
        }
        Event::ToolStart(label) => {
            with(|c| {
                if let Some(s) = c.shown.last_mut() {
                    s.segs.push(Seg::Tool { label, table: ToolTable::default(), running: true, error: false });
                }
            });
            refresh_last();
        }
        Event::ToolDone { label, table, error } => {
            with(|c| {
                if let Some(s) = c.shown.last_mut() {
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
            with(|c| {
                if let Some(s) = c.shown.last_mut() {
                    s.segs.push(Seg::Text(format!("\n\n**出错了：** {}", msg)));
                }
            });
            refresh_last();
        }
        Event::Finished(new_msgs) => {
            let ui = with(|c| {
                c.history.extend(new_msgs);
                // A tool call that never got its result (stopped) cannot stay in the history.
                if let Some(m) = c.history.last() {
                    if m.role == Role::Assistant && m.parts.iter().any(|p| matches!(p, Part::ToolUse { .. })) {
                        c.history.pop();
                    }
                }
                let stopped = c.cancel.as_ref().map(|f| f.load(Ordering::Relaxed)).unwrap_or(false);
                if let Some(s) = c.shown.last_mut() {
                    s.streaming = false;
                    if stopped {
                        s.segs.push(Seg::Text("\n\n（已停止）".into()));
                    }
                }
                c.cancel = None;
                c.ui.clone()
            });
            refresh_last();
            if let Some(ui) = ui.and_then(|w| w.upgrade()) {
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
        let n = c.shown.len();
        if n == 0 {
            return;
        }
        let m = render(&c.shown[n - 1], false);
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
