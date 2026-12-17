import { useState } from 'react';
import { useAuth } from '../auth/AuthContext';
import { AddVideoForm } from './AddVideoForm';
import { VideoList } from './VideoList';

export function VideosPage() {
  const { session } = useAuth();
  const [page, setPage] = useState(1);
  const [version, setVersion] = useState(0);

  return (
    <>
      <header className="top">
        <strong>VideoProcessor</strong>
        <button type="button" className="link" onClick={() => session.logout()}>
          Log out
        </button>
      </header>
      <main>
        <AddVideoForm
          onAdded={() => {
            // A new Video is the newest, so it appears on the first page.
            setPage(1);
            setVersion((v) => v + 1);
          }}
        />
        <h2>Your Videos</h2>
        <VideoList page={page} onPageChange={setPage} version={version} />
      </main>
    </>
  );
}
