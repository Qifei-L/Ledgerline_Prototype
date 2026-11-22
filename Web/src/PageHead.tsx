// The page header, as on the desktop: back / forward, the title, BC's English name, an info mark with the
// description, and the page's actions on the right.
import type { ReactNode } from "react";
import type { Page } from "./desc";

export function PageHead({ page, children }: { page: Page; children?: ReactNode }) {
  return (
    <div className="pagehead">
      <button className="arrow" title="后退" onClick={() => history.back()}>←</button>
      <button className="arrow" title="前进" onClick={() => history.forward()}>→</button>
      <span className="title">{page.title}</span>
      {page.bcName && <span className="en">{page.bcName}</span>}
      {page.description && <span className="info" title={page.description}>ⓘ</span>}
      <div className="actions">{children}</div>
    </div>
  );
}
