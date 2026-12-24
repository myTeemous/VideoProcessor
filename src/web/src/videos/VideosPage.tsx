import { useState } from 'react';
import { AppHeader } from '../common/AppHeader';
import { AddVideoForm } from './AddVideoForm';
import { VideoList } from './VideoList';

export function VideosPage() {
  const [page, setPage] = useState(1);
  const [reloadKey, setReloadKey] = useState(0);

  return (
    <>
      <AppHeader />
      <main>
        <AddVideoForm
          onAdded={() => {
            // A new Video is the newest, so it appears on the first page.
            setPage(1);
            setReloadKey((k) => k + 1);
          }}
        />
        <h2>Your Videos</h2>
        <VideoList page={page} onPageChange={setPage} reloadKey={reloadKey} />
      </main>
    </>
  );
}
