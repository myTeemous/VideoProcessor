import { NavLink } from 'react-router';
import { useAuth } from '../auth/AuthContext';

export function AppHeader() {
  const { session } = useAuth();
  return (
    <header className="top">
      <nav className="nav">
        <strong>VideoProcessor</strong>
        <NavLink to="/" end>
          Videos
        </NavLink>
        <NavLink to="/jobs">Jobs</NavLink>
      </nav>
      <button type="button" className="link" onClick={() => session.logout()}>
        Log out
      </button>
    </header>
  );
}
