import { useMemo, useState } from "react";
import { useParams } from "react-router-dom";
import { bankApi, type BankPostingGroup } from "../../api/bank";
import { glApi } from "../../api/gl";
import { ACCT_CLASSES, accountOptions } from "../../lib/accountFilter";
import { useLoad } from "../../lib/useLoad";
import { SetupList, num, str, type Form } from "../settings/SetupList";

export function BankPostingGroupsPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () => Promise.all([bankApi.postingGroups(book), glApi.accounts(book)]),
    [book, n],
  );
  const [groups, accounts] = loaded.data ?? [[], []];
  const accountById = useMemo(() => new Map(accounts.map((a) => [a.id, a])), [accounts]);
  const options = (f: Form) => accountOptions(accounts, { classes: ACCT_CLASSES.asset, includeId: num(f, "gl_account") });

  const body = (f: Form) => {
    const gl = num(f, "gl_account");
    if (gl === null) throw new Error("Choose a G/L account.");
    return { code: str(f, "code").toUpperCase(), description: str(f, "description"), gl_account: gl };
  };

  return (
    <SetupList<BankPostingGroup>
      title="Bank Account Posting Groups"
      rows={groups}
      rowKey={(r) => r.code}
      columns={[
        { id: "code", header: "Code", width: 140, render: (r) => r.code },
        { id: "desc", header: "Description", width: 240, render: (r) => r.description },
        { id: "gl", header: "G/L Account No.", width: 140, render: (r) => accountById.get(r.gl_account)?.code ?? "" },
        { id: "glname", header: "G/L Account Name", width: 240, render: (r) => accountById.get(r.gl_account)?.name ?? "" },
      ]}
      search={(r) => `${r.code} ${r.description} ${accountById.get(r.gl_account)?.code ?? ""}`}
      fields={[
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "description", label: "Description" },
        { key: "gl_account", label: "G/L Account No.", kind: "lookup", options, required: true },
      ]}
      toForm={(r) =>
        r
          ? { code: r.code, description: r.description, gl_account: r.gl_account }
          : { code: "", description: "", gl_account: null }
      }
      singleColumn
      onCreate={(f) => bankApi.createPostingGroup(book, body(f))}
      onUpdate={(_, f) => bankApi.updatePostingGroup(book, body(f))}
      onDelete={(r) => bankApi.deletePostingGroup(book, r.code)}
      deleteText={(r) => `Delete bank account posting group ${r.code}?`}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}
