import { type ReactNode } from "react";
import {
  Button,
  Dialog,
  DialogSurface,
  Tab,
  TabList,
  Text,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import { DismissRegular } from "@fluentui/react-icons";

export interface PopupTabItem {
  key: string;
  label: string;
  icon?: ReactNode;
  count?: number;
}

export interface PopupTemplateProps {
  open: boolean;
  onClose: () => void;
  title: string;
  subtitle?: string;
  width?: "md" | "lg";
  tabs?: PopupTabItem[];
  activeTab?: string;
  onTabChange?: (key: string) => void;
  toolbar?: ReactNode;
  children: ReactNode;
  footerLeft?: ReactNode;
  cancelLabel?: string;
  primaryAction?: {
    label: string;
    icon?: ReactNode;
    disabled?: boolean;
    onClick: () => void;
  };
}

const useStyles = makeStyles({
  surface: {
    padding: 0,
    backgroundColor: "#FFFFFF",
    borderRadius: "8px",
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    boxShadow: "0 12px 32px rgba(15, 23, 42, 0.14)",
    overflow: "hidden",
    display: "flex",
    flexDirection: "column",
    maxHeight: "84vh",
  },
  header: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    padding: "14px 20px",
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
  },
  titleBlock: {
    display: "flex",
    alignItems: "baseline",
    columnGap: "10px",
  },
  title: {
    fontSize: "16px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
  },
  subtitle: {
    fontSize: "12.5px",
    color: tokens.colorNeutralForeground3,
  },
  tabsBar: {
    padding: "0 16px",
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: "#FAFBFD",
  },
  tabCount: {
    marginLeft: "5px",
    fontSize: "11px",
    padding: "0 5px",
    borderRadius: "10px",
    backgroundColor: "#E2E8F0",
    color: tokens.colorNeutralForeground2,
    fontVariantNumeric: "tabular-nums",
  },
  tabCountActive: {
    backgroundColor: "#CCFBF1",
    color: "#0F766E",
    fontWeight: tokens.fontWeightSemibold,
  },
  toolbar: {
    padding: "10px 20px",
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: "12px",
    flexWrap: "wrap",
    rowGap: "8px",
  },
  body: {
    flex: 1,
    overflowY: "auto",
    minHeight: "240px",
  },
  footer: {
    padding: "12px 20px",
    borderTop: `1px solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: "#FAFBFD",
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: "12px",
  },
  footerLeft: {
    fontSize: "12.5px",
    color: tokens.colorNeutralForeground2,
  },
  footerRight: {
    display: "flex",
    alignItems: "center",
    columnGap: "8px",
    marginLeft: "auto",
  },
});

export function PopupTemplate(props: PopupTemplateProps) {
  const s = useStyles();
  const targetWidth = props.width === "lg" ? "900px" : "680px";

  return (
    <Dialog open={props.open} onOpenChange={(_, d) => !d.open && props.onClose()}>
      <DialogSurface
        className={s.surface}
        style={{ width: targetWidth, maxWidth: "94vw", padding: 0 }}
      >
        <div className={s.header}>
          <div className={s.titleBlock}>
            <Text className={s.title}>{props.title}</Text>
            {props.subtitle && <span className={s.subtitle}>{props.subtitle}</span>}
          </div>
          <Button
            size="small"
            appearance="subtle"
            icon={<DismissRegular />}
            onClick={props.onClose}
            aria-label="Close dialog"
          />
        </div>

        {props.tabs && props.tabs.length > 0 && (
          <div className={s.tabsBar}>
            <TabList
              size="small"
              selectedValue={props.activeTab}
              onTabSelect={(_, d) => props.onTabChange?.(String(d.value))}
            >
              {props.tabs.map((t) => {
                const active = t.key === props.activeTab;
                return (
                  <Tab key={t.key} value={t.key} icon={t.icon ? <span>{t.icon}</span> : undefined}>
                    <span>{t.label}</span>
                    {t.count !== undefined && (
                      <span className={mergeClasses(s.tabCount, active && s.tabCountActive)}>
                        {t.count}
                      </span>
                    )}
                  </Tab>
                );
              })}
            </TabList>
          </div>
        )}

        {props.toolbar && <div className={s.toolbar}>{props.toolbar}</div>}

        <div className={s.body}>{props.children}</div>

        <div className={s.footer}>
          <div className={s.footerLeft}>{props.footerLeft}</div>
          <div className={s.footerRight}>
            <Button size="medium" appearance="subtle" onClick={props.onClose}>
              {props.cancelLabel ?? "Cancel"}
            </Button>
            {props.primaryAction && (
              <Button
                size="medium"
                appearance="primary"
                icon={props.primaryAction.icon}
                disabled={props.primaryAction.disabled}
                onClick={props.primaryAction.onClick}
              >
                {props.primaryAction.label}
              </Button>
            )}
          </div>
        </div>
      </DialogSurface>
    </Dialog>
  );
}
