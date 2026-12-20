import { useMemo } from "react";
import { bankApi, type BankPostingGroup } from "../api/bank";
import { useLoad } from "./useLoad";

export function useBankGroupAccounts(book: string): ReadonlySet<number> {
  const loaded = useLoad(() => bankApi.postingGroups(book).catch(() => [] as BankPostingGroup[]), [book]);
  return useMemo(() => new Set((loaded.data ?? []).map((g) => g.gl_account)), [loaded.data]);
}
