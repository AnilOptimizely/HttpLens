# Changelog

## [2.0.0] — Safe by default

HttpLens 2.0 changes several defaults so that installing the package can never leak credentials or expose an open dashboard. These are **breaking changes**; see *Migrating from 1.x* below.

### Breaking changes

- **Targets .NET 10 and .NET 11 only.** All packages (`HttpLens`, `HttpLens.Core`, `HttpLens.Dashboard`, `HttpLens.Abstractions`) now target `net10.0;net11.0`. `net8.0` and `net9.0` were dropped because .NET 8 and .NET 9 reached end of support on 2026-11-10. Stay on HttpLens 1.x if you cannot upgrade. Microsoft.Extensions.* / Microsoft.Data.Sqlite dependencies now require 10.0.x or later.
- **Development only by default.** An empty `AllowedEnvironments` now means `["Development"]` (via `EnvironmentGuard.DefaultAllowedEnvironments`), in both `AddHttpLens` overloads. In any other environment no capture handler is attached, the diagnostic interceptor does not start, and `MapHttpLensDashboard()` maps no routes (404). If no `IHostEnvironment` is registered, capture is off.
- **No unauthenticated dashboard outside Development.** `MapHttpLensDashboard()` throws `InvalidOperationException` at startup when the dashboard is allowed in a non-Development environment without `ApiKey` or `AuthorizationPolicy`. When the dashboard is mapped by `MapLens()`, the Lens `ApiKey` or `AuthorizationPolicy` also counts, and is re-checked on every API and hub request.
- **API key via header only.** The JSON API accepts the key only in the `X-HttpLens-Key` header; `?key=` is rejected with 401. The SignalR hub still accepts `?key=` because browsers cannot set headers on WebSocket/SSE connections. The static SPA shell is served without a key. The SPA removes `?key=` from the address bar after reading it. The same rules now apply to `/lens`: its JSON API (including `/export`) accepts the key only in the `X-Lens-Key` (or `X-HttpLens-Key`) header, the `/lens` shell is served without a key, and the Lens page downloads exports using the header instead of a `?key=` link.
- **Full redaction.** Sensitive header values are stored as `[REDACTED]` instead of showing the first and last 4 characters. `Proxy-Authorization` was added to `SensitiveHeaders`. `HttpLensOptions.FullyRedactSensitiveHeaders` (added in 1.4) is now `[Obsolete]` and has no effect, and the `SensitiveHeaderMasker.Mask(headers, names, fullyRedact)` overload was removed.
- **Body and query-string redaction.** JSON and `application/x-www-form-urlencoded` bodies have sensitive fields (`access_token`, `refresh_token`, `id_token`, `client_secret`, `password`, …) replaced with `[REDACTED]`, and sensitive query parameters (`code`, `access_token`, `api_key`, `key`, `sig`, …) are redacted in the stored URI. Redaction uses `Lens.Abstractions.IRedactor`.
- **Streaming and binary bodies are not captured.** `text/event-stream`, NDJSON, multipart, image/audio/video, `application/octet-stream` and similar responses are passed through untouched. Other request and response bodies that are not already in memory are captured *as the application reads (or the transport writes) them*: HttpLens never reads ahead of the consumer, keeps at most `MaxBodyCaptureSize` bytes, and fills the body into the stored record once the stream ends, passes the limit or is disposed (the dashboard receives a `RecordUpdated` push). Long-polls and chunked JSON watches therefore return headers immediately. Content without a `Content-Type` is stored only if it looks like text.
- **Credentials in the URI are stripped.** `https://user:pass@host/` is stored as `https://[REDACTED]@host/`.
- **`IHttpContextAccessor` is no longer registered by HttpLens.** `InboundRequestPath` uses the hosting `Activity` (`http.route` / `url.path`) and, if your app calls `AddHttpContextAccessor()`, the current `HttpContext`.

### Added

