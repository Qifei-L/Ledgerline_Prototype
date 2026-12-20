import { useState } from "react";
import { useParams } from "react-router-dom";
import { MessageBar, MessageBarBody, Switch } from "@fluentui/react-components";
import { setupApi, type ModuleState, type ModulesSetup } from "../../api/setup";
import { useLoad } from "../../lib/useLoad";
import { ListPage } from "../../templates/ListPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FactBox, FactBoxPane, FactRows, NothingToShow } from "../../templates/parts/FactBox";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { useAccounts } from "./GlSetup";

export const MODULE_NAMES: Record<string, string> = {
  ar_ap: "Receivables & Payables",
  bank: "Bank",
  tax: "Tax",
  inventory: "Inventory",
  trade: "Sales & Purchases",
  assets: "Fixed Assets",
  projects: "Projects",
  mfg: "Manufacturing",
  service: "Service",
};
const name = (k: string) => MODULE_NAMES[k] ?? k;

export function ModulesPage() {
  const { book = "" } = useParams();
  const loaded = useLoad(() => setupApi.modules(book), [book]);
  const accounts = useAccounts(book);
  const [rec, setRec] = useState<ModulesSetup | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [selected, setSelected] = useState<string | null>(null);
  const [turningOff, setTurningOff] = useState<ModuleState | null>(null);
  const shown = rec ?? loaded.data ?? null;
  const rows = shown?.modules ?? [];
  const current = rows.find((m) => m.key === selected) ?? rows[0] ?? null;

  const toggle = async (m: ModuleState, on: boolean) => {
    setBusy(m.key);
    try {
      setRec(await setupApi.setModules(book, { [m.key]: on }));
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(null);
    }
  };

  const columns: Column<ModuleState>[] = [
    { id: "name", header: "Module", width: 220, render: (m) => name(m.key) },
    {
      id: "on",
      header: "Enabled",
      width: 90,
      render: (m) => (
        <Switch
          checked={m.enabled}
          disabled={busy !== null}
          aria-label={`Enabled ${name(m.key)}`}
          onChange={(_, d) => (d.checked ? void toggle(m, true) : setTurningOff(m))}
        />
      ),
    },
    { id: "deps", header: "Requires", width: 280, render: (m) => m.dependencies.map(name).join(", ") },
  ];

  const blocked = (shown?.switch_blocked_accounts ?? []) as number[];
  return (
    <ListPage
      caption="Modules"
      title="Modules"
      factbox={
        <FactBoxPane>
          <FactBox title="Accounts Blocked by Switched-Off Modules">
            {blocked.length ? <FactRows rows={blocked.map((id) => [accounts.code(id), ""])} /> : <NothingToShow />}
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
      <ConfirmDialog
        open={turningOff !== null}
        title={`Turn off ${turningOff ? name(turningOff.key) : ""}?`}
        busy={busy !== null}
        yesLabel="Turn Off"
        onNo={() => setTurningOff(null)}
        onYes={() => {
          const m = turningOff;
          setTurningOff(null);
          if (m) void toggle(m, false);
        }}
      >
        The pages of this module will be hidden, and the G/L accounts it controls will be blocked for direct posting.
        You can turn it on again later.
      </ConfirmDialog>
      <DataTable
        label="Modules"
        rows={rows}
        columns={columns}
        rowKey={(m) => m.key}
        selectedKey={current?.key ?? null}
        onSelect={(m) => setSelected(m.key)}
      />
    </ListPage>
  );
}
