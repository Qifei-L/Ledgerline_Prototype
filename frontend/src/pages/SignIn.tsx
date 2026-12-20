import { useState, type FormEvent } from "react";
import {
  Button,
  Field,
  Input,
  Link,
  MessageBar,
  MessageBarBody,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { AuthFrame } from "./AuthFrame";
import { authApi } from "../api/auth";
import { useSession } from "../session";

const FEATURES = [
  "General ledger and financial reports",
  "Sales, purchases and bank reconciliation",
  "Inventory and fixed assets",
];

const useStyles = makeStyles({
  form: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalL,
  },
  forgot: {
    alignSelf: "flex-start",
  },
  newHere: {
    marginTop: tokens.spacingVerticalL,
    textAlign: "center",
    fontSize: tokens.fontSizeBase200,
    color: tokens.colorNeutralForeground2,
  },
  inlineLink: {
    fontSize: "inherit",
  },
});

export function SignInPage({ mode = "signIn" }: { mode?: "signIn" | "setup" }) {
  const s = useStyles();
  const { signIn, signInWithToken, refreshMe } = useSession();
  const setup = mode === "setup";
  const [orgName, setOrgName] = useState("");
  const [name, setName] = useState("");
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      if (setup) {
        if (!orgName.trim()) throw new Error("Organization name is required.");
        const res = await authApi.register(email.trim(), name.trim(), password, orgName.trim());
        if (res.token) {
          signInWithToken(res.token, res.user, res.organization ?? null);
          await refreshMe().catch(() => undefined);
        } else {
          await signIn(email.trim(), password);
        }
      } else {
        await signIn(email.trim(), password);
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <AuthFrame
      headline="Books you can trust."
      intro="Sign in to manage your ledgers, invoices, banking and inventory in one place."
      features={FEATURES}
      title={setup ? "Create your organization" : "Welcome back"}
      subtitle={setup ? "Set up the first administrator" : "Sign in to your account"}
    >
      <form className={s.form} onSubmit={submit}>
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {setup && (
          <>
            <Field label="Organization Name" required>
              <Input
                size="large"
                value={orgName}
                onChange={(_, d) => setOrgName(d.value)}
                autoComplete="organization"
              />
            </Field>
            <Field label="Your Name" required>
              <Input size="large" value={name} onChange={(_, d) => setName(d.value)} autoComplete="name" />
            </Field>
          </>
        )}
        <Field label="Email" required>
          <Input
            size="large"
            type="email"
            value={email}
            onChange={(_, d) => setEmail(d.value)}
            autoComplete="username"
          />
        </Field>
        <Field label="Password" required>
          <Input
            size="large"
            type="password"
            value={password}
            onChange={(_, d) => setPassword(d.value)}
            autoComplete={setup ? "new-password" : "current-password"}
          />
        </Field>
        {!setup && (
          <Link className={s.forgot} disabled>
            {/* BACKEND-GAP(missing): password reset (forgot password) has no endpoint. */}
            Forgot password?
          </Link>
        )}
        <Button appearance="primary" size="large" type="submit" disabled={busy}>
          {busy ? (setup ? "Creating…" : "Signing in…") : setup ? "Create account" : "Continue"}
        </Button>
      </form>
      {!setup && (
        <Text className={s.newHere}>
          New here?{" "}
          <Link className={s.inlineLink} disabled>
            {/* BACKEND-GAP(no-api): self-service sign-up of a new organization once the server is initialized. */}
            Create your organization
          </Link>
        </Text>
      )}
    </AuthFrame>
  );
}
