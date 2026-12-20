import { Outlet, useLocation, useNavigate, useParams } from "react-router-dom";
import { ShellBar, ShellBarItem, ThemeProvider } from "@ui5/webcomponents-react";
import "@ui5/webcomponents-react/dist/Assets.js";
import "@ui5/webcomponents-icons/dist/navigation-right-arrow.js";
import "@ui5/webcomponents-icons/dist/slim-arrow-right.js";
import "@ui5/webcomponents-icons/dist/search.js";
import "@ui5/webcomponents-icons/dist/switch-views.js";
import "@ui5/webcomponents-icons/dist/delete.js";
import "@ui5/webcomponents-icons/dist/accept.js";
import "@ui5/webcomponents-icons/dist/nav-back.js";
import "@ui5/webcomponents-icons/dist/upload.js";
import "@ui5/webcomponents-react/styles.css";
import { setLanguage } from "@ui5/webcomponents-base/dist/config/Language.js";
import { setTheme } from "@ui5/webcomponents-base/dist/config/Theme.js";

void setLanguage("en");
void setTheme("sap_horizon");

export default function V2Shell() {
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const v1Path = pathname
    .replace(/^\/v2/, "")
    .replace(/\/reports\/balance-sheet$/, "/reports/statements/balance-sheet")
    .replace(/\/sales\/invoices$/, "/sales/posted-invoices")
    .replace(/\/sales\/invoices\/posted\//, "/sales/posted-invoices/");
  return (
    <ThemeProvider>
      <div data-ui5-compact-size style={{ display: "flex", flexDirection: "column", height: "100vh", background: "var(--sapBackgroundColor)", ["--ui5-form-item-label-justify" as string]: "start", ["--ui5-form-item-label-text-align" as string]: "left" }}>
        <ShellBar primaryTitle="Ledgerline" secondaryTitle={book} onLogoClick={() => navigate(`/b/${encodeURIComponent(book)}`)}>
          <ShellBarItem icon="switch-views" text="Switch to v1" onClick={() => navigate(v1Path)} />
        </ShellBar>
        <div style={{ flex: 1, minHeight: 0 }}>
          <Outlet />
        </div>
      </div>
    </ThemeProvider>
  );
}
