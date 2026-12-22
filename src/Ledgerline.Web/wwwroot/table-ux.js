// Lightweight ERP table viewing & reading ergonomics (zero dependencies, zero server round-trips)
(() => {
    let toastEl = null;
    let toastTimer = null;
    const zhUi = () => (document.documentElement.lang || "").toLowerCase().startsWith("zh");

    function showToast(text) {
        if (!toastEl) {
            toastEl = document.createElement('div');
            toastEl.className = 'll-copy-toast';
            document.body.appendChild(toastEl);
        }
        toastEl.textContent = text;
        toastEl.classList.add('show');
        clearTimeout(toastTimer);
        toastTimer = setTimeout(() => toastEl.classList.remove('show'), 1200);
    }

    // 1. Universal UTF-8 BOM CSV downloader (Excel-friendly for Chinese)
    window.llDownloadCsv = (filename, csvText) => {
        const blob = new Blob(['\uFEFF' + csvText], { type: 'text/csv;charset=utf-8;' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = filename;
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        URL.revokeObjectURL(url);
        showToast((zhUi() ? '\u5DF2\u5BFC\u51FA ' : 'Exported ') + filename);
    };

    // 1b. Attachment download / open: bytes come from the server as a stream reference (DocAttachments).
    window.llDownloadFile = async (filename, contentType, streamRef, open) => {
        const buf = await streamRef.arrayBuffer();
        const url = URL.createObjectURL(new Blob([buf], { type: contentType || 'application/octet-stream' }));
        if (open && window.open(url, '_blank')) {
            setTimeout(() => URL.revokeObjectURL(url), 60000);
            return;
        }
        const a = document.createElement('a');
        a.href = url;
        a.download = filename;
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        setTimeout(() => URL.revokeObjectURL(url), 10000);
    };

    // 2. Click-to-highlight reading guide on report & COA tables (ignores links/buttons/inputs)
    document.addEventListener('click', (e) => {
        if (e.target.closest('a, button, input, select, textarea, .mud-checkbox, .mud-switch')) return;
        const tr = e.target.closest('.ll-rep-table tbody tr, .ll-coa-table tbody tr');
        if (!tr || tr.classList.contains('sec-title')) return;
        const table = tr.closest('table');
        const wasFocused = tr.classList.contains('ll-row-focus');
        table.querySelectorAll('tbody tr.ll-row-focus').forEach(r => r.classList.remove('ll-row-focus'));
        if (!wasFocused) tr.classList.add('ll-row-focus');
    });

    // 3. Double-click numeric/code cells (or Shift+Click any cell) to copy exact value
    document.addEventListener('dblclick', (e) => {
        const cell = e.target.closest('td.ll-dt-num, td.ll-rep-num, td.ll-amt, td.ll-num, td.ll-rep-code, .ll-dt-clip');
        if (!cell) return;
        const text = (cell.textContent || '').trim();
        if (!text || text === '—' || text === '-') return;
        if (navigator.clipboard && navigator.clipboard.writeText) {
            navigator.clipboard.writeText(text).then(() => showToast((zhUi() ? '\u5DF2\u590D\u5236\uFF1A' : 'Copied: ') + (text.length > 24 ? text.slice(0, 24) + '…' : text))).catch(() => {});
        }
    });

    // 4. Keyboard Up/Down stepping on highlighted report/COA rows, Escape to clear
    document.addEventListener('keydown', (e) => {
        if (e.target.closest('input, textarea, select, [contenteditable]')) return;
        const active = document.querySelector('tbody tr.ll-row-focus');
        if (!active) return;
        if (e.key === 'Escape') {
            active.classList.remove('ll-row-focus');
            return;
        }
        if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
        const rows = Array.from(active.closest('tbody').querySelectorAll('tr:not(.sec-title)'));
        const idx = rows.indexOf(active);
        const next = rows[e.key === 'ArrowDown' ? idx + 1 : idx - 1];
        if (!next) return;
        e.preventDefault();
        active.classList.remove('ll-row-focus');
        next.classList.add('ll-row-focus');
        next.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
    });

    // 5. Horizontal scroll edge shadow hints for wide tables
    function syncScrollShadows(el) {
        const canLeft = el.scrollLeft > 4;
        const canRight = el.scrollLeft + el.clientWidth < el.scrollWidth - 4;
        el.classList.toggle('ll-scroll-l', canLeft);
        el.classList.toggle('ll-scroll-r', canRight);
    }

    document.addEventListener('scroll', (e) => {
        const el = e.target;
        if (el && el.classList && (el.classList.contains('mud-table-container') || el.classList.contains('ll-coa-wrap'))) {
            syncScrollShadows(el);
        }
    }, true);

    // 6. Document Lines (.ll-line-table) Keyboard Switching & Placeholder-Number Clearing UX
    function isPopoverOpen(el) {
        if (el && !el.closest('.mud-select, .mud-autocomplete, .mud-picker')) return false;
        const pops = document.querySelectorAll('.mud-popover-open');
        for (const p of pops) {
            const r = p.getBoundingClientRect();
            if (r.width > 0 && r.height > 0 && p.querySelector('.mud-list-item, .mud-picker')) return true;
        }
        return false;
    }

    function isVisibleFocusable(el) {
        if (!el || el.disabled || el.getAttribute('aria-disabled') === 'true') return false;
        if (el.getAttribute('tabindex') === '-1') return false;
        if (el.type === 'hidden') return false;
        if (el.closest('.mud-input-adornment')) return false;
        if (el.closest('.ll-lc-del')) return false;
        const r = el.getBoundingClientRect();
        return r.width > 0 && r.height > 0;
    }

    function getRowControls(tr) {
        if (!tr) return [];
        const raw = Array.from(tr.querySelectorAll('input, textarea, select, button, [tabindex="0"]'));
        return raw.filter(isVisibleFocusable);
    }

    function findControlInTd(td) {
        if (!td) return null;
        const raw = Array.from(td.querySelectorAll('input, textarea, select, button, [tabindex="0"]'));
        return raw.find(isVisibleFocusable) || null;
    }

    function getCellPosition(el) {
        const td = el && el.closest ? el.closest('td') : null;
        const tr = td ? td.closest('tr') : null;
        const tbody = tr ? tr.closest('tbody') : null;
        if (!td || !tr || !tbody) return null;
        const rows = Array.from(tbody.children).filter(n => n.tagName === 'TR');
        const cells = Array.from(tr.children).filter(n => n.tagName === 'TD');
        return { row: rows.indexOf(tr), col: cells.indexOf(td) };
    }

    function focusRowCell(wrap, rowIdx, colIdx, pickLast) {
        if (!wrap) return;
        let attempts = 0;
        const maxAttempts = 18;

        function tryFocus() {
            const tbody = wrap.querySelector('.ll-line-table tbody');
            if (!tbody) return;
            const rows = Array.from(tbody.children).filter(n => n.tagName === 'TR');
            if (rowIdx < 0 || rowIdx >= rows.length) return;
            const tr = rows[rowIdx];
            const controls = getRowControls(tr);

            if (controls.length === 0) {
                if (attempts === 0) tr.click();
                if (++attempts < maxAttempts) setTimeout(tryFocus, 25);
                return;
            }

            let target = null;
            if (pickLast) {
                target = controls[controls.length - 1];
            } else if (typeof colIdx === 'number' && colIdx >= 0) {
                const tds = Array.from(tr.children).filter(n => n.tagName === 'TD');
                target = findControlInTd(tds[colIdx]);
                if (!target) {
                    for (let i = colIdx + 1; i < tds.length && !target; i++) target = findControlInTd(tds[i]);
                }
                if (!target) target = controls[0];
            } else {
                target = controls[0];
            }

            if (target) {
                target.scrollIntoView({ block: 'nearest', inline: 'nearest' });
                target.focus();
            }
        }

        requestAnimationFrame(tryFocus);
    }

    window.llDocLinesFocusCell = (wrap, rowIdx, colIdx, pickLast) => {
        focusRowCell(wrap, rowIdx, colIdx, !!pickLast);
    };

    window.llDocLinesRestoreFocus = (wrap) => {
        if (!wrap || !wrap.__llLastCell) return;
        const { row, col } = wrap.__llLastCell;
        focusRowCell(wrap, row, col, false);
    };

    function isZeroPlaceholder(val) {
        return val === '0' || val === '0.0' || val === '0.00' || /^0+\.0+$/.test(val);
    }

    function isNumericLineInput(el) {
        if (!el || el.tagName !== 'INPUT') return false;
        return el.type === 'number' || el.inputMode === 'decimal' || !!el.closest('td.ll-dt-num') || !!el.closest('.ll-clear-default');
    }

    // Focusin: track last focused cell, clear placeholder numbers, or select text cleanly
    document.addEventListener('focusin', (e) => {
        const el = e.target;
        if (!el || !el.closest) return;
        const wrap = el.closest('.ll-doclines-wrap');
        if (!wrap) return;

        const pos = getCellPosition(el);
        if (pos && pos.row >= 0 && pos.col >= 0) {
            wrap.__llLastCell = pos;
        }

        if (el.tagName === 'INPUT' && !el.readOnly && !el.disabled) {
            const raw = (el.value || '').trim();
            if (isNumericLineInput(el)) {
                const isDefaultQty = !!el.closest('.ll-qty-field') && (raw === '1' || raw === '1.00');
                if (isZeroPlaceholder(raw) || isDefaultQty) {
                    el.dataset.llClearedDefault = raw;
                    if (!el.dataset.llOrigPh) el.dataset.llOrigPh = el.placeholder || '';
                    el.placeholder = raw;
                    el.value = '';
                } else if (raw.length > 0) {
                    requestAnimationFrame(() => { try { el.select(); } catch (_) {} });
                }
            } else if (raw.length > 0 && el.type !== 'checkbox' && el.type !== 'radio') {
                requestAnimationFrame(() => { try { el.select(); } catch (_) {} });
            }
        }
    }, true);

    // Focusout: if user didn't type anything into a cleared placeholder numeric input, restore its original default cleanly
    document.addEventListener('focusout', (e) => {
        const el = e.target;
        if (!el || !el.dataset || !el.dataset.llClearedDefault) return;
        const saved = el.dataset.llClearedDefault;
        delete el.dataset.llClearedDefault;
        if (el.dataset.llOrigPh !== undefined) {
            el.placeholder = el.dataset.llOrigPh;
            delete el.dataset.llOrigPh;
        }
        if ((el.value || '').trim() === '') {
            el.value = saved;
        }
    }, true);

    // Keydown: seamless Tab / Enter / Shift+Tab / ArrowUp / ArrowDown / Ctrl+Delete / Header-to-Lines jump
    document.addEventListener('keydown', (e) => {
        const el = e.target;
        if (!el || !el.closest) return;

        // Header last field (Description) -> Enter or Tab jumps directly to Row 0 of Document Lines
        if (el.closest('.ll-jump-lines, [data-ll-jump-lines="true"]') && (e.key === 'Enter' || (e.key === 'Tab' && !e.shiftKey)) && !isPopoverOpen(el)) {
            const wrap = document.querySelector('.ll-doclines-wrap');
            if (wrap) {
                e.preventDefault();
                focusRowCell(wrap, 0, 2, false);
                return;
            }
        }

        const wrap = el.closest('.ll-doclines-wrap');
        if (!wrap) return;
        const tr = el.closest('.ll-line-table tbody tr');
        if (!tr) return;

        // Let open MudSelect / MudAutocomplete dropdowns handle keys natively
        if (isPopoverOpen(el)) return;

        // Ctrl + Delete -> remove current line
        if (e.key === 'Delete' && (e.ctrlKey || e.metaKey)) {
            const delBtn = tr.querySelector('.ll-lc-del button');
            if (delBtn) {
                e.preventDefault();
                delBtn.click();
            }
            return;
        }

        const tbody = tr.closest('tbody');
        const rows = Array.from(tbody.children).filter(n => n.tagName === 'TR');
        const rowIdx = rows.indexOf(tr);
        const controls = getRowControls(tr);
        const ctrlIdx = controls.indexOf(el);

        // ArrowUp / ArrowDown on numeric/text inputs -> switch row keeping same column
        if ((e.key === 'ArrowDown' || e.key === 'ArrowUp') && el.tagName === 'INPUT' && !el.closest('.mud-select, .mud-autocomplete')) {
            const pos = getCellPosition(el);
            const targetRow = e.key === 'ArrowDown' ? rowIdx + 1 : rowIdx - 1;
            if (pos && targetRow >= 0 && targetRow < rows.length) {
                e.preventDefault();
                focusRowCell(wrap, targetRow, pos.col, false);
                return;
            }
        }

        // Enter on input (not button, let buttons click naturally on Enter) -> next control or next row col 2
        if (e.key === 'Enter' && el.tagName !== 'BUTTON') {
            e.preventDefault();
            if (ctrlIdx >= 0 && ctrlIdx < controls.length - 1) {
                controls[ctrlIdx + 1].focus();
            } else if (rowIdx + 1 < rows.length) {
                focusRowCell(wrap, rowIdx + 1, 2, false);
            }
            return;
        }

        // Tab at end of row -> switch to next row col 2
        if (e.key === 'Tab' && !e.shiftKey && ctrlIdx === controls.length - 1 && rowIdx + 1 < rows.length) {
            e.preventDefault();
            focusRowCell(wrap, rowIdx + 1, 2, false);
            return;
        }

        // Shift+Tab at start of row -> switch to previous row last control
        if (e.key === 'Tab' && e.shiftKey && ctrlIdx === 0 && rowIdx > 0) {
            e.preventDefault();
            focusRowCell(wrap, rowIdx - 1, -1, true);
            return;
        }
    }, true);
})();

// Label-left form rows (.ll-rows): the label is only a caption. A click on it must not open the dropdown /
// date picker of its field (the label sits inside the field's clickable area), so the click stops here.
(function () {
    function onLabel(e) {
        var t = e.target;
        if (t && t.closest && t.closest('.ll-rows label.mud-input-label')) { e.stopPropagation(); e.preventDefault(); }
    }
    ['mousedown', 'mouseup', 'click'].forEach(function (n) { window.addEventListener(n, onLabel, true); });
})();
