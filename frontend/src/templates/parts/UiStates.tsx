import { Component, type ErrorInfo, type ReactElement, type ReactNode } from "react";
import {
  Badge,
  Button,
  MessageBar,
  MessageBarActions,
  MessageBarBody,
  Text,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import {
  ArrowClockwiseRegular,
  DismissRegular,
  DocumentSearchRegular,
  ErrorCircleRegular,
  FolderOpenRegular,
} from "@fluentui/react-icons";
import { label as formatLabel } from "../../lib/format";

const useStyles = makeStyles({
  empty: {
    display: "flex",
    flexDirection: "column",
    alignItems: "center",
    justifyContent: "center",
    textAlign: "center",
    rowGap: tokens.spacingVerticalS,
    paddingTop: tokens.spacingVerticalXXXL,
    paddingBottom: tokens.spacingVerticalXXXL,
    paddingLeft: tokens.spacingHorizontalXL,
    paddingRight: tokens.spacingHorizontalXL,
    color: tokens.colorNeutralForeground2,
  },
  emptyCompact: {
    paddingTop: tokens.spacingVerticalL,
    paddingBottom: tokens.spacingVerticalL,
  },
  emptyIcon: {
    fontSize: tokens.fontSizeHero700,
    color: tokens.colorNeutralForeground4,
    display: "inline-flex",
  },
  emptyTitle: {
    fontSize: tokens.fontSizeBase300,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground2,
  },
  emptyActions: {
    marginTop: tokens.spacingVerticalXS,
    display: "flex",
    columnGap: tokens.spacingHorizontalS,
  },
  errBar: {
    minWidth: 0,
    maxWidth: "100%",
    overflowWrap: "anywhere",
    whiteSpace: "normal",
  },
  boundaryWrap: {
    display: "flex",
    alignItems: "center",
    justifyContent: "center",
    minHeight: "320px",
    padding: tokens.spacingHorizontalXXL,
  },
  boundaryCard: {
    maxWidth: "520px",
    width: "100%",
    padding: tokens.spacingHorizontalXXL,
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
    backgroundColor: tokens.colorNeutralBackground1,
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalM,
  },
  boundaryHead: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalS,
    color: tokens.colorPaletteRedForeground1,
    fontSize: tokens.fontSizeBase400,
    fontWeight: tokens.fontWeightSemibold,
  },
  boundaryDetail: {
    fontFamily: tokens.fontFamilyMonospace,
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorNeutralForeground2,
    backgroundColor: tokens.colorNeutralBackground3,
    padding: tokens.spacingHorizontalM,
    overflowWrap: "anywhere",
    margin: 0,
  },
  boundaryActions: {
    display: "flex",
    columnGap: tokens.spacingHorizontalS,
    justifyContent: "flex-end",
  },
});

export function EmptyState(props: {
  title?: string;
  filtered?: boolean;
  compact?: boolean;
  icon?: ReactElement;
  actionLabel?: string;
  onAction?: () => void;
  onClearFilter?: () => void;
}) {
  const s = useStyles();
  const title = props.title ?? (props.filtered ? "No matching records found" : "No records yet");
  return (
    <div className={mergeClasses(s.empty, props.compact && s.emptyCompact)}>
      <span className={s.emptyIcon} aria-hidden="true">
        {props.icon ?? (props.filtered ? <DocumentSearchRegular /> : <FolderOpenRegular />)}
      </span>
      <Text className={s.emptyTitle}>{title}</Text>
      {(props.onClearFilter || props.onAction) && (
        <div className={s.emptyActions}>
          {props.filtered && props.onClearFilter && (
            <Button size="small" appearance="secondary" onClick={props.onClearFilter}>
              Clear filters
            </Button>
          )}
          {props.onAction && props.actionLabel && (
            <Button size="small" appearance="primary" onClick={props.onAction}>
              {props.actionLabel}
            </Button>
          )}
        </div>
      )}
    </div>
  );
}

export function ErrorBanner(props: {
  message: string | null | undefined;
  intent?: "error" | "warning" | "info" | "success";
  onDismiss?: () => void;
  onRetry?: () => void;
}) {
  const s = useStyles();
  if (!props.message) return null;
  return (
    <MessageBar intent={props.intent ?? "error"} className={s.errBar}>
      <MessageBarBody>{props.message}</MessageBarBody>
      {(props.onRetry || props.onDismiss) && (
        <MessageBarActions
          containerAction={
            props.onDismiss ? (
              <Button
                aria-label="Dismiss"
                appearance="transparent"
                size="small"
                icon={<DismissRegular />}
                onClick={props.onDismiss}
              />
            ) : undefined
          }
        >
          {props.onRetry && (
            <Button size="small" appearance="secondary" icon={<ArrowClockwiseRegular />} onClick={props.onRetry}>
              Retry
            </Button>
          )}
        </MessageBarActions>
      )}
    </MessageBar>
  );
}

type BadgeColor = "brand" | "danger" | "important" | "informative" | "severe" | "subtle" | "success" | "warning";

const STATUS_COLORS: Record<string, BadgeColor> = {
  active: "success",
  posted: "success",
  approved: "success",
  completed: "success",
  done: "success",
  ready: "success",
  paid: "success",
  closed: "subtle",
  archived: "subtle",
  draft: "informative",
  open: "brand",
  released: "brand",
  in_transit: "warning",
  pending: "warning",
  pending_approval: "warning",
  partially_shipped: "warning",
  overdue: "danger",
  blocked: "danger",
  voided: "danger",
  cancelled: "danger",
  canceled: "danger",
  rejected: "danger",
  failed: "danger",
  error: "danger",
  disposed: "subtle",
};

export function StatusBadge(props: { status: string; label?: string }) {
  const key = props.status.trim().toLowerCase().replace(/\s+/g, "_");
  const color: BadgeColor = STATUS_COLORS[key] ?? "informative";
  return (
    <Badge appearance="tint" color={color}>
      {props.label ?? formatLabel(props.status)}
    </Badge>
  );
}

interface BoundaryProps {
  resetKey?: string;
  children: ReactNode;
}
interface BoundaryState {
  error: Error | null;
}

function BoundaryFallback(props: { error: Error; onReset: () => void }) {
  const s = useStyles();
  return (
    <div className={s.boundaryWrap}>
      <div className={s.boundaryCard} role="alert">
        <div className={s.boundaryHead}>
          <ErrorCircleRegular />
          <Text weight="semibold">Something went wrong on this page</Text>
        </div>
        <pre className={s.boundaryDetail}>{props.error.message || "Unexpected rendering error"}</pre>
        <div className={s.boundaryActions}>
          <Button appearance="secondary" onClick={() => window.history.back()}>
            Go back
          </Button>
          <Button appearance="primary" icon={<ArrowClockwiseRegular />} onClick={props.onReset}>
            Reload view
          </Button>
        </div>
      </div>
    </div>
  );
}

export class ErrorBoundary extends Component<BoundaryProps, BoundaryState> {
  state: BoundaryState = { error: null };

  static getDerivedStateFromError(error: Error): BoundaryState {
    return { error };
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error("[Ledgerline ErrorBoundary]", error, info.componentStack);
  }

  componentDidUpdate(prevProps: BoundaryProps) {
    if (this.state.error && prevProps.resetKey !== this.props.resetKey) {
      this.setState({ error: null });
    }
  }

  render() {
    if (this.state.error) {
      return <BoundaryFallback error={this.state.error} onReset={() => this.setState({ error: null })} />;
    }
    return this.props.children;
  }
}
