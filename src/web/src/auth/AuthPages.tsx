import { useState, type FormEvent, type ReactNode } from 'react';
import { Link, Navigate, useLocation, useNavigate } from 'react-router';
import { useAuth } from './AuthContext';

export function LoginPage() {
  const { session, loggedIn } = useAuth();
  const location = useLocation();
  const from = (location.state as { from?: string } | null)?.from ?? '/';
  const registered = (location.state as { registered?: boolean } | null)?.registered ?? false;

  if (loggedIn) {
    return <Navigate to={from} replace />;
  }

  return (
    <AuthForm
      title="Log in"
      submitLabel="Log in"
      passwordAutoComplete="current-password"
      busyLabel="Logging in…"
      notice={registered ? 'Your account is ready. Log in to continue.' : undefined}
      onSubmit={(email, password) => session.login(email, password)}
      footer={
        <>
          No account yet? <Link to="/register">Register</Link>
        </>
      }
    />
  );
}

export function RegisterPage() {
  const { session, loggedIn } = useAuth();
  const navigate = useNavigate();

  if (loggedIn) {
    return <Navigate to="/" replace />;
  }

  return (
    <AuthForm
      title="Register"
      submitLabel="Register"
      passwordAutoComplete="new-password"
      busyLabel="Registering…"
      onSubmit={async (email, password) => {
        await session.register(email, password);
        navigate('/login', { state: { registered: true } });
      }}
      footer={
        <>
          Already registered? <Link to="/login">Log in</Link>
        </>
      }
    />
  );
}

interface AuthFormProps {
  title: string;
  submitLabel: string;
  busyLabel: string;
  passwordAutoComplete: 'current-password' | 'new-password';
  notice?: string;
  onSubmit: (email: string, password: string) => Promise<void>;
  footer: ReactNode;
}

function AuthForm({ title, submitLabel, busyLabel, passwordAutoComplete, notice, onSubmit, footer }: AuthFormProps) {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await onSubmit(email, password);
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Something went wrong.');
      setBusy(false);
    }
  }

  return (
    <main className="auth">
      <h1>{title}</h1>
      {notice && <p className="notice">{notice}</p>}
      <form onSubmit={submit}>
        <label>
          Email
          <input type="email" autoComplete="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
        </label>
        <label>
          Password
          <input
            type="password"
            autoComplete={passwordAutoComplete}
            required
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
        </label>
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        <button type="submit" disabled={busy}>
          {busy ? busyLabel : submitLabel}
        </button>
      </form>
      <p>{footer}</p>
    </main>
  );
}
