import { escapeHtml } from '../utils/html.js';
import type { LensInfo, LensSection } from '../types/traffic.js';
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

  constructor(private readonly api: TrafficApiService, private readonly basePath = '') {}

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
      lensView.innerHTML = lens ? renderLens(lens, this.basePath) : '';
    }
  }
}

/**
 * Returns `{basePath}/{detailsPath}` when detailsPath is a plain relative path, otherwise null.
 * Rejects schemes (`javascript:`, `https:`), protocol-relative or rooted paths, backslashes,
 * whitespace/control characters (which browsers strip from URLs) and `..` segments.
 */
export function lensDetailsHref(basePath: string, detailsPath: string | null | undefined): string | null {
  if (!detailsPath) return null;
  if (/[\u0000-\u0020\u007f\\]/.test(detailsPath)) return null;
  if (detailsPath.startsWith('/')) return null;
  const firstSegment = detailsPath.split(/[/?#]/, 1)[0];
  if (firstSegment.includes(':')) return null;
  const pathPart = detailsPath.split(/[?#]/, 1)[0];
  if (pathPart.split('/').some(seg => seg === '..' || seg === '.')) return null;
  return `${basePath.replace(/\/+$/, '')}/${detailsPath}`;
}

function renderSection(section: LensSection): string {
  const columns = Array.isArray(section.columns) ? section.columns : [];
  const rows = Array.isArray(section.rows) ? section.rows : [];
  const head = columns.map(c => `<th>${escapeHtml(c == null ? '' : String(c))}</th>`).join('');
  const body = rows
    .map(r => `<tr>${(Array.isArray(r) ? r : []).map(v => `<td>${escapeHtml(v == null ? '' : String(v))}</td>`).join('')}</tr>`)
    .join('');
  return `
    <h4>${escapeHtml(section.title == null ? '' : String(section.title))}</h4>
    ${rows.length
      ? `<table class="headers-table lens-section-table"><thead><tr>${head}</tr></thead><tbody>${body}</tbody></table>`
      : '<p class="muted">No rows.</p>'}`;
}

/** Renders a contributor's metadata and latest snapshot as key-value tables, plus any structured sections. */
export function renderLens(lens: LensInfo, basePath = ''): string {
  const m = lens.metadata ?? { packageId: '', displayName: '', description: null, version: null };
  const meta = [
    ['Package', m.packageId],
    ['Version', m.version],
    ['Description', m.description],
  ]
    .filter(([, v]) => v)
    .map(([k, v]) => `<tr><th>${escapeHtml(k as string)}</th><td>${escapeHtml(v as string)}</td></tr>`)
    .join('');
  const detailsHref = lensDetailsHref(basePath, m.detailsPath);
  const detailsRow = detailsHref
    ? `<tr><th>Details</th><td><a href="${escapeHtml(detailsHref)}" target="_blank" rel="noopener noreferrer">${escapeHtml(m.detailsPath)}</a></td></tr>`
    : '';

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
        : (s.sections?.length ? '' : '<p class="muted">Snapshot contains no data.</p>')}
      ${Array.isArray(s.sections) ? s.sections.filter(sec => sec).map(renderSection).join('') : ''}`;
  }

  return `
    <div class="detail-section">
      <h3>${escapeHtml(m.displayName || m.packageId)} <button id="btn-lens-refresh">⟳ Refresh</button></h3>
      <table class="timing-table">${meta}${detailsRow}</table>
      ${body}
    </div>`;
}
