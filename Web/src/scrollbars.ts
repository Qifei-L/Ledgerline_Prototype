// Thin overlay scroll bars (OverlayScrollbars) on every scroll area: the grids, the menu, the page and the FactBox pane.
// Each element stays its own scroll container (it is the plugin's viewport), so sticky headers, scrollIntoView and the
// column fitting keep working; the bars float over the content and fade out when the mouse leaves.
import { OverlayScrollbars } from "overlayscrollbars";
import "overlayscrollbars/overlayscrollbars.css";

const AREAS = ".scroll, main, nav, .fui-DrawerBody";

function attach(el: HTMLElement) {
  if (OverlayScrollbars(el)) return;
  OverlayScrollbars(
    { target: el, elements: { viewport: el } },
    { scrollbars: { autoHide: "leave", autoHideDelay: 500, theme: "os-theme-dark", clickScroll: true } },
  );
}

export function overlayScrollbars() {
  const scan = () => document.querySelectorAll<HTMLElement>(AREAS).forEach(attach);
  scan();
  new MutationObserver(scan).observe(document.body, { childList: true, subtree: true });
}
