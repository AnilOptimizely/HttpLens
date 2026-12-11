import type { HttpTrafficRecord, LensInfo, TrafficListResponse } from '../types/traffic.js';

const SESSION_KEY = 'httplens_api_key';

/** Returns the API key stored in sessionStorage (set from the ?key= query param on page load). */
function getStoredApiKey(): string | null {
  return sessionStorage.getItem(SESSION_KEY);
}

/**
 * Persists the API key from the current page URL's ?key= parameter into sessionStorage, then removes it
 * from the address bar so it does not linger in history, bookmarks or Referer headers.
 */
function captureKeyFromUrl(): void {
  const url = new URL(window.location.href);
  const key = url.searchParams.get('key');
  if (key) {
    sessionStorage.setItem(SESSION_KEY, key);
    url.searchParams.delete('key');
    window.history.replaceState(window.history.state, '', url.pathname + url.search + url.hash);
  }
}

// Run once on module load so the key is available before any API calls.
captureKeyFromUrl();

/** Builds fetch request headers, injecting X-HttpLens-Key when an API key is stored. */
function buildHeaders(): HeadersInit {
  const key = getStoredApiKey();
  return key ? { 'X-HttpLens-Key': key } : {};
}

export class TrafficApiService {
  constructor(private readonly basePath: string) {}

  async fetchTraffic(take = 100, skip = 0): Promise<TrafficListResponse> {
    const res = await fetch(`${this.basePath}/api/traffic?skip=${skip}&take=${take}`, {
      headers: buildHeaders(),
    });
    if (res.status === 401) {
      throw new Error('HttpLens API key required. Open the dashboard with ?key=<your-key> once; it is kept in session storage and sent as the X-HttpLens-Key header.');
    }
    if (!res.ok) throw new Error(`Fetch failed: ${res.status}`);
    return res.json();
  }

  async fetchById(id: string): Promise<HttpTrafficRecord | null> {
    const res = await fetch(`${this.basePath}/api/traffic/${id}`, {
      headers: buildHeaders(),
    });
    if (res.status === 404) return null;
    if (res.status === 401) {
      throw new Error('HttpLens API key required. Open the dashboard with ?key=<your-key> once; it is kept in session storage and sent as the X-HttpLens-Key header.');
    }
    if (!res.ok) throw new Error(`Fetch failed: ${res.status}`);
    return res.json();
  }

  async clearAll(): Promise<void> {
    await fetch(`${this.basePath}/api/traffic`, {
      method: 'DELETE',
      headers: buildHeaders(),
    });
  }

  /** Fetches a captured request as a .http file block (VS / Rider / VS Code REST Client). */
  async fetchHttpFile(id: string): Promise<string> {
    const res = await fetch(`${this.basePath}/api/traffic/${id}/export/http`, {
      headers: buildHeaders(),
    });
    if (!res.ok) throw new Error(`Export failed: ${res.status}`);
    return res.text();
  }

  /** Lists registered Lens diagnostics contributors and their latest snapshots. */
  async fetchLenses(): Promise<LensInfo[]> {
    const res = await fetch(`${this.basePath}/api/lenses`, {
      headers: buildHeaders(),
    });
    if (!res.ok) throw new Error(`Lens discovery failed: ${res.status}`);
    return res.json();
  }
}
