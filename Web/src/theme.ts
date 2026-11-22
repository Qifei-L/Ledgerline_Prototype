// Fluent UI v9 (the design language Business Central uses), at the desktop's density: 12px text, small controls.
import { webLightTheme, type Theme } from "@fluentui/react-components";

/** The font everything uses; columns.tsx measures text in it. */
export const FONT = `"Segoe UI", "Microsoft YaHei", system-ui, sans-serif`;

export const theme: Theme = {
  ...webLightTheme,
  fontFamilyBase: FONT,
  fontSizeBase100: "10px",
  fontSizeBase200: "11px",
  fontSizeBase300: "12px",
  fontSizeBase400: "13px",
  fontSizeBase500: "16px",
  fontSizeBase600: "18px",
  lineHeightBase200: "14px",
  lineHeightBase300: "16px",
  lineHeightBase400: "18px",
  lineHeightBase500: "22px",
  lineHeightBase600: "24px",
};

/** The top bar's navy (as the desktop). */
export const NAVY = "#1b2b45";
