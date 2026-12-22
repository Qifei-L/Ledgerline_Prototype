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
});
