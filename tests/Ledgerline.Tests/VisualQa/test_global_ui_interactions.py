#!/usr/bin/env python3
"""
Layer 2: Global Real-Browser E2E UI/UX Regression Suite (Python Selenium).

Runs against the live Ledgerline Blazor app at http://127.0.0.2:5188
and reports honest PASS / FAIL ("RED LIGHT") results for every check:
  1. Global Search contrast, dropdown & placeholder clipping (/purchases/bills)
  2. Filter Popover zero-SQL-jargon, solid teal Apply Filters, + Add Rule & Escape close (/purchases/bills)
  3. Shared <SearchSelect> code/name rendering, multi-token search, popover width >= 380px, no-match text
     (/trade/purchases/documents/new AND /trade/sales/documents/new)
  4. DocLines keyboard switching & placeholder-number clearing (/trade/purchases/documents/new)
  5. 3-Viewport Desktop/Laptop Responsive & Centering Check (1280x800, 1440x900, 1920x1080)
     (/trade/purchases/documents/new, /trade/sales/documents/new, /purchases/bills)

Usage:
  python3 tests/Ledgerline.Tests/VisualQa/test_global_ui_interactions.py
"""
import os
import re
import sys
import time
import shutil
from dataclasses import dataclass, field
from typing import Callable, List

from selenium import webdriver
from selenium.webdriver.chrome.options import Options
from selenium.webdriver.chrome.service import Service
from selenium.webdriver.common.by import By
from selenium.webdriver.common.keys import Keys
from selenium.webdriver.support.ui import WebDriverWait
from selenium.webdriver.support import expected_conditions as EC

BASE_URL = os.environ.get("LEDGERLINE_BASE_URL", "http://127.0.0.2:5188").rstrip("/")
LOGIN_EMAIL = os.environ.get("LEDGERLINE_EMAIL", "admin@ledgerline.local")
LOGIN_PASSWORD = os.environ.get("LEDGERLINE_PASSWORD", "admin123")


@dataclass
class CheckResult:
    name: str
    passed: bool
    detail: str
    page: str = ""


results: List[CheckResult] = []


def record(name: str, passed: bool, detail: str, page: str = ""):
    status = "PASS" if passed else "RED LIGHT"
    print(f"[{status}] {name}" + (f" ({page})" if page else "") + f" -> {detail}")
    results.append(CheckResult(name=name, passed=passed, detail=detail, page=page))


def make_driver() -> webdriver.Chrome:
    opts = Options()
    opts.add_argument("--headless=new")
    opts.add_argument("--no-sandbox")
    opts.add_argument("--disable-gpu")
    opts.add_argument("--disable-dev-shm-usage")
    opts.add_argument("--window-size=1440,900")
    chrome_bin = shutil.which("chromium") or shutil.which("google-chrome") or "/usr/bin/chromium"
    opts.binary_location = chrome_bin
    driver_bin = shutil.which("chromedriver") or "/usr/bin/chromedriver"
    service = Service(executable_path=driver_bin)
    return webdriver.Chrome(service=service, options=opts)


def wait_blazor(driver: webdriver.Chrome, timeout: float = 12.0):
    WebDriverWait(driver, timeout).until(
        lambda d: d.execute_script("return document.readyState === 'complete'")
    )
    time.sleep(1.5)


def login(driver: webdriver.Chrome):
    driver.get(f"{BASE_URL}/login")
    wait_blazor(driver)
    # Use direct /ui/login POST via fetch (same pattern as capture_visual_qa.py)
    status = driver.execute_async_script(
        """
        const email = arguments[0], pwd = arguments[1], done = arguments[2];
        const fd = new URLSearchParams();
        fd.append('email', email);
        fd.append('password', pwd);
        fetch('/ui/login', { method: 'POST', body: fd, credentials: 'include' })
            .then(r => done(r.status + ':' + r.url))
            .catch(e => done('ERR:' + e));
        """,
        LOGIN_EMAIL,
        LOGIN_PASSWORD,
    )
    print(f"[INFO] Authenticated via /ui/login -> {status}")
    time.sleep(0.5)


