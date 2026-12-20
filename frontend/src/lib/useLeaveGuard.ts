import { useContext, useEffect, useRef, useState } from "react";
import { UNSAFE_NavigationContext } from "react-router-dom";

export function useLeaveGuard(active: boolean) {
  const { navigator } = useContext(UNSAFE_NavigationContext);
  const [pending, setPending] = useState<(() => void) | null>(null);
  const free = useRef(false);

  useEffect(() => {
    if (!active) return;
    free.current = false;
    const push = navigator.push.bind(navigator);
    const replace = navigator.replace.bind(navigator);
    const go = navigator.go.bind(navigator);
    const hold = (run: () => void) => {
      if (free.current) {
        free.current = false;
        run();
      } else setPending(() => run);
    };
    navigator.push = (...a) => hold(() => push(...a));
    navigator.replace = (...a) => hold(() => replace(...a));
    navigator.go = (n) => hold(() => go(n));
    const warn = (e: BeforeUnloadEvent) => e.preventDefault();
    window.addEventListener("beforeunload", warn);
    return () => {
      navigator.push = push;
      navigator.replace = replace;
      navigator.go = go;
      window.removeEventListener("beforeunload", warn);
    };
  }, [active, navigator]);

  return {
    asking: pending !== null,
    allowNext: () => {
      free.current = true;
    },
    leave: () => {
      const run = pending;
      setPending(null);
      run?.();
    },
    stay: () => setPending(null),
  };
}
