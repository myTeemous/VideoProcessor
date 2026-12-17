import { createContext, useContext, useSyncExternalStore, type ReactNode } from 'react';
import { AuthSession } from './session';

const AuthContext = createContext<AuthSession | null>(null);

export function AuthProvider({ session, children }: { session: AuthSession; children: ReactNode }) {
  return <AuthContext.Provider value={session}>{children}</AuthContext.Provider>;
}

/** The User's session, and whether they are logged in; re-renders when they log in or out. */
export function useAuth() {
  const session = useContext(AuthContext);
  if (!session) {
    throw new Error('useAuth must be used inside an AuthProvider.');
  }
  const loggedIn = useSyncExternalStore(
    (listener) => session.subscribe(listener),
    () => session.isLoggedIn(),
  );
  return { session, loggedIn };
}
