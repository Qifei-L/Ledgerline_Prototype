// The desktop's current user. The prototype has no login: the top bar offers the open company's users
// (GET /api/ui/data/users → rows { userId, label }), the choice is kept per company in ui-prefs.json ("users": { company: userId }),
// and every write and run sends it as params.user; page templates read it as `{@user}`. Nothing here knows what the server
// does with it (approvals, today).

use std::cell::RefCell;

use serde_json::Value;
use slint::{ComponentHandle, ModelRc, VecModel};

use crate::{http, AppWindow, Shell, UserEntry};

thread_local! {
    static USER: RefCell<String> = const { RefCell::new(String::new()) };
}

/// The current user's id ("" = none chosen, or the company has no users).
pub(crate) fn current() -> String {
    USER.with(|u| u.borrow().clone())
}

fn saved(company: &str) -> String {
    crate::view::read_prefs().get("users").and_then(|m| m.get(company)).and_then(|v| v.as_str()).unwrap_or_default().to_string()
}

fn save(company: &str, id: &str) {
    crate::view::write_prefs(|root| {
        if !root.get("users").map(|u| u.is_object()).unwrap_or(false) {
            root["users"] = Value::Object(Default::default());
        }
        root["users"][company] = Value::String(id.to_string());
    });
}

fn show(ui: &AppWindow, id: &str) {
    let sh = ui.global::<Shell>();
    let name = (0..slint::Model::row_count(&sh.get_users()))
        .filter_map(|i| slint::Model::row_data(&sh.get_users(), i))
        .find(|u| u.id.as_str() == id)
        .map(|u| u.name.to_string());
    sh.set_user_id(id.into());
    sh.set_user_name(name.unwrap_or_else(|| "选择用户".into()).into());
}

/// After the company is known: its users, and the one chosen last time for it.
pub(crate) fn load(company: String) {
    let base = crate::api();
    crate::run_bg(
        move || http::get(&base, "/api/ui/data/users"),
        move |res| {
            let Some(ui) = crate::win() else { return };
            let rows = res.ok().and_then(|r| r.json.get("rows").and_then(|x| x.as_array()).cloned()).unwrap_or_default();
            let users: Vec<UserEntry> = rows
                .iter()
                .map(|r| {
                    let t = |k: &str| r.get(k).and_then(|x| x.as_str()).unwrap_or_default().to_string();
                    UserEntry { id: t("userId").into(), name: t("label").into() }
                })
                .collect();
            let pick = saved(&company);
            let pick = if users.iter().any(|u| u.id.as_str() == pick) { pick } else { String::new() };
            ui.global::<Shell>().set_users(ModelRc::new(VecModel::from(users)));
            let before = USER.with(|u| std::mem::replace(&mut *u.borrow_mut(), pick.clone()));
            show(&ui, &pick);
            // Another company (or the first load) may mean another user: the page shown may depend on it.
            if before != pick {
                crate::view::refresh();
            }
        },
    );
}

/// The user picked in the top bar: remember it and show the page again (its data and buttons may depend on who looks).
pub(crate) fn pick(id: String) {
    let Some(ui) = crate::win() else { return };
    let company = ui.global::<Shell>().get_company_code().to_string();
    USER.with(|u| *u.borrow_mut() = id.clone());
    save(&company, &id);
    show(&ui, &id);
    crate::status(format!("当前用户：{}", ui.global::<Shell>().get_user_name()), false);
    crate::view::refresh();
}
