// AI chat box: Enter sends, Shift+Enter breaks the line, Enter that confirms a Chinese IME word does nothing;
// the box grows with its text up to the CSS max-height.
// Copy text; true when it worked. Falls back to the old copy command when the browser refuses the clipboard API.
window.llAiCopy = async function (text) {
    try {
        await navigator.clipboard.writeText(text);
        return true;
    } catch {
        const t = document.createElement('textarea');
        t.value = text;
        t.style.position = 'fixed';
        t.style.opacity = '0';
        document.body.appendChild(t);
        t.select();
        let ok = false;
        try { ok = document.execCommand('copy'); } catch { ok = false; }
        t.remove();
        return ok;
    }
};

(function () {
    function fit(t) {
        t.style.height = 'auto';
        t.style.height = t.scrollHeight + 'px';
    }
    document.addEventListener('keydown', function (e) {
        const t = e.target;
        if (!(t instanceof HTMLTextAreaElement) || !t.closest('.ll-ai-input')) return;
        if (e.key !== 'Enter' || e.shiftKey || e.isComposing || e.keyCode === 229) return;
        e.preventDefault();
        const send = t.closest('.ll-ai-input').querySelector('.ll-ai-send');
        if (send && !send.disabled) send.click();
    });
    document.addEventListener('input', function (e) {
        const t = e.target;
        if (t instanceof HTMLTextAreaElement && t.closest('.ll-ai-input')) fit(t);
    });
    // Blazor rewrites the value (a starter filled in, the box cleared after sending) without an input event.
    new MutationObserver(function () {
        document.querySelectorAll('.ll-ai-input textarea').forEach(fit);
    }).observe(document.documentElement, { subtree: true, childList: true, attributes: true, attributeFilter: ['disabled'] });
})();
