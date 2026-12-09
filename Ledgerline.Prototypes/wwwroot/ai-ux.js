// AI chat box (home page). The page (Home.razor) owns the data; this file does what needs the caret and the keyboard:
//  - Enter sends, Shift+Enter breaks the line, Enter that confirms a Chinese IME word does nothing;
//  - while an answer is coming Enter does not send (the button is "stop" then) and never stops it;
//  - "@" opens the pick list (documents, customers, vendors, items): ↑ ↓ choose, Enter / Tab insert, Esc close;
//  - ↑ in an empty box brings back the last question;
//  - the box grows with its text, and shows a scroll bar only past its max height.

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
    let page = null;    // the chat page (DotNetObjectReference)
    let mention = null; // the "@query" being typed: { start, end } in the box's text

    const box = () => document.querySelector('.ll-ai-input textarea');

    // Measure at 'auto', then go back to the old height before setting the new one, so the CSS transition runs between the two.
    function fit(t) {
        const max = parseFloat(getComputedStyle(t).maxHeight) || 200;
        const prev = t.offsetHeight + 'px';
        t.style.height = 'auto';
        const want = Math.min(t.scrollHeight, max) + 'px';
        const over = t.scrollHeight > max;
        t.style.height = prev;
        void t.offsetHeight;
        t.style.height = want;
        t.style.overflowY = over ? 'auto' : 'hidden';
    }

    function setText(t, text) {
        t.value = text;
        t.dispatchEvent(new Event('input', { bubbles: true }));
        t.focus();
        t.setSelectionRange(text.length, text.length);
    }

    function checkMention(t) {
        const before = t.value.slice(0, t.selectionStart);
        const m = /(^|\s)@([^\s@]{0,30})$/.exec(before);
        const was = mention;
        mention = m ? { start: t.selectionStart - m[2].length - 1, end: t.selectionStart } : null;
        if (!page) return;
        if (mention) page.invokeMethodAsync('MentionQuery', m[2]);
        else if (was) page.invokeMethodAsync('MentionQuery', null);
    }

    const mentionOpen = () => mention && document.querySelector('.ll-ai-mention-item');

    window.llAiInit = function (ref) { page = ref; };
    window.llAiDispose = function () { page = null; mention = null; };

    window.llAiFit = function () {
        const t = box();
        if (t) fit(t);
    };

    // Caret to the end of the box (after a starter question, sending, switching conversations). Leaves the caret where it is when
    // the box already has it (typing the next question while an answer comes), and never takes it from another field.
    window.llAiFocus = function () {
        const t = box();
        if (!t) return;
        fit(t);
        const a = document.activeElement;
        if (a === t) return;
        if (a && a !== document.body && (a.matches('input, textarea, select, [contenteditable="true"]'))) return;
        t.focus();
        t.setSelectionRange(t.value.length, t.value.length);
    };

    // The message list runs bottom-up (column-reverse), so its bottom is scrollTop 0.
    window.llAiScrollBottom = function () {
        const s = document.querySelector('.ll-ai-scroll');
        if (s) s.scrollTop = 0;
    };

    // Keep the highlighted entry of the pick list in view while moving with ↑ ↓.
    window.llAiMentionShow = function () {
        document.querySelector('.ll-ai-mention-item.active')?.scrollIntoView({ block: 'nearest' });
    };

    // Put a picked entry in place of "@query", with a space after it.
    window.llAiMentionInsert = function (text) {
        const t = box();
        if (!t || !mention) return;
        const ins = text + ' ';
        const v = t.value.slice(0, mention.start) + ins + t.value.slice(mention.end);
        const pos = mention.start + ins.length;
        mention = null;
        t.value = v;
        t.dispatchEvent(new Event('input', { bubbles: true }));
        t.focus();
        t.setSelectionRange(pos, pos);
    };

    // The box for editing a sent question: Enter saves and asks again, Esc cancels.
    window.llAiFocusEdit = function () {
        const t = document.querySelector('.ll-ai-edit textarea');
        if (!t) return;
        fit(t);
        t.focus();
        t.setSelectionRange(t.value.length, t.value.length);
    };

    document.addEventListener('keydown', function (e) {
        const t = e.target;
        if (!(t instanceof HTMLTextAreaElement)) return;
        if (e.isComposing || e.keyCode === 229) return;

        const edit = t.closest('.ll-ai-edit');
        if (edit) {
            if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); edit.querySelector('.ll-ai-edit-send')?.click(); }
            else if (e.key === 'Escape') { e.preventDefault(); edit.querySelector('.ll-ai-edit-cancel')?.click(); }
            return;
        }

        const input = t.closest('.ll-ai-input');
        if (!input) return;

        if (mentionOpen() && page) {
            if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
                e.preventDefault();
                page.invokeMethodAsync('MentionMove', e.key === 'ArrowDown' ? 1 : -1);
                return;
            }
            if (e.key === 'Enter' || e.key === 'Tab') {
                e.preventDefault();
                page.invokeMethodAsync('MentionPick').then(function (s) { if (s) window.llAiMentionInsert(s); });
                return;
            }
            if (e.key === 'Escape') {
                e.preventDefault();
                mention = null;
                page.invokeMethodAsync('MentionQuery', null);
                return;
            }
        }

        if (e.key === 'ArrowUp' && t.value === '') {
            const asked = document.querySelectorAll('.ll-ai-msg.user .ll-ai-bubble');
            if (asked.length) {
                e.preventDefault();
                setText(t, asked[asked.length - 1].innerText);
            }
            return;
        }

        if (e.key === 'Enter' && !e.shiftKey) {
            e.preventDefault();
            const send = input.querySelector('.ll-ai-send');
            if (send && !send.disabled && !send.classList.contains('stop')) send.click();
        }
    });

    document.addEventListener('input', function (e) {
        const t = e.target;
        if (!(t instanceof HTMLTextAreaElement)) return;
        if (t.closest('.ll-ai-edit')) { fit(t); return; }
        if (!t.closest('.ll-ai-input')) return;
        fit(t);
        checkMention(t);
    });

    // Moving the caret out of "@query" (click, ← →) closes the list.
    document.addEventListener('selectionchange', function () {
        const t = document.activeElement;
        if (mention && t instanceof HTMLTextAreaElement && t.closest('.ll-ai-input')
            && (t.selectionStart < mention.start + 1 || t.selectionStart > t.value.length)) {
            checkMention(t);
        }
    });
    document.addEventListener('focusout', function (e) {
        if (mention && e.target instanceof HTMLTextAreaElement && e.target.closest('.ll-ai-input')) {
            mention = null;
            page?.invokeMethodAsync('MentionQuery', null);
        }
    });
})();
