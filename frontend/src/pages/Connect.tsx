import { useCallback, useEffect, useMemo, useState, type FormEvent } from "react";
import {
  Button,
  Caption1,
  Checkbox,
  Field,
  Input,
  Link,
  MessageBar,
  MessageBarBody,
  MessageBarTitle,
  Spinner,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { useLocation } from "react-router-dom";
import { AUTHORIZE_URL, connectContext, type ConnectContext } from "../api/oauth";
import { useSession } from "../session";
import { AuthFrame } from "./AuthFrame";

const FEATURES = [
  "It can never do more than you can",
  "Read only unless you allow writes",
  "Disconnect it any time from your account",
];

const NOTICES: Record<string, string> = {
  refused: "That request did not come from this page, or the page expired. Check the choices below and try again.",
  signed_out: "Your session expired. Sign in again to continue.",
  change_password: "Change your temporary password in Ledgerline first.",
  no_books: "Choose at least one book.",
  failed: "The connection could not be saved. Try again.",
};

const useStyles = makeStyles({
  stack: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalL,
  },
  app: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalXXS,
    paddingTop: tokens.spacingVerticalM,
    paddingBottom: tokens.spacingVerticalM,
    paddingLeft: tokens.spacingHorizontalL,
    paddingRight: tokens.spacingHorizontalL,
    borderRadius: tokens.borderRadiusLarge,
    backgroundColor: tokens.colorNeutralBackground3,
  },
  appName: {
    fontSize: tokens.fontSizeBase400,
    lineHeight: tokens.lineHeightBase400,
    fontWeight: tokens.fontWeightSemibold,
  },
  muted: {
    color: tokens.colorNeutralForeground3,
  },
  who: {
    display: "flex",
    flexWrap: "wrap",
    alignItems: "baseline",
    columnGap: tokens.spacingHorizontalS,
    color: tokens.colorNeutralForeground2,
  },
  books: {
    display: "flex",
    flexDirection: "column",
    maxHeight: "240px",
    overflowY: "auto",
  },
  bookLabel: {
    display: "flex",
    flexDirection: "column",
  },
  access: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalXS,
  },
  hint: {
    paddingLeft: tokens.spacingHorizontalXXL,
    color: tokens.colorNeutralForeground3,
  },
  buttons: {
    display: "flex",
    columnGap: tokens.spacingHorizontalM,
    marginTop: tokens.spacingVerticalS,
  },
  grow: {
    flexGrow: 1,
  },
  loading: {
    marginTop: "120px",
  },
});

function contextQuery(search: string): string {
  const params = new URLSearchParams(search);
  params.delete("notice");
  return params.toString();
}

