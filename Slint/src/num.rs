// Amounts arrive as exact JSON decimals; keep them as integers scaled by 10^6 (no floats),
// round half away from zero only for display.

use serde_json::Value;

pub const SCALE: u32 = 6;

/// Parse "1234.5", "-0.333", "12" into units of 10^-6. Unreadable -> 0.
pub fn parse(s: &str) -> i128 {
    let s = s.trim();
    let (neg, s) = match s.strip_prefix('-') {
        Some(r) => (true, r),
        None => (false, s),
    };
    let (int, frac) = s.split_once('.').unwrap_or((s, ""));
    let mut v: i128 = 0;
    for c in int.chars() {
        match c.to_digit(10) {
            Some(d) => v = v * 10 + d as i128,
            None => return 0,
        }
    }
    let mut f: i128 = 0;
    let mut digits = 0;
    let mut round_up = false;
    for c in frac.chars() {
        let Some(d) = c.to_digit(10) else { return 0 };
        if digits < SCALE {
            f = f * 10 + d as i128;
            digits += 1;
        } else if digits == SCALE {
            round_up = d >= 5;
            digits += 1;
        }
    }
    while digits < SCALE {
        f *= 10;
        digits += 1;
    }
    let mut total = v * 10i128.pow(SCALE) + f + if round_up { 1 } else { 0 };
    if neg {
        total = -total;
    }
    total
}

/// A JSON number (or numeric string) as scaled units.
pub fn of(v: &Value) -> i128 {
    match v {
        Value::Number(n) => parse(&n.to_string()),
        Value::String(s) => parse(s),
        _ => 0,
    }
}

fn group(int: u128) -> String {
    let s = int.to_string();
    let mut out = String::with_capacity(s.len() + s.len() / 3);
    for (i, ch) in s.chars().enumerate() {
        if i > 0 && (s.len() - i) % 3 == 0 {
            out.push(',');
        }
        out.push(ch);
    }
    out
}

/// Round to `dec` places (half away from zero) and format with thousands separators.
pub fn fmt(v: i128, dec: u32) -> String {
    let dec = dec.min(SCALE);
    let step = 10i128.pow(SCALE - dec);
    let neg = v < 0;
    let a = v.unsigned_abs() as i128;
    let rounded = (a + step / 2) / step;
    let unit = 10i128.pow(dec);
    let int = (rounded / unit) as u128;
    let frac = rounded % unit;
    let mut s = String::new();
    if neg && rounded != 0 {
        s.push('-');
    }
    s.push_str(&group(int));
    if dec > 0 {
        s.push('.');
        s.push_str(&format!("{:0width$}", frac, width = dec as usize));
    }
    s
}

/// Like fmt, but blank for zero (BC shows empty debit/credit cells).
pub fn fmt_nz(v: i128, dec: u32) -> String {
    if v == 0 { String::new() } else { fmt(v, dec) }
}

/// Unit amounts and quantities: at least `min` places, up to 5, trailing zeros trimmed.
pub fn fmt_flex(v: i128, min: u32) -> String {
    let full = fmt(v, 5);
    let Some((int, frac)) = full.split_once('.') else { return full };
    let mut frac = frac.trim_end_matches('0').to_string();
    while (frac.len() as u32) < min {
        frac.push('0');
    }
    if frac.is_empty() { int.to_string() } else { format!("{}.{}", int, frac) }
}
