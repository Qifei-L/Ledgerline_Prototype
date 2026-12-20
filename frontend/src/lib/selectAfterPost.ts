
import { useLocation } from "react-router-dom";

interface SelectState {
  select: string;
}

export function selectAfterPost(key: string): { replace: true; state: SelectState } {
  return { replace: true, state: { select: key } };
}

export function useSelectAfterPost(): string | null {
  const state = useLocation().state as Partial<SelectState> | null;
  return typeof state?.select === "string" ? state.select : null;
}
