import type { KeyboardEvent } from "react";

export interface LineGridKeyOpts {
  onCopyAbove?: (rowIndex: number, colIndex: number, ariaLabel: string) => void;
  onDuplicateRow?: (rowIndex: number) => void;
  onDeleteRow?: (rowIndex: number) => void;
  onAutoBalance?: (rowIndex: number) => void;
  onAddRow?: () => void;
}

function isEditableControl(el: HTMLElement): boolean {
  if (el.hasAttribute("disabled") || el.getAttribute("aria-disabled") === "true") return false;
  if (el instanceof HTMLInputElement) return !el.readOnly && el.type !== "hidden";
  if (el instanceof HTMLButtonElement) return el.getAttribute("role") === "combobox";
  return false;
}

export function handleLineGridKeyDown(e: KeyboardEvent<HTMLElement>, opts: LineGridKeyOpts) {
  const target = e.target as HTMLElement | null;
  if (!target) return;
  const tr = target.closest("tbody tr") as HTMLTableRowElement | null;
  if (!tr) return;
  const tbody = tr.parentElement;
  if (!tbody) return;
  const rows = Array.from(tbody.querySelectorAll("tr"));
  const rowIndex = rows.indexOf(tr);
  if (rowIndex < 0) return;

  if (e.key === "F8" && opts.onCopyAbove && rowIndex > 0) {
    e.preventDefault();
    const td = target.closest("td") as HTMLTableCellElement | null;
    const colIndex = td ? Array.from(tr.cells).indexOf(td) : -1;
    const aria = target.getAttribute("aria-label") ?? "";
    opts.onCopyAbove(rowIndex, colIndex, aria);
    return;
  }

  if (e.ctrlKey && e.shiftKey && e.key.toLowerCase() === "d" && opts.onDuplicateRow) {
    e.preventDefault();
    opts.onDuplicateRow(rowIndex);
    return;
  }

  if (e.altKey && e.key === "Delete" && opts.onDeleteRow) {
    e.preventDefault();
    opts.onDeleteRow(rowIndex);
    return;
  }

  if (e.key === "F9" && opts.onAutoBalance) {
    e.preventDefault();
    opts.onAutoBalance(rowIndex);
    return;
  }

  if (e.key === "Enter" && !e.shiftKey && !e.ctrlKey && !e.altKey) {
    if (target.getAttribute("aria-expanded") === "true") return;
    if (!(target instanceof HTMLInputElement)) return;
    e.preventDefault();

    const controlsInRow = Array.from(tr.querySelectorAll<HTMLElement>("input, button[role='combobox']")).filter(
      isEditableControl,
    );
    const idx = controlsInRow.indexOf(target);
    if (idx >= 0 && idx < controlsInRow.length - 1) {
      controlsInRow[idx + 1].focus();
      if (controlsInRow[idx + 1] instanceof HTMLInputElement) {
        (controlsInRow[idx + 1] as HTMLInputElement).select();
      }
      return;
    }

    const nextTr = rows[rowIndex + 1];
    if (nextTr) {
      const nextControls = Array.from(nextTr.querySelectorAll<HTMLElement>("input, button[role='combobox']")).filter(
        isEditableControl,
      );
      nextControls[0]?.focus();
    } else if (opts.onAddRow) {
      opts.onAddRow();
      window.setTimeout(() => {
        const updatedRows = Array.from(tbody.querySelectorAll("tr"));
        const added = updatedRows[rowIndex + 1];
        if (!added) return;
        const first = Array.from(added.querySelectorAll<HTMLElement>("input, button[role='combobox']")).find(
          isEditableControl,
        );
        first?.focus();
      }, 40);
    }
  }
}

export function withTrailingBlank<T>(lines: T[], isBlank: (line: T) => boolean, blankAfter: (lines: T[]) => T): T[] {
  if (lines.length === 0) return [blankAfter(lines)];
  return isBlank(lines[lines.length - 1]) ? lines : [...lines, blankAfter(lines)];
}