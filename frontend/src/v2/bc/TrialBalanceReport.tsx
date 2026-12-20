import { useMemo, useState } from "react";
import {
  Breadcrumbs,
  BreadcrumbsItem,
  DateRangePicker,
  DynamicPage,
  DynamicPageTitle,
  FlexBox,
  Form,
  FormGroup,
  FormItem,
  Input,
  Label,
  Link,
  Panel,
  Switch,
  Table,
  TableCell,
  TableHeaderCell,
  TableHeaderRow,
  TableRow,
  Text,
  Title,
  Toast,
  Toolbar,
  ToolbarButton,
  ToolbarSpacer,
} from "@ui5/webcomponents-react";
import "@ui5/webcomponents-icons/dist/refresh.js";
import "@ui5/webcomponents-icons/dist/navigation-left-arrow.js";
import "@ui5/webcomponents-icons/dist/navigation-right-arrow.js";
import "@ui5/webcomponents-icons/dist/excel-attachment.js";
import "@ui5/webcomponents-icons/dist/print.js";
import "@ui5/webcomponents-icons/dist/filter.js";
import "@ui5/webcomponents-icons/dist/hide.js";
import "@ui5/webcomponents-icons/dist/share-2.js";
import "@ui5/webcomponents-icons/dist/ai.js";
import "@ui5/webcomponents-icons/dist/action.js";
import "@ui5/webcomponents-icons/dist/full-screen.js";
import { shiftPeriod } from "../../lib/period";

type Account = { no: string; name: string; ncd: string; ncc: string; bd: string; bc: string };
type Group = { name: string; accounts: Account[] };
type Line = {
  key: string;
  no: string;
  name: string;
  cents: [number, number, number, number];
  bold: boolean;
  indent: number;
  drill: boolean;
};

const GROUPS: Group[] = [
  {
    name: "Cash and Bank",
    accounts: [
      { no: "1011", name: "Cash on Hand", ncd: "12,400.00", ncc: "11,150.00", bd: "2,250.00", bc: "" },
      { no: "1021", name: "ABA Bank USD", ncd: "186,300.00", ncc: "171,820.00", bd: "24,480.00", bc: "" },
    ],
  },
  {
    name: "Accounts Receivable",
    accounts: [{ no: "1121", name: "Trade Receivables", ncd: "154,000.00", ncc: "139,600.00", bd: "14,400.00", bc: "" }],
  },
  {
    name: "Inventory",
    accounts: [{ no: "1405", name: "Merchandise Inventory", ncd: "98,000.00", ncc: "81,500.00", bd: "16,500.00", bc: "" }],
  },
  {
    name: "Payables",
    accounts: [
      { no: "2201", name: "Trade Payables", ncd: "79,500.00", ncc: "98,000.00", bd: "", bc: "18,500.00" },
      { no: "2301", name: "VAT Payable", ncd: "12,600.00", ncc: "14,000.00", bd: "", bc: "1,400.00" },
    ],
  },
  {
    name: "Equity",
    accounts: [
      { no: "3001", name: "Share Capital", ncd: "", ncc: "", bd: "", bc: "10,000.00" },
      { no: "3101", name: "Retained Earnings", ncd: "", ncc: "", bd: "", bc: "1,000.00" },
    ],
  },
  {
    name: "Revenue",
    accounts: [{ no: "4001", name: "Sales Revenue", ncd: "", ncc: "140,000.00", bd: "", bc: "140,000.00" }],
  },
  {
    name: "Cost of Goods Sold",
    accounts: [{ no: "5001", name: "Cost of Goods Sold", ncd: "81,500.00", ncc: "", bd: "81,500.00", bc: "" }],
  },
  {
    name: "Operating Expenses",
    accounts: [
      { no: "6101", name: "Salaries", ncd: "24,000.00", ncc: "", bd: "24,000.00", bc: "" },
      { no: "6201", name: "Rent", ncd: "6,000.00", ncc: "", bd: "6,000.00", bc: "" },
      { no: "6301", name: "Utilities", ncd: "1,770.00", ncc: "", bd: "1,770.00", bc: "" },
      { no: "6401", name: "Depreciation", ncd: "", ncc: "", bd: "", bc: "" },
    ],
  },
];

const COLS = [
  { header: "No.", width: "6rem" },
  { header: "Name" },
  { header: "Net Change Debit", width: "9rem", end: true },
  { header: "Net Change Credit", width: "9rem", end: true },
  { header: "Balance Debit", width: "9rem", end: true },
  { header: "Balance Credit", width: "9rem", end: true },
];
const MONTHS = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
const KHR_PER_USD = 4100;
const BOLD = { fontFamily: "var(--sapFontBoldFamily)" } as const;

function cents(v: string): number {
  return v ? Number(v.replace(/[,.]/g, "")) : 0;
}

