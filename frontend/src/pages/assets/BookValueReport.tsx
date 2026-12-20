import { useParams } from "react-router-dom";
import { assetsApi, type BookValueRow } from "../../api/assets";
import { reportsApi } from "../../api/reports";
import { defaultPeriod } from "../../lib/period";
import { flatLine, isTotal, withTotal, type TotalRow } from "../../lib/reportView";
import { useLoad } from "../../lib/useLoad";
import { BarChoice, ReportPage, type ReportColumn } from "../../templates/ReportPage";
import { periodMoves, useReportOptions } from "../reports/reportOptions";

type Line = TotalRow<BookValueRow>;

export function BookValueReportPage() {
  const { book = "" } = useParams();
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("fa-book-value", () => ({
    ...(defaultPeriod() as { from: string | null; to: string }),
    deprBook: "",
    cls: "",
    loc: "",
    disposed: false,
  }));
  const setup = useLoad(
    () => Promise.all([assetsApi.deprBooks(book), assetsApi.classes(book), assetsApi.locations(book)]),
    [book],
  );
  const [books, classes, locations] = setup.data ?? [[], [], []];
  const deprBook =
    books.some((b) => b.document_no === opts.deprBook)
      ? opts.deprBook
      : (books.find((b) => b.default_book) ?? books[0])?.document_no ?? "";
  const query = {
    from: opts.from ?? undefined,
    as_of: opts.to,
    book: deprBook || undefined,
    class: opts.cls || undefined,
    location: opts.loc || undefined,
    include_disposed: opts.disposed ? "true" : ("false" as "true" | "false"),
  };
  const loaded = useLoad(
    () => (setup.data ? assetsApi.bookValue(book, query) : Promise.resolve(null)),
    [book, opts.from, opts.to, deprBook, opts.cls, opts.loc, opts.disposed, run, setup.data],
  );
  const report = loaded.data;
  const m = (id: keyof BookValueRow & string, header: string, hidden = false): ReportColumn<Line> => ({
    id,
    header,
    format: "amount",
    defaultHidden: hidden,
    value: (r) => r[id] as string | undefined,
    drill: (r) => (r.asset_no ? { page: "fa-entries", filter: { asset: r.asset_no } } : null),
  });
  const columns: ReportColumn<Line>[] = [
    {
      id: "no",
      header: "No.",
      value: (r) => r.asset_no,
      drill: (r) => (r.asset_no ? { page: "fa-entries", filter: { asset: r.asset_no } } : null),
    },
    { id: "desc", header: "Description", hideable: false, value: (r) => (isTotal(r) ? "Total" : r.asset_name) },
    { id: "acq", header: "Acquisition Date", format: "date", value: (r) => r.acquisition_date },
    m("opening_cost", "Acquisition Cost (Start)"),
    m("period_additions", "Addition in Period"),
    m("period_appreciations", "Appreciation in Period", true),
    m("period_write_downs", "Write-Down in Period", true),
    m("period_disposals_cost", "Disposal in Period"),
    m("ending_cost", "Acquisition Cost (End)"),
    m("opening_accum_depr", "Depreciation (Start)"),
    m("period_depreciation", "Depreciation in Period"),
    m("period_disposals_depr", "Depreciation Disposed", true),
    m("ending_accum_depr", "Depreciation (End)"),
    m("opening_book_value", "Book Value (Start)", true),
    m("ending_book_value", "Book Value (End)"),
  ];
  const choices = (list: { document_no: string }[], blank: boolean) => [
    ...(blank ? [{ value: "", text: "" }] : []),
    ...list.map((x) => ({ value: x.document_no, text: x.document_no })),
  ];
  return (
    <ReportPage
      caption="Report"
      title="Fixed Asset - Book Value"
      reportKey="fa-book-value"
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      onResetOptions={reset}
      template="common.report"
      print={() => reportsApi.assetsBookValueFile(book, query, "pdf")}
      excel={(view) => reportsApi.assetsBookValueFile(book, { ...query, ...view }, "xlsx")}
      exportData={() => reportsApi.assetsBookValueData(book, query)}
      bar={{
        dates: { from: opts.from, to: opts.to, onChange: (f, t) => setOpts({ from: f, to: t }) },
        fields: (
          <BarChoice label="Depreciation Book" value={deprBook} choices={choices(books, false)} onChange={(v) => setOpts({ deprBook: v })} />
        ),
        filters: {
          count: (opts.cls ? 1 : 0) + (opts.loc ? 1 : 0),
          content: (
            <>
              <BarChoice label="FA Class Code" value={opts.cls} choices={choices(classes, true)} onChange={(v) => setOpts({ cls: v })} />
              <BarChoice label="FA Location Code" value={opts.loc} choices={choices(locations, true)} onChange={(v) => setOpts({ loc: v })} />
            </>
          ),
          onClear: () => setOpts({ cls: "", loc: "" }),
        },
        toggles: [{ label: "Include Disposed Assets", checked: opts.disposed, onChange: (v) => setOpts({ disposed: v }) }],
      }}
      loading={(loaded.loading && !report) || (setup.loading && !setup.data)}
      error={loaded.error ?? setup.error}
      table={
        report
          ? {
              label: "Fixed Asset - Book Value",
              rows: withTotal(report.rows, report.totals),
              columns,
              line: flatLine,
              rowKey: (r) => r.lineKey ?? `${r.asset_no}/${r.book_id ?? ""}`,
            }
          : undefined
      }
    />
  );
}