def parse_rgb(color_str: str):
    if not color_str:
        return None
    m = re.search(r"rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)(?:\s*,\s*([\d.]+))?\s*\)", color_str)
    if not m:
        return None
    return int(m.group(1)), int(m.group(2)), int(m.group(3)), float(m.group(4)) if m.group(4) is not None else 1.0


def relative_luminance(r: int, g: int, b: int) -> float:
    def ch(v):
        x = v / 255.0
        return x / 12.92 if x <= 0.03928 else ((x + 0.055) / 1.055) ** 2.4
    return 0.2126 * ch(r) + 0.7152 * ch(g) + 0.0722 * ch(b)


def test_1_global_search(driver: webdriver.Chrome):
    page = "/purchases/bills"
    driver.set_window_size(1440, 900)
    driver.get(f"{BASE_URL}{page}")
    wait_blazor(driver)

    try:
        inp = WebDriverWait(driver, 10).until(
            EC.presence_of_element_located((By.CSS_SELECTOR, "#ll-global-search"))
        )
    except Exception as e:
        record("1. Global Search present", False, f"#ll-global-search not found: {e}", page)
        return

    # Check placeholder clipping against Ctrl K badge
    clip_info = driver.execute_script(
        """
        const inp = document.getElementById('ll-global-search');
        const kbd = document.querySelector('.ll-w1-kbd');
        const box = inp ? inp.closest('.ll-w1-search') : null;
        if (!inp || !kbd || !box) return { ok: false, reason: 'missing element(s)' };
        const inpR = inp.getBoundingClientRect();
        const kbdR = kbd.getBoundingClientRect();
        const boxR = box.getBoundingClientRect();
        const ph = inp.getAttribute('placeholder') || '';
        const ctx = document.createElement('canvas').getContext('2d');
        const cs = getComputedStyle(inp);
        ctx.font = cs.fontWeight + ' ' + cs.fontSize + ' ' + cs.fontFamily;
        const textW = ctx.measureText(ph).width;
        const availW = inpR.width - parseFloat(cs.paddingLeft || 0) - parseFloat(cs.paddingRight || 0);
        const overlapsKbd = inpR.right > kbdR.left + 1;
        return {
            ok: (textW <= availW + 2) && !overlapsKbd,
            placeholder: ph,
            textW: Math.round(textW),
            availW: Math.round(availW),
            boxW: Math.round(boxR.width),
            overlapsKbd: overlapsKbd
        };
        """
    )
    record(
        "1a. Global Search placeholder fits without clipping Ctrl K",
        bool(clip_info.get("ok")),
        f"placeholder='{clip_info.get('placeholder')}' textW={clip_info.get('textW')}px availW={clip_info.get('availW')}px boxW={clip_info.get('boxW')}px overlapsKbd={clip_info.get('overlapsKbd')}",
        page,
    )

    inp.click()
    inp.send_keys("pur")
    time.sleep(0.8)

    hit_info = driver.execute_script(
        """
        const pop = document.querySelector('.ll-w1-search-pop');
        if (!pop) return { open: false };
        const titles = Array.from(pop.querySelectorAll('.ll-w1-hit-title'));
        const nonSel = titles.find(el => !el.closest('.sel')) || titles[0];
        if (!nonSel) return { open: true, count: 0 };
        const cs = getComputedStyle(nonSel);
        const popCs = getComputedStyle(pop);
        return {
            open: true,
            count: titles.length,
            sampleText: nonSel.innerText.trim(),
            titleColor: cs.color,
            popBg: popCs.backgroundColor,
            popColor: popCs.color
        };
        """
    )
    if not hit_info.get("open"):
        record("1b. Global Search dropdown opens on typing 'pur'", False, "Dropdown .ll-w1-search-pop did not open", page)
        return
    if hit_info.get("count", 0) == 0:
        record("1b. Global Search dropdown has hits for 'pur'", False, "0 .ll-w1-hit-title elements rendered", page)
        return

    rgb = parse_rgb(hit_info.get("titleColor", ""))
    lum = relative_luminance(rgb[0], rgb[1], rgb[2]) if rgb else 1.0
    record(
        "1b. Global Search hit title dark text contrast (lum < 0.4)",
        rgb is not None and lum < 0.4,
        f"hits={hit_info['count']} sample='{hit_info.get('sampleText')}' color={hit_info.get('titleColor')} lum={lum:.3f} popBg={hit_info.get('popBg')}",
        page,
    )
    inp.send_keys(Keys.ESCAPE)


