// AutoSave: a new draft gets its own address without a page navigation (that would move focus and scroll to the top).
// Blazor's own history state is kept, so back / forward keep working.
window.llReplaceUrl = function (url) {
    history.replaceState(history.state, '', url);
};

// Top nav menus open on hover by CSS; this only nudges a menu left when it would run past the window's right edge.
(function () {
    let last = null;
    document.addEventListener('mouseover', function (e) {
        const item = e.target.closest && e.target.closest('.ll-navitem');
        if (!item || item === last) { if (!item) last = null; return; }
        last = item;
        const menu = item.querySelector(':scope > .ll-mega');
        if (!menu) return;
        menu.style.left = '0px';
        // Measure once the hover style has shown the menu (it is display:none until then).
        requestAnimationFrame(function () {
            const r = menu.getBoundingClientRect();
            if (r.width === 0) return;
            const over = r.right - (window.innerWidth - 12);
            if (over > 0) menu.style.left = (-over) + 'px';
        });
    });
})();
