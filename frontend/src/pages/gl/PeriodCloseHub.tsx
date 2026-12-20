import { taskKey } from "../../lib/homeTodos";
import { useNavigate, useParams } from "react-router-dom";
import { Badge, Button, Text, makeStyles, tokens } from "@fluentui/react-components";
import {
  ArrowRightRegular,
  CalculatorRegular,
  CalendarLockRegular,
  CheckmarkCircleRegular,
  CurrencyDollarEuroRegular,
  MoneyHandRegular,
  ReceiptMoneyRegular,
} from "@fluentui/react-icons";
import { setupApi, type JobLogEntry } from "../../api/setup";
import { date } from "../../lib/format";
import { bookDateTime } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({
  list: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalM,
  },
  step: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: tokens.spacingHorizontalL,
    padding: tokens.spacingVerticalM,
    paddingLeft: tokens.spacingHorizontalL,
    paddingRight: tokens.spacingHorizontalL,
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: tokens.colorNeutralBackground2,
  },
  stepLeft: { display: "flex", alignItems: "center", columnGap: tokens.spacingHorizontalM, minWidth: 0 },
  stepText: { display: "flex", flexDirection: "column", rowGap: "2px" },
  stepTitle: { fontWeight: tokens.fontWeightSemibold },
  stepMeta: { fontSize: tokens.fontSizeBase200, color: tokens.colorNeutralForeground3 },
  stepRight: { display: "flex", alignItems: "center", columnGap: tokens.spacingHorizontalS, flexShrink: 0 },
});

const MONTHS = [
  "January",
  "February",
  "March",
  "April",
  "May",
  "June",
  "July",
  "August",
  "September",
  "October",
  "November",
  "December",
];

function latestJobFor(logs: JobLogEntry[], keyword: string): JobLogEntry | undefined {
  return logs.find((l) => taskKey(l.task).toLowerCase().includes(keyword));
}

export function PeriodCloseHubPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;

  const loaded = useLoad(
    () =>
      Promise.all([
        setupApi.periodClose(book),
        setupApi.jobLog(book, 100).catch(() => []),
      ]),
    [book],
  );
  const [pc, logs] = loaded.data ?? [null, []];

  const steps = [
    {
      no: "1",
      title: "Adjust & Post Inventory Cost",
      icon: <CalculatorRegular fontSize={20} />,
      last: latestJobFor(logs, "cost"),
      to: "inventory/periods",
      cta: "Open Inventory Periods",
      disabled: false,
    },
    {
      no: "2",
      title: "Calculate Fixed Asset Depreciation",
      icon: <MoneyHandRegular fontSize={20} />,
      last: latestJobFor(logs, "deprec"),
      to: "assets/depreciation",
      cta: "Open Depreciation",
      disabled: false,
    },
    {
      no: "3",
      title: "Adjust Foreign Currency Exchange Rates",
      icon: <CurrencyDollarEuroRegular fontSize={20} />,
      last: latestJobFor(logs, "rate"),
      to: "gl/rate-adjustments",
      cta: "Open Exch. Rate Adjustment",
      disabled: false,
    },
    {
      no: "4",
      title: "Review & Settle VAT / Tax Returns",
      icon: <ReceiptMoneyRegular fontSize={20} />,
      last: latestJobFor(logs, "vat"),
      to: "reports/sales-tax-register",
      cta: "Open Tax Registers",
      disabled: false,
    },
    {
      no: "5",
      title: "Close Fiscal Year (Income Statement)",
      icon: <CheckmarkCircleRegular fontSize={20} />,
      last: latestJobFor(logs, "close"),
      to: "settings/gl-setup?run=close-income",
      cta: "Open Year-End Close",
      disabled: false,
    },
    {
      no: "6",
      title: "Update Lock Date & Posting Window",
      icon: <CalendarLockRegular fontSize={20} />,
      last: undefined,
      to: "settings/gl-setup",
      cta: "Manage Lock Date",
      disabled: false,
    },
  ];

  return (
    <CardPage
      caption="Period Close Hub"
      title="Period Close & Month-End"
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    >
      {pc && (
        <FastTab title="Current Status" summary={[pc.lock_date ?? "Unlocked", `${pc.closed_years.length} closed year(s)`]}>
          <FieldGrid
            left={
              <>
                <TextField label="Lock Date" value={pc.lock_date ? date(pc.lock_date) : "None"} readOnly />
                <TextField
                  label="Fiscal Year Start Month"
                  value={MONTHS[pc.fiscal_year_start - 1] ?? String(pc.fiscal_year_start)}
                  readOnly
                />
              </>
            }
            right={
              <>
                <TextField
                  label="Closed Fiscal Years"
                  value={pc.closed_years.length > 0 ? pc.closed_years.join(", ") : "None"}
                  readOnly
                />
              </>
            }
          />
        </FastTab>
      )}
      <FastTab title="Closing Checklist">
        <div className={s.list}>
          {steps.map((st) => (
            <div key={st.no} className={s.step}>
              <div className={s.stepLeft}>
                <Badge appearance="filled" color="brand" size="large">
                  {st.no}
                </Badge>
                {st.icon}
                <div className={s.stepText}>
                  <Text className={s.stepTitle}>{st.title}</Text>
                  {st.last && <Text className={s.stepMeta}>{`Last run: ${bookDateTime(st.last.end || st.last.start)}`}</Text>}
                </div>
              </div>
              <div className={s.stepRight}>
                {st.last && (
                  <Badge appearance="tint" color={st.last.status === "error" ? "danger" : "success"}>
                    {st.last.status}
                  </Badge>
                )}
                <Button
                  appearance="subtle"
                  icon={<ArrowRightRegular />}
                  iconPosition="after"
                  disabled={st.disabled}
                  title={st.disabled ? "Year-end close runs automatically while Auto-Close is enabled." : undefined}
                  onClick={() => navigate(`${bookPath}/${st.to}`)}
                >
                  {st.cta}
                </Button>
              </div>
            </div>
          ))}
        </div>
      </FastTab>
    </CardPage>
  );
}