def test_2_filter_popover(driver: webdriver.Chrome):
    page = "/purchases/bills"
    driver.set_window_size(1440, 900)
    driver.get(f"{BASE_URL}{page}")
    wait_blazor(driver)

    # Open filter button
    opened = driver.execute_script(
        """
        const btn = Array.from(document.querySelectorAll('.ll-sqlf-anchor button.ll-cmd-btn, .ll-filter-anchor button.ll-cmd-btn'))
            .find(b => /filter/i.test(b.innerText || ''));
        if (!btn) return false;
        btn.click();
        return true;
        """
    )
    if not opened:
        record("2. Filter Popover button found", False, "No Filter button found in toolbar", page)
        return

    time.sleep(0.7)
    info = driver.execute_script(
        """
        const pop = document.querySelector('.ll-sql-filter-pop.mud-popover-open, .ll-filter-pop.mud-popover-open');
        if (!pop) return { open: false };
        const txt = (pop.innerText || '').trim();
        const applyBtn = pop.querySelector('.ll-sqlf-btn-apply');
        const applyCs = applyBtn ? getComputedStyle(applyBtn) : null;
        const rulesBefore = pop.querySelectorAll('.ll-sqlf-rule-row').length;
        return {
            open: true,
            text: txt,
            rulesBefore: rulesBefore,
            hasApply: !!applyBtn,
            applyBg: applyCs ? applyCs.backgroundColor : null,
            applyColor: applyCs ? applyCs.color : null,
        };
        """
    )
    if not info.get("open"):
        record("2a. Filter Popover opens", False, "Popover did not open after clicking Filter button", page)
        return

    txt = info.get("text", "")
    forbidden_hits = []
    for pat in [r"\bSQL\b", r"\bWHERE\b", r"PostgreSQL", r"SERVER PIVOT"]:
        if re.search(pat, txt, re.IGNORECASE):
            forbidden_hits.append(pat)
    record(
        "2a. Filter Popover zero SQL jargon in visible text",
        len(forbidden_hits) == 0,
        f"forbidden_hits={forbidden_hits}" if forbidden_hits else "clean user-friendly copy",
        page,
    )

    apply_bg = info.get("applyBg") or ""
    rgb = parse_rgb(apply_bg)
    # Solid teal #00858A = rgb(0, 133, 138)
    is_solid_teal = rgb is not None and rgb[0] <= 25 and 105 <= rgb[1] <= 165 and 110 <= rgb[2] <= 170 and rgb[3] >= 0.9
    record(
        "2b. Filter Popover 'Apply Filters' solid teal background",
        bool(info.get("hasApply")) and is_solid_teal,
        f"hasApply={info.get('hasApply')} bg={apply_bg} color={info.get('applyColor')}",
        page,
    )

    # Click + Add Rule
    rules_before = info.get("rulesBefore", 0)
    added = driver.execute_script(
        """
        const add = Array.from(document.querySelectorAll('.ll-sqlf-add'))[0];
        if (!add) return false;
        add.click();
        return true;
        """
    )
    time.sleep(0.4)
    rules_after = driver.execute_script("return document.querySelectorAll('.ll-sqlf-rule-row').length;")
    record(
        "2c. Filter Popover '+ Add Rule' adds a condition row",
        bool(added) and rules_after == rules_before + 1,
        f"before={rules_before} after={rules_after}",
        page,
    )

    # Press Escape to close
    driver.execute_script(
        """
        const box = document.querySelector('.ll-sqlf-box, .ll-filter-box');
        if (box) { box.focus(); box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })); }
        """
    )
    time.sleep(0.4)
    still_open = driver.execute_script(
        "return !!document.querySelector('.ll-sql-filter-pop.mud-popover-open, .ll-filter-pop.mud-popover-open');"
    )
    record("2d. Filter Popover closes on Escape", not still_open, f"still_open={still_open}", page)


