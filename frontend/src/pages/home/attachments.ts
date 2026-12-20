import type { AttachmentAdapter, CompleteAttachment, PendingAttachment } from "@assistant-ui/react";

const TEXT_TYPES = /^(text\/|application\/(json|xml|csv))/;

export const MAX_ATTACHMENT_BYTES = 8 * 1024 * 1024;

function read(file: File, as: "text" | "dataUrl"): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onerror = () => reject(reader.error ?? new Error(`Could not read ${file.name}`));
    reader.onload = () => resolve(String(reader.result));
    if (as === "text") reader.readAsText(file);
    else reader.readAsDataURL(file);
  });
}

export const fileAttachments: AttachmentAdapter = {
  accept: "*",
  async add({ file }): Promise<PendingAttachment> {
    if (file.size > MAX_ATTACHMENT_BYTES) throw new Error(`${file.name}: files over 8 MB cannot be sent.`);
    return {
      id: crypto.randomUUID(),
      type: "file",
      name: file.name,
      contentType: file.type || "application/octet-stream",
      file,
      status: { type: "requires-action", reason: "composer-send" },
    };
  },
  async send(attachment): Promise<CompleteAttachment> {
    const mimeType = attachment.contentType || "application/octet-stream";
    const content: CompleteAttachment["content"] = TEXT_TYPES.test(mimeType)
      ? [{ type: "text", text: await read(attachment.file, "text") }]
      : [
          {
            type: "file",
            filename: attachment.name,
            mimeType,
            data: (await read(attachment.file, "dataUrl")).replace(/^[^,]*,/, ""),
          },
        ];
    return { ...attachment, status: { type: "complete" }, content };
  },
  async remove() {},
};
