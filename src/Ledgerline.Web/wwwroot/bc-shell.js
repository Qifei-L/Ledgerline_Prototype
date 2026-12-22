window.addEventListener("keydown", (e) => {
    const isK = (e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k";
    const isSlash = e.key === "/" && !["INPUT", "TEXTAREA", "SELECT"].includes((document.activeElement?.tagName || "").toUpperCase());
    if (isK || isSlash) {
        const el = document.getElementById("ll-global-search");
        if (el) {
            e.preventDefault();
            el.focus();
            el.select();
        }
    }
    if (e.key === "Escape") {
        closeAllShellMenus();
    }
});

function closeAllShellMenus(exceptEl) {
    document.querySelectorAll(".bc-mod-item.is-open, .ll-launcher-wrap.is-open").forEach((el) => {
        if (el !== exceptEl) {
            el.classList.remove("is-open");
            const btn = el.querySelector("[aria-expanded]");
            if (btn) btn.setAttribute("aria-expanded", "false");
        }
    });
}

document.addEventListener("click", (e) => {
    const modBtn = e.target.closest("[data-bc-mod-toggle]");
    if (modBtn) {
        e.preventDefault();
        const item = modBtn.closest(".bc-mod-item");
        if (!item) return;
        const willOpen = !item.classList.contains("is-open");
        closeAllShellMenus(willOpen ? item : null);
        item.classList.toggle("is-open", willOpen);
        modBtn.setAttribute("aria-expanded", willOpen ? "true" : "false");
        return;
    }

    const launchBtn = e.target.closest("[data-bc-launcher-toggle]");
    if (launchBtn) {
        e.preventDefault();
        const wrap = launchBtn.closest(".ll-launcher-wrap");
        if (!wrap) return;
        const willOpen = !wrap.classList.contains("is-open");
        closeAllShellMenus(willOpen ? wrap : null);
        wrap.classList.toggle("is-open", willOpen);
        launchBtn.setAttribute("aria-expanded", willOpen ? "true" : "false");
        return;
    }

    if (e.target.closest(".bc-mod-dropdown a, .ll-launcher-pop a")) {
        closeAllShellMenus();
        return;
    }

    if (!e.target.closest(".bc-mod-dropdown, .ll-launcher-pop")) {
        closeAllShellMenus();
    }
});