def test_3_search_select(driver: webdriver.Chrome, page: str):
    driver.set_window_size(1440, 900)
    driver.get(f"{BASE_URL}{page}")
    wait_blazor(driver)

    has_ss = driver.execute_script("return document.querySelectorAll('.ll-ss').length;")
    has_ss_inline = driver.execute_script("return document.querySelectorAll('.ll-ss-inline').length;")
    if has_ss == 0:
        record(
            "3. Shared <SearchSelect> present",
            False,
            f"0 .ll-ss pickers found (page still uses raw <MudSelect> instead of <SearchSelect>?)",
            page,
        )
        return

    # Open first header or inline picker
    inp = driver.find_element(By.CSS_SELECTOR, ".ll-ss input")
    inp.click()
    time.sleep(0.7)

    pop_info = driver.execute_script(
        """
        const pop = Array.from(document.querySelectorAll('.ll-ss-pop.mud-popover-open'))
            .find(p => p.getBoundingClientRect().width > 0);
        if (!pop) return { open: false };
        const rect = pop.getBoundingClientRect();
        return {
            open: true,
            width: Math.round(rect.width),
            hasCode: pop.querySelectorAll('.ll-ss-code').length,
            hasName: pop.querySelectorAll('.ll-ss-name').length,
            items: pop.querySelectorAll('.ll-ss-opt').length
        };
        """
    )
    record(
        "3a. <SearchSelect> renders .ll-ss-code + .ll-ss-name",
        bool(pop_info.get("open")) and pop_info.get("hasCode", 0) > 0 and pop_info.get("hasName", 0) > 0,
        f"open={pop_info.get('open')} width={pop_info.get('width')}px items={pop_info.get('items')} codes={pop_info.get('hasCode')} names={pop_info.get('hasName')}",
        page,
    )

    # Test no-match message
    inp.send_keys(Keys.CONTROL, "a")
    inp.send_keys("zzzxxyy_no_match_999")
    time.sleep(0.6)
    no_match_text = driver.execute_script(
        """
        const pop = Array.from(document.querySelectorAll('.ll-ss-pop.mud-popover-open'))
            .find(p => p.getBoundingClientRect().width > 0);
        return pop ? (pop.innerText || '').trim() : '';
        """
    )
    record(
        "3b. <SearchSelect> shows 'No matching results' on empty search",
        "No matching results" in no_match_text,
        f"text='{no_match_text[:80]}'",
        page,
    )
    inp.send_keys(Keys.ESCAPE)
    time.sleep(0.3)

    # Click first row in DocLines (if present) so RowEditingTemplate renders inline SearchSelect
    activated = driver.execute_script(
        """
        const tr = document.querySelector('.ll-line-table tbody tr');
        if (tr) tr.click();
        return !!tr;
        """
    )
    if activated:
        time.sleep(0.8)
    has_ss_inline = driver.execute_script("return document.querySelectorAll('.ll-ss-inline').length;")

    # If page has an inline DocLines SearchSelect, check width >= 380px and multi-token search
    if has_ss_inline > 0:
        inline_inputs = driver.find_elements(By.CSS_SELECTOR, ".ll-doclines-wrap .ll-ss-inline input")
        if not inline_inputs:
            record("3c. Inline <SearchSelect> in DocLines activates", False, f"activated={activated} but 0 .ll-ss-inline inputs found", page)
            return
        in_inp = inline_inputs[0]
        in_inp.click()
        time.sleep(0.6)
        in_pop = driver.execute_script(
            """
            const pop = Array.from(document.querySelectorAll('.ll-ss-pop-wide.mud-popover-open, .ll-ss-pop.mud-popover-open'))
                .find(p => p.getBoundingClientRect().width > 0);
            if (!pop) return { open: false, width: 0, sampleText: '' };
            const r = pop.getBoundingClientRect();
            const firstOpt = pop.querySelector('.ll-ss-opt');
            return {
                open: true,
                width: Math.round(r.width),
                isWideClass: pop.classList.contains('ll-ss-pop-wide'),
                sampleText: firstOpt ? (firstOpt.innerText || '').replace(/\\s+/g, ' ').trim() : ''
            };
            """
        )
        record(
            "3c. Inline <SearchSelect> popover width >= 380px",
            bool(in_pop.get("open")) and in_pop.get("width", 0) >= 380,
            f"open={in_pop.get('open')} width={in_pop.get('width')}px hasWideClass={in_pop.get('isWideClass')} sample='{in_pop.get('sampleText', '')[:60]}'",
            page,
        )

        # Multi-token search: try "hilux 2026" or "toy 2026" or derive 2 tokens from sampleText
        in_inp.send_keys(Keys.CONTROL, "a")
        in_inp.send_keys("toy 2026")
        time.sleep(0.5)
        mt_count = driver.execute_script(
            """
            const pop = Array.from(document.querySelectorAll('.ll-ss-pop.mud-popover-open'))
                .find(p => p.getBoundingClientRect().width > 0);
            return pop ? pop.querySelectorAll('.ll-ss-opt').length : 0;
            """
        )
        record(
            "3d. Inline <SearchSelect> multi-token search ('toy 2026')",
            mt_count > 0,
            f"matches={mt_count} (if 0, verify seed data contains Hilux/Toyota 2026)",
            page,
        )
        in_inp.send_keys(Keys.ESCAPE)
    else:
        record(
            "3c. Inline <SearchSelect> in DocLines present",
            False,
            "0 .ll-ss-inline pickers found on this page",
            page,
        )


