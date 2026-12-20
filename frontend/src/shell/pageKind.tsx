import { createContext, useContext, useLayoutEffect, type ReactNode } from "react";

export type PageKind = "list" | "sheet";

const PageKindContext = createContext<(kind: PageKind) => void>(() => undefined);

export function PageKindProvider(props: { setKind: (kind: PageKind) => void; children: ReactNode }) {
  return <PageKindContext.Provider value={props.setKind}>{props.children}</PageKindContext.Provider>;
}

export function usePageKind(kind: PageKind) {
  const setKind = useContext(PageKindContext);
  useLayoutEffect(() => {
    setKind(kind);
  }, [setKind, kind]);
}
