import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { FluentProvider } from "@fluentui/react-components";
import { App } from "./App";
import { theme } from "./theme";
import "./styles.css";
import { overlayScrollbars } from "./scrollbars";

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <FluentProvider theme={theme} style={{ height: "100%" }}>
      <App />
    </FluentProvider>
  </StrictMode>,
);

overlayScrollbars();