def test_4_doclines_keyboard_and_placeholder(driver: webdriver.Chrome):
    page = "/trade/purchases/documents/new"
    driver.set_window_size(1440, 900)
    driver.get(f"{BASE_URL}{page}")
    wait_blazor(driver)

    activated = driver.execute_script(
        """
        const tr = document.querySelector('.ll-line-table tbody tr');
        if (tr) tr.click();
        return !!tr;
        """
    )
    if not activated:
        record("4. DocLines table present", False, "No .ll-line-table tbody tr found", page)
        return
    time.sleep(0.8)

    # Qty placeholder-number clearing test (default "1")
    qty_res = driver.execute_script(
        """
        const inp = document.querySelector('.ll-qty-field input');
        if (!inp) return { found: false };
        const beforeVal = inp.value;
        inp.focus();
        const focusedVal = inp.value;
        const focusedPh = inp.placeholder;
        inp.blur();
        const afterVal = inp.value;
        return { found: true, beforeVal, focusedVal, focusedPh, afterVal };
        """
    )
    if not qty_res.get("found"):
        record("4a. DocLines Qty clears '1' on focus & restores on blur", False, ".ll-qty-field input not found", page)
    else:
        ok = (
            qty_res["focusedVal"] == ""
            and qty_res["focusedPh"] in ("1", "1.00")
            and qty_res["afterVal"] == qty_res["beforeVal"]
        )
        record("4a. DocLines Qty clears '1' on focus & restores on blur", ok, str(qty_res), page)

    # Unit Cost placeholder-number clearing test (default "0" or "0.00")
    cost_res = driver.execute_script(
        """
        const tds = Array.from(document.querySelectorAll('.ll-line-table tbody tr:first-child td.ll-dt-num'));
        const costInp = tds.map(td => td.querySelector('input')).find(i => i && !i.closest('.ll-qty-field'));
        if (!costInp) return { found: false };
        const beforeVal = costInp.value;
        costInp.focus();
        const focusedVal = costInp.value;
        const focusedPh = costInp.placeholder;
        costInp.blur();
        const afterVal = costInp.value;
        return { found: true, beforeVal, focusedVal, focusedPh, afterVal };
        """
    )
    if not cost_res.get("found"):
        record("4b. DocLines Unit Cost clears '0' on focus & restores on blur", False, "Unit Cost input not found", page)
    else:
        ok = (
            cost_res["focusedVal"] == ""
            and cost_res["focusedPh"] in ("0", "0.0", "0.00")
            and cost_res["afterVal"] == cost_res["beforeVal"]
        )
        record("4b. DocLines Unit Cost clears '0' on focus & restores on blur", ok, str(cost_res), page)

    # Enter key stepping moves focus to a different control inside DocLines
    step_res = driver.execute_script(
        """
        const inp = document.querySelector('.ll-qty-field input');
        if (!inp) return { ok: false, reason: 'no qty input' };
        inp.focus();
        const before = document.activeElement;
        before.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
        const after = document.activeElement;
        return {
            ok: before !== after && !!after.closest('.ll-doclines-wrap'),
            beforeTag: before.tagName,
            afterTag: after ? after.tagName : null,
            afterInsideDocLines: !!(after && after.closest('.ll-doclines-wrap'))
        };
        """
    )
    record("4c. DocLines Enter key steps to next control", bool(step_res.get("ok")), str(step_res), page)


