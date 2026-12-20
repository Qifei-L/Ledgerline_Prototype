import { createLightTheme, makeStaticStyles, type BrandVariants, type Theme } from "@fluentui/react-components";

export const BC_FONT_BASE =
  "'Segoe UI', 'Segoe UI Web (West European)', 'Noto Sans Khmer', 'Khmer OS Siemreap', 'Leelawadee UI', -apple-system, BlinkMacSystemFont, Roboto, 'Helvetica Neue', sans-serif";
export const BC_FONT_MONO = "'Cascadia Mono', Consolas, 'Courier New', monospace";

const bcTeal: BrandVariants = {
  10: "#020505",
  20: "#0A1C1D",
  30: "#0C2E30",
  40: "#0A3C3E",
  50: "#064A4D",
  60: "#02585C",
  70: "#00676B",
  80: "#00767B",
  90: "#00858A",
  100: "#1E9398",
  110: "#3DA1A5",
  120: "#5BAFB3",
  130: "#78BEC1",
  140: "#96CCCF",
  150: "#B4DBDD",
  160: "#D2E9EA",
};

const BC_GREYS: [number, [number, number, number]][] = [
  [0, [0, 0, 0]],
  [33, [0x21, 0x21, 0x21]],
  [97, [0x52, 0x5c, 0x6b]],
  [112, [0x67, 0x70, 0x7d]],
  [150, [0x8e, 0x95, 0x9f]],
  [209, [0xd3, 0xd6, 0xda]],
  [235, [0xeb, 0xed, 0xef]],
  [245, [0xf6, 0xf7, 0xf8]],
  [255, [0xff, 0xff, 0xff]],
];

export function coolGrey(value: string): string {
  const m = /^#([0-9a-f]{2})\1\1$/i.exec(value);
  if (!m) return value;
  const v = parseInt(m[1], 16);
  const i = BC_GREYS.findIndex(([level]) => level >= v);
  const [hi, hiRgb] = BC_GREYS[i];
  if (hi === v) return toHex(hiRgb);
  const [lo, loRgb] = BC_GREYS[i - 1];
  const t = (v - lo) / (hi - lo);
  return toHex([0, 1, 2].map((c) => Math.round(loRgb[c] + (hiRgb[c] - loRgb[c]) * t)) as [number, number, number]);
}

function toHex(rgb: [number, number, number]): string {
  return "#" + rgb.map((c) => c.toString(16).padStart(2, "0").toUpperCase()).join("");
}

const fluent = createLightTheme(bcTeal);

export const theme: Theme = {
  ...(Object.fromEntries(
    Object.entries(fluent).map(([name, value]) =>
      name.startsWith("colorNeutral") && !name.includes("Inverted") && typeof value === "string"
        ? [name, coolGrey(value)]
        : [name, value],
    ),
  ) as Theme),
  colorBrandBackground2: "#DDEFF1",
  colorBrandBackground2Hover: "#B2E9ED",
  fontFamilyBase: BC_FONT_BASE,
  fontFamilyMonospace: BC_FONT_MONO,
};

export const useScrollbarStyles = makeStaticStyles({
  "*::-webkit-scrollbar": { width: "8px", height: "8px" },
  "*::-webkit-scrollbar-track": { backgroundColor: "transparent" },
  "*::-webkit-scrollbar-corner": { backgroundColor: "transparent" },
  "*::-webkit-scrollbar-button": { display: "none" },
  "*::-webkit-scrollbar-thumb": {
    backgroundColor: theme.colorNeutralStroke1,
    borderRadius: "4px",
    border: "2px solid transparent",
    backgroundClip: "padding-box",
  },
  "*::-webkit-scrollbar-thumb:hover": { backgroundColor: theme.colorNeutralForeground3 },
});
