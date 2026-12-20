import { useState } from "react";
import { useParams } from "react-router-dom";
import { PeopleAddRegular, PlayRegular, StopRegular } from "@fluentui/react-icons";
import {
  APPROVAL_DOC_KINDS,
  APPROVER_TYPES,
  WORKFLOW_TEMPLATES,
  setupApi,
  type ApprovalUserSetup,
  type WorkflowRule,
  type WorkflowUserGroup,
} from "../../api/setup";
import { amount, label } from "../../lib/format";
import { adminApi } from "../../api/admin";
import { useLoad } from "../../lib/useLoad";
import type { Column } from "../../templates/parts/DataTable";
import { RecordDialog, SetupList, bool, num, opt, str, type Form } from "./SetupList";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const yes = (v: boolean, l: string) => <ReadOnlyCheck checked={v} label={l} />;

function useMembers(book: string) {
  const loaded = useLoad(() => adminApi.members(book), [book]);
  const all = loaded.data ?? [];
  const options = all.map((m) => ({ id: m.user_id, code: m.name, name: m.email }));
  const byId = new Map(all.map((m) => [m.user_id, m.name]));
  return { loaded, options, name: (id: string | null) => (id === null ? "" : (byId.get(id) ?? "")) };
}

export function ApprovalUsersPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => setupApi.approvalUsers(book), [book, n]);
  const m = useMembers(book);
  const limit = (v: string, unlimited: boolean) => (unlimited ? "" : amount(v));
  const columns: Column<ApprovalUserSetup>[] = [
    { id: "user", header: "User ID", width: 120, render: (r) => m.name(r.user_id) },
    { id: "appr", header: "Approver ID", width: 120, render: (r) => m.name(r.approver_id) },
    {
      id: "sl",
      header: "Sales Amount Approval Limit",
      width: 120,
      align: "end",
      render: (r) => limit(r.sales_approval_limit, r.unlimited_sales),
    },
    {
      id: "su",
      header: "Unlimited Sales Approval",
      width: 90,
      render: (r) => yes(r.unlimited_sales, "Unlimited Sales Approval"),
    },
    {
      id: "pl",
      header: "Purchase Amount Approval Limit",
      width: 120,
      align: "end",
      render: (r) => limit(r.purchase_approval_limit, r.unlimited_purchase),
    },
    {
      id: "pu",
      header: "Unlimited Purchase Approval",
      width: 90,
      render: (r) => yes(r.unlimited_purchase, "Unlimited Purchase Approval"),
    },
    {
      id: "rl",
      header: "Request Amount Approval Limit",
      width: 120,
      align: "end",
      render: (r) => limit(r.request_approval_limit, r.unlimited_request),
    },
    {
      id: "ru",
      header: "Unlimited Request Approval",
      width: 90,
      render: (r) => yes(r.unlimited_request, "Unlimited Request Approval"),
    },
    { id: "sub", header: "Substitute", width: 110, render: (r) => m.name(r.substitute_id) },
    {
      id: "adm",
      header: "Approval Administrator",
      width: 90,
      render: (r) => yes(r.approval_administrator, "Approval Administrator"),
    },
  ];
  const toSetup = (f: Form, user: string): ApprovalUserSetup => ({
    user_id: user,
    approver_id: opt(f, "appr"),
    sales_approval_limit: str(f, "sl"),
    purchase_approval_limit: str(f, "pl"),
    request_approval_limit: str(f, "rl"),
    unlimited_sales: bool(f, "su"),
    unlimited_purchase: bool(f, "pu"),
    unlimited_request: bool(f, "ru"),
    substitute_id: opt(f, "sub"),
    approval_administrator: bool(f, "adm"),
  });
  return (
    <SetupList<ApprovalUserSetup>
      title="Approval User Setup"
      rows={loaded.data ?? []}
      rowKey={(r) => r.user_id}
      columns={columns}
      search={(r) => m.name(r.user_id)}
      fields={[
        { key: "user", label: "User ID", kind: "lookup", options: m.options, required: true, createOnly: true },
        { key: "appr", label: "Approver ID", kind: "lookup", options: m.options },
        { key: "sl", label: "Sales Amount Approval Limit", kind: "decimal", required: true },
        { key: "su", label: "Unlimited Sales Approval", kind: "bool" },
        { key: "pl", label: "Purchase Amount Approval Limit", kind: "decimal", required: true },
        { key: "pu", label: "Unlimited Purchase Approval", kind: "bool" },
        { key: "rl", label: "Request Amount Approval Limit", kind: "decimal", required: true },
        { key: "ru", label: "Unlimited Request Approval", kind: "bool" },
        { key: "sub", label: "Substitute", kind: "lookup", options: m.options },
        { key: "adm", label: "Approval Administrator", kind: "bool" },
      ]}
      toForm={(r) =>
        r
          ? {
              user: r.user_id,
              appr: r.approver_id,
              sl: r.sales_approval_limit,
              su: r.unlimited_sales,
              pl: r.purchase_approval_limit,
              pu: r.unlimited_purchase,
              rl: r.request_approval_limit,
              ru: r.unlimited_request,
              sub: r.substitute_id,
              adm: r.approval_administrator,
            }
          : {
              user: null,
              appr: null,
              sl: "0",
              su: false,
              pl: "0",
              pu: false,
              rl: "0",
              ru: false,
              sub: null,
              adm: false,
            }
      }
      onCreate={(f) => setupApi.putApprovalUser(book, toSetup(f, str(f, "user")))}
      onUpdate={(r, f) => setupApi.putApprovalUser(book, toSetup(f, r.user_id))}
      // BACKEND-GAP(missing): removing a user from approval user setup.
      reload={() => setN((x) => x + 1)}
      loading={(loaded.loading && !loaded.data) || (m.loaded.loading && !m.loaded.data)}
      error={loaded.error ?? m.loaded.error}
    />
  );
}

