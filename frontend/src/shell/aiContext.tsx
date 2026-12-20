import { createContext, useContext, useLayoutEffect, type ReactNode } from "react";

export interface AiScreen {
  page: string;
  record: string | null;
  path: string;
}

interface AiShell {
  setScreen: (screen: AiScreen | null) => void;
  askAi: (prompt?: string) => void;
}

const AiContext = createContext<AiShell>({ setScreen: () => undefined, askAi: () => undefined });

export function AiShellProvider(props: AiShell & { children: ReactNode }) {
  return (
    <AiContext.Provider value={{ setScreen: props.setScreen, askAi: props.askAi }}>{props.children}</AiContext.Provider>
  );
}

export function useAskAi() {
  return useContext(AiContext).askAi;
}

export function useAiScreen(page: string, record: string | null, path: string) {
  const { setScreen } = useContext(AiContext);
  useLayoutEffect(() => {
    setScreen({ page, record, path });
    return () => setScreen(null);
  }, [setScreen, page, record, path]);
}
