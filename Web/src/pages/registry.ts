// Which described pages this web client draws, and with what. Add a page id here once its kind is drawn well.
import type { ComponentType } from "react";
import type { Page } from "../desc";
import { EntryPage } from "./EntryPage";
import { ListPage } from "./ListPage";

/** The module the shell shows and the pages of it that are ready on the web. */
export const MODULE = "银行";
export const PAGES = ["ar.cash-receipt-journal", "bank.ledger-entries"];

const kinds: [(p: Page) => boolean, ComponentType<{ page: Page }>][] = [
  [(p) => p.entry === "simple" && !!p.write, EntryPage],
  [(p) => p.type === "List", ListPage],
];

export const componentFor = (p: Page) => kinds.find(([test]) => test(p))?.[1] ?? null;
