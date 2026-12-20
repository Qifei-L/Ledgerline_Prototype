export interface SseEvent {
  event: string;
  data: Record<string, unknown>;
}

export function splitSse(text: string, end = false): { events: SseEvent[]; rest: string } {
  const blocks = text.split(/\r?\n\r?\n/);
  const rest = end ? "" : (blocks.pop() ?? "");
  const events: SseEvent[] = [];
  for (const block of blocks) {
    let event = "message";
    const data: string[] = [];
    for (const line of block.split(/\r?\n/)) {
      if (line.startsWith("event:")) event = line.slice(6).trim();
      else if (line.startsWith("data:")) data.push(line.slice(5).trim());
    }
    if (data.length === 0) continue;
    try {
      events.push({ event, data: JSON.parse(data.join("\n")) as Record<string, unknown> });
    } catch {
    }
  }
  return { events, rest };
}
