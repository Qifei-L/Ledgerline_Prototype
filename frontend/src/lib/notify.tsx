import { createContext, useCallback, useContext, useId, useMemo, type ReactNode } from "react";
import {
  Toast,
  ToastBody,
  ToastTitle,
  Toaster,
  useToastController,
  type ToastIntent,
} from "@fluentui/react-components";

export interface NotifyApi {
  success: (title: string, body?: string) => void;
  error: (title: string, body?: string) => void;
  info: (title: string, body?: string) => void;
  warning: (title: string, body?: string) => void;
}

const noop: NotifyApi = {
  success: () => undefined,
  error: () => undefined,
  info: () => undefined,
  warning: () => undefined,
};

const NotifyContext = createContext<NotifyApi>(noop);

export function NotifyProvider(props: { children: ReactNode }) {
  const toasterId = useId();
  const { dispatchToast } = useToastController(toasterId);

  const show = useCallback(
    (intent: ToastIntent, title: string, body?: string) => {
      dispatchToast(
        <Toast>
          <ToastTitle>{title}</ToastTitle>
          {body ? <ToastBody>{body}</ToastBody> : null}
        </Toast>,
        { intent, timeout: intent === "error" ? 6000 : 3500 },
      );
    },
    [dispatchToast],
  );

  const api = useMemo<NotifyApi>(
    () => ({
      success: (t, b) => show("success", t, b),
      error: (t, b) => show("error", t, b),
      info: (t, b) => show("info", t, b),
      warning: (t, b) => show("warning", t, b),
    }),
    [show],
  );

  return (
    <NotifyContext.Provider value={api}>
      <Toaster toasterId={toasterId} position="top-end" pauseOnHover />
      {props.children}
    </NotifyContext.Provider>
  );
}

export function useNotify(): NotifyApi {
  return useContext(NotifyContext);
}
