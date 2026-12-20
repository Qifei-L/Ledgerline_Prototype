import { createLightTheme, type BrandVariants, type Theme } from "@fluentui/react-components";

const v4Brand: BrandVariants = {
  10: "#041716",
  20: "#072624",
  30: "#0A3633",
  40: "#0C4743",
  50: "#0E5853",
  60: "#0F6A64",
  70: "#0F766E",
  80: "#11847B",
  90: "#169389",
  100: "#24A197",
  110: "#3EB0A7",
  120: "#5CC0B8",
  130: "#7ED0C9",
  140: "#A3DFDA",
  150: "#C8EEEB",
  160: "#E8F8F6",
};

const base = createLightTheme(v4Brand);

export const v4Theme: Theme = {
  ...base,
  fontFamilyBase:
    "'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', 'PingFang SC', 'Hiragino Sans GB', 'Microsoft YaHei', sans-serif",
  fontFamilyMonospace: "'JetBrains Mono', 'Cascadia Mono', 'SFMono-Regular', Consolas, monospace",
  colorNeutralBackground1: "#FFFFFF",
  colorNeutralBackground2: "#F8FAFC",
  colorNeutralBackground3: "#F1F5F9",
  colorNeutralStroke1: "#CBD5E1",
  colorNeutralStroke2: "#E2E8F0",
  colorNeutralForeground1: "#0F172A",
  colorNeutralForeground2: "#475569",
  colorNeutralForeground3: "#64748B",
  borderRadiusMedium: "6px",
  borderRadiusLarge: "10px",
  borderRadiusXLarge: "12px",
};
