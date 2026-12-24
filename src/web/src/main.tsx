import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router';
import { AuthProvider } from './auth/AuthContext';
import { LoginPage, RegisterPage } from './auth/AuthPages';
import { RequireAuth } from './auth/RequireAuth';
import { AuthSession } from './auth/session';
import { JobsPage } from './jobs/JobsPage';
import { VideoPage } from './videos/VideoPage';
import { VideosPage } from './videos/VideosPage';
import './styles.css';

const session = new AuthSession({ fetch: (input, init) => fetch(input, init), store: localStorage, now: Date.now });
// Another tab logged in, refreshed or logged out.
window.addEventListener('storage', () => session.syncFromStore());

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <AuthProvider session={session}>
      <BrowserRouter>
        <Routes>
          <Route path="/login" element={<LoginPage />} />
          <Route path="/register" element={<RegisterPage />} />
          <Route
            path="/"
            element={
              <RequireAuth>
                <VideosPage />
              </RequireAuth>
            }
          />
          <Route
            path="/videos/:id"
            element={
              <RequireAuth>
                <VideoPage />
              </RequireAuth>
            }
          />
          <Route
            path="/jobs"
            element={
              <RequireAuth>
                <JobsPage />
              </RequireAuth>
            }
          />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Routes>
      </BrowserRouter>
    </AuthProvider>
  </StrictMode>,
);
