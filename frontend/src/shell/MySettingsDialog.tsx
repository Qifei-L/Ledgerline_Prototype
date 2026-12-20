import { useEffect, useState } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  MessageBar,
  MessageBarBody,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import type { BookSummary } from "../api/books";
import { useSession } from "../session";
import { ChoiceField, TextField } from "../templates/parts/Field";

const useStyles = makeStyles({
  surface: { maxWidth: "520px", width: "92vw" },
  form: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalM, paddingTop: tokens.spacingVerticalS },
  dateRow: { display: "grid", gridTemplateColumns: "1fr auto", columnGap: tokens.spacingHorizontalS, alignItems: "center" },
});

const DATE_FORMATS = [
  { value: "", text: "System Default (YYYY-MM-DD)" },
  { value: "YYYY-MM-DD", text: "YYYY-MM-DD" },
  { value: "DD/MM/YYYY", text: "DD/MM/YYYY" },
  { value: "MM/DD/YYYY", text: "MM/DD/YYYY" },
];

const NUMBER_FORMATS = [
  { value: "", text: "System Default (1,234.56)" },
  { value: "1,234.56", text: "1,234.56" },
  { value: "1.234,56", text: "1.234,56" },
];

export function MySettingsDialog(props: {
  open: boolean;
  bookCode: string | null;
  books: BookSummary[];
  onClose: () => void;
}) {
  const s = useStyles();
  const { preferences, bookPreferences, patchPreferences, patchBookPreferences } = useSession();
  const [workDate, setWorkDate] = useState("");
  const [defaultBook, setDefaultBook] = useState("");
  const [timezone, setTimezone] = useState("");
  const [dateFormat, setDateFormat] = useState("");
  const [numberFormat, setNumberFormat] = useState("");
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!props.open) return;
    setWorkDate(bookPreferences?.work_date ?? "");
    setDefaultBook(preferences?.default_book_code ?? "");
    setTimezone(preferences?.timezone ?? "");
    setDateFormat(preferences?.date_format ?? "");
    setNumberFormat(preferences?.number_format ?? "");
    setError(null);
  }, [props.open, bookPreferences, preferences]);

  const save = async () => {
    setSaving(true);
    setError(null);
    try {
      await patchPreferences({
        default_book_code: defaultBook || null,
        timezone: timezone.trim() || null,
        date_format: dateFormat || null,
        number_format: numberFormat || null,
      });
      if (props.bookCode) {
        if (workDate.trim()) {
          await patchBookPreferences(props.bookCode, { work_date: workDate.trim() });
        } else {
          await patchBookPreferences(props.bookCode, { clear_work_date: true });
        }
      }
      props.onClose();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setSaving(false);
    }
  };

  const bookChoices = [
    { value: "", text: "(None)" },
    ...props.books.filter((b) => !b.archived).map((b) => ({ value: b.code, text: `${b.code} · ${b.name}` })),
  ];

  return (
    <Dialog open={props.open} onOpenChange={(_, d) => !d.open && props.onClose()}>
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>My Settings</DialogTitle>
          <DialogContent>
            <div className={s.form}>
              {error && (
                <MessageBar intent="error">
                  <MessageBarBody>{error}</MessageBarBody>
                </MessageBar>
              )}
              {props.bookCode && (
                <div className={s.dateRow}>
                  <TextField label="Work Date" type="date" value={workDate} onChange={setWorkDate} />
                  <Button
                    appearance="subtle"
                    size="small"
                    disabled={!workDate}
                    onClick={() => setWorkDate("")}
                  >
                    Today
                  </Button>
                </div>
              )}
              <ChoiceField
                label="Default Company"
                value={defaultBook}
                choices={bookChoices}
                onChange={setDefaultBook}
              />
              <TextField label="Time Zone" value={timezone} placeholder="+07:00" onChange={setTimezone} />
              <ChoiceField
                label="Date Format"
                value={dateFormat}
                choices={DATE_FORMATS}
                onChange={setDateFormat}
              />
              <ChoiceField
                label="Number Format"
                value={numberFormat}
                choices={NUMBER_FORMATS}
                onChange={setNumberFormat}
              />
            </div>
          </DialogContent>
          <DialogActions>
            <Button appearance="secondary" disabled={saving} onClick={props.onClose}>
              Cancel
            </Button>
            <Button appearance="primary" disabled={saving} onClick={() => void save()}>
              OK
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
