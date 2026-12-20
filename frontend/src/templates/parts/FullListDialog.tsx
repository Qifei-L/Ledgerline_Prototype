import { useEffect, useMemo, useState } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  SearchBox,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  makeStyles,
  mergeClasses,
  tokens,
  useRestoreFocusTarget,
} from "@fluentui/react-components";
import { AddRegular } from "@fluentui/react-icons";

export interface FullListOption {
  id: number | string;
  code: string;
  name: string;
  localName?: string;
  extra?: string[];
}

const useStyles = makeStyles({
  surface: { maxWidth: "900px", width: "90vw" },
  bar: { display: "flex", alignItems: "center", columnGap: tokens.spacingHorizontalS, marginBottom: tokens.spacingVerticalS },
  search: { flexGrow: 1, maxWidth: "320px" },
  scroll: { maxHeight: "60vh", overflowY: "auto", borderTop: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}` },
  head: { position: "sticky", top: 0, backgroundColor: tokens.colorNeutralBackground1, zIndex: 1 },
  row: { cursor: "pointer" },
  current: { backgroundColor: tokens.colorBrandBackground2 },
  code: { whiteSpace: "nowrap" },
  empty: { padding: tokens.spacingVerticalM, color: tokens.colorNeutralForeground3 },
});

export function useFullListLookup() {
  const [listOpen, setListOpen] = useState(false);
  const [full, setFull] = useState(false);
  const restoreFocus = useRestoreFocusTarget();
  return {
    combobox: { ...restoreFocus, open: listOpen },
    setListOpen,
    full,
    openFull: () => {
      setListOpen(false);
      setFull(true);
    },
    closeFull: () => setFull(false),
  };
}

export function FullListDialog(props: {
  open: boolean;
  title: string;
  headers: string[];
  options: FullListOption[];
  value: number | string | null;
  onPick: (id: number | string) => void;
  onClose: () => void;
  onNew?: () => void;
}) {
  const s = useStyles();
  const [query, setQuery] = useState("");
  const [cursor, setCursor] = useState<number | string | null>(props.value);
  useEffect(() => {
    if (props.open) {
      setQuery("");
      setCursor(props.value);
    }
  }, [props.open, props.value]);
  const q = query.trim().toLowerCase();
  const rows = useMemo(
    () =>
      q === ""
        ? props.options
        : props.options.filter(
            (o) =>
              o.code.toLowerCase().includes(q) ||
              o.name.toLowerCase().includes(q) ||
              (o.localName ?? "").toLowerCase().includes(q) ||
              (o.extra ?? []).some((x) => x.toLowerCase().includes(q)),
          ),
    [q, props.options],
  );
  const extraHeads = props.headers.slice(2);
  const pick = (id: number | string) => {
    props.onPick(id);
    props.onClose();
  };
  return (
    <Dialog open={props.open} onOpenChange={(_, d) => !d.open && props.onClose()}>
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>{props.title}</DialogTitle>
          <DialogContent>
            <div className={s.bar}>
              <SearchBox
                className={s.search}
                placeholder="Search"
                value={query}
                autoFocus
                onChange={(_, d) => setQuery(d.value)}
                onKeyDown={(e) => {
                  if (e.key === "Enter" && rows.length > 0) pick(rows[0].id);
                }}
              />
              <Button appearance="subtle" icon={<AddRegular />} disabled={!props.onNew} onClick={props.onNew}>
                New
              </Button>
            </div>
            <div className={s.scroll}>
              <Table size="small" aria-label={props.title}>
                <TableHeader className={s.head}>
                  <TableRow>
                    <TableHeaderCell>{props.headers[0] ?? "No."}</TableHeaderCell>
                    <TableHeaderCell>{props.headers[1] ?? "Name"}</TableHeaderCell>
                    {extraHeads.map((h) => (
                      <TableHeaderCell key={h}>{h}</TableHeaderCell>
                    ))}
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {rows.map((o) => (
                    <TableRow
                      key={o.id}
                      className={mergeClasses(s.row, o.id === cursor && s.current)}
                      tabIndex={0}
                      onClick={() => setCursor(o.id)}
                      onDoubleClick={() => pick(o.id)}
                      onKeyDown={(e) => e.key === "Enter" && pick(o.id)}
                    >
                      <TableCell className={s.code}>{o.code}</TableCell>
                      <TableCell>{o.name}</TableCell>
                      {extraHeads.map((h, i) => (
                        <TableCell key={h}>{o.extra?.[i] ?? ""}</TableCell>
                      ))}
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
              {rows.length === 0 && <div className={s.empty}>No matches</div>}
            </div>
          </DialogContent>
          <DialogActions>
            <Button appearance="primary" disabled={cursor === null} onClick={() => cursor !== null && pick(cursor)}>
              OK
            </Button>
            <Button onClick={props.onClose}>Cancel</Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
