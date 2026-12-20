import { useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import { BuildingRegular, BoxRegular, GridRegular, ReceiptRegular } from "@fluentui/react-icons";
import { ROUNDING_MODES } from "../../api/setup";
import { DEFAULT_VAT_DATES, VAT_PERIODS, taxApi, type VatSetup } from "../../api/tax";
import { isDecimal } from "../../lib/decimal";
import { label } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";

export function VatSetupCardPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const loaded = useLoad(() => taxApi.vatSetup(book), [book]);
  const [rec, setRec] = useState<VatSetup | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const timer = useRef<number | undefined>(undefined);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const shown = rec ?? loaded.data ?? null;

  const update = (next: VatSetup) => {
    setRec(next);
    if (!isDecimal(next.max_vat_difference)) return;
    setSave("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => {
      queue.current = queue.current.then(async () => {
        try {
          await taxApi.setVatSetup(book, next);
          setSave("saved");
          setError(null);
        } catch (e) {
          setSave("error");
          setError(e instanceof Error ? e.message : String(e));
        }
      });
    }, 600);
  };

  return (
    <CardPage
      caption="VAT Setup"
      title="VAT Setup"
      save={save}
      groups={[
        {
          label: "VAT Posting Groups",
          actions: [
            { label: "VAT Posting Setup", icon: <GridRegular />, onClick: () => navigate(`${bookPath}/tax/vat-posting-setup`) },
            {
              label: "VAT Business Posting Groups",
              icon: <BuildingRegular />,
              onClick: () => navigate(`${bookPath}/tax/vat-bus-groups`),
            },
            {
              label: "VAT Product Posting Groups",
              icon: <BoxRegular />,
              onClick: () => navigate(`${bookPath}/tax/vat-prod-groups`),
            },
            { label: "Tax Types", icon: <ReceiptRegular />, onClick: () => navigate(`${bookPath}/tax/types`) },
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      {shown && (
        <>
          <FastTab title="General">
            <FieldGrid
              left={
                <>
                  <SwitchField
                    label="Unrealized VAT"
                    checked={shown.unrealized_vat ?? false}
                    onChange={(v) => update({ ...shown, unrealized_vat: v })}
                  />
                  <SwitchField
                    label="Pmt. Disc. Excl. VAT"
                    checked={shown.pmt_disc_excl_vat ?? false}
                    onChange={(v) => update({ ...shown, pmt_disc_excl_vat: v })}
                  />
                  <SwitchField
                    label="Adjust for Payment Disc."
                    checked={shown.adjust_for_payment_discount ?? false}
                    onChange={(v) => update({ ...shown, adjust_for_payment_discount: v })}
                  />
                </>
              }
              right={
                <>
                  <TextField
                    label="Max. VAT Difference Allowed"
                    number
                    value={shown.max_vat_difference}
                    invalid={!isDecimal(shown.max_vat_difference)}
                    onChange={(v) => update({ ...shown, max_vat_difference: v })}
                  />
                  <ChoiceField
                    label="VAT Rounding Type"
                    value={shown.vat_rounding_mode}
                    choices={ROUNDING_MODES.map((m) => ({ value: m, text: label(m) }))}
                    onChange={(v) => update({ ...shown, vat_rounding_mode: v })}
                  />
                </>
              }
            />
          </FastTab>
          <FastTab title="VAT Date">
            <FieldGrid
              left={
                <>
                  <ChoiceField
                    label="Default VAT Date"
                    value={shown.default_vat_date ?? "posting_date"}
                    choices={DEFAULT_VAT_DATES.map((m) => ({ value: m, text: label(m) }))}
                    onChange={(v) => update({ ...shown, default_vat_date: v })}
                  />
                  <TextField
                    label="Allow VAT From"
                    type="date"
                    value={shown.allow_vat_from ?? ""}
                    onChange={(v) => update({ ...shown, allow_vat_from: v || null })}
                  />
                  <TextField
                    label="Allow VAT To"
                    type="date"
                    value={shown.allow_vat_to ?? ""}
                    onChange={(v) => update({ ...shown, allow_vat_to: v || null })}
                  />
                </>
              }
            />
          </FastTab>
          <FastTab title="VAT Reporting">
            <FieldGrid
              left={
                <>
                  <SwitchField
                    label="VAT Reporting"
                    checked={shown.reporting_enabled}
                    onChange={(v) => update({ ...shown, reporting_enabled: v })}
                  />
                  <ChoiceField
                    label="VAT Return Period"
                    value={shown.reporting_period}
                    choices={VAT_PERIODS.map((m) => ({ value: m, text: label(m) }))}
                    onChange={(v) => update({ ...shown, reporting_period: v })}
                  />
                </>
              }
            />
          </FastTab>
          <FastTab title="Non-Deductible VAT">
            <FieldGrid
              left={
                <SwitchField
                  label="Use For Item Cost"
                  checked={shown.use_for_item_cost ?? false}
                  onChange={(v) => update({ ...shown, use_for_item_cost: v })}
                />
              }
            />
          </FastTab>
        </>
      )}
    </CardPage>
  );
}
