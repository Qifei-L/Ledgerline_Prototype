import { useEffect, useState } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  Dropdown,
  Link,
  MessageBar,
  MessageBarActions,
  MessageBarBody,
  Option,
  Spinner,
  Tab,
  TabList,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { ArrowDownloadRegular, OpenRegular } from "@fluentui/react-icons";
import { useNavigate } from "react-router-dom";
import { ApiError, type ApiFile } from "../../api/client";
import { openFile, saveFile } from "../../lib/download";

const useStyles = makeStyles({
  surface: { maxWidth: "960px", width: "92vw" },
  controls: {
    display: "flex",
    flexWrap: "wrap",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalM,
    rowGap: tokens.spacingVerticalS,
    marginBottom: tokens.spacingVerticalM,
  },
  field: { display: "flex", alignItems: "center", columnGap: tokens.spacingHorizontalS },
  frameWrap: {
    width: "100%",
    height: "62vh",
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
    backgroundColor: tokens.colorNeutralBackground3,
    display: "flex",
    alignItems: "center",
    justifyContent: "center",
  },
  frame: { width: "100%", height: "100%", border: "none" },
});

import type { InvoicePrintKind } from "../../lib/printTemplates";

export type { InvoicePrintKind };

export interface PrintVersionChoice {
  id: number | null;
  label: string;
}

export function PrintPreviewDialog(props: {
  open: boolean;
  title: string;
  showInvoiceKind?: boolean;
  defaultKind?: InvoicePrintKind;
  taxInvoiceWarnings?: string[];
  versions?: (kind: InvoicePrintKind | undefined) => PrintVersionChoice[];
  loadPdf: (opts: { kind?: InvoicePrintKind; version_id?: number }) => Promise<ApiFile>;
  layoutsPath?: string;
  onClose: () => void;
}) {
  const s = useStyles();
  const navigate = useNavigate();
  const [noTemplate, setNoTemplate] = useState(false);
  const [kind, setKind] = useState<InvoicePrintKind>(props.defaultKind ?? "tax");
  const [versionId, setVersionId] = useState<number | null>(null);
  const [file, setFile] = useState<ApiFile | null>(null);
  const [blobUrl, setBlobUrl] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (props.open && props.defaultKind) setKind(props.defaultKind);
  }, [props.open, props.defaultKind]);

  useEffect(() => {
    if (!props.open) return;
    let alive = true;
    let objectUrl: string | null = null;
    setLoading(true);
    setError(null);
    props
      .loadPdf({
        ...(props.showInvoiceKind ? { kind } : {}),
        ...(versionId !== null ? { version_id: versionId } : {}),
      })
      .then((res) => {
        if (!alive) return;
        objectUrl = URL.createObjectURL(res.blob);
        setFile(res);
        setBlobUrl(objectUrl);
      })
      .catch((e) => {
        if (!alive) return;
        setFile(null);
        setBlobUrl(null);
        setNoTemplate(e instanceof ApiError && e.message.includes("Report Layouts"));
        setError(e instanceof Error ? e.message : String(e));
      })
      .finally(() => {
        if (alive) setLoading(false);
      });
    return () => {
      alive = false;
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [props.open, kind, versionId]);

  const versions = props.versions?.(props.showInvoiceKind ? kind : undefined) ?? [];
  useEffect(() => {
    setVersionId(null);
  }, [kind]);

  const showWarnings =
    props.showInvoiceKind && kind === "tax" && (props.taxInvoiceWarnings?.length ?? 0) > 0;

  return (
    <Dialog open={props.open} onOpenChange={(_, d) => !d.open && props.onClose()}>
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>{props.title}</DialogTitle>
          <DialogContent>
            <div className={s.controls}>
              {props.showInvoiceKind && (
                <div className={s.field}>
                  <Text size={200} weight="semibold">
                    Invoice Kind
                  </Text>
                  <TabList
                    size="small"
                    selectedValue={kind}
                    onTabSelect={(_, d) => setKind(d.value as InvoicePrintKind)}
                  >
                    <Tab value="tax">Tax Invoice</Tab>
                    <Tab value="commercial">Commercial Invoice</Tab>
                    <Tab value="state_charge">State Charge</Tab>
                  </TabList>
                </div>
              )}
              {versions.length > 1 && (
                <div className={s.field}>
                  <Text size={200} weight="semibold">
                    Template
                  </Text>
                  <Dropdown
                    size="small"
                    value={versions.find((v) => v.id === versionId)?.label ?? versions[0].label}
                    selectedOptions={[String(versionId ?? "default")]}
                    onOptionSelect={(_, d) =>
                      setVersionId(d.optionValue === "default" ? null : Number(d.optionValue))
                    }
                  >
                    {versions.map((v) => (
                      <Option key={String(v.id ?? "default")} value={String(v.id ?? "default")}>
                        {v.label}
                      </Option>
                    ))}
                  </Dropdown>
                </div>
              )}
            </div>

            {showWarnings && (
              <MessageBar intent="warning" style={{ marginBottom: 12 }}>
                <MessageBarBody>{props.taxInvoiceWarnings!.join(" ")}</MessageBarBody>
              </MessageBar>
            )}
            {error && (
              <MessageBar intent="error" style={{ marginBottom: 12 }}>
                <MessageBarBody>{error}</MessageBarBody>
                {noTemplate && props.layoutsPath && (
                  <MessageBarActions>
                    <Link onClick={() => navigate(props.layoutsPath!)}>Open Report Layouts</Link>
                  </MessageBarActions>
                )}
              </MessageBar>
            )}
            <div className={s.frameWrap}>
              {loading ? (
                <Spinner label="Rendering PDF preview..." />
              ) : blobUrl ? (
                <iframe className={s.frame} src={blobUrl} title={props.title} />
              ) : (
                <Text>No preview available.</Text>
              )}
            </div>
          </DialogContent>
          <DialogActions>
            <Button
              appearance="secondary"
              icon={<OpenRegular />}
              disabled={!file}
              onClick={() => file && openFile(file)}
            >
              Open in New Tab
            </Button>
            <Button
              appearance="primary"
              icon={<ArrowDownloadRegular />}
              disabled={!file}
              onClick={() => file && saveFile(file)}
            >
              Download PDF
            </Button>
            <Button appearance="subtle" onClick={props.onClose}>
              Close
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}
