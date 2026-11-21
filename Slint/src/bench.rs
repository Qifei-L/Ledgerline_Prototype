// Scripted runs, both quit at the end:
// --bench          timings to metrics.log;
// --shots <dir>    one PNG per page of the env var SHOTS: "name|page|k=v,k=v;name2|page2|..." (run with --size 1440x900
//                  and SLINT_SCALE_FACTOR=1 for 1:1 pixels). Keys starting with @ are steps after the page loaded, not
//                  page parameters: @tab=vend (a tabs-of-tables tab), @sel=0+2+3 (Ctrl-select rows), @more=1 (open the
//                  title row's last dropdown, e.g. 「更多 ▾」), @act=key (run that action);
//                  they run in that order.

use std::collections::BTreeMap;
use std::rc::Rc;
use std::time::Duration;

use slint::{ComponentHandle, Model, Timer};

use crate::{log_line, snap, view, AppWindow, PageState, Tip};

type Step = (u64, Box<dyn Fn(&AppWindow)>);

fn run_steps(ui: &AppWindow, steps: Vec<Step>) {
    fn run(w: slint::Weak<AppWindow>, steps: Rc<Vec<Step>>, i: usize) {
        let Some((delay, _)) = steps.get(i) else { return };
        Timer::single_shot(Duration::from_millis(*delay), move || {
            if let Some(ui) = w.upgrade() {
                (steps[i].1)(&ui);
            }
            run(w, steps, i + 1);
        });
    }
    run(ui.as_weak(), Rc::new(steps), 0);
}

fn p(pairs: &[(&str, &str)]) -> BTreeMap<String, String> {
    pairs.iter().map(|(k, v)| (k.to_string(), v.to_string())).collect()
}

fn quit() -> Box<dyn Fn(&AppWindow)> {
    Box::new(|_| {
        let _ = slint::quit_event_loop();
    })
}

pub fn bench(ui: &AppWindow) {
    let mut steps: Vec<Step> = Vec::new();
    let mut add = |delay: u64, f: Box<dyn Fn(&AppWindow)>| steps.push((delay, f));
    add(1500, Box::new(|_| view::open("gl.chart", p(&[]))));
    add(1500, Box::new(|_| view::open("gl.entries", p(&[]))));
    add(1500, Box::new(|ui| {
        let n = ui.global::<PageState>().get_rows().row_count();
        log_line(&format!("bench: gl entries rows={}", n));
        ui.global::<PageState>().set_scroll_y(-(n as f32 * 26.0 / 2.0));
    }));
    // Back restores the list: same rows, same scroll position.
    add(800, Box::new(|ui| {
        log_line(&format!("bench: gl entries scroll before card = {:.0}", ui.global::<PageState>().get_scroll_y()));
        view::open("doc.trade", p(&[("no", "SI-001")]));
    }));
    add(1500, Box::new(|_| view::back()));
    add(1500, Box::new(|ui| log_line(&format!("bench: gl entries scroll after back = {:.0}", ui.global::<PageState>().get_scroll_y()))));
    // Cut-off text shows in full on hover.
    add(100, Box::new(|_| view::open("ar.entries", p(&[]))));
    add(1500, Box::new(|ui| {
        for x in [300.0, 520.0, 600.0, 700.0] {
            view::hover("page", 6, x, 0.0, 0.0);
            let t = ui.global::<Tip>();
            log_line(&format!("bench: hover x={} shown={} text={}", x, t.get_shown(), t.get_text()));
        }
        view::unhover();
    }));
    add(1500, Box::new(|_| view::open("ar.customers", p(&[]))));
    add(1500, Box::new(|_| view::open("ar.customer.card", p(&[("no", "C00010")]))));
    add(1500, Box::new(|_| view::open("doc.trade", p(&[("no", "SI-001")]))));
    add(1500, Box::new(|_| view::open("doc.journal", p(&[("no", "JV-001")]))));
    add(1500, Box::new(|_| view::open("gl.navigate", p(&[("doc", "SI-001")]))));
    add(1500, Box::new(|_| view::open("ar.aging", p(&[]))));
    add(1500, Box::new(|_| view::open("gl.chart", p(&[]))));
    add(1500, Box::new(|_| view::back()));
    add(1500, Box::new(|_| view::back()));
    add(1500, Box::new(|_| log_line("bench: done")));
    add(500, quit());
    run_steps(ui, steps);
}

/// SHOTS: "name|page|k=v,k=v;..." → (name, page, params).
fn shot_list(spec: &str) -> Vec<(String, String, BTreeMap<String, String>)> {
    spec.split(';')
        .filter_map(|item| {
            let mut parts = item.trim().splitn(3, '|');
            let (name, page) = (parts.next()?.trim(), parts.next()?.trim());
            let params = parts.next().unwrap_or("").split(',').filter_map(|kv| kv.split_once('=')).map(|(k, v)| (k.trim().to_string(), v.trim().to_string())).collect();
            (!name.is_empty() && !page.is_empty()).then(|| (name.to_string(), page.to_string(), params))
        })
        .collect()
}

pub fn shots(ui: &AppWindow, dir: String) {
    let list = shot_list(&std::env::var("SHOTS").unwrap_or_default());
    if list.is_empty() {
        log_line("shots: SHOTS is empty (\"name|page|k=v,k=v;...\")");
    }
    let dir = Rc::new(dir);
    let mut steps: Vec<Step> = vec![(2500, Box::new(|_| {}))];
    for (name, page, mut params) in list {
        let mut script: Vec<(String, String)> = params.iter().filter(|(k, _)| k.starts_with('@')).map(|(k, v)| (k.clone(), v.clone())).collect();
        script.sort_by_key(|(k, _)| ["@tab", "@sel", "@more", "@act"].iter().position(|x| x == k).unwrap_or(9));
        params.retain(|k, _| !k.starts_with('@'));
        steps.push((100, Box::new(move |_| view::open(&page, params.clone()))));
        if !script.is_empty() {
            steps.push((1800, Box::new(move |_| {
                for (k, v) in &script {
                    match k.as_str() {
                        "@tab" => view::script_tab(v),
                        "@sel" => view::script_select(&v.split('+').filter_map(|x| x.trim().parse().ok()).collect::<Vec<usize>>()),
                        "@more" => view::script_more(),
                        "@act" => view::script_action(v),
                        _ => log_line(&format!("shots: unknown step {}", k)),
                    }
                }
            })));
        }
        let d = dir.clone();
        steps.push((1800, Box::new(move |ui| {
            let path = format!("{}/{}.png", d, name);
            if let Err(e) = snap::save(ui, &path) {
                log_line(&format!("shot {} failed: {}", name, e));
            }
        })));
    }
    steps.push((100, quit()));
    run_steps(ui, steps);
}
