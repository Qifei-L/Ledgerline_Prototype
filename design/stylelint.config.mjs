// 样式只能用 css/tokens.css 里的变量：颜色、字号、间距、圆角（npm run lint:style）
const KEYWORDS = ["inherit", "initial", "unset", "transparent", "currentColor", "currentcolor", "none", "0", "auto", "/^-?0(px)?$/", "50%", "100%"];
export default {
  plugins: ["stylelint-declaration-strict-value"],
  rules: {
    "color-no-hex": true,
    "color-named": "never",
    "function-disallowed-list": ["rgb", "rgba", "hsl", "hsla", "hwb", "lab", "lch", "oklab", "oklch", "color"],
    "scale-unlimited/declaration-strict-value": [
      ["/color$/", "fill", "stroke",
       "font-size", "/^padding/", "/^margin/", "gap", "row-gap", "column-gap", "/radius$/"],
      { ignoreValues: KEYWORDS, expandShorthand: true, recurseLonghand: true, disableFix: true },
    ],
  },
  overrides: [
    { files: ["css/tokens.css"], rules: { "color-no-hex": null, "color-named": null, "function-disallowed-list": null } },
  ],
  ignoreFiles: ["vendor/**", "node_modules/**"],
};