- `HttpLensOptions.AllowAllEnvironments` — explicit escape hatch that disables the environment guard.
- `HttpLensOptions.SensitiveBodyKeys` and `HttpLensOptions.SensitiveQueryKeys`.
- `HttpTrafficRecord.HttpClientName` is now populated for `IHttpClientFactory` clients (previously always `(unnamed)`).
- `HttpTrafficRecord.InboundRequestPath` is now populated (`"GET /orders/{id}"`) from the parent hosting `Activity`'s `http.route` tag, or from the current `HttpContext` when the app registers `IHttpContextAccessor`.
- `ITrafficStore.Update(record)` and `ITrafficStore.OnRecordUpdated` (default interface members) for bodies that complete after the record is stored; the SignalR hub broadcasts `RecordUpdated`.
- `.http` export: `GET {DashboardPath}/api/traffic/{id}/export/http` and an **.http** button in the dashboard (VS Code REST Client / Visual Studio / Rider format).
- Lens family integration: `GET {DashboardPath}/api/lenses` lists every registered `ILensDiagnosticsContributor`, and the dashboard renders a generic key/value tab for each one. A contributor that throws is reported with its exception type name (never the message).
- `HttpLens.Core` now references `HttpLens.Abstractions`.
- `HttpLens.Abstractions` 0.2.0 also adds `LensPackageMetadata.DetailsPath` (optional path relative to the dashboard base path) and `LensDiagnosticsSnapshot.Sections` (optional list of `LensSection` tables with `Title`, `Columns` and `Rows`; values must already be redacted). `GET {DashboardPath}/api/lenses` returns both fields (`null` when unset). The dashboard renders each section as a table and links to `DetailsPath` only when it is a plain relative path (absolute URLs, `javascript:`, rooted paths and `..` segments are ignored).
- `benchmarks/HttpLens.Benchmarks` — BenchmarkDotNet project measuring handler overhead (disabled / enabled without bodies / enabled with bodies).
- `global.json` (.NET 11 SDK band `11.0.100`, `rollForward: latestFeature`).

### Changed

- `MapHttpLensDashboard(string? path = null)` — the path now defaults to `HttpLensOptions.DashboardPath` instead of a hard-coded `/_httplens`.
- API keys are compared in constant time (SHA-256 + `CryptographicOperations.FixedTimeEquals`).
- The "authentication required outside Development" rule is also enforced per request: if `ApiKey` is removed by a configuration reload and no `AuthorizationPolicy` was mapped, the API and hub return 404 instead of failing open.
- `TrafficHub` no longer repeats the security checks; the endpoint gate covers negotiate and direct WebSocket connects.
- JSON body redaction preserves the original formatting (only redacted values change). Redactors are cached instead of allocated per request.
- `.http` exports flag requests that contain `{{`, which REST Client would treat as a variable.
- Dashboard: lens tab ids are namespaced (`lens:{packageId}`) so a contributor cannot collide with built-in tabs, null values from contributors render as empty, and `.http` export failures are shown to the user.
- CI and release workflows install the .NET 10 and 11 SDKs so every target framework is built and tested.
- Fixed the stale `SensitiveHeaders` XML documentation ("Not implemented in v0.1").

### Removed

- The unused `Microsoft.AspNetCore.SignalR` 1.2.9 central package version (SignalR comes from the `Microsoft.AspNetCore.App` framework reference).

### Migrating from 1.x

| If you… | Do this |
|---|---|
| Use HttpLens only in Development | Nothing. |
| Run HttpLens in Staging, QA or another shared environment | Add the environment to `AllowedEnvironments` **and** set `ApiKey` or `AuthorizationPolicy`. |
| Want HttpLens in every environment (e.g. a sandbox app) | Set `AllowAllEnvironments = true` and configure `ApiKey` or `AuthorizationPolicy`. |
| Call the API with `?key=` (scripts, bookmarks) | Send the `X-HttpLens-Key` header instead. Opening the dashboard with `?key=` still works. |
| Write integration tests with `TestServer` | `TestServer` hosts default to `Production`; call `UseEnvironment("Development")` or set `AllowAllEnvironments = true`. |
| Use HttpLens from a plain `ServiceCollection` (no host) | Set `AllowAllEnvironments = true`, or register an `IHostEnvironment`. |
| Relied on partially masked header values (`Bear…xyz1`) | Values are now fully `[REDACTED]`. |
| Set `FullyRedactSensitiveHeaders = true` (1.4) | Remove it; full redaction is always on. |
| Need a body field or query parameter shown unredacted | Remove it from `SensitiveBodyKeys` / `SensitiveQueryKeys`. |
| Called `MapHttpLensDashboard()` with a custom `DashboardPath` | You no longer need to pass the path twice. |

## [1.4.0] — Lens host (`/lens`)

The shared Lens foundation, built into the existing packages. See [ADR-001](docs/lens-core-adr-001.md).

### Added

