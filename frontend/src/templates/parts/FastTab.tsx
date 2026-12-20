import { useState, type ReactNode } from "react";
import { Badge, Button, Text, makeStyles, tokens } from "@fluentui/react-components";
import { ChevronRightRegular } from "@fluentui/react-icons";

const useStyles = makeStyles({
  root: {
    marginTop: tokens.spacingVerticalXXXL,
  },
  head: {
    display: "flex",
    alignItems: "flex-end",
    columnGap: tokens.spacingHorizontalS,
    borderBottom: `${tokens.strokeWidthThick} solid ${tokens.colorNeutralForeground3}`,
  },
  toggle: {
    paddingLeft: 0,
    paddingBottom: tokens.spacingVerticalXXS,
    minWidth: 0,
    fontSize: tokens.fontSizeBase500,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
    ":focus": { outlineStyle: "none" },
    ":focus-visible": {
      outlineStyle: "solid",
      outlineWidth: "1px",
      outlineColor: tokens.colorBrandStroke1,
      outlineOffset: "2px",
    },
  },
  badge: {
    marginBottom: tokens.spacingVerticalXS,
  },
  spacer: { flexGrow: 1 },
  showMore: {
    paddingBottom: tokens.spacingVerticalXXS,
    paddingRight: 0,
    minWidth: 0,
    fontSize: tokens.fontSizeBase200,
    fontWeight: tokens.fontWeightRegular,
    color: tokens.colorBrandForeground1,
  },
  summary: {
    display: "flex",
    columnGap: tokens.strokeWidthThin,
    paddingBottom: tokens.spacingVerticalXS,
  },
  summaryValue: {
    backgroundColor: tokens.colorNeutralBackground3,
    paddingLeft: tokens.spacingHorizontalM,
    paddingRight: tokens.spacingHorizontalM,
    paddingTop: tokens.spacingVerticalXXS,
    paddingBottom: tokens.spacingVerticalXXS,
    fontSize: tokens.fontSizeBase200,
  },
  body: {
    paddingTop: tokens.spacingVerticalL,
  },
  additional: {
    marginTop: tokens.spacingVerticalM,
    paddingTop: tokens.spacingVerticalM,
    borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
});

export function FastTab(props: {
  title: string;
  badge?: string;
  defaultOpen?: boolean;
  summary?: string[];
  additional?: ReactNode;
  children: ReactNode | ((more: boolean) => ReactNode);
}) {
  const s = useStyles();
  const [open, setOpen] = useState(props.defaultOpen ?? true);
  const [more, setMore] = useState(false);
  const summary = (props.summary ?? []).filter((v) => v !== "");
  return (
    <section className={s.root} aria-label={props.title}>
      <div className={s.head}>
        <Button
          className={s.toggle}
          appearance="transparent"
          icon={open ? undefined : <ChevronRightRegular />}
          iconPosition="after"
          aria-expanded={open}
          onClick={() => setOpen(!open)}
        >
          {props.title}
        </Button>
        {props.badge && (
          <Badge className={s.badge} size="small" shape="rounded" appearance="tint" color="brand">
            {props.badge}
          </Badge>
        )}
        <span className={s.spacer} />
        {open && (props.additional || typeof props.children === "function") && (
          <Button
            className={s.showMore}
            appearance="transparent"
            size="small"
            aria-expanded={more}
            onClick={() => setMore((v) => !v)}
          >
            {more ? "Show less" : "Show more"}
          </Button>
        )}
        {!open && summary.length > 0 && (
          <span className={s.summary}>
            {summary.map((v, i) => (
              <Text key={i} className={s.summaryValue}>
                {v}
              </Text>
            ))}
          </span>
        )}
      </div>
      {open && (
        <div className={s.body}>
          {typeof props.children === "function" ? props.children(more) : props.children}
          {props.additional && more && <div className={s.additional}>{props.additional}</div>}
        </div>
      )}
    </section>
  );
}
