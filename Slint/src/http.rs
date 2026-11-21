// One shared HTTP agent for the whole app (keep-alive connections are reused).
// The prototype API is asked for MessagePack; decimals arrive as strings and are parsed exactly (see num.rs).
// Runs on worker threads; never on the UI thread.

use std::io::Read;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::OnceLock;
use std::time::{Duration, Instant};

use serde_json::Value;

pub struct Reply {
    pub json: Value,
    pub ms: f64,
    pub bytes: usize,
    pub msgpack: bool,
}

static AGENT: OnceLock<ureq::Agent> = OnceLock::new();
static FORCE_JSON: AtomicBool = AtomicBool::new(false);

pub fn agent() -> &'static ureq::Agent {
    AGENT.get_or_init(|| ureq::AgentBuilder::new().timeout_connect(Duration::from_secs(5)).timeout_read(Duration::from_secs(120)).max_idle_connections_per_host(8).build())
}

/// `--json`: ask for JSON instead of MessagePack (for comparing the two).
pub fn set_force_json(on: bool) {
    FORCE_JSON.store(on, Ordering::Relaxed);
}

pub fn get(base: &str, path: &str) -> Result<Reply, String> {
    request(base, "GET", path)
}

/// A refused write: the API's message and, for a field-level error, the field it is about. `confirm`: the server asks for the
/// user's go-ahead first (a delete of something in use); the same write sent again with values { confirmed: true } goes through.
pub struct Refusal {
    pub error: String,
    pub field: String,
    pub confirm: bool,
}

/// POST a JSON body (the desktop's writes and runs); a 400 keeps the field the server names.
pub fn post_json(base: &str, path: &str, body: &Value) -> Result<Reply, Refusal> {
    send(base, "POST", path, &body.to_string()).map_err(|(error, json)| Refusal {
        error,
        field: json.get("field").and_then(|v| v.as_str()).unwrap_or_default().to_string(),
        confirm: json.get("confirm").and_then(|v| v.as_bool()).unwrap_or(false),
    })
}

fn request(base: &str, method: &str, path: &str) -> Result<Reply, String> {
    send(base, method, path, "{}").map_err(|(e, _)| e)
}

fn send(base: &str, method: &str, path: &str, body: &str) -> Result<Reply, (String, Value)> {
    let t = Instant::now();
    let url = format!("{}{}", base.trim_end_matches('/'), path);
    let accept = if FORCE_JSON.load(Ordering::Relaxed) { "application/json" } else { "application/msgpack" };
    // 1. Send.
    let req = agent().request(method, &url).set("Accept", accept);
    let res = if method == "POST" { req.set("Content-Type", "application/json").send_string(body) } else { req.call() };
    let (status, resp) = match res {
        Ok(r) => (r.status(), r),
        Err(ureq::Error::Status(code, r)) => (code, r),
        Err(e) => return Err((format!("连不上 API {}：{}", base, e), Value::Null)),
    };
    // 2. Body.
    let msgpack = resp.content_type().contains("msgpack");
    let mut buf = Vec::new();
    resp.into_reader().read_to_end(&mut buf).map_err(|e| (format!("读取失败：{}", e), Value::Null))?;
    // 3. Decode, or the API's { "error": "..." }.
    let json: Value = if buf.is_empty() {
        Value::Null
    } else if msgpack {
        rmp_serde::from_slice(&buf).map_err(|e| (format!("API 返回的 MessagePack 读不懂（HTTP {}）：{}", status, e), Value::Null))?
    } else {
        serde_json::from_slice(&buf).map_err(|e| (format!("API 返回的不是 JSON（HTTP {}）：{}", status, e), Value::Null))?
    };
    if status >= 400 {
        let msg = json.get("error").and_then(|v| v.as_str()).map(|s| s.to_string()).unwrap_or_else(|| format!("HTTP {}", status));
        return Err((msg, json));
    }
    Ok(Reply { json, ms: t.elapsed().as_secs_f64() * 1000.0, bytes: buf.len(), msgpack })
}

/// Percent-encode one query value or path segment.
pub fn enc(s: &str) -> String {
    let mut out = String::with_capacity(s.len() * 3);
    for b in s.bytes() {
        if b.is_ascii_alphanumeric() || b == b'-' || b == b'_' || b == b'.' || b == b'~' {
            out.push(b as char);
        } else {
            out.push_str(&format!("%{:02X}", b));
        }
    }
    out
}
