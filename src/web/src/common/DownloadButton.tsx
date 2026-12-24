import { useState } from 'react';
import type { DownloadLink } from '../api/contracts';

/** Fetches a short-lived download link only when asked, so it never expires on the page. */
export function DownloadButton({
  getLink,
  label = 'Download',
}: {
  getLink: () => Promise<DownloadLink>;
  label?: string;
}) {
  const [error, setError] = useState<string | null>(null);

  async function download() {
    setError(null);
    // Opened before the request so the browser treats it as a response to the click, not a popup.
    const tab = window.open('about:blank', '_blank');
    if (tab) {
      tab.opener = null;
    }
    try {
      const link = await getLink();
      if (tab) {
        tab.location.href = link.url;
      } else {
        window.location.assign(link.url);
      }
    } catch (e) {
      tab?.close();
      setError(e instanceof Error ? e.message : 'The download link could not be created.');
    }
  }

  return (
    <>
      <button type="button" className="link" onClick={download}>
        {label}
      </button>
      {error && <div className="error">{error}</div>}
    </>
  );
}