- `HttpLens.Abstractions` 0.2.0 (additive): `LensEntry`, `LensSeverity`, `ILensRecorder`, `ILensModule`, `ILensExporter`, `IRedactionPipeline`, `DefaultRedactionPipeline`.
- `HttpLens.Core`: `services.AddLens(options => …)` with `DashboardPath`, `Environments` (default `["Development"]`, `"*"` = all), `Storage = LensStorage.InMemory(maxEntries)` / `LensStorage.Sqlite(path, maxEntries)`, `ApiKey`, `AllowedIpRanges`, `AuthorizationPolicy`, `SensitiveKeys`.
- Exporters: `.AddConsoleExporter()`, `.AddJsonFileExporter(path)` (`.lens` NDJSON), `.AddOpenTelemetryExporter()` (`ActivitySource`/`Meter` "Lens"), `.AddSeqExporter(url, apiKey)`, `.AddExporter<T>()`. They run on a bounded background queue and failures are isolated.
- `AddHttpLens()` registers the Lens host, the `http` module, and a bridge that copies each captured request into the recorder as a fully redacted `LensEntry`.
- `HttpLens.Dashboard`: `app.MapLens()` serves a unified dashboard at `/lens`:
  - a left-nav tab for every `ILensModule` and every `ILensDiagnosticsContributor`, so JwtLens 0.2.0 appears automatically
  - an entries/detail view and `.lens` export
  - the HTTP tab embeds the existing dashboard (mapped automatically)
- New package `HttpLens.Tool`: the `dotnet lens` CLI for `.lens` files (`summary`, `list`, `show`, `convert --to har`).
- `HttpLensOptions.FullyRedactSensitiveHeaders` (opt-in): `[REDACTED]` masking in `/_httplens`.

### Unchanged

- Behavior, defaults and security of `/_httplens` and `ITrafficStore`.

## [1.3.0] — Real-Time & Persistence

### Added

- SignalR hub endpoint at `/_httplens/hub` for real-time push of new traffic records
- `TrafficHubNotifier` hosted service that broadcasts `RecordAdded` events to connected clients
- Optional SQLite persistence via `SqliteTrafficStore` with schema versioning (`schema_version` table)
- New options:
  - `EnableSqlitePersistence` (default: `false`)
  - `SqliteDatabasePath` (default: `httplens.db`)
- Dashboard SignalR client with automatic reconnect and polling fallback
- Header connection indicator states: `⚡ Live`, `🔄 Polling`, `🔁 Reconnecting...`, `⚠️ Disconnected`
- New tests for SQLite store behavior, DI store selection, hub notifier broadcasting, and hub endpoint security

### Changed

- `AddHttpLens()` now conditionally registers `SqliteTrafficStore` or `InMemoryTrafficStore`
- `MapHttpLensDashboard()` now maps and secures the SignalR hub endpoint
- Dashboard transport changed from polling-only to SignalR-first with fallback polling

## [1.2.0] — Filtering & URL Patterns

### Added

- `ExcludeUrlPatterns` option on `HttpLensOptions` — glob-style patterns (`*` wildcard) to exclude specific URLs from capture. Any matching URL is skipped. Exclude takes precedence over include.
- `IncludeUrlPatterns` option on `HttpLensOptions` — glob-style patterns to capture only matching URLs. When non-empty, only URLs matching at least one pattern are captured.
- `UrlPatternMatcher` — static utility class that evaluates URL capture decisions based on exclude/include patterns. Integrated into both `HttpLensDelegatingHandler` and `DiagnosticInterceptor`.
- `TrafficFilterCriteria` — immutable record for server-side traffic filtering criteria (method, status, host, search).
- `TrafficFilter` — static class that applies server-side filtering to traffic records. All criteria combined with AND logic.
- Server-side filtering on `GET /api/traffic` — new optional query parameters: `method`, `status`, `host`, `search`. Filters applied before pagination; `total` reflects filtered count.
- Dashboard filter bar — visual filter bar with method dropdown, status dropdown, host input, search input, and clear button. Wired to the client-side store for instant filtering.
- `FilterBar` TypeScript component — initializes filter inputs and syncs state with the store.
- Comprehensive test suite: `UrlPatternMatcherTests` (13 tests), handler integration tests (4 tests), `TrafficFilterTests` (12 tests), API integration tests (7 tests).

### Changed

- `HttpLensDelegatingHandler.SendAsync()` now checks URL patterns before creating a traffic record.
- `DiagnosticInterceptor.HandleStart()` now checks URL patterns before creating a traffic record.
- `TrafficApiEndpoints.MapHttpLensApi()` GET /traffic endpoint now accepts filter query parameters.
- Dashboard `index.html` now includes a filter bar between the header and the main layout.

## [2.0.0] — Security & Authorization

### Added

