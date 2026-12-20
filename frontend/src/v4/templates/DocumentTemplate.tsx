import { type ReactNode } from "react";
import {
  Button,
  Text,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import { ArrowLeftRegular } from "@fluentui/react-icons";

export interface DocumentStatusTag {
  label: string;
  tone: "draft" | "posted" | "warning";
}

export interface DocumentAction {
  key: string;
  label: string;
  icon?: ReactNode;
  disabled?: boolean;
  onClick: () => void;
}

export interface DocumentTemplateProps {
  onBack?: () => void;
  title: string;
  documentNo?: string;
  status?: DocumentStatusTag;
  secondaryActions?: DocumentAction[];
  primaryAction?: DocumentAction;
  banner?: { tone: "error" | "success"; message: string } | null;
  headerFields: ReactNode;
  advancedFields?: ReactNode;
  children: ReactNode;
  footerLeft?: ReactNode;
  footerRight?: ReactNode;
}

const useStyles = makeStyles({
  root: {
    display: "flex",
    flexDirection: "column",
  },
  topBar: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: "16px",
    paddingBottom: "14px",
    flexWrap: "wrap",
    rowGap: "10px",
  },
  titleGroup: {
    display: "flex",
    alignItems: "center",
    columnGap: "10px",
  },
  title: {
    fontSize: "20px",
    lineHeight: "26px",
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
    letterSpacing: "-0.01em",
  },
  docNo: {
    fontFamily: tokens.fontFamilyMonospace,
    fontSize: "14px",
    color: tokens.colorNeutralForeground2,
    paddingLeft: "2px",
  },
  statusPill: {
    fontSize: "12px",
    fontWeight: tokens.fontWeightMedium,
    padding: "2px 8px",
    borderRadius: "4px",
  },
  statusDraft: {
    color: "#B45309",
    backgroundColor: "#FEF3C7",
  },
  statusPosted: {
    color: "#047857",
    backgroundColor: "#D1FAE5",
  },
  statusWarning: {
    color: "#B91C1C",
    backgroundColor: "#FEE2E2",
  },
  actions: {
    display: "flex",
    alignItems: "center",
    columnGap: "8px",
  },
  banner: {
    padding: "9px 12px",
    marginBottom: "12px",
    fontSize: "13px",
    borderLeft: "3px solid",
  },
  bannerError: {
    borderLeftColor: "#DC2626",
    backgroundColor: "#FEF2F2",
    color: "#991B1B",
  },
  bannerSuccess: {
    borderLeftColor: "#059669",
    backgroundColor: "#ECFDF5",
    color: "#065F46",
  },
  headerBand: {
    paddingTop: "14px",
    paddingBottom: "16px",
    borderTop: `1px solid ${tokens.colorNeutralStroke2}`,
    borderBottom: `1.5px solid ${tokens.colorNeutralForeground1}`,
  },
  advancedBand: {
    paddingTop: "12px",
    marginTop: "12px",
    borderTop: "1px dashed #E2E8F0",
  },
  bodyBand: {
    width: "100%",
  },
  footer: {
    marginTop: "14px",
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    fontSize: "12px",
    color: tokens.colorNeutralForeground3,
    flexWrap: "wrap",
    rowGap: "8px",
  },
});

export function DocumentTemplate(props: DocumentTemplateProps) {
  const s = useStyles();

  return (
    <div className={s.root}>
      <div className={s.topBar}>
        <div className={s.titleGroup}>
          {props.onBack && (
            <Button
              size="small"
              appearance="subtle"
              icon={<ArrowLeftRegular />}
              onClick={props.onBack}
              aria-label="Back"
            />
          )}
          <Text as="h1" className={s.title}>
            {props.title}
          </Text>
          {props.documentNo && <span className={s.docNo}>{props.documentNo}</span>}
          {props.status && (
            <span
              className={mergeClasses(
                s.statusPill,
                props.status.tone === "draft" && s.statusDraft,
                props.status.tone === "posted" && s.statusPosted,
                props.status.tone === "warning" && s.statusWarning,
              )}
            >
              {props.status.label}
            </span>
          )}
        </div>

        <div className={s.actions}>
          {props.secondaryActions?.map((act) => (
            <Button
              key={act.key}
              size="medium"
              appearance="subtle"
              icon={act.icon}
              disabled={act.disabled}
              onClick={act.onClick}
            >
              {act.label}
            </Button>
          ))}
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

      {props.banner && (
        <div
          className={mergeClasses(
            s.banner,
            props.banner.tone === "error" ? s.bannerError : s.bannerSuccess,
          )}
        >
          {props.banner.message}
        </div>
      )}

      <div className={s.headerBand}>
        {props.headerFields}
        {props.advancedFields && <div className={s.advancedBand}>{props.advancedFields}</div>}
      </div>

      <div className={s.bodyBand}>{props.children}</div>

      {(props.footerLeft || props.footerRight) && (
        <div className={s.footer}>
          <div>{props.footerLeft}</div>
          <div>{props.footerRight}</div>
        </div>
      )}
    </div>
  );
}
