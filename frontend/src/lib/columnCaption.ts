
const SHORT: Record<string, string> = {
  Quantity: "Qty.",
  "Unit of Measure Code": "Unit",
  "Unit of Measure": "Unit",
  "Line Discount %": "Disc. %",
};

export function shortCaption(caption: string): string {
  return SHORT[caption] ?? caption;
}