- `IsEnabled` master switch on `HttpLensOptions` — disables all capture and returns 404 on dashboard when `false`
- `AllowedEnvironments` option — skip service registration entirely when the current hosting environment is not in the list (zero overhead)
- `ApiKey` option — require `X-HttpLens-Key` header or `?key=` query parameter to access dashboard and API
- `AuthorizationPolicy` option — apply any named ASP.NET Core authorization policy to all HttpLens routes
- `AllowedIpRanges` option — restrict dashboard access by IPv4, IPv6, or CIDR range (e.g. `10.0.0.0/8`)
- `AddHttpLens(IHostEnvironment, Action<HttpLensOptions>?)` overload — checks `AllowedEnvironments` at registration time
- `EnabledGuardMiddleware` — path-scoped 404 when `IsEnabled = false`
- `IpAllowlistMiddleware` — CIDR matching with IPv4-mapped IPv6 normalisation (`::ffff:127.0.0.1` → `127.0.0.1`)
- `ApiKeyAuthMiddleware` — header-first, query-param fallback; returns 401 with JSON error body
- Frontend API key support — `traffic-api.service.ts` reads `?key=` from page URL, stores in `sessionStorage`, injects `X-HttpLens-Key` on every fetch; 401 responses show clear message
- Comprehensive test suite: 135 automated tests covering all security layers, layered combinations, middleware execution order, and edge cases

### Changed

- `HttpLensDelegatingHandler` migrated from `IOptions<HttpLensOptions>` to `IOptionsMonitor<HttpLensOptions>` — options are now read at request time, enabling runtime toggles without restart
- `DiagnosticInterceptor` migrated from `IOptions<HttpLensOptions>` to `IOptionsMonitor<HttpLensOptions>`
- `MapHttpLensApi` return type changed from `void` to `RouteGroupBuilder` (backward-compatible)
- Security middleware applied automatically inside `MapHttpLensDashboard()` — no `UseMiddleware` calls needed in host apps
- All security layers are opt-in — existing users with no security config see zero behavior change

## [1.1.0] — DiagnosticListener Interception

### Added
- `DiagnosticInterceptor` — process-wide interception via `System.Diagnostics.DiagnosticListener` that captures outbound HTTP traffic from manually-newed `HttpClient` instances
- `DiagnosticInterceptorHostedService` — `IHostedService` that manages the interceptor lifecycle
- `EnableDiagnosticInterception` option on `HttpLensOptions` (default: `true`)
- Deduplication flag (`HttpLens.CapturedByHandler`) on `HttpRequestMessage.Options` to prevent double-capture
- Manual HttpClient records show `HttpClientName = "(manual)"` in the dashboard
- `/api/manual` test endpoint in SampleWebApi
- Comprehensive xUnit tests for DiagnosticInterceptor

### Changed
- `HttpLensDelegatingHandler` now sets `HttpLens.CapturedByHandler` option on requests before invoking the inner handler
- `ServiceCollectionExtensions.AddHttpLens()` now registers `DiagnosticInterceptor` and its hosted service

## [1.0.0] — Production Ready

### Added
- Sensitive header masking (Authorization, Cookie, Set-Cookie, X-Api-Key) — headers masked before storage
- Custom sensitive headers configurable via `HttpLensOptions.SensitiveHeaders`
- `RetryDetectionHandler` — Polly retry detection and grouping
- `AddRetryDetection()` extension method for `IHttpClientBuilder`
- Export as cURL — one-click copy of valid cURL command
- Export as C# — one-click copy of `HttpClient`/`HttpRequestMessage` code
- Export as HAR 1.2 — download traffic as HAR file, importable in Chrome DevTools
- Dark/light theme toggle with localStorage persistence
- Correlation tab — TraceId, ParentSpanId, InboundRequestPath, HttpClient name, retry group info
- Export tab — cURL, C#, and HAR export in the detail panel
- Retry group visual — retried requests grouped and indented in the traffic table
- API endpoints for retry groups and exports
- `GetByRetryGroupId()` on `ITrafficStore`
- `SampleWithPolly` sample project demonstrating retry grouping
- Comprehensive test coverage for masker, exporters, and retry handler

### Changed
- `HttpLensDelegatingHandler` now masks sensitive headers and reads retry context
- Version bumped to 1.0.0 across all packages

## [0.5.0] — Dashboard & Live Updates

### Added
- Embedded TypeScript SPA dashboard with esbuild bundling
- REST API with JSON endpoints for traffic data
- Polling-based live updates
- Inbound-to-outbound request correlation via Activity tags
- Client-side filtering (method, status, host, text search)
- Connection status indicator
- Options validation

## [0.1.0] — Initial Release

### Added
- `HttpLensDelegatingHandler` — captures all outbound `HttpClient` requests/responses
- `InMemoryTrafficStore` — thread-safe ring-buffer in-memory traffic store
- `AddHttpLens()` extension — registers services and auto-attaches to all `IHttpClientFactory` clients
- `MapHttpLensDashboard()` extension — mounts the embedded SPA + JSON API
- Traffic JSON API: `GET /api/traffic`, `GET /api/traffic/{id}`, `DELETE /api/traffic`
- TypeScript dashboard UI with dark theme (esbuild-bundled, embedded resource)
- Sample `SampleWebApi` project
- xUnit test suite for Core and Dashboard
- GitHub Actions CI/CD workflows
