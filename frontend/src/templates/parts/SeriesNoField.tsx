import { useParams } from "react-router-dom";
import { noSeriesApi } from "../../api/noSeries";
import { useLoad } from "../../lib/useLoad";
import { TextField } from "./Field";

export function useNextNo(usage: string, date?: string) {
  const { book = "" } = useParams();
  return useLoad(() => noSeriesApi.next(book, usage, date || undefined), [book, usage, date]).data;
}

export function SeriesNoField(props: {
  label?: string;
  usage: string;
  date?: string;
  value: string;
  onChange: (value: string) => void;
}) {
  const n = useNextNo(props.usage, props.date);
  const manual = n?.manual_nos ?? true;
  const info = n?.series_code
    ? manual
      ? `Leave empty to get the next number from No. Series ${n.series_code}, or type your own.`
      : `The number comes from No. Series ${n.series_code}.`
    : "No number series is set up for this document; type the number.";
  return (
    <TextField
      label={props.label ?? "No."}
      value={manual ? props.value : ""}
      placeholder={n?.next_no ?? ""}
      info={info}
      readOnly={!manual}
      onChange={manual ? props.onChange : undefined}
    />
  );
}
