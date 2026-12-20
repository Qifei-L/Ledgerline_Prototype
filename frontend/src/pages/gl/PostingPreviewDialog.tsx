import { useState } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  MessageBar,
  MessageBarBody,
  Spinner,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { glApi, type GlEffects } from "../../api/gl";
import { amount, date } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { previewRows, type PreviewRow } from "../../lib/voucher";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, SwitchField } from "../../templates/parts/Field";
import { setting } from "../../templates/parts/PageChrome";

const hierarchicalView = setting("ll.preview.hierarchical", false);

const useStyles = makeStyles({
  surface: { width: "calc(100vw - 96px)", maxWidth: "none", height: "calc(100vh - 96px)", maxHeight: "none" },
  body: { height: "100%", maxHeight: "100%" },
  content: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalL },
  part: { backgroundColor: tokens.colorNeutralBackground2, paddingBottom: tokens.spacingVerticalS },
  partTitle: {
    display: "block",
    fontSize: tokens.fontSizeBase400,
    fontWeight: tokens.fontWeightSemibold,
    paddingTop: tokens.spacingVerticalM,
    paddingLeft: tokens.spacingHorizontalL,
  },
});

export interface RelatedRow {
  table: string;
  count: number;
}

// BACKEND-GAP(field): page 1570's G/L entries show by default Description, Document Type,
// Gen. Posting Type, Gen. Bus. / Gen. Prod. Posting Group, Amount, Bal. Account Type and
// Bal. Account No.; an entry from POST gl/vouchers/drafts/{id}/preview has none of them (no line description,
// no document type, no signed amount, no balancing account, no posting groups). Debit Amount and
// Credit Amount (page 1570 fields) stand for Amount. No VAT entries part: the preview returns
// G/L entries only.
export interface PostingPreview {
  effects: GlEffects;
  related: RelatedRow[];
  note?: string;
}

interface PreviewProps {
  open: boolean;
  load: () => Promise<PostingPreview>;
  canPost: boolean;
  busy: boolean;
  onPost: () => void;
  onClose: () => void;
}

export async function voucherPreview(book: string, draftId: number, before?: () => Promise<void>): Promise<PostingPreview> {
  await before?.();
  const effects = await glApi.previewDraft(book, draftId);
  return { effects, related: effects.lines.length ? [{ table: "G/L Entry", count: effects.lines.length }] : [] };
}

export function PostingPreviewDialog(props: PreviewProps) {
  const s = useStyles();
  return (
    <Dialog open={props.open} onOpenChange={(_, d) => !d.open && props.onClose()}>
      <DialogSurface className={s.surface}>
        {props.open && <PreviewBody {...props} />}
      </DialogSurface>
    </Dialog>
  );
}

function PreviewBody(props: PreviewProps) {
  const s = useStyles();
  const hierarchical = hierarchicalView.use();
  const [open, setOpen] = useState<Set<string>>(new Set());
  const [selected, setSelected] = useState<string | null>(null);

  // eslint-disable-next-line react-hooks/exhaustive-deps
  const loaded = useLoad(() => props.load(), []);

  const lines = loaded.data?.effects.lines ?? [];
  const rows: PreviewRow[] = [];
  let shown = true;
  for (const r of previewRows(lines, hierarchical)) {
    if (r.group) shown = open.has(r.key);
    if (r.group || shown) rows.push(r);
  }
  const toggle = (r: PreviewRow) =>
    setOpen((o) => {
      const next = new Set(o);
      if (next.has(r.key)) next.delete(r.key);
      else next.add(r.key);
      return next;
    });

  const columns: Column<PreviewRow>[] = [
    { id: "acc", header: "G/L Account No.", width: 140, indented: true, render: (r) => r.accountNo },
    { id: "name", header: "G/L Account Name", width: 200, render: (r) => r.accountName },
    { id: "date", header: "Posting Date", width: 100, render: (r) => date(r.date) },
    { id: "doc", header: "Document No.", width: 130, render: (r) => r.documentNo },
    { id: "debit", header: "Debit Amount", width: 120, align: "end", render: (r) => r.debit },
    { id: "credit", header: "Credit Amount", width: 120, align: "end", render: (r) => r.credit },
    { id: "cur", header: "Source Currency Code", width: 100, render: (r) => r.currency },
    {
      id: "src",
      header: "Source Currency Amount",
      width: 130,
      align: "end",
      render: (r) => (r.group ? "" : amount(r.sourceAmount, r.currency)),
    },
  ];
  const related = loaded.data?.related ?? [];

  return (
    <DialogBody className={s.body}>
      <DialogTitle>Posting Preview</DialogTitle>
      <DialogContent className={s.content}>
        {loaded.loading ? (
          <Spinner size="small" />
        ) : loaded.error ? (
          <MessageBar intent="error">
            <MessageBarBody>{loaded.error}</MessageBarBody>
          </MessageBar>
        ) : (
          <>
            {loaded.data?.note && (
              <MessageBar intent="info" layout="multiline">
                <MessageBarBody>{loaded.data.note}</MessageBarBody>
              </MessageBar>
            )}
            <FieldGrid
              left={
                <SwitchField label="Show Hierarchical View" checked={hierarchical} onChange={hierarchicalView.set} />
              }
            />
            <section className={s.part} aria-label="G/L Entries">
              <Text className={s.partTitle}>G/L Entries</Text>
              <DataTable
                label="G/L Entries"
                rows={rows}
                columns={columns}
                rowKey={(r) => r.key}
                selectedKey={selected}
                onSelect={(r) => setSelected(r.key)}
                rowStrong={(r) => r.group}
                level={(r) => (hierarchical && !r.group ? 1 : 0)}
                tree={
                  hierarchical ? { expanded: (r) => (r.group ? open.has(r.key) : null), onToggle: toggle } : undefined
                }
              />
            </section>
            <FastTab title="Related Entries" defaultOpen={false}>
              <DataTable
                label="Related Entries"
                rows={related}
                columns={[
                  { id: "table", header: "Related Entries", width: 240, render: (r) => r.table },
                  { id: "count", header: "No. of Entries", width: 120, align: "end", render: (r) => String(r.count) },
                ]}
                rowKey={(r) => r.table}
              />
            </FastTab>
          </>
        )}
      </DialogContent>
      <DialogActions>
        <Button
          appearance="primary"
          disabled={!props.canPost || props.busy || loaded.loading || loaded.error !== null}
          onClick={props.onPost}
        >
          Post
        </Button>
        <Button disabled={props.busy} onClick={props.onClose}>
          Close
        </Button>
      </DialogActions>
    </DialogBody>
  );
}
