import { escapeHtml } from '../utils/html.js';
import type { LensInfo } from '../types/traffic.js';
import type { TrafficApiService } from '../services/traffic-api.service.js';

const TRAFFIC_VIEW = 'traffic';
const LENS_VIEW_PREFIX = 'lens:';

/**
 * Builds a unique tab id per contributor. The prefix keeps a packageId such as `traffic` from colliding with
 * the built-in tab, and a suffix separates contributors that share a packageId.
 */
export function lensViewIds(lenses: LensInfo[]): string[] {
  const seen = new Map<string, number>();
  return lenses.map(l => {
    const base = LENS_VIEW_PREFIX + (l.metadata?.packageId ?? '');
    const count = (seen.get(base) ?? 0) + 1;
    seen.set(base, count);
    return count === 1 ? base : `${base}#${count}`;
  });
}

/**
 * Renders one generic key-value tab per registered Lens diagnostics contributor
 * (ILensDiagnosticsContributor) returned by GET {basePath}/api/lenses.
 */
export class LensesView {
  private lenses: LensInfo[] = [];
  private lensIds: string[] = [];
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
    this.lensIds = lensViewIds(this.lenses);
    if (this.currentView !== TRAFFIC_VIEW && !this.lensIds.includes(this.currentView)) {
      this.currentView = TRAFFIC_VIEW;
    }
    try {
      this.render();
    } catch (err) {
      console.error('Lens rendering failed:', err);
    }
  }

  private render(): void {
    const tabs = document.getElementById('view-tabs');
    const lensView = document.getElementById('lens-view');
    if (!tabs || !lensView) return;

    tabs.classList.toggle('hidden', this.lenses.length === 0);
    const tabButtons = [{ id: TRAFFIC_VIEW, label: '📡 HTTP Traffic' }]
      .concat(this.lenses.map((l, i) => ({ id: this.lensIds[i], label: l.metadata?.displayName || l.metadata?.packageId || 'Lens' })))
      .map(t => `<button class="view-tab-btn${t.id === this.currentView ? ' active' : ''}" data-view="${escapeHtml(t.id)}">${escapeHtml(t.label)}</button>`)
      .join('');
    tabs.innerHTML = tabButtons;

    const showTraffic = this.currentView === TRAFFIC_VIEW;
    document.querySelector('.filter-bar')?.classList.toggle('hidden', !showTraffic);
    document.querySelector('.main-layout')?.classList.toggle('hidden', !showTraffic);
    lensView.classList.toggle('hidden', showTraffic);

    if (!showTraffic) {
      const lens = this.lenses[this.lensIds.indexOf(this.currentView)];
      lensView.innerHTML = lens ? renderLens(lens) : '';
    }
  }
}

/** Renders a contributor's metadata and latest snapshot as key-value tables. */
export function renderLens(lens: LensInfo): string {
  const m = lens.metadata ?? { packageId: '', displayName: '', description: null, version: null };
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
      .map(([k, v]) => `<tr><td>${escapeHtml(k)}</td><td><code>${escapeHtml(v == null ? '' : String(v))}</code></td></tr>`)
      .join('');
    body = `
      <table class="timing-table">
        <tr><th>Captured</th><td>${escapeHtml(new Date(s.timestamp).toLocaleString())}</td></tr>
        <tr><th>Events</th><td>${escapeHtml(String(s.eventCount ?? ''))}</td></tr>
      </table>
      ${rows
        ? `<table class="headers-table"><thead><tr><th>Key</th><th>Value</th></tr></thead><tbody>${rows}</tbody></table>`
        : '<p class="muted">Snapshot contains no data.</p>'}`;
  }

  return `
    <div class="detail-section">
      <h3>${escapeHtml(m.displayName || m.packageId)} <button id="btn-lens-refresh">⟳ Refresh</button></h3>
      <table class="timing-table">${meta}</table>
      ${body}
    </div>`;
}
