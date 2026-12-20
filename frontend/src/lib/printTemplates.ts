
import { templatesApi, type Format, type Overview } from "../api/templates";
import { useLoad } from "./useLoad";
import type { DocKind, TradeSide } from "../api/trade";

export type InvoicePrintKind = "tax" | "commercial" | "state_charge";

export function tradeTemplateKey(side: TradeSide, kind: DocKind, invoiceKind: InvoicePrintKind = "tax"): string {
  if (side === "purchase") {
    if (kind === "credit_memo") return "trade.purchase-credit-memo";
    return kind === "invoice" ? "trade.purchase-invoice" : "trade.purchase-order";
  }
  if (kind === "quote") return "trade.sales-quote";
  if (kind === "order") return "trade.sales-order";
  if (kind === "credit_memo") return "trade.sales-credit-memo";
  if (invoiceKind === "commercial") return "trade.commercial-invoice";
  if (invoiceKind === "state_charge") return "trade.state-charge-invoice";
  return "trade.sales-invoice";
}

export function layoutChoices(overview: Overview, template: string): { id: number | null; label: string }[] {
  const versions = overview.versions.filter((v) => v.template === template && v.format === "pdf");
  const chosen = overview.choices.find((c) => c.template === template && c.format === "pdf");
  const chosenName = chosen ? versions.find((v) => v.id === chosen.version)?.name : undefined;
  return [
    { id: null, label: `Default · ${chosenName ?? "Built-in"}` },
    ...versions.map((v) => ({ id: v.id, label: v.name })),
  ];
}

export const PRO_FORMA_TEMPLATE = "trade.pro-forma-invoice";

export function printBlock(overview: Overview | null | undefined, template: string, format: Format = "pdf"): string | null {
  const b = overview?.builtin.find((x) => x.key === template);
  if (!b) return null;
  const supported = format === "pdf" ? b.supports_pdf : b.supports_excel;
  const printable = format === "pdf" ? b.printable_pdf : b.printable_excel;
  if (!supported || printable) return null;
  return `No template for ${b.name}. Add one in Report Layouts.`;
}

export function reportLayoutsPath(book: string): string {
  return `/b/${encodeURIComponent(book)}/settings/templates`;
}

export function usePrintTemplates(book: string | null) {
  const loaded = useLoad(() => (book ? templatesApi.overview(book).catch(() => null) : Promise.resolve(null)), [book]);
  return {
    overview: loaded.data,
    block: (template: string, format: Format = "pdf") => printBlock(loaded.data, template, format),
  };
}
