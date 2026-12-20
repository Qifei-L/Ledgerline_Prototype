import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { FluentProvider } from "@fluentui/react-components";
import { BrowserRouter } from "react-router-dom";
import { App } from "./App";
import { theme, useScrollbarStyles } from "./theme";

function GlobalStyles() {
  useScrollbarStyles();
  return null;
}

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <FluentProvider theme={theme} style={{ height: "100%" }}>
      <GlobalStyles />
      <BrowserRouter>
        <App />
      </BrowserRouter>
    </FluentProvider>
  </StrictMode>,
);
