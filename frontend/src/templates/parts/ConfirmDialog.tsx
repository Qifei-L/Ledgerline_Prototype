import { useEffect, useEffectEvent, type ReactNode } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  ProgressBar,
  Spinner,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { QuestionCircleRegular } from "@fluentui/react-icons";
import { useCoveredByCard } from "../../shell/cardOverlay";

const useStyles = makeStyles({
  wide: { maxWidth: "1040px", width: "94vw" },
  ask: { maxWidth: "480px" },
  askRow: {
    display: "flex",
    alignItems: "flex-start",
    columnGap: tokens.spacingHorizontalM,
  },
  askIcon: {
    flexShrink: 0,
    fontSize: "28px",
    color: tokens.colorBrandForeground1,
  },
  askText: { whiteSpace: "pre-line", paddingTop: tokens.spacingVerticalXXS },
  progress: { marginBottom: tokens.spacingVerticalM },
  hidden: {
    position: "absolute",
    width: "1px",
    height: "1px",
    overflow: "hidden",
    clip: "rect(0 0 0 0)",
    whiteSpace: "nowrap",
  },
});

export function ConfirmDialog(props: {
  open: boolean;
  title: string;
  children: ReactNode;
  busy?: boolean;
  canConfirm?: boolean;
  onYes: () => void;
  onNo: () => void;
  yesLabel?: string;
  noLabel?: string;
  wide?: boolean;
  okOnly?: boolean;
}) {
  const s = useStyles();
  const covered = useCoveredByCard();
  const closeUnder = useEffectEvent(() => {
    if (props.open) props.onNo();
  });
  useEffect(() => {
    if (covered) closeUnder();
  }, [covered]);
  const ask = typeof props.children === "string" && !props.wide;
  return (
    <Dialog
      open={props.open && !covered}
      onOpenChange={(_, d) => !d.open && !props.busy && props.onNo()}
    >
      <DialogSurface className={props.wide ? s.wide : ask ? s.ask : undefined}>
        <DialogBody>
          <DialogTitle className={ask ? s.hidden : undefined}>
            {props.title}
          </DialogTitle>
          <DialogContent>
            {props.busy && (
              <ProgressBar className={s.progress} aria-label="Working" />
            )}
            {ask ? (
              <div className={s.askRow}>
                <QuestionCircleRegular className={s.askIcon} />
                <span className={s.askText}>{props.children}</span>
              </div>
            ) : (
              props.children
            )}
          </DialogContent>
          <DialogActions>
            {props.okOnly ? (
              <Button appearance="primary" onClick={props.onNo}>
                OK
              </Button>
            ) : (
              <>
                <Button
                  appearance="primary"
                  disabled={props.busy || props.canConfirm === false}
                  icon={props.busy ? <Spinner size="tiny" /> : undefined}
                  onClick={props.onYes}
                >
                  {props.yesLabel ?? "Yes"}
                </Button>
                <Button disabled={props.busy} onClick={props.onNo}>
                  {props.noLabel ?? "No"}
                </Button>
              </>
            )}
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}

export function postQuestion(
  noun: string,
  no?: string | null,
  on?: string,
): string {
  const when = on ? ` on ${on}` : "";
  const n = no?.trim() ?? "";
  return n !== ""
    ? `Do you want to post ${noun} ${n}${when}?`
    : `Do you want to post this ${noun}${when}? It gets the next number from the No. Series.`;
}

export function PostedDialog(props: {
  posted: { number: string } | null;
  noun: string;
  listName?: string;
  onOpen: () => void;
  onClose: () => void;
}) {
  const noun = props.noun.toLowerCase();
  const moved = props.listName
    ? ` and moved to the ${props.listName} window`
    : "";
  return (
    <ConfirmDialog
      open={props.posted !== null}
      title="Posted"
      onYes={props.onOpen}
      onNo={props.onClose}
    >
      {`The ${noun} is posted as number ${props.posted?.number ?? ""}${moved}.\n\nDo you want to open the posted ${noun}?`}
    </ConfirmDialog>
  );
}
