import { useEffect, useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import {
  Button,
  MessageBar,
  MessageBarBody,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import {
  BookRegular,
  CheckmarkCircleRegular,
  HistoryRegular,
  PeopleRegular,
  PlugConnectedRegular,
  SaveRegular,
} from "@fluentui/react-icons";
import { adminApi, type OrganizationRecord } from "../../api/admin";
import { aiApi, type AiSettings, type TestAiSettingsResp } from "../../api/ai";
import { ApiError } from "../../api/client";
import { useNotify } from "../../lib/notify";
import { useLoad } from "../../lib/useLoad";
import { useSession } from "../../session";
import { CardPage } from "../../templates/CardPage";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, Field, FieldGrid, SpinField, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";
import { ErrorBanner, StatusBadge } from "../../templates/parts/UiStates";

const PROVIDER_DEFAULTS: Record<string, { baseUrl: string; model: string }> = {
  anthropic: {
    baseUrl: "https://api.anthropic.com",
    model: "claude-sonnet-4-6",
  },
  openai_compatible: {
    baseUrl: "https://api.openai.com/v1",
    model: "gpt-4o",
  },
};

const PROVIDERS = [
  { value: "anthropic", text: "Anthropic (Claude)" },
  { value: "openai_compatible", text: "OpenAI-Compatible (OpenAI / DeepSeek / Gemini / OpenRouter)" },
];

const EFFORTS = [
  { value: "", text: "Default" },
  { value: "low", text: "Low" },
  { value: "medium", text: "Medium" },
  { value: "high", text: "High" },
  { value: "xhigh", text: "Extra High" },
  { value: "max", text: "Max" },
];

const useStyles = makeStyles({
  aiActions: {
    display: "flex",
    flexWrap: "wrap",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalS,
    rowGap: tokens.spacingVerticalS,
    marginTop: tokens.spacingVerticalL,
  },
  aiStatusWrap: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalS,
    height: "28px",
  },
  keySource: {
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorNeutralForeground3,
  },
  aiResult: {
    marginTop: tokens.spacingVerticalM,
  },
});

export function OrganizationSettingsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const notify = useNotify();
  const { refreshMe } = useSession();
  const loaded = useLoad(() => adminApi.orgCurrent(), []);
  const aiLoaded = useLoad<AiSettings | null>(async () => {
    try {
      return await aiApi.getSettings();
    } catch (e) {
      if (e instanceof ApiError && (e.status === 403 || e.status === 404)) return null;
      throw e;
    }
  }, []);

  const summary = loaded.data;
  const [rec, setRec] = useState<OrganizationRecord | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const timer = useRef<number | undefined>(undefined);

  const [aiServer, setAiServer] = useState<AiSettings | null>(null);
  const [provider, setProvider] = useState("anthropic");
  const [baseUrl, setBaseUrl] = useState("");
  const [model, setModel] = useState("");
  const [apiKey, setApiKey] = useState("");
  const [effort, setEffort] = useState("");
  const [aiBusy, setAiBusy] = useState(false);
  const [aiTesting, setAiTesting] = useState(false);
  const [aiError, setAiError] = useState<string | null>(null);
  const [testResult, setTestResult] = useState<TestAiSettingsResp | null>(null);

  const ai = aiServer ?? aiLoaded.data ?? null;

  useEffect(() => {
    if (!aiLoaded.data) return;
    setProvider(aiLoaded.data.provider || "anthropic");
    setBaseUrl(aiLoaded.data.baseUrl || "");
    setModel(aiLoaded.data.model || "");
  }, [aiLoaded.data]);

  const org = rec ?? summary?.organization ?? null;

  const patchOrg = (next: OrganizationRecord, body: Parameters<typeof adminApi.updateOrg>[1], immediate = false) => {
    setRec(next);
    setSave("saving");
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(async () => {
      try {
        const updated = await adminApi.updateOrg(next.id, body);
        setRec(updated);
        await refreshMe().catch(() => undefined);
        setSave("saved");
        setError(null);
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    }, immediate ? 0 : 600);
  };

  const handleProviderChange = (nextProvider: string) => {
    const prevDef = PROVIDER_DEFAULTS[provider];
    const nextDef = PROVIDER_DEFAULTS[nextProvider];
    setProvider(nextProvider);
    setTestResult(null);
    if (nextDef) {
      if (!baseUrl.trim() || baseUrl.trim() === prevDef?.baseUrl) {
        setBaseUrl(nextDef.baseUrl);
      }
      if (!model.trim() || model.trim() === prevDef?.model) {
        setModel(nextDef.model);
      }
    }
  };

  const buildAiPayload = () => ({
    provider,
    baseUrl: baseUrl.trim(),
    model: model.trim(),
    apiKey: apiKey.trim() || null,
    effort: effort.trim() || null,
  });

  const saveAi = async () => {
    setAiBusy(true);
    setAiError(null);
    try {
      const saved = await aiApi.saveSettings(buildAiPayload());
      setAiServer(saved);
      setProvider(saved.provider);
      setBaseUrl(saved.baseUrl);
      setModel(saved.model);
      setApiKey("");
      notify.success("AI Assistant settings saved.");
    } catch (e) {
      setAiError(e instanceof Error ? e.message : String(e));
    } finally {
      setAiBusy(false);
    }
  };

  const testAi = async () => {
    setAiTesting(true);
    setAiError(null);
    setTestResult(null);
    try {
      const res = await aiApi.testSettings(buildAiPayload());
      setTestResult(res);
    } catch (e) {
      setAiError(e instanceof Error ? e.message : String(e));
    } finally {
      setAiTesting(false);
    }
  };

  const keySourceLabel = ai
    ? ai.hasApiKey
      ? "Saved key"
      : ai.envApiKey
        ? "Environment variable"
        : "No key"
    : "";

  const apiKeyPlaceholder = ai?.hasApiKey
    ? "Saved (enter new key to replace)"
    : ai?.envApiKey
      ? "Using server env key (enter to override)"
      : "Paste API key...";

  return (
    <CardPage
      caption="Organization Settings"
      title={org?.name || "Organization Settings"}
      save={save}
      groups={[
        {
          label: "Related",
          actions: [
            { label: "Books", icon: <BookRegular />, onClick: () => navigate("/books") },
            { label: "Members", icon: <PeopleRegular />, onClick: () => navigate("/members") },
            { label: "Audit Log", icon: <HistoryRegular />, onClick: () => navigate("/audit") },
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    >
      <ErrorBanner message={error} onDismiss={() => setError(null)} />
      {org && summary && (
        <>
          <FastTab title="General" summary={[org.name, `${summary.book_count} books`]}>
            <FieldGrid
              left={
                <TextField
                  label="Organization Name"
                  required
                  value={org.name}
                  onChange={(v) => patchOrg({ ...org, name: v }, { name: v.trim() })}
                />
              }
              right={
                <>
                  <TextField label="Books" value={String(summary.book_count)} readOnly />
                  <TextField label="Administrators" value={String(summary.admin_count)} readOnly />
                </>
              }
            />
          </FastTab>
          <FastTab
            title="Security Policy"
            summary={[`Min ${org.password_min_length} chars`, `${org.session_hours}h session`]}
          >
            <FieldGrid
              left={
                <SpinField
                  label="Minimum Password Length"
                  min={12}
                  max={128}
                  value={String(org.password_min_length)}
                  onChange={(v) => {
                    const n = Number(v);
                    if (Number.isInteger(n) && n >= 12 && n <= 128) {
                      patchOrg({ ...org, password_min_length: n }, { password_min_length: n });
                    }
                  }}
                />
              }
              right={
                <SpinField
                  label="Session Timeout (Hours)"
                  min={1}
                  max={720}
                  value={String(org.session_hours)}
                  onChange={(v) => {
                    const n = Number(v);
                    if (Number.isInteger(n) && n >= 1 && n <= 720) {
                      patchOrg({ ...org, session_hours: n }, { session_hours: n });
                    }
                  }}
                />
              }
            />
          </FastTab>
          {ai && (
            <FastTab
              title="AI Assistant"
              badge={ai.configured ? "Configured" : "Not Set Up"}
              summary={[ai.configured ? "Configured" : "Not set up", ai.provider, ai.model]}
            >
              <ErrorBanner message={aiError ?? aiLoaded.error} onDismiss={() => setAiError(null)} />
              <FieldGrid
                left={
                  <>
                    <ChoiceField
                      label="Provider"
                      value={provider}
                      choices={PROVIDERS}
                      onChange={handleProviderChange}
                    />
                    <TextField
                      label="Base URL"
                      value={baseUrl}
                      placeholder={PROVIDER_DEFAULTS[provider]?.baseUrl}
                      onChange={(v) => {
                        setBaseUrl(v);
                        setTestResult(null);
                      }}
                    />
                    <TextField
                      label="Model"
                      value={model}
                      placeholder={PROVIDER_DEFAULTS[provider]?.model}
                      onChange={(v) => {
                        setModel(v);
                        setTestResult(null);
                      }}
                    />
                  </>
                }
                right={
                  <>
                    <Field label="Status">
                      {() => (
                        <div className={s.aiStatusWrap}>
                          <StatusBadge
                            status={ai.configured ? "active" : "pending"}
                            label={ai.configured ? "Configured" : "Not Set Up"}
                          />
                          <Text className={s.keySource}>{keySourceLabel}</Text>
                        </div>
                      )}
                    </Field>
                    <TextField
                      label="API Key"
                      type="password"
                      value={apiKey}
                      placeholder={apiKeyPlaceholder}
                      onChange={(v) => {
                        setApiKey(v);
                        setTestResult(null);
                      }}
                    />
                    <ChoiceField
                      label="Reasoning Effort"
                      value={effort}
                      choices={EFFORTS}
                      onChange={setEffort}
                    />
                  </>
                }
              />

              <div className={s.aiActions}>
                <Button
                  appearance="primary"
                  icon={<SaveRegular />}
                  disabled={aiBusy || aiTesting}
                  onClick={() => void saveAi()}
                >
                  {aiBusy ? "Saving..." : "Save AI Settings"}
                </Button>
                <Button
                  appearance="secondary"
                  icon={<PlugConnectedRegular />}
                  disabled={aiBusy || aiTesting}
                  onClick={() => void testAi()}
                >
                  {aiTesting ? "Testing..." : "Test Connection"}
                </Button>
              </div>

              {testResult && (
                <div className={s.aiResult}>
                  <MessageBar intent={testResult.ok ? "success" : "error"}>
                    <MessageBarBody>
                      {testResult.ok ? (
                        <>
                          <CheckmarkCircleRegular style={{ verticalAlign: "middle", marginRight: "6px" }} />
                          Connected to {testResult.model} ({testResult.latencyMs} ms · Vision:{" "}
                          {testResult.supportsVision ? "Yes" : "No"})
                          {testResult.message ? ` — ${testResult.message}` : ""}
                        </>
                      ) : (
                        <>Connection failed: {testResult.message}</>
                      )}
                    </MessageBarBody>
                  </MessageBar>
                </div>
              )}
            </FastTab>
          )}
        </>
      )}
    </CardPage>
  );
}
