import { useState, type FormEvent } from "react";
import { useNavigate } from "react-router-dom";
import {
  Button,
  Field,
  Input,
  MessageBar,
  MessageBarBody,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import { authApi } from "../api/auth";
import { useSession } from "../session";

const useStyles = makeStyles({
  page: {
    position: "relative",
    minHeight: "100%",
    backgroundColor: tokens.colorNeutralBackground2,
    display: "flex",
    alignItems: "center",
    justifyContent: "center",
    padding: tokens.spacingHorizontalXL,
    boxSizing: "border-box",
  },
  card: {
    width: "480px",
    maxWidth: "100%",
    backgroundColor: tokens.colorNeutralBackground1,
    boxShadow: tokens.shadow16,
    padding: "40px 44px",
    boxSizing: "border-box",
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalL,
  },
  title: {
    fontSize: tokens.fontSizeBase600,
    lineHeight: tokens.lineHeightBase600,
    fontWeight: tokens.fontWeightSemibold,
  },
  form: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalM,
  },
  actions: {
    display: "flex",
    justifyContent: "space-between",
    alignItems: "center",
    marginTop: tokens.spacingVerticalS,
  },
});

export function ChangePasswordPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { user, organization, refreshMe, signOut } = useSession();
  const forced = Boolean(user?.must_change_password);
  const minLen = organization?.password_min_length ?? 12;

  const [currentPassword, setCurrentPassword] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    if (newPassword.length < minLen) {
      setError(`New password must be at least ${minLen} characters.`);
      return;
    }
    if (newPassword !== confirmPassword) {
      setError("New passwords do not match.");
      return;
    }
    setBusy(true);
    try {
      await authApi.changePassword(currentPassword, newPassword);
      await refreshMe();
      navigate("/", { replace: true });
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className={s.page}>
      <div className={s.card}>
        <Text as="h1" className={s.title}>
          {forced ? "Set a new password" : "Change password"}
        </Text>
        {forced && (
          <MessageBar intent="warning">
            <MessageBarBody>Your password must be changed before continuing.</MessageBarBody>
          </MessageBar>
        )}
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <form className={s.form} onSubmit={submit}>
          <Field label="Current Password" required>
            <Input
              size="large"
              type="password"
              value={currentPassword}
              onChange={(_, d) => setCurrentPassword(d.value)}
              autoComplete="current-password"
            />
          </Field>
          <Field label={`New Password (min ${minLen} chars)`} required>
            <Input
              size="large"
              type="password"
              value={newPassword}
              onChange={(_, d) => setNewPassword(d.value)}
              autoComplete="new-password"
            />
          </Field>
          <Field label="Confirm New Password" required>
            <Input
              size="large"
              type="password"
              value={confirmPassword}
              onChange={(_, d) => setConfirmPassword(d.value)}
              autoComplete="new-password"
            />
          </Field>
          <div className={s.actions}>
            {forced ? (
              <Button appearance="subtle" type="button" onClick={() => void signOut()}>
                Sign out
              </Button>
            ) : (
              <Button appearance="subtle" type="button" onClick={() => navigate(-1)}>
                Cancel
              </Button>
            )}
            <Button appearance="primary" type="submit" disabled={busy}>
              {busy ? "Saving…" : "Change Password"}
            </Button>
          </div>
        </form>
      </div>
    </div>
  );
}
