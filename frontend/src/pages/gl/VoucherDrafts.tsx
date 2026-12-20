import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, makeStyles } from "@fluentui/react-components";
import {
  AddRegular,
  DeleteRegular,
  DocumentCheckmarkRegular,
  EditRegular,
  HistoryRegular,
  PreviewLinkRegular,
} from "@fluentui/react-icons";
import { glApi, type VoucherDraft } from "../../api/gl";
import { date } from "../../lib/format";
import { useNotify } from "../../lib/notify";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { usePagedList } from "../../lib/usePagedList";
import { canPost, draftTotals } from "../../lib/voucher";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog, postQuestion } from "../../templates/parts/ConfirmDialog";
import { FactBox, FactBoxPane, FactRows } from "../../templates/parts/FactBox";
import { ErrorBanner, StatusBadge } from "../../templates/parts/UiStates";
import { PostingPreviewDialog, voucherPreview } from "./PostingPreviewDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

export function VoucherDraftsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const notify = useNotify();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [reload, setReload] = useState(0);
  const list = usePagedList((q) => glApi.draftsPage(book, q), [book, reload]);
  const [selected, setSelected] = useState<number | null>(null);
  const [confirm, setConfirm] = useState<"post" | "delete" | "preview" | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const rows = list.rows;
  const current = rows.find((d) => d.id === selected) ?? rows[0] ?? null;
  const open = (d: VoucherDraft) => navigate(`${bookPath}/gl/vouchers/drafts/${d.id}`);

  const run = async (what: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await what();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
      setConfirm(null);
    }
  };
  const create = () => navigate(`${bookPath}/gl/vouchers/drafts/new`);
  const post = () =>
    void run(async () => {
      if (!current) return;
      const res = await glApi.postDraft(book, current.id);
      notify.success(`Posted voucher ${res.document_no}`);
      navigate(`${bookPath}/gl/vouchers`, selectAfterPost(res.transaction_id));
    });
  const remove = () =>
    void run(async () => {
      if (!current) return;
      await glApi.deleteDraft(book, current.id);
      notify.info(current.document_no ? `Deleted voucher ${current.document_no}` : "Deleted the voucher");
      setReload((n) => n + 1);
    });

  // BACKEND-GAP(field): External Document No. and Assigned User ID are not on a draft (GET
  // gl/vouchers/drafts); a posted voucher has an external document no.
  const columns: Column<VoucherDraft>[] = [
    {
      id: "no",
      header: "No.",
      width: 140,
      render: (d) => (
        <Link className={s.link} onClick={() => open(d)}>
          {d.document_no || "(numbered on posting)"}
        </Link>
      ),
    },
    { id: "date", header: "Posting Date", width: 110, render: (d) => date(d.posting_date) },
    { id: "desc", header: "Description", width: 300, render: (d) => d.description },
    { id: "amount", header: "Amount", width: 130, align: "end", render: (d) => draftTotals(d.lines).debit },
  ];

  const currentTotals = current ? draftTotals(current.lines) : null;
  const factbox = current ? (
    <FactBoxPane book={book} recordKey={{ gl: { voucher: current.id } }}>
      <FactBox title="Voucher Details">
        <FactRows
          rows={[
            ["No.", current.document_no],
            ["Status", <StatusBadge status="draft" />],
            ["Posting Date", date(current.posting_date)],
            ["Total Debit", currentTotals?.debit ?? "0.00"],
            ["Total Credit", currentTotals?.credit ?? "0.00"],
            ["Lines", String(current.lines.length)],
          ]}
        />
      </FactBox>
    </FactBoxPane>
  ) : undefined;

  return (
    <>
      <ListPage
        caption="Journal Vouchers"
        title="Journal Vouchers"
        list={list}
        quick={[
          { label: "New", icon: <AddRegular />, disabled: busy, onClick: create },
          { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
          { label: "Delete", icon: <DeleteRegular />, disabled: !current || busy, onClick: () => setConfirm("delete") },
        ]}
        groups={[
          {
            label: "Posting",
            actions: [
              {
                label: "Post",
                icon: <DocumentCheckmarkRegular />,
                disabled: !current || !canPost(current.lines) || busy,
                onClick: () => setConfirm("post"),
              },
              {
                label: "Preview Posting",
                icon: <PreviewLinkRegular />,
                disabled: !current || busy,
                onClick: () => setConfirm("preview"),
              },
            ],
          },
          {
            label: "Voucher",
            actions: [
              {
                label: "Posted Journal Vouchers",
                icon: <HistoryRegular />,
                onClick: () => navigate(`${bookPath}/gl/vouchers`),
              },
            ],
          },
        ]}
        factbox={factbox}
        error={list.error}
        onRetry={() => setReload((n) => n + 1)}
      >
        <ErrorBanner message={error} onDismiss={() => setError(null)} />
        <DataTable
          label="Journal Vouchers"
          layoutKey="gl.vouchers.drafts"
          rows={rows}
          columns={columns}
          rowKey={(d) => d.id}
          selectedKey={current?.id ?? null}
          onSelect={(d) => setSelected(d.id)}
          onOpen={open}
          paging={list}
          rowActions={(d) => [
            { label: "Edit", icon: <EditRegular />, onClick: () => open(d) },
            {
              label: "Post",
              icon: <DocumentCheckmarkRegular />,
              disabled: !canPost(d.lines) || busy,
              onClick: () => {
                setSelected(d.id);
                setConfirm("post");
              },
            },
            {
              label: "Delete",
              icon: <DeleteRegular />,
              disabled: busy,
              onClick: () => {
                setSelected(d.id);
                setConfirm("delete");
              },
            },
          ]}
        />
      </ListPage>
      <ConfirmDialog open={confirm === "post"} title="Post" busy={busy} onYes={post} onNo={() => setConfirm(null)}>
        {current ? postQuestion("Journal Voucher", current.document_no) : ""}
      </ConfirmDialog>
      <PostingPreviewDialog
        open={confirm === "preview" && current !== null}
        load={() => voucherPreview(book, current!.id)}
        canPost={current !== null && canPost(current.lines)}
        busy={busy}
        onPost={post}
        onClose={() => setConfirm(null)}
      />
      <ConfirmDialog
        open={confirm === "delete"}
        title="Delete"
        busy={busy}
        onYes={remove}
        onNo={() => setConfirm(null)}
      >
        {current ? (current.document_no ? `Do you want to delete voucher ${current.document_no}?` : "Do you want to delete this voucher?") : ""}
      </ConfirmDialog>
    </>
  );
}
