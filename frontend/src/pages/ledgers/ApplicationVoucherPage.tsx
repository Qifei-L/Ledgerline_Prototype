import { useEffect, useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import { AddRegular, ArrowUndoRegular, CheckmarkCircleRegular, DeleteRegular } from "@fluentui/react-icons";
import {
  arApApi,
  type ApplicationVoucher,
  type ApplicationVoucherLine,
  type CvEntry,
  type PartyKind,
} from "../../api/arAp";
import { isDecimal, isPositiveDecimal, sumDecimals } from "../../lib/decimal";
import { amount, documentType } from "../../lib/format";
import { withTrailingBlank } from "../../lib/lineKeys";
import { POSTING_DATE_INFO, today } from "../../lib/period";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { useSession } from "../../session";
import { DocumentPage } from "../../templates/DocumentPage";
import { CellLookup, CellText } from "../../templates/parts/Cells";
import { ConfirmDialog, PostedDialog } from "../../templates/parts/ConfirmDialog";
import { useRunAction } from "../../templates/parts/ErrorDialog";
import { DocumentCheckFactBox, FactBoxPane, type DocumentIssue } from "../../templates/parts/FactBox";
import { LinesGrid, type LineColumn } from "../../templates/parts/LinesGrid";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, LookupField, TextField } from "../../templates/parts/Field";
import { SeriesNoField } from "../../templates/parts/SeriesNoField";
import type { SaveState } from "../../templates/parts/PageHeader";

interface AppLineDraft {
  line_no: number;
  applying_entry_id: number | null;
  target_entry_id: number | null;
  amount: string;
  memo: string;
}

const blankLine = (line_no: number): AppLineDraft => ({ line_no, applying_entry_id: null, target_entry_id: null, amount: "", memo: "" });
const isBlank = (l: AppLineDraft) =>
  l.applying_entry_id === null && l.target_entry_id === null && l.amount.trim() === "" && l.memo.trim() === "";
const nextLineNo = (lines: AppLineDraft[]) => Math.max(0, ...lines.map((l) => l.line_no)) + 10000;
const withBlank = (lines: AppLineDraft[]) => withTrailingBlank(lines, isBlank, (ls) => blankLine(ls.length ? nextLineNo(ls) : 10000));
const positive = isPositiveDecimal;

export function ApplicationVoucherPage(props: { kind: PartyKind }) {
  const navigate = useNavigate();
  const { book = "", id = "new" } = useParams();
  const { bookPreferences } = useSession();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const isCust = props.kind === "customer";
  const basePath = isCust ? "sales/application-vouchers" : "purchases/application-vouchers";
  const caption = isCust ? "Customer Application Voucher" : "Vendor Application Voucher";
  const isNew = id === "new";

  const loaded = useLoad(
    () =>
      Promise.all([
        isNew ? Promise.resolve(null) : arApApi.appVoucher(book, props.kind, Number(id)),
        arApApi.parties(book, props.kind),
      ]),
    [book, id, props.kind],
  );

  const [voucher, parties] = loaded.data ?? [null, []];
  const [rec, setRec] = useState<ApplicationVoucher | null>(null);
  const active = rec ?? voucher;
  const readOnly = active !== null && active.status !== "draft";

  const [partyId, setPartyId] = useState<number | null>(null);
  const [docNo, setDocNo] = useState("");
  const [postingDate, setPostingDate] = useState(() => bookPreferences?.work_date ?? today());
  const [description, setDescription] = useState("");
  const [lines, setLines] = useState<AppLineDraft[]>(() => withBlank([]));
  const [selectedLine, setSelectedLine] = useState<number | null>(10000);
  const [openEntries, setOpenEntries] = useState<CvEntry[]>([]);
  const [save, setSave] = useState<SaveState>("saved");
  const runner = useRunAction();
  const busy = runner.busy;
  const [error, setError] = useState<string | null>(null);
  const [confirm, setConfirm] = useState<"void" | "delete" | null>(null);
  const [posted, setPosted] = useState<ApplicationVoucher | null>(null);

  const showVoucher = (v: ApplicationVoucher) => {
    setRec(v);
    setPartyId(v.party_id);
    setDocNo(v.document_no);
    setPostingDate(v.posting_date);
    setDescription(v.description);
    const shown = v.lines.map((l) => ({
      line_no: l.line_no,
      applying_entry_id: l.applying_entry_id,
      target_entry_id: l.target_entry_id,
      amount: l.amount,
      memo: l.memo,
    }));
    setLines(v.status === "draft" ? withBlank(shown) : shown);
    setSelectedLine(shown[0]?.line_no ?? null);
  };

  useEffect(() => {
    if (voucher) showVoucher(voucher);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [voucher]);

  useEffect(() => {
    if (!partyId) {
      setOpenEntries([]);
      return;
    }
    arApApi
      .entries(book, props.kind, { kind: props.kind, party_id: partyId, open: readOnly ? undefined : true })
      .then(setOpenEntries)
      .catch(() => setOpenEntries([]));
  }, [book, props.kind, partyId, readOnly]);

  const entryOptions = useMemo(
    () =>
      openEntries.map((e) => ({
        id: e.system_id,
        code: e.document_no,
        name: e.doc_type ? documentType(e.doc_type) : "Entry",
        extra: [e.external_document_no ?? "", amount(e.remaining_foreign), e.original_foreign.currency],
      })),
    [openEntries],
  );

  const buildReq = () => {
    if (!partyId) throw new Error(`Choose a ${props.kind}.`);
    if (active && !docNo.trim()) throw new Error("Document No. is required.");
    const valid: ApplicationVoucherLine[] = lines
      .filter((l) => l.applying_entry_id && l.target_entry_id && isPositiveDecimal(l.amount))
      .map((l, idx) => ({
        line_no: (idx + 1) * 10000,
        applying_entry_id: l.applying_entry_id!,
        target_entry_id: l.target_entry_id!,
        amount: l.amount.trim(),
        memo: l.memo.trim(),
      }));
    if (valid.length === 0) throw new Error("Add at least one valid application line.");
    return {
      party_kind: props.kind,
      party_id: partyId,
      document_no: docNo.trim(),
      posting_date: postingDate,
      description: description.trim(),
      lines: valid,
    };
  };

  const saveDraft = async (): Promise<ApplicationVoucher> => {
    const req = buildReq();
    setSave("saving");
    if (!active) {
      const created = await arApApi.createAppVoucher(book, props.kind, req);
      setRec(created);
      setDocNo(created.document_no);
      setSave("saved");
      window.history.replaceState(window.history.state, "", `${bookPath}/${basePath}/${created.system_id}`);
      return created;
    }
    const updated = await arApApi.updateAppVoucher(book, props.kind, active.system_id, req);
    setRec(updated);
    setSave("saved");
    return updated;
  };

  const handlePost = () =>
    runner.run(async () => {
      setError(null);
      const saved = await saveDraft();
      setPosted(await arApApi.postAppVoucher(book, props.kind, saved.system_id));
    }, `The ${caption.toLowerCase()} can't be posted`);

  const handleVoid = () =>
    runner.run(async () => {
      if (!active) return;
      setConfirm(null);
      setError(null);
      const voided = await arApApi.voidAppVoucher(book, props.kind, active.system_id, {
        void_date: bookPreferences?.work_date ?? today(),
        mode: "reverse",
      });
      setRec(voided);
    }, `The ${caption.toLowerCase()} can't be voided`);

  const handleDelete = () =>
    runner.run(async () => {
      if (!active) return;
      setConfirm(null);
      await arApApi.deleteAppVoucher(book, props.kind, active.system_id);
      navigate(`${bookPath}/${basePath}`, { replace: true });
    }, `The ${caption.toLowerCase()} can't be deleted`);

  const patchLine = (lineNo: number, patch: Partial<AppLineDraft>) =>
    setLines((prev) => withBlank(prev.map((l) => (l.line_no === lineNo ? { ...l, ...patch } : l))));
  const addLine = () => {
    const next = withBlank(lines);
    setLines(next);
    setSelectedLine(next[next.length - 1].line_no);
  };
  const deleteRow = (lineNo: number) => setLines((prev) => withBlank(prev.filter((l) => l.line_no !== lineNo)));
  const lineActive = (l: AppLineDraft) => !isBlank(l) || l.line_no === selectedLine;
  const entryHeaders = ["Document No.", "Document Type", "External Document No.", "Remaining Amount", "Currency Code"];
  const filled = lines.filter((l) => !isBlank(l));
  const issues: DocumentIssue[] =
    readOnly || filled.length === 0
      ? []
      : [
          ...(active && docNo.trim() === "" ? [{ text: "Document No. must have a value." }] : []),
          ...(partyId === null ? [{ text: `${isCust ? "Customer" : "Vendor"} must have a value.` }] : []),
          ...filled.flatMap((l, i) => {
            const open = () => setSelectedLine(l.line_no);
            return [
              ...(l.applying_entry_id === null ? [{ text: `Line ${i + 1}: Choose the applying entry.`, onOpen: open }] : []),
              ...(l.target_entry_id === null ? [{ text: `Line ${i + 1}: Choose the target entry.`, onOpen: open }] : []),
              ...(!positive(l.amount) ? [{ text: `Line ${i + 1}: Enter an amount greater than zero.`, onOpen: open }] : []),
            ];
          }),
        ];

  const columns: LineColumn<AppLineDraft>[] = [
    {
      id: "applying",
      header: "Applying Entry (Payment / Credit)",
      width: 240,
      render: (l) => {
        if (readOnly) {
          const e = entryOptions.find((x) => x.id === l.applying_entry_id);
          return e ? `${e.code} · ${e.name}` : `#${l.applying_entry_id ?? ""}`;
        }
        return (
          <CellLookup
            label="Applying Entry"
            headers={entryHeaders}
            listTitle={`${isCust ? "Customer" : "Vendor"} Ledger Entries`}
            required={lineActive(l) && l.applying_entry_id === null}
            options={entryOptions}
            value={l.applying_entry_id}
            onPick={(v) => patchLine(l.line_no, { applying_entry_id: Number(v) })}
            onFocus={() => setSelectedLine(l.line_no)}
          />
        );
      },
    },
    {
      id: "target",
      header: "Target Entry (Invoice)",
      width: 240,
      render: (l) => {
        if (readOnly) {
          const e = entryOptions.find((x) => x.id === l.target_entry_id);
          return e ? `${e.code} · ${e.name}` : `#${l.target_entry_id ?? ""}`;
        }
        return (
          <CellLookup
            label="Target Entry"
            headers={entryHeaders}
            listTitle={`${isCust ? "Customer" : "Vendor"} Ledger Entries`}
            required={lineActive(l) && l.target_entry_id === null}
            options={entryOptions}
            value={l.target_entry_id}
            onPick={(v) => patchLine(l.line_no, { target_entry_id: Number(v) })}
            onFocus={() => setSelectedLine(l.line_no)}
          />
        );
      },
    },
    {
      id: "amount",
      header: "Amount to Apply",
      width: 140,
      align: "end",
      render: (l) =>
        readOnly ? (
          amount(l.amount)
        ) : (
          <CellText
            label="Amount"
            amount
            required={l.applying_entry_id !== null && l.target_entry_id !== null && !positive(l.amount)}
            invalid={l.amount.trim() !== "" && !isDecimal(l.amount)}
            value={l.amount}
            onChange={(v) => patchLine(l.line_no, { amount: v })}
            onFocus={() => setSelectedLine(l.line_no)}
          />
        ),
    },
    {
      id: "memo",
      header: "Memo",
      width: 220,
      render: (l) =>
        readOnly ? (
          l.memo
        ) : (
          <CellText
            label="Memo"
            value={l.memo}
            onChange={(v) => patchLine(l.line_no, { memo: v })}
            onFocus={() => setSelectedLine(l.line_no)}
          />
        ),
    },
  ];

  return (
    <>
      <DocumentPage
        caption={caption}
        title={active ? `${active.document_no} · ${active.description || caption}` : `${caption} (new)`}
        save={readOnly ? undefined : save}
        groups={[
          {
            label: "Posting",
            actions: readOnly
              ? [
                  {
                    label: "Void / Unapply",
                    icon: <ArrowUndoRegular />,
                    disabled: busy || active?.status !== "posted",
                    onClick: () => setConfirm("void"),
                  },
                ]
              : [
                  { label: "Post", icon: <CheckmarkCircleRegular />, disabled: busy, onClick: () => void handlePost() },
                  {
                    label: "Save Draft",
                    disabled: busy,
                    onClick: () =>
                      void saveDraft().catch((e) => {
                        setSave("error");
                        setError(e instanceof Error ? e.message : String(e));
                      }),
                  },
                  {
                    label: "Delete Draft",
                    icon: <DeleteRegular />,
                    disabled: busy || !active,
                    onClick: () => setConfirm("delete"),
                  },
                ],
          },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
        header={
          <>
            {error && (
              <MessageBar intent="error">
                <MessageBarBody>{error}</MessageBarBody>
              </MessageBar>
            )}
            <FastTab title="General">
              <FieldGrid
                left={
                  <>
                    {active ? (
                      <TextField label="Document No." required readOnly={readOnly} value={docNo} onChange={setDocNo} />
                    ) : (
                      <SeriesNoField
                        label="Document No."
                        usage={isCust ? "customer_application" : "vendor_application"}
                        date={postingDate}
                        value={docNo}
                        onChange={setDocNo}
                      />
                    )}
                    <LookupField
                      label={isCust ? "Customer" : "Vendor"}
                      required
                      options={parties.map((p) => ({ id: p.system_id, code: p.document_no, name: p.name }))}
                      value={partyId}
                      onPick={readOnly ? undefined : (v) => setPartyId(Number(v))}
                    />
                  </>
                }
                right={
                  <>
                    <TextField
                      label="Posting Date"
                      required
                      type="date"
                      readOnly={readOnly}
                      value={postingDate}
                      onChange={setPostingDate}
                      info={readOnly ? undefined : POSTING_DATE_INFO}
                    />
                    <TextField label="Description" readOnly={readOnly} value={description} onChange={setDescription} />
                  </>
                }
              />
            </FastTab>
          </>
        }
        lineActions={
          readOnly
            ? undefined
            : [
                {
                  label: "Manage",
                  actions: [
                    { label: "New Line", icon: <AddRegular />, onClick: addLine },
                    {
                      label: "Delete Line",
                      icon: <DeleteRegular />,
                      disabled: lines.length <= 1 || selectedLine === null,
                      onClick: () => selectedLine !== null && deleteRow(selectedLine),
                    },
                  ],
                },
              ]
        }
        lines={
          <LinesGrid
            rows={lines}
            columns={columns}
            rowKey={(l) => l.line_no}
            selectedKey={selectedLine}
            onSelect={(l) => setSelectedLine(l.line_no)}
            keys={
              readOnly
                ? undefined
                : {
                    onCopyAbove: (idx, _c, aria) => {
                      const above = lines[idx - 1];
                      const target = lines[idx];
                      if (!above || !target) return;
                      const k = aria.toLowerCase();
                      if (k.includes("applying")) patchLine(target.line_no, { applying_entry_id: above.applying_entry_id });
                      else if (k.includes("target")) patchLine(target.line_no, { target_entry_id: above.target_entry_id });
                      else if (k.includes("amount")) patchLine(target.line_no, { amount: above.amount });
                      else if (k.includes("memo")) patchLine(target.line_no, { memo: above.memo });
                    },
                    onDuplicateRow: (idx) => {
                      const src = lines[idx];
                      if (!src) return;
                      const nextNo = nextLineNo(lines);
                      setLines((prev) => withBlank([...prev.filter((l) => !isBlank(l)), { ...src, line_no: nextNo }]));
                      setSelectedLine(nextNo);
                    },
                    onDeleteRow: (idx) => {
                      const targetNo = lines[idx]?.line_no;
                      if (targetNo !== undefined && lines.length > 1) deleteRow(targetNo);
                    },
                    onAddRow: addLine,
                  }
            }
          />
        }
        totals={
          <FieldGrid
            left={null}
            right={
              <TextField
                label="Total Applied"
                value={amount(sumDecimals(lines.map((l) => (isDecimal(l.amount) ? l.amount : ""))))}
                number
                strong
                readOnly
              />
            }
          />
        }
        factbox={
          readOnly ? undefined : (
            <FactBoxPane>
              <DocumentCheckFactBox issues={issues} />
            </FactBoxPane>
          )
        }
      />

      <ConfirmDialog
        open={confirm === "void"}
        title="Void Application Voucher"
        busy={busy}
        onYes={() => void handleVoid()}
        onNo={() => setConfirm(null)}
      >
        {`Unapply all applications created by ${active?.document_no ?? ""}?`}
      </ConfirmDialog>
      <ConfirmDialog
        open={confirm === "delete"}
        title="Delete"
        busy={busy}
        onYes={() => void handleDelete()}
        onNo={() => setConfirm(null)}
      >
        {`Do you want to delete the ${caption.toLowerCase()}?`}
      </ConfirmDialog>
      <PostedDialog
        posted={posted && { number: posted.document_no }}
        noun={caption}
        listName={isCust ? "Customer Application Vouchers" : "Vendor Application Vouchers"}
        onOpen={() => {
          if (posted) showVoucher(posted);
          setPosted(null);
        }}
        onClose={() => posted && navigate(`${bookPath}/${basePath}`, selectAfterPost(String(posted.system_id)))}
      />
      {runner.dialog}

    </>
  );
}