export function WorkflowUserGroupsPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => setupApi.userGroups(book), [book, n]);
  const m = useMembers(book);
  const [adding, setAdding] = useState<WorkflowUserGroup | null>(null);
  const all = loaded.data ?? [];
  return (
    <SetupList<WorkflowUserGroup>
      title="Workflow User Groups"
      rows={all}
      rowKey={(r) => r.system_id}
      columns={[
        { id: "code", header: "Code", width: 140, render: (r) => r.document_no },
        { id: "desc", header: "Description", width: 320, render: (r) => r.description },
      ]}
      search={(r) => `${r.document_no} ${r.description}`}
      fields={[
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "description", label: "Description", required: true },
      ]}
      toForm={(r) => (r ? { code: r.document_no, description: r.description } : { code: "", description: "" })}
      onCreate={(f) =>
        setupApi.putUserGroup(book, {
          document_no: str(f, "code").toUpperCase(),
          description: str(f, "description"),
        })
      }
      onUpdate={(r, f) => setupApi.putUserGroup(book, { ...r, description: str(f, "description") })}
      // BACKEND-GAP(missing): listing a group's members, removing a member, deleting a group.
      groups={(current) => [
        {
          label: "Group",
          actions: [
            {
              label: "Add Member...",
              icon: <PeopleAddRegular />,
              disabled: !current,
              onClick: () => setAdding(current),
            },
          ],
        },
      ]}
      extra={
        <RecordDialog
          open={adding !== null}
          title={`Add Member to ${adding?.document_no ?? ""}`}
          editing={false}
          initial={{ user: null, seq: "1" }}
          fields={[
            { key: "user", label: "User Name", kind: "lookup", options: m.options, required: true },
            { key: "seq", label: "Sequence No.", kind: "integer", required: true },
          ]}
          onClose={() => setAdding(null)}
          onSave={async (f) => {
            if (adding)
              await setupApi.addGroupMember(book, adding.document_no, {
                user_id: str(f, "user"),
                sequence_no: num(f, "seq") ?? 1,
              });
            setAdding(null);
          }}
        />
      }
      reload={() => setN((x) => x + 1)}
      loading={(loaded.loading && !loaded.data) || (m.loaded.loading && !m.loaded.data)}
      error={loaded.error ?? m.loaded.error}
    />
  );
}

