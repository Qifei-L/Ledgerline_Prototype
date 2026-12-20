
import type { ApiFile } from "../api/client";

export function openFile(file: ApiFile) {
  const url = URL.createObjectURL(file.blob);
  const tab = window.open(url, "_blank");
  if (!tab) saveFile(file);
  window.setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

export function saveFile(file: ApiFile) {
  const url = URL.createObjectURL(file.blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = file.name;
  document.body.appendChild(a);
  a.click();
  a.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 60_000);
}
