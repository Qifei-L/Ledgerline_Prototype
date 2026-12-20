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