export function ConnectPage() {
  const s = useStyles();
  const { search } = useLocation();
  const { signIn, signOut } = useSession();
  const query = useMemo(() => contextQuery(search), [search]);
  const [notice, setNotice] = useState<string | null>(() => new URLSearchParams(search).get("notice"));
  const [ctx, setCtx] = useState<ConnectContext | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [checked, setChecked] = useState<Set<string>>(new Set());
  const [allowWrites, setAllowWrites] = useState(false);
  const framed = window.top !== window.self;

  const load = useCallback(async () => {
    try {
      const next = await connectContext(query);
      setCtx(next);
      setLoadError(null);
      setChecked(new Set(next.books.filter((b) => b.checked).map((b) => b.code)));
      setAllowWrites(next.allow_writes);
    } catch (err) {
      setLoadError(err instanceof Error ? err.message : String(err));
    }
  }, [query]);

  useEffect(() => {
    if (!framed) void load();
  }, [load, framed]);

  if (framed || loadError) {
    return (
      <AuthFrame
        headline="Connect an app"
        intro="Let an AI assistant work with your Ledgerline books."
        features={FEATURES}
        title="Cannot connect"
      >
        <div className={s.stack}>
          <MessageBar intent="error">
            <MessageBarBody>{framed ? "This page cannot be shown inside another site." : loadError}</MessageBarBody>
          </MessageBar>
          <Text className={s.muted}>Start the connection again from the app.</Text>
        </div>
      </AuthFrame>
    );
  }

  if (!ctx) return <Spinner className={s.loading} />;

  const noticeText = notice ? NOTICES[notice] : undefined;
  const user = ctx.user;
  const title = !user ? "Connect to Ledgerline" : `Allow ${ctx.client.name}?`;
  const subtitle = !user
    ? "Sign in to connect this app to your books."
    : "It will act as you in the books you choose.";

  return (
    <AuthFrame
      headline="Connect an app"
      intro="Let an AI assistant work with your Ledgerline books."
      features={FEATURES}
      title={title}
      subtitle={subtitle}
      wide={!!user}
    >
      <div className={s.stack}>
        <AppBox ctx={ctx} />
        {noticeText && (
          <MessageBar intent={notice === "no_books" || notice === "signed_out" ? "warning" : "error"}>
            <MessageBarBody>{noticeText}</MessageBarBody>
          </MessageBar>
        )}
        {!user ? (
          <SignInForm
            onSignIn={async (email, password) => {
              await signIn(email, password);
              setNotice(null);
              await load();
            }}
          />
        ) : user.must_change_password ? (
          <>
            <MessageBar intent="warning">
              <MessageBarBody>
                <MessageBarTitle>Change your password first</MessageBarTitle>
                You signed in with a temporary password. Change it in Ledgerline, then come back to this page.
              </MessageBarBody>
            </MessageBar>
            <div className={s.buttons}>
              <Button appearance="primary" as="a" href="/" target="_blank" rel="noopener">
                Open Ledgerline
              </Button>
              <Button onClick={() => void load()}>I have changed it</Button>
            </div>
          </>
        ) : (
          <form className={s.stack} method="post" action={AUTHORIZE_URL}>
            {Object.entries(ctx.form).map(([k, v]) => (
              <input key={k} type="hidden" name={k} value={v} />
            ))}
            <input type="hidden" name="csrf" value={ctx.csrf} />
            <div className={s.who}>
              <Text>
                Signed in as <b>{user.email}</b>
              </Text>
              <Link
                as="button"
                type="button"
                onClick={async () => {
                  await signOut();
                  await load();
                }}
              >
                Use another account
              </Link>
            </div>
            <Field label="Books" hint={ctx.books.length ? "The app can only use the books you tick." : undefined}>
              {ctx.books.length === 0 ? (
                <Text className={s.muted}>You are not a member of any book yet.</Text>
              ) : (
                <div className={s.books}>
                  {ctx.books.map((b) => (
                    <Checkbox
                      key={b.code}
                      name="book"
                      value={b.code}
                      checked={checked.has(b.code)}
                      onChange={(_, d) =>
                        setChecked((prev) => {
                          const next = new Set(prev);
                          if (d.checked) next.add(b.code);
                          else next.delete(b.code);
                          return next;
                        })
                      }
                      label={
                        <span className={s.bookLabel}>
                          <span>
                            {b.code} · {b.name}
                          </span>
                          <Caption1 className={s.muted}>
                            {b.role}
                            {b.archived ? " · archived" : ""}
                          </Caption1>
                        </span>
                      }
                    />
                  ))}
                </div>
              )}
            </Field>
            <Field label="Access">
              {ctx.read_only_scope ? (
                <div className={s.access}>
                  <Text>Read only. The app asked only to read.</Text>
                  <Caption1 className={s.muted}>{ctx.read_description}</Caption1>
                </div>
              ) : (
                <div className={s.access}>
                  <Checkbox
                    name="allow_writes"
                    value="on"
                    checked={allowWrites}
                    onChange={(_, d) => setAllowWrites(d.checked === true)}
                    label="Allow writes"
                  />
                  <Caption1 className={s.hint}>
                    {allowWrites ? ctx.write_description : `Leave it unticked to allow reading only. ${ctx.read_description}`}
                  </Caption1>
                </div>
              )}
            </Field>
            <div className={s.buttons}>
              <Button
                appearance="primary"
                size="large"
                type="submit"
                name="action"
                value="approve"
                className={s.grow}
                disabled={checked.size === 0}
              >
                Allow
              </Button>
              <Button size="large" type="submit" name="action" value="deny" className={s.grow}>
                Deny
              </Button>
            </div>
          </form>
        )}
      </div>
    </AuthFrame>
  );
}

function AppBox({ ctx }: { ctx: ConnectContext }) {
  const s = useStyles();
  const c = ctx.client;
  return (
    <>
      <div className={s.app}>
        <Text className={s.appName}>{c.name}</Text>
        <Caption1 className={s.muted}>
          {c.verified_host ? (
            <>
              Identity published by <b>{c.verified_host}</b>
            </>
          ) : (
            "Self-registered app; its name is not verified"
          )}
        </Caption1>
        <Caption1 className={s.muted}>
          Returns to <b>{c.returns_to}</b>
        </Caption1>
      </div>
      {c.loopback && (
        <MessageBar intent="warning">
          <MessageBarBody>
            This app returns to an address on this computer. Allow it only if you just started the connection from a
            program on your own computer, such as Claude Code.
          </MessageBarBody>
        </MessageBar>
      )}
    </>
  );
}

function SignInForm({ onSignIn }: { onSignIn: (email: string, password: string) => Promise<void> }) {
  const s = useStyles();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await onSignIn(email.trim(), password);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <form className={s.stack} onSubmit={submit}>
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      <Field label="Email" required>
        <Input
          size="large"
          type="email"
          value={email}
          onChange={(_, d) => setEmail(d.value)}
          autoComplete="username"
          autoFocus
        />
      </Field>
      <Field label="Password" required>
        <Input
          size="large"
          type="password"
          value={password}
          onChange={(_, d) => setPassword(d.value)}
          autoComplete="current-password"
        />
      </Field>
      <Button appearance="primary" size="large" type="submit" disabled={busy}>
        {busy ? "Signing in…" : "Continue"}
      </Button>
    </form>
  );
}