def test_5_responsive_viewports(driver: webdriver.Chrome):
    pages = [
        "/trade/purchases/documents/new",
        "/trade/sales/documents/new",
        "/purchases/bills",
    ]
    viewports = [(1280, 800), (1440, 900), (1920, 1080)]

    for page in pages:
        for w, h in viewports:
            driver.set_window_size(w, h)
            driver.get(f"{BASE_URL}{page}")
            wait_blazor(driver)

            tel = driver.execute_script(
                """
                const doc = document.documentElement;
                const overflowX = doc.scrollWidth > doc.clientWidth + 1;
                const sheet = document.querySelector('.ll-w1-sheet');
                const hasDocLines = !!document.querySelector('.ll-doclines-wrap');
                let sheetW = null, sheetLeft = null, sheetRightGap = null;
                if (sheet) {
                    const r = sheet.getBoundingClientRect();
                    sheetW = Math.round(r.width);
                    sheetLeft = Math.round(r.left);
                    sheetRightGap = Math.round(window.innerWidth - r.right);
                }
                const rows = Array.from(document.querySelectorAll('.ll-line-table tbody tr'));
                const rowHeights = rows.map(tr => Math.round(tr.getBoundingClientRect().height));
                const maxDiff = rowHeights.length >= 2 ? (Math.max(...rowHeights) - Math.min(...rowHeights)) : 0;
                return {
                    scrollW: doc.scrollWidth,
                    clientW: doc.clientWidth,
                    overflowX,
                    hasDocLines,
                    sheetW,
                    sheetLeft,
                    sheetRightGap,
                    rowHeights,
                    maxDiff
                };
                """
            )
            ok_overflow = not tel["overflowX"]
            ok_rows = tel["maxDiff"] <= 8
            ok_1920 = True
            extra = ""
            if w == 1920 and tel["hasDocLines"] and tel["sheetW"] is not None:
                centered = abs(tel["sheetLeft"] - tel["sheetRightGap"]) <= 20
                ok_1920 = (tel["sheetW"] == 1620) and centered
                extra = f" sheetW={tel['sheetW']} left={tel['sheetLeft']} rightGap={tel['sheetRightGap']} centered={centered}"
            elif tel["sheetW"] is not None:
                extra = f" sheetW={tel['sheetW']} left={tel['sheetLeft']} rightGap={tel['sheetRightGap']}"

            passed = ok_overflow and ok_rows and ok_1920
            record(
                f"5. Responsive {w}x{h}",
                passed,
                f"overflowX={tel['overflowX']} ({tel['scrollW']}/{tel['clientW']}) hasDocLines={tel['hasDocLines']} rowH={tel['rowHeights']}{extra}",
                page,
            )


def main():
    driver = make_driver()
    try:
        login(driver)
        test_1_global_search(driver)
        test_2_filter_popover(driver)
        test_3_search_select(driver, "/trade/purchases/documents/new")
        test_3_search_select(driver, "/trade/sales/documents/new")
        test_4_doclines_keyboard_and_placeholder(driver)
        test_5_responsive_viewports(driver)
    finally:
        driver.quit()

    passed_cnt = sum(1 for r in results if r.passed)
    failed_cnt = sum(1 for r in results if not r.passed)
    print("\n" + "=" * 72)
    print(f"SUMMARY: {passed_cnt} PASSED, {failed_cnt} RED LIGHT(S) (Total: {len(results)})")
    print("=" * 72)
    if failed_cnt > 0:
        print("RED LIGHTS:")
        for r in results:
            if not r.passed:
                print(f"  - [{r.page}] {r.name}: {r.detail}")
    sys.exit(0 if failed_cnt == 0 else 1)


if __name__ == "__main__":
    main()
