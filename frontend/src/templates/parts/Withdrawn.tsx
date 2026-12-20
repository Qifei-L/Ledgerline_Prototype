import { EyeOffRegular, EyeRegular } from "@fluentui/react-icons";
import { useSession } from "../../session";
import type { Action } from "./ActionBar";

/** What a list can hold that the toggle hides: reversed entries, voided vouchers, or both. */
export type WithdrawnKind = "reversed" | "reversedVoided" | "voided";

const NOUN: Record<WithdrawnKind, string> = {
  reversed: "Reversed Entries",
  reversedVoided: "Reversed and Voided",
  voided: "Voided",
};

/**
 * The list toggle that shows or hides reversed and voided records (API `hide_withdrawn`), remembered per book and page.
 * `query` is the API filter; pages that filter on the client, or keep their own Show/Hide pair, use `show` and `set`.
 */
export function useWithdrawn(pageKey: string, kind: WithdrawnKind = "reversed") {
  const { activeBook, bookPreferences, patchBookPreferences } = useSession();
  const prefKey = `withdrawn.${pageKey}`;
  const stored = bookPreferences?.list_layouts?.[prefKey] as { show?: boolean } | undefined;
  const show = stored?.show === true;
  const set = (next: boolean) => {
    if (!activeBook || next === show) return;
    void patchBookPreferences(activeBook, { list_layouts: { [prefKey]: next ? { show: true } : null } }).catch(() => undefined);
  };
  const noun = NOUN[kind];
  const action: Action = {
    label: show ? `Hide ${noun}` : `Show ${noun}`,
    icon: show ? <EyeOffRegular /> : <EyeRegular />,
    onClick: () => set(!show),
  };
  return { show, set, action, query: { hide_withdrawn: show ? "false" : undefined } as Record<string, string | undefined> };
}
