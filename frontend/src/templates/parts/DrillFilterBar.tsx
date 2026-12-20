import { Button, MessageBar, MessageBarActions, MessageBarBody } from "@fluentui/react-components";
import { date } from "../../lib/format";

export type DrillFilter = string | null | undefined | false;

export function dateRangeFilter(from: string | null | undefined, to: string | null | undefined): string | null {
  if (from && to) return `${date(from)} .. ${date(to)}`;
  if (from) return `From ${date(from)}`;
  if (to) return `Up to ${date(to)}`;
  return null;
}

export function DrillFilterBar(props: { filters: DrillFilter[]; onClear: () => void; clearLabel?: string }) {
  const shown = props.filters.filter((x): x is string => typeof x === "string" && x !== "");
  if (shown.length === 0) return null;
  return (
    <MessageBar intent="info">
      <MessageBarBody>Filtered by: {shown.join(" · ")}</MessageBarBody>
      <MessageBarActions>
        <Button size="small" appearance="secondary" onClick={props.onClear}>
          {props.clearLabel ?? "Show all entries"}
        </Button>
      </MessageBarActions>
    </MessageBar>
  );
}
