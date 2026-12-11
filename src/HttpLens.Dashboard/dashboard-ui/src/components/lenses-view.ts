import { escapeHtml } from '../utils/html.js';
import type { LensInfo } from '../types/traffic.js';
import type { TrafficApiService } from '../services/traffic-api.service.js';

const TRAFFIC_VIEW = 'traffic';

/**
 * Renders one generic key-value tab per registered Lens diagnostics contributor
 * (ILensDiagnosticsContributor) returned by GET {basePath}/api/lenses.
 */
export class LensesView {
  private lenses: LensInfo[] = [];
  private currentView = TRAFFIC_VIEW;

  constructor(private readonly api: TrafficApiService) {}

  async init(): Promise<void> {
    document.getElementById('view-tabs')?.addEventListener('click', (e) => {
      const btn = (e.target as Element).closest('.view-tab-btn');
      const view = btn?.getAttribute('data-view');
      if (!view) return;
      this.currentView = view;
      if (view !== TRAFFIC_VIEW) {
        void this.refresh();
      } else {
        this.render();
      }
    });

    document.getElementById('lens-view')?.addEventListener('click', (e) => {
      if ((e.target as Element).closest('#btn-lens-refresh')) void this.refresh();
    });

    await this.refresh();
  }

  async refresh(): Promise<void> {
    try {
      this.lenses = await this.api.fetchLenses();
    } catch (err) {
      console.error('Lens discovery failed:', err);
      this.lenses = [];
    }
    if (this.currentView !== TRAFFIC_VIEW && !this.lenses.some(l => l.metadata.packageId === this.currentView)) {
      this.currentView = TRAFFIC_VIEW;
    }
    this.render();
  }

  private render(): void {
    const tabs = document.getElementById('view-tabs');
    const lensView = document.getElementById('lens-view');
    if (!tabs || !lensView) return;

    tabs.classList.toggle('hidden', this.lenses.length === 0);
    const tabButtons = [{ id: TRAFFIC_VIEW, label: '📡 HTTP Traffic' }]
      .concat(this.lenses.map(l => ({ id: l.metadata.packageId, label: l.metadata.displayName })))
      .map(t => `<button class="view-tab-btn${t.id === this.currentView ? ' active' : ''}" data-view="${escapeHtml(t.id)}">${escapeHtml(t.label)}</button>`)
      .join('');
    tabs.innerHTML = tabButtons;

    const showTraffic = this.currentView === TRAFFIC_VIEW;
    document.querySelector('.filter-bar')?.classList.toggle('hidden', !showTraffic);
    document.querySelector('.main-layout')?.classList.toggle('hidden', !showTraffic);
    lensView.classList.toggle('hidden', showTraffic);

    if (!showTraffic) {
      const lens = this.lenses.find(l => l.metadata.packageId === this.currentView);
      lensView.innerHTML = lens ? renderLens(lens) : '';
    }
  }
}

/** Renders a contributor's metadata and latest snapshot as key-value tables. */
export function renderLens(lens: LensInfo): string {
  const m = lens.metadata;
  const meta = [
    ['Package', m.packageId],
    ['Version', m.version],
    ['Description', m.description],
  ]
    .filter(([, v]) => v)
    .map(([k, v]) => `<tr><th>${escapeHtml(k as string)}</th><td>${escapeHtml(v as string)}</td></tr>`)
    .join('');

  let body: string;
  if (lens.error) {
    body = `<div class="error-box">Snapshot failed: ${escapeHtml(lens.error)}</div>`;
  } else if (!lens.snapshot) {
    body = '<p class="muted">No diagnostics captured yet.</p>';
  } else {
    const s = lens.snapshot;
    const rows = Object.entries(s.data ?? {})
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([k, v]) => `<tr><td>${escapeHtml(k)}</td><td><code>${escapeHtml(v)}</code></td></tr>`)
      .join('');
    body = `
      <table class="timing-table">
        <tr><th>Captured</th><td>${escapeHtml(new Date(s.timestamp).toLocaleString())}</td></tr>
        <tr><th>Events</th><td>${s.eventCount}</td></tr>
      </table>
      ${rows
        ? `<table class="headers-table"><thead><tr><th>Key</th><th>Value</th></tr></thead><tbody>${rows}</tbody></table>`
        : '<p class="muted">Snapshot contains no data.</p>'}`;
  }

  return `
    <div class="detail-section">
      <h3>${escapeHtml(m.displayName)} <button id="btn-lens-refresh">⟳ Refresh</button></h3>
      <table class="timing-table">${meta}</table>
      ${body}
    </div>`;
}
