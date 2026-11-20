// Date entry and period presets, shared by every DateField / PeriodSelector.

use chrono::{Datelike, Local, NaiveDate};

pub fn work_date() -> NaiveDate {
    Local::now().date_naive()
}

fn iso(d: NaiveDate) -> String {
    d.format("%Y-%m-%d").to_string()
}

fn ymd(y: i32, m: u32, d: u32) -> Option<NaiveDate> {
    NaiveDate::from_ymd_opt(y, m, d)
}

/// "2026-01-31", "2026/1/31", "20260131", "260131", "0131", "1-31", "31", "t" -> "yyyy-mm-dd".
/// Empty stays empty; unreadable -> "?".
pub fn parse(input: &str, work: NaiveDate) -> String {
    let s = input.trim().to_lowercase();
    if s.is_empty() {
        return String::new();
    }
    if s == "t" || s == "today" || s == "今天" {
        return iso(work);
    }
    let parts: Vec<&str> = s.split(|c| c == '-' || c == '/' || c == '.').collect();
    let num = |p: &str| p.parse::<u32>().ok();
    let d = if parts.len() == 3 {
        match (parts[0].parse::<i32>().ok(), num(parts[1]), num(parts[2])) {
            (Some(y), Some(m), Some(d)) => ymd(if y < 100 { 2000 + y } else { y }, m, d),
            _ => None,
        }
    } else if parts.len() == 2 {
        match (num(parts[0]), num(parts[1])) {
            (Some(m), Some(d)) => ymd(work.year(), m, d),
            _ => None,
        }
    } else if s.chars().all(|c| c.is_ascii_digit()) {
        match s.len() {
            1 | 2 => num(&s).and_then(|d| ymd(work.year(), work.month(), d)),
            4 => ymd(work.year(), num(&s[0..2]).unwrap_or(0), num(&s[2..4]).unwrap_or(0)),
            6 => ymd(2000 + s[0..2].parse::<i32>().unwrap_or(0), num(&s[2..4]).unwrap_or(0), num(&s[4..6]).unwrap_or(0)),
            8 => ymd(s[0..4].parse().unwrap_or(0), num(&s[4..6]).unwrap_or(0), num(&s[6..8]).unwrap_or(0)),
            _ => None,
        }
    } else {
        None
    };
    d.map(iso).unwrap_or_else(|| "?".into())
}

fn month_end(y: i32, m: u32) -> NaiveDate {
    let (ny, nm) = if m == 12 { (y + 1, 1) } else { (y, m + 1) };
    ymd(ny, nm, 1).and_then(|d| d.pred_opt()).unwrap_or(NaiveDate::MIN)
}

/// 0 本月, 1 上月, 2 本季, 3 本年, 4 上年, 5 全部 -> (from, to); 全部 is ("", "").
pub fn preset(i: i32, work: NaiveDate) -> (String, String) {
    let (y, m) = (work.year(), work.month());
    let range = |a: Option<NaiveDate>, b: NaiveDate| (a.map(iso).unwrap_or_default(), iso(b));
    match i {
        0 => range(ymd(y, m, 1), month_end(y, m)),
        1 => {
            let (py, pm) = if m == 1 { (y - 1, 12) } else { (y, m - 1) };
            range(ymd(py, pm, 1), month_end(py, pm))
        }
        2 => {
            let q = (m - 1) / 3 * 3 + 1;
            range(ymd(y, q, 1), month_end(y, q + 2))
        }
        3 => range(ymd(y, 1, 1), month_end(y, 12)),
        4 => range(ymd(y - 1, 1, 1), month_end(y - 1, 12)),
        _ => (String::new(), String::new()),
    }
}
