export interface HttpTrafficRecord {
  id: string;
  timestamp: string;
  duration: string;
  httpClientName: string;
  requestMethod: string;
  requestUri: string;
  requestHeaders: Record<string, string[]>;
  requestBody: string | null;
  requestContentType: string | null;
  requestBodySizeBytes: number | null;
  responseStatusCode: number | null;
  responseHeaders: Record<string, string[]>;
  responseBody: string | null;
  responseContentType: string | null;
  responseBodySizeBytes: number | null;
  isSuccess: boolean;
  exception: string | null;
  traceId: string | null;
  parentSpanId: string | null;
  inboundRequestPath: string | null;
  attemptNumber: number;
  retryGroupId: string | null;
}

export interface TrafficListResponse {
  total: number;
  records: HttpTrafficRecord[];
}

/** Lens.Abstractions LensPackageMetadata as serialized by GET /api/lenses. */
export interface LensPackageMetadata {
  packageId: string;
  displayName: string;
  description: string | null;
  version: string | null;
  /** Optional path relative to the dashboard base path (HttpLens.Abstractions 0.2+). */
  detailsPath?: string | null;
}

/** Lens.Abstractions LensDiagnosticsSnapshot as serialized by GET /api/lenses. */
export interface LensDiagnosticsSnapshot {
  packageId: string;
  timestamp: string;
  data: Record<string, string>;
  eventCount: number;
  /** Optional structured tables (HttpLens.Abstractions 0.2+). Values are already redacted. */
  sections?: LensSection[] | null;
}

/** Lens.Abstractions LensSection as serialized by GET /api/lenses. */
export interface LensSection {
  title: string;
  columns: string[];
  rows: string[][];
}

/** One entry of GET /api/lenses. */
export interface LensInfo {
  metadata: LensPackageMetadata;
  snapshot: LensDiagnosticsSnapshot | null;
  error: string | null;
}

export type StatusClass = 'success' | 'redirect' | 'client-error' | 'server-error' | 'error';
export type DetailTab = 'request' | 'response' | 'headers' | 'timing' | 'correlation' | 'export';

export interface FilterState {
  method: string;
  status: string;
  host: string;
  search: string;
}

export type ConnectionStatus = 'connected' | 'live' | 'reconnecting' | 'disconnected';