function money(c: number, khr: boolean): string {
  if (c === 0) return "";
  const units = khr ? (c * KHR_PER_USD) / 100 : Math.trunc(c / 100);
  const whole = String(units).replace(/\B(?=(\d{3})+(?!\d))/g, ",");
  return khr ? whole : `${whole}.${String(c % 100).padStart(2, "0")}`;
}

function longDate(iso: string): string {
  const [y, m, d] = iso.split("-").map(Number);
  return `${d} ${MONTHS[m - 1]} ${y}`;
}

function net(d: number, c: number): [number, number] {
  return d >= c ? [d - c, 0] : [0, c - d];
}

function buildLines(noFilter: string, showAll: boolean): { lines: Line[]; total: [number, number, number, number] } {
  const lines: Line[] = [];
  const total: [number, number, number, number] = [0, 0, 0, 0];
  for (const g of GROUPS) {
    const accounts = g.accounts
      .filter((a) => !noFilter || a.no.startsWith(noFilter))
      .map((a) => ({ a, c: [cents(a.ncd), cents(a.ncc), cents(a.bd), cents(a.bc)] as [number, number, number, number] }))
      .filter(({ c }) => showAll || c.some((v) => v !== 0));
    if (accounts.length === 0) continue;
    const sum = accounts.reduce((s, { c }) => s.map((v, i) => v + c[i]) as [number, number, number, number], [0, 0, 0, 0]);
    const [nd, nc] = net(sum[0], sum[1]);
    const [bd, bc] = net(sum[2], sum[3]);
    lines.push({ key: `g-${g.name}`, no: "", name: g.name, cents: [nd, nc, bd, bc], bold: true, indent: 0, drill: false });
    for (const { a, c } of accounts) {
      lines.push({ key: a.no, no: a.no, name: a.name, cents: c, bold: false, indent: 1, drill: true });
      c.forEach((v, i) => (total[i] += v));
    }
  }
  return { lines, total };
}

