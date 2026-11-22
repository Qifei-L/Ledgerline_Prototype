// The page header, as on the desktop: back / forward, the title, BC's English name, an info mark with the
// description, and the page's actions on the right.
import type { ReactNode } from "react";
import { Button, makeStyles, Text, tokens, Tooltip } from "@fluentui/react-components";
import { ArrowLeftRegular, ArrowRightRegular, InfoRegular } from "@fluentui/react-icons";
import type { Page } from "./desc";

const useStyles = makeStyles({
  head: {
    display: "flex", alignItems: "center", gap: tokens.spacingHorizontalXS, padding: `6px ${tokens.spacingHorizontalL}`,
    margin: `0 calc(-1 * ${tokens.spacingHorizontalL})`, borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
  },
  title: { marginLeft: tokens.spacingHorizontalXS, whiteSpace: "nowrap" },
  en: { color: tokens.colorNeutralForeground3, whiteSpace: "nowrap", marginLeft: tokens.spacingHorizontalS },
  info: { color: tokens.colorNeutralForeground3, cursor: "help", display: "inline-flex" },
  actions: { marginLeft: "auto", minWidth: 0, display: "flex", alignItems: "center", gap: tokens.spacingHorizontalS },
  tip: { maxWidth: "480px" },
});

export function PageHead({ page, children }: { page: Page; children?: ReactNode }) {
  const s = useStyles();
  return (
    <div className={s.head}>
      <Tooltip content="后退" relationship="label"><Button appearance="subtle" size="small" icon={<ArrowLeftRegular />} onClick={() => history.back()} /></Tooltip>
      <Tooltip content="前进" relationship="label"><Button appearance="subtle" size="small" icon={<ArrowRightRegular />} onClick={() => history.forward()} /></Tooltip>
      <Text size={600} weight="bold" className={s.title}>{page.title}</Text>
      {page.bcName && <Text className={s.en}>{page.bcName}</Text>}
      {page.description && (
        <Tooltip content={{ children: page.description, className: s.tip }} relationship="description" withArrow>
          <span className={s.info} tabIndex={0}><InfoRegular fontSize={16} /></span>
        </Tooltip>
      )}
      <div className={s.actions}>{children}</div>
    </div>
  );
}
