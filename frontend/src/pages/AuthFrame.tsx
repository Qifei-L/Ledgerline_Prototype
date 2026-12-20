import type { ReactNode } from "react";
import { Text, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { CheckmarkRegular } from "@fluentui/react-icons";

const useStyles = makeStyles({
  page: {
    height: "100%",
    display: "grid",
    gridTemplateColumns: "1.1fr 1fr",
    backgroundColor: tokens.colorNeutralBackground1,
    "@media (max-width: 899px)": {
      gridTemplateColumns: "1fr",
    },
  },
  brandPane: {
    position: "relative",
    overflow: "hidden",
    display: "flex",
    flexDirection: "column",
    paddingTop: `calc(${tokens.spacingVerticalXXXL} * 2)`,
    paddingBottom: `calc(${tokens.spacingVerticalXXXL} * 2)`,
    paddingLeft: `calc(${tokens.spacingHorizontalXXXL} * 2)`,
    paddingRight: `calc(${tokens.spacingHorizontalXXXL} * 2)`,
    color: tokens.colorNeutralForegroundOnBrand,
    backgroundImage: `linear-gradient(160deg, ${tokens.colorBrandBackgroundPressed} 0%, ${tokens.colorBrandBackground} 60%, ${tokens.colorBrandBackgroundHover} 100%)`,
    "@media (max-width: 899px)": {
      display: "none",
    },
  },
  wordmark: {
    fontSize: tokens.fontSizeBase500,
    lineHeight: tokens.lineHeightBase500,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForegroundOnBrand,
  },
  pitch: {
    position: "relative",
    marginTop: "auto",
    marginBottom: "auto",
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalL,
    maxWidth: "460px",
  },
  headline: {
    fontSize: tokens.fontSizeHero800,
    lineHeight: tokens.lineHeightHero800,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForegroundOnBrand,
  },
  intro: {
    fontSize: tokens.fontSizeBase400,
    lineHeight: tokens.lineHeightBase400,
    color: tokens.colorBrandBackground2,
    marginBottom: tokens.spacingVerticalS,
  },
  features: {
    listStyleType: "none",
    margin: 0,
    padding: 0,
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalM,
  },
  feature: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalS,
    fontSize: tokens.fontSizeBase300,
    lineHeight: tokens.lineHeightBase300,
  },
  check: {
    color: tokens.colorBrandBackground2,
    fontSize: tokens.fontSizeBase400,
  },
  ring: {
    position: "absolute",
    right: "-160px",
    bottom: "-160px",
    width: "460px",
    height: "460px",
    borderRadius: tokens.borderRadiusCircular,
    border: `60px solid ${tokens.colorNeutralForegroundOnBrand}`,
    boxSizing: "border-box",
    opacity: 0.07,
    pointerEvents: "none",
  },
  formPane: {
    position: "relative",
    display: "flex",
    alignItems: "center",
    justifyContent: "center",
    paddingTop: tokens.spacingVerticalXXXL,
    paddingBottom: `calc(${tokens.spacingVerticalXXXL} * 2)`,
    paddingLeft: tokens.spacingHorizontalXXL,
    paddingRight: tokens.spacingHorizontalXXL,
    backgroundColor: tokens.colorNeutralBackground1,
    overflowY: "auto",
  },
  formColumn: {
    width: "360px",
    maxWidth: "100%",
    display: "flex",
    flexDirection: "column",
  },
  wide: {
    width: "440px",
  },
  compactWordmark: {
    display: "none",
    fontSize: tokens.fontSizeBase500,
    lineHeight: tokens.lineHeightBase500,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorBrandForeground1,
    marginBottom: tokens.spacingVerticalXXL,
    "@media (max-width: 899px)": {
      display: "block",
    },
  },
  title: {
    fontSize: tokens.fontSizeBase600,
    lineHeight: tokens.lineHeightBase600,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
  },
  subtitle: {
    marginTop: tokens.spacingVerticalXS,
    marginBottom: tokens.spacingVerticalXXL,
    color: tokens.colorNeutralForeground3,
  },
  footer: {
    position: "absolute",
    left: 0,
    right: 0,
    bottom: tokens.spacingVerticalXL,
    textAlign: "center",
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorNeutralForeground3,
  },
});

export function AuthFrame(props: {
  headline: string;
  intro: string;
  features: string[];
  title: string;
  subtitle?: ReactNode;
  wide?: boolean;
  children: ReactNode;
}) {
  const s = useStyles();
  return (
    <div className={s.page}>
      <div className={s.brandPane}>
        <Text className={s.wordmark}>Ledgerline</Text>
        <div className={s.pitch}>
          <Text as="h2" className={s.headline}>
            {props.headline}
          </Text>
          <Text className={s.intro}>{props.intro}</Text>
          <ul className={s.features}>
            {props.features.map((f) => (
              <li key={f} className={s.feature}>
                <CheckmarkRegular className={s.check} aria-hidden />
                {f}
              </li>
            ))}
          </ul>
        </div>
        <div className={s.ring} aria-hidden />
      </div>

      <div className={s.formPane}>
        <div className={mergeClasses(s.formColumn, props.wide && s.wide)}>
          <Text className={s.compactWordmark}>Ledgerline</Text>
          <Text as="h1" className={s.title}>
            {props.title}
          </Text>
          {props.subtitle ? <Text className={s.subtitle}>{props.subtitle}</Text> : <div className={s.subtitle} />}
          {props.children}
        </div>
        <Text className={s.footer}>© Ledgerline</Text>
      </div>
    </div>
  );
}