export default function TrialBalanceReport() {
  const [from, setFrom] = useState<string | null>("2026-01-01");
  const [to, setTo] = useState("2026-12-16");
  const [noFilter, setNoFilter] = useState("");
  const [excludeClosing, setExcludeClosing] = useState(false);
  const [showAll, setShowAll] = useState(false);
  const [khr, setKhr] = useState(false);
  const [options, setOptions] = useState(true);
  const [notice, setNotice] = useState<string | null>(null);
  const tell = (what: string) => setNotice(`${what}: page preview only, not connected yet.`);

  const { lines, total } = useMemo(() => buildLines(noFilter.trim(), showAll), [noFilter, showAll]);
  const period = from ? `For the period from ${longDate(from)} to ${longDate(to)}` : `As of ${longDate(to)}`;
  const unit = khr ? "Expressed in Cambodian Riel" : "Expressed in US Dollar";
  const move = (step: 1 | -1) => {
    const next = shiftPeriod(from, to, step);
    setFrom(next.from);
    setTo(next.to);
  };

  const amount = (line: Line, i: number) => {
    const text = money(line.cents[i], khr);
    if (!text) return null;
    if (line.bold) return <Text style={BOLD}>{text}</Text>;
    if (!line.drill) return <Text>{text}</Text>;
    return <Link onClick={() => tell(`General Ledger Entries for ${line.no} ${line.name}`)}>{text}</Link>;
  };

  return (
    <>
      <DynamicPage
        style={{ height: "100%" }}
        titleArea={
          <DynamicPageTitle
            breadcrumbs={
              <Breadcrumbs onItemClick={(e) => tell(e.detail.item.textContent ?? "Reports")}>
                <BreadcrumbsItem>Reports</BreadcrumbsItem>
                <BreadcrumbsItem>Trial Balance</BreadcrumbsItem>
              </Breadcrumbs>
            }
            heading={<Title level="H2">Trial Balance</Title>}
            snappedHeading={<Title level="H3">Trial Balance</Title>}
            actionsBar={
              <Toolbar design="Transparent">
                {[
                  { icon: "share-2", text: "Share" },
                  { icon: "ai", text: "Copilot" },
                  { icon: "action", text: "Open in new window" },
                  { icon: "full-screen", text: "Collapse the page" },
                ].map((b) => (
                  <ToolbarButton
                    key={b.icon}
                    design="Transparent"
                    icon={b.icon}
                    tooltip={b.text}
                    accessibleName={b.text}
                    onClick={() => tell(b.text)}
                  />
                ))}
              </Toolbar>
            }
          />
        }
      >
        <FlexBox direction="Column" style={{ gap: "1rem" }}>
          <Toolbar design="Transparent" alignContent="Start" style={{ borderBottom: "none" }}>
            <ToolbarButton design="Transparent" icon="refresh" text="Recalculate" onClick={() => tell("Recalculate")} />
            <ToolbarButton design="Transparent" icon="navigation-left-arrow" text="Previous Period" onClick={() => move(-1)} />
            <ToolbarButton design="Transparent" icon="navigation-right-arrow" text="Next Period" onClick={() => move(1)} />
            <ToolbarButton design="Transparent" icon="excel-attachment" text="Open in Excel" onClick={() => tell("Open in Excel")} />
            <ToolbarButton design="Transparent" icon="print" text="Print" onClick={() => tell("Print")} />
            <ToolbarButton
              design="Transparent"
              icon={options ? "hide" : "filter"}
              text={options ? "Hide Options" : "Show Options"}
              onClick={() => setOptions(!options)}
            />
          </Toolbar>

          {options ? (
            <Panel headerText="Options">
              <Form layout="S1 M2 L2 XL2" labelSpan="S12 M5 L5 XL5">
                <FormGroup>
                  <FormItem labelContent={<Label showColon>Date Filter</Label>}>
                    <DateRangePicker
                      accessibleName="Date Filter"
                      formatPattern="yyyy-MM-dd"
                      value={from ? `${from} - ${to}` : to}
                      onChange={(e) => {
                        const [f, t] = e.target.value.split(" - ");
                        if (f && t) {
                          setFrom(f);
                          setTo(t);
                        }
                      }}
                    />
                  </FormItem>
                  <FormItem labelContent={<Label showColon>No. Filter</Label>}>
                    <Input accessibleName="No. Filter" value={noFilter} onChange={(e) => setNoFilter(e.target.value)} />
                  </FormItem>
                </FormGroup>
                <FormGroup>
                  <FormItem labelContent={<Label showColon>Exclude Closing Entries</Label>}>
                    <Switch
                      accessibleName="Exclude Closing Entries"
                      checked={excludeClosing}
                      onChange={(e) => setExcludeClosing(e.target.checked)}
                    />
                  </FormItem>
                  <FormItem labelContent={<Label showColon>Show All Lines</Label>}>
                    <Switch accessibleName="Show All Lines" checked={showAll} onChange={(e) => setShowAll(e.target.checked)} />
                  </FormItem>
                  <FormItem labelContent={<Label showColon>Show Amounts in KHR</Label>}>
                    <Switch accessibleName="Show Amounts in KHR" checked={khr} onChange={(e) => setKhr(e.target.checked)} />
                  </FormItem>
                  <FormItem labelContent={<Label showColon>Period</Label>}>
                    <Text>{period}</Text>
                  </FormItem>
                  <FormItem labelContent={<Label showColon>Unit</Label>}>
                    <Text>{unit}</Text>
                  </FormItem>
                </FormGroup>
              </Form>
            </Panel>
          ) : null}

          <Panel
            fixed
            header={
              <Toolbar design="Transparent" style={{ borderBottom: "none" }}>
                <Title level="H4">Trial Balance</Title>
                <ToolbarSpacer />
                <Label>{`${period} · ${unit}`}</Label>
              </Toolbar>
            }
          >
            <Table
              accessibleName="Trial Balance"
              noData={<Text>No accounts match these options.</Text>}
              headerRow={
                <TableHeaderRow sticky>
                  {COLS.map((c) => (
                    <TableHeaderCell key={c.header} width={c.width} horizontalAlign={c.end ? "End" : undefined}>
                      {c.header}
                    </TableHeaderCell>
                  ))}
                </TableHeaderRow>
              }
            >
              {lines.map((l) => (
                <TableRow key={l.key} rowKey={l.key}>
                  <TableCell>
                    <Text>{l.no}</Text>
                  </TableCell>
                  <TableCell>
                    <Text style={{ ...(l.bold ? BOLD : {}), paddingInlineStart: `${l.indent}rem` }}>{l.name}</Text>
                  </TableCell>
                  {[0, 1, 2, 3].map((i) => (
                    <TableCell key={i} horizontalAlign="End">
                      {amount(l, i)}
                    </TableCell>
                  ))}
                </TableRow>
              ))}
              {lines.length > 0 ? (
                <TableRow rowKey="total">
                  <TableCell />
                  <TableCell>
                    <Text style={BOLD}>Total</Text>
                  </TableCell>
                  {total.map((c, i) => (
                    <TableCell key={i} horizontalAlign="End">
                      <Text style={BOLD}>{money(c, khr)}</Text>
                    </TableCell>
                  ))}
                </TableRow>
              ) : null}
            </Table>
          </Panel>
        </FlexBox>
      </DynamicPage>

      <Toast open={notice !== null} duration={2500} onClose={() => setNotice(null)}>
        {notice}
      </Toast>
    </>
  );
}
