import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, MessageBar, MessageBarBody, makeStyles } from "@fluentui/react-components";
import { AddRegular, DeleteRegular, EditRegular, TagMultipleRegular } from "@fluentui/react-icons";
import { inventoryApi, type ItemCategory } from "../../api/inventory";
import { useLoad } from "../../lib/useLoad";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FactBox, FactBoxPane } from "../../templates/parts/FactBox";
import { CategoryAttributesFacts, loadCategoryAttributes } from "./CategoryCard";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

function treeOrder(all: ItemCategory[]): { cat: ItemCategory; depth: number }[] {
  const codes = new Set(all.map((c) => c.code));
  const children = (parent: string | null) =>
    all
      .filter((c) => (parent === null ? c.parent === null || !codes.has(c.parent) : c.parent === parent))
      .sort((a, b) => a.code.localeCompare(b.code));
  const out: { cat: ItemCategory; depth: number }[] = [];
  const walk = (parent: string | null, depth: number) => {
    for (const c of children(parent)) {
      out.push({ cat: c, depth });
      if (depth < 20) walk(c.code, depth + 1);
    }
  };
  walk(null, 0);
  return out;
}

export function CategoriesPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [reload, setReload] = useState(0);
  const loaded = useLoad(() => inventoryApi.categories(book), [book, reload]);
  const [selected, setSelected] = useState<string | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const rows = treeOrder(loaded.data ?? []);
  const current = rows.find((r) => r.cat.code === selected)?.cat ?? rows[0]?.cat ?? null;
  const attrs = useLoad(
    () => (current ? loadCategoryAttributes(book, current.code) : Promise.resolve(null)),
    [book, current?.code],
  );
  const open = (c: ItemCategory) => navigate(`${bookPath}/inventory/categories/${encodeURIComponent(c.code)}`);

  const columns: Column<{ cat: ItemCategory; depth: number }>[] = [
    {
      id: "code",
      header: "Code",
      width: 180,
      render: (r) => (
        <span style={{ paddingLeft: `${r.depth * 16}px` }}>
          <Link className={s.link} onClick={() => open(r.cat)}>
            {r.cat.code}
          </Link>
        </span>
      ),
    },
    { id: "name", header: "Description", width: 280, render: (r) => r.cat.name },
    { id: "parent", header: "Parent Category", width: 140, defaultHidden: true, render: (r) => r.cat.parent ?? "" },
  ];

  return (
    <>
      <ListPage
        caption="Item Categories"
        title="Item Categories"
        quick={[
          { label: "New", icon: <AddRegular />, onClick: () => navigate(`${bookPath}/inventory/categories/new`) },
          { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
          { label: "Delete", icon: <DeleteRegular />, disabled: !current || busy, onClick: () => setDeleting(true) },
        ]}
        groups={[
          {
            label: "Category",
            actions: [
              {
                label: "Item Attributes",
                icon: <TagMultipleRegular />,
                onClick: () => navigate(`${bookPath}/inventory/attributes`),
              },
            ],
          },
        ]}
        factbox={
          <FactBoxPane>
            <FactBox title="Attributes">
              <CategoryAttributesFacts data={attrs.data ?? null} />
            </FactBox>
          </FactBoxPane>
        }
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="Item Categories"
          rows={rows}
          columns={columns}
          rowKey={(r) => r.cat.code}
          selectedKey={current?.code ?? null}
          onSelect={(r) => setSelected(r.cat.code)}
          onOpen={(r) => open(r.cat)}
        />
      </ListPage>
      <ConfirmDialog
        open={deleting}
        title="Delete"
        busy={busy}
        onYes={async () => {
          if (!current) return;
          setBusy(true);
          setError(null);
          try {
            await inventoryApi.deleteCategoryWithAttributes(book, current.code, false);
            setSelected(null);
            setReload((n) => n + 1);
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
          } finally {
            setBusy(false);
            setDeleting(false);
          }
        }}
        onNo={() => setDeleting(false)}
      >
        {`Delete item category ${current?.code ?? ""}?`}
      </ConfirmDialog>
    </>
  );
}
