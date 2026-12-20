import { Outlet, useLocation, useNavigate, useParams } from "react-router-dom";
import { Button, Text, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { applyBookTimeZone } from "../lib/period";

const NAV: { label: string; path: string | null }[] = [
  { label: "Home", path: null },
  { label: "Sales", path: "sales/invoices/new" },
  { label: "Purchases", path: null },
  { label: "Bank", path: null },
  { label: "Reports", path: null },
];

const useStyles = makeStyles({
  page: {
    minHeight: "100vh",
    display: "flex",
    flexDirection: "column",
    backgroundColor: tokens.colorNeutralBackground2,
  },
  bar: {
    position: "sticky",
    top: 0,
    zIndex: 10,
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalXXL,
    height: "48px",
    paddingLeft: tokens.spacingHorizontalXXL,
    paddingRight: tokens.spacingHorizontalXXL,
    backgroundColor: tokens.colorNeutralBackground1,
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  brand: { display: "flex", alignItems: "baseline", columnGap: tokens.spacingHorizontalS },
  product: { fontWeight: tokens.fontWeightSemibold, color: tokens.colorBrandForeground1 },
  book: { color: tokens.colorNeutralForeground3 },
  nav: { display: "flex", columnGap: tokens.spacingHorizontalXS },
  active: {
    color: tokens.colorBrandForeground1,
    fontWeight: tokens.fontWeightSemibold,
  },
  content: {
    flex: 1,
    width: "100%",
    maxWidth: "1440px",
    marginLeft: "auto",
    marginRight: "auto",
    boxSizing: "border-box",
    paddingTop: tokens.spacingVerticalXL,
    paddingBottom: tokens.spacingVerticalXXXL,
    paddingLeft: tokens.spacingHorizontalXXL,
    paddingRight: tokens.spacingHorizontalXXL,
  },
});

export default function V3Shell() {
  const s = useStyles();
  const { book = "" } = useParams();
  const navigate = useNavigate();
  const { pathname } = useLocation();
  applyBookTimeZone(book);
  const base = `/v3/b/${encodeURIComponent(book)}`;
  return (
    <div className={s.page}>
      <header className={s.bar}>
        <div className={s.brand}>
          <Text size={400} className={s.product}>
            Ledgerline
          </Text>
          <Text size={300} className={s.book}>
            {book}
          </Text>
        </div>
        <nav className={s.nav}>
          {NAV.map((n) => {
            const on = n.path !== null && pathname.startsWith(`${base}/${n.path.split("/")[0]}`);
            return (
              <Button
                key={n.label}
                appearance="subtle"
                disabled={n.path === null}
                className={mergeClasses(on && s.active)}
                onClick={() => n.path && navigate(`${base}/${n.path}`)}
              >
                {n.label}
              </Button>
            );
          })}
        </nav>
      </header>
      <main className={s.content}>
        <Outlet />
      </main>
    </div>
  );
}