export function WorkflowsPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(() => Promise.all([setupApi.workflows(book), setupApi.userGroups(book)]), [book, n]);
  const m = useMembers(book);
  const [rows, groups] = loaded.data ?? [[], []];
  const groupCode = new Map(groups.map((g) => [g.system_id, g.document_no]));
  const columns: Column<WorkflowRule>[] = [
    { id: "code", header: "Code", width: 110, render: (r) => r.document_no },
    { id: "desc", header: "Description", width: 220, render: (r) => r.description },
    { id: "enabled", header: "Enabled", width: 70, render: (r) => yes(r.enabled, "Enabled") },
    { id: "tpl", header: "Template", width: 180, render: (r) => (r.template ? label(r.template) : "") },
    { id: "doc", header: "Document Type", width: 140, render: (r) => label(r.condition.doc_kind) },
    { id: "min", header: "Minimum Amount", width: 110, align: "end", render: (r) => amount(r.condition.min_amount) },
    { id: "type", header: "Approver Type", width: 160, render: (r) => label(r.approver_limit_type) },
    { id: "appr", header: "Approver ID", width: 110, render: (r) => m.name(r.specific_approver) },
    {
      id: "grp",
      header: "Workflow User Group",
      width: 120,
      render: (r) => (r.user_group_id === null ? "" : (groupCode.get(r.user_group_id) ?? "")),
    },
    {
      id: "due",
      header: "Due Date Formula (Days)",
      width: 90,
      align: "end",
      render: (r) => (r.due_date_days === null ? "" : String(r.due_date_days)),
    },
    {
      id: "del",
      header: "Delegate After (Days)",
      width: 90,
      align: "end",
      render: (r) => (r.delegate_after_days === null ? "" : String(r.delegate_after_days)),
    },
  ];
  const choice = (values: readonly string[]) => values.map((v) => ({ value: v, text: label(v) }));
  const toRule = (f: Form, base: { system_id: number; enabled: boolean }): WorkflowRule => ({
    system_id: base.system_id,
    document_no: str(f, "code").toUpperCase(),
    description: str(f, "desc"),
    enabled: base.enabled,
    template: opt(f, "tpl"),
    condition: { doc_kind: str(f, "doc"), min_amount: opt(f, "min"), currency: opt(f, "cur")?.toUpperCase() ?? null },
    limit_kind: (str(f, "limit") || "purchase") as WorkflowRule["limit_kind"],
    approver_limit_type: str(f, "type"),
    specific_approver: opt(f, "appr"),
    user_group_id: num(f, "grp"),
    due_date_days: num(f, "due"),
    delegate_after_days: num(f, "del"),
  });
  return (
    <SetupList<WorkflowRule>
      title="Workflows"
      rows={rows}
      rowKey={(r) => r.system_id}
      columns={columns}
      search={(r) => `${r.document_no} ${r.description}`}
      fields={[
        { key: "code", label: "Code", required: true, createOnly: true },
        { key: "desc", label: "Description", required: true },
        {
          key: "tpl",
          label: "Template",
          kind: "choice",
          choices: [{ value: "", text: "" }, ...choice(WORKFLOW_TEMPLATES)],
        },
        { key: "doc", label: "Document Type", kind: "choice", choices: choice(APPROVAL_DOC_KINDS) },
        { key: "min", label: "Minimum Amount", kind: "decimal" },
        { key: "cur", label: "Currency Code" },
        { key: "limit", label: "Approval Limit", kind: "choice", choices: choice(["sales", "purchase", "request"]) },
        { key: "type", label: "Approver Type", kind: "choice", choices: choice(APPROVER_TYPES) },
        { key: "appr", label: "Approver ID", kind: "lookup", options: m.options },
        {
          key: "grp",
          label: "Workflow User Group",
          kind: "lookup",
          options: groups.map((g) => ({ id: g.system_id, code: g.document_no, name: g.description })),
        },
        { key: "due", label: "Due Date Formula (Days)", kind: "integer" },
        { key: "del", label: "Delegate After (Days)", kind: "integer" },
      ]}
      toForm={(r) =>
        r
          ? {
              code: r.document_no,
              desc: r.description,
              tpl: r.template ?? "",
              doc: r.condition.doc_kind,
              min: r.condition.min_amount ?? "",
              cur: r.condition.currency ?? "",
              limit: r.limit_kind,
              type: r.approver_limit_type,
              appr: r.specific_approver,
              grp: r.user_group_id,
              due: r.due_date_days === null ? "" : String(r.due_date_days),
              del: r.delegate_after_days === null ? "" : String(r.delegate_after_days),
            }
          : {
              code: "",
              desc: "",
              tpl: "purchase_invoice_approval",
              doc: "purchase_invoice",
              min: "",
              cur: "",
              limit: "purchase",
              type: "approver_chain",
              appr: null,
              grp: null,
              due: "",
              del: "",
            }
      }
      onCreate={(f) => {
        const { system_id: _omit, ...rule } = toRule(f, { system_id: 0, enabled: false });
        void _omit;
        return setupApi.putWorkflow(book, rule);
      }}
      onUpdate={(r, f) => setupApi.putWorkflow(book, { ...toRule(f, r), document_no: r.document_no })}
      // BACKEND-GAP(missing): deleting a workflow (disable it instead).
      groups={(current) => [
        {
          label: "Workflow",
          actions: [
            {
              label: "Enable",
              icon: <PlayRegular />,
              disabled: !current || current.enabled,
              onClick: () =>
                current && setupApi.enableWorkflow(book, current.document_no, true).then(() => setN((x) => x + 1)),
            },
            {
              label: "Disable",
              icon: <StopRegular />,
              disabled: !current || !current.enabled,
              onClick: () =>
                current && setupApi.enableWorkflow(book, current.document_no, false).then(() => setN((x) => x + 1)),
            },
          ],
        },
      ]}
      reload={() => setN((x) => x + 1)}
      loading={(loaded.loading && !loaded.data) || (m.loaded.loading && !m.loaded.data)}
      error={loaded.error ?? m.loaded.error}
    />
  );
}
