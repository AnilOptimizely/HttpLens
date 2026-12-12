# HttpLens

> Install one NuGet package, add two lines of code, and see every outbound HTTP call your app makes — in a browser dashboard.

## The Lens family for .NET

HttpLens is the first package in a broader Lens family for .NET: focused, local-first diagnostics packages that make one runtime area visible with minimal setup.

| Package | Purpose |
|---|---|
| HttpLens | Inspect outbound `HttpClient` traffic and retries in a built-in dashboard. |
| AiLens | Diagnose AI/LLM request pipelines, prompts, and model call behavior. |
| AsyncLens | Surface async flow, task timing, and continuation behavior. |
| BlazorLens | Diagnose Blazor render cycles, circuit events, and component interactions. |
| CacheLens | Track cache hits, misses, expirations, and invalidation behavior. |
| ConfigLens | Inspect configuration sources, overrides, and effective values. |
| CookieLens | Diagnose cookie creation, mutation, transport, and policy behavior. |
| DiLens | Inspect dependency injection registrations, lifetimes, and resolutions. |
| GcLens | Surface allocation and garbage collection activity for runtime tuning. |
| [JwtLens](https://github.com/AnilOptimizely/JwtLens) | Diagnose JWT issuance, claims shape, validation, and failures. |
| LogLens | Inspect structured logging flow, enrichment, filtering, and sinks. |
| MailLens | Diagnose email composition, SMTP delivery attempts, and failures. |
| MigrationLens | Track database migration planning, execution, and drift signals. |
| SignalRLens | Diagnose SignalR connection lifecycle, hubs, and message flow. |
| SqlLens | Diagnose SQL command execution, timing, and database interactions. |

> Most Lens packages are currently published as `0.0.1-placeholder` while v0.1 architecture and package design are being finalized.

## Features

- **Automatic interception** — captures all `HttpClient` requests/responses via `IHttpClientFactory`
- **Embedded dashboard** — dark/light theme SPA served at `/_httplens`
- **Safe by default** — captures and serves the dashboard only in `Development` unless you opt in to other environments
- **Redaction** — sensitive headers, JSON / form body fields (`access_token`, `password`, …) and query parameters (`code`, `api_key`, …) are replaced with `[REDACTED]` before storage
- **Request/response body capture** — with configurable size limits; streaming (`text/event-stream`) and binary bodies are never buffered
- **Polly retry detection** — groups retry attempts visually in the dashboard
- **Export** — one-click copy as cURL or C# `HttpClient` code; download `.http` files or HAR 1.2
- **Correlation** — W3C Trace ID, inbound request (`GET /orders/{id}`) that triggered the call (from the hosting `Activity`, or `HttpContext` if you call `AddHttpContextAccessor()`), `IHttpClientFactory` client name
- **Lens family tab** — other Lens packages (e.g. JwtLens) registered as `ILensDiagnosticsContributor` appear as extra dashboard tabs
- **Configurable storage** — in-memory ring buffer by default, optional SQLite persistence
- **Real-time updates** — SignalR live push with automatic polling fallback

## Installation

```shell
dotnet add package HttpLens
```

## Quick Start

```csharp
var builder = WebApplication.CreateBuilder(args);

// 1. Register HttpLens services
builder.Services.AddHttpLens();

var app = builder.Build();

// 2. Mount the dashboard
app.MapHttpLensDashboard();

app.Run();
```

Then open **https://localhost:5001/_httplens** in your browser.

> **HttpLens 2.0 is safe by default.** With no configuration it only captures traffic and maps the dashboard when the app runs in the `Development` environment. In any other environment nothing is attached and `/_httplens` returns 404. See [Security](#security) to enable other environments. Upgrading from 1.x? Read the [migration notes](CHANGELOG.md#200--safe-by-default).

## Unified Lens dashboard (`/lens`)

Since 1.4, HttpLens also hosts the shared Lens foundation. One `/lens` dashboard shows a tab for every installed Lens, so installing JwtLens adds a JWT tab automatically.

```csharp
using Lens.Core;
using Lens.Dashboard;

builder.Services.AddHttpLens();
builder.Services.AddJwtLens(); // any Lens: its tab appears automatically

builder.Services.AddLens(options =>
{
    options.DashboardPath = "/lens";        // unified dashboard
    options.Environments = ["Development"]; // safety (default); "*" = all environments
    options.Storage = LensStorage.InMemory(maxEntries: 1000); // or LensStorage.Sqlite("lens.db")
})
.AddConsoleExporter()
.AddJsonFileExporter("diagnostics.lens")
.AddOpenTelemetryExporter()               // ActivitySource/Meter "Lens"
.AddSeqExporter("http://localhost:5341");

var app = builder.Build();
app.MapLens(); // /lens (also maps /_httplens for the HTTP tab)
```

- **`ILensRecorder`**: a shared in-memory ring buffer or SQLite store (per-module limits) that every Lens writes `LensEntry`s to.
- **`ILensModule`**: the contract a Lens implements to get a tab (id, icon, order, optional dashboard URL). Plain `ILensDiagnosticsContributor`s also get a tab.
- **Shared redaction**: secrets (`Authorization`, `Cookie`, `password`, `token`, `client_secret`, … plus `options.SensitiveKeys`) are replaced with `[REDACTED]` in headers, query strings, and form/JSON bodies before anything is stored or exported.
- **Security**: `/lens` maps nothing outside `options.Environments` and supports `ApiKey`, `AllowedIpRanges` and `AuthorizationPolicy`. The API accepts the key only in the `X-Lens-Key` header. Open `/lens?key=…` once and the page moves the key to `sessionStorage`. For the `/_httplens` dashboard that `MapLens()` maps, a Lens `ApiKey` or `AuthorizationPolicy` also satisfies HttpLens's "authentication required outside Development" rule.
- **`dotnet lens`**: `dotnet tool install -g HttpLens.Tool`, then `dotnet lens summary|list|show|convert --to har <file.lens>`. Download `.lens` files from the dashboard's **Export .lens** button or from the JSON file exporter.

See [ADR-001](docs/lens-core-adr-001.md) for the design.

## Configuration

| Option | Default | Description |
|---|---|---|
| `MaxStoredRecords` | `500` | Maximum number of records kept in memory |
| `MaxBodyCaptureSize` | `64000` | Max characters captured per body |
| `DashboardPath` | `/_httplens` | URL path for the dashboard |
| `SensitiveHeaders` | `Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, `X-Api-Key` | Headers whose values are replaced with `[REDACTED]` |
| `SensitiveBodyKeys` | `access_token`, `refresh_token`, `id_token`, `client_secret`, `password`, … | JSON property / form field names whose values are redacted (case-insensitive) |
| `SensitiveQueryKeys` | `access_token`, `api_key`, `code`, `client_secret`, `password`, … | Query parameter names whose values are redacted in stored URLs |
| `CaptureRequestBody` | `true` | Whether to capture request bodies |
| `CaptureResponseBody` | `true` | Whether to capture response bodies |
| `EnableSqlitePersistence` | `false` | Use SQLite-backed persistent storage instead of in-memory |
| `SqliteDatabasePath` | `httplens.db` | SQLite database file path when persistence is enabled |

```csharp
builder.Services.AddHttpLens(options =>
{
    options.MaxStoredRecords = 1000;
    options.SensitiveHeaders.Add("X-Custom-Secret");
    options.CaptureRequestBody = true;
});
```

## Filtering

### URL Exclusion / Inclusion Patterns

Control which outbound HTTP request URLs are captured using glob-style patterns with `*` wildcards:

```csharp
builder.Services.AddHttpLens(options =>
{
    // Skip health checks and internal service calls
    options.ExcludeUrlPatterns.AddRange(["*health*", "https://internal-service/*"]);

    // Only capture calls to specific APIs
    options.IncludeUrlPatterns.AddRange(["https://api.github.com/*", "*/graphql"]);
});
```

| Option | Default | Description |
|---|---|---|
| `ExcludeUrlPatterns` | `[]` | Glob patterns — URLs matching ANY pattern are NOT captured |
| `IncludeUrlPatterns` | `[]` | Glob patterns — when non-empty, ONLY matching URLs are captured |

- **Exclude takes precedence** — a URL matching both lists is excluded.
- Empty lists preserve default behavior (capture everything).
- Patterns are case-insensitive.

### Server-Side Traffic Filtering

The traffic API supports query parameter-based filtering:

```
GET /_httplens/api/traffic?method=GET&status=2&host=github.com&search=repos
```

| Parameter | Match Type | Example | Description |
|---|---|---|---|
| `method` | Exact (case-insensitive) | `?method=GET` | Filter by HTTP method |
| `status` | Prefix | `?status=4` | Matches 400, 404, 429, etc. |
| `host` | Substring (case-insensitive) | `?host=github.com` | Filter by host in URL |
| `search` | Substring (case-insensitive) | `?search=api` | Free-text URL search |

Filters are applied server-side before pagination. The `total` in the response reflects the filtered count.

### Dashboard Filter Bar

The embedded dashboard includes a visual filter bar with:
- **Method dropdown** — filter by GET, POST, PUT, PATCH, DELETE, HEAD, OPTIONS
- **Status dropdown** — filter by 2xx, 3xx, 4xx, 5xx
- **Host input** — filter by hostname
- **Search input** — free-text URL search
- **Clear Filters button** — reset all filters

## Security

Since 2.0, HttpLens is **safe by default**:

- Capture and the dashboard are active only in `Development` unless `AllowedEnvironments` or `AllowAllEnvironments` says otherwise. When no `IHostEnvironment` is registered, nothing is captured unless `AllowAllEnvironments = true`.
- Outside `Development`, `MapHttpLensDashboard()` throws at startup unless `ApiKey` or `AuthorizationPolicy` is configured.
- The JSON API accepts the API key only via the `X-HttpLens-Key` header; keys are compared in constant time.
- Sensitive headers, body fields and query parameters are stored as `[REDACTED]`. URI user-info (`user:pass@`) is replaced with `[REDACTED]`. Credentials are never stored.
- If a configuration reload removes `ApiKey` outside Development (and no `AuthorizationPolicy` was mapped), the dashboard API returns 404 rather than becoming open.

For a comprehensive security guide, see [Security Documentation](docs/SECURITY.md).

### Security Layers

| Layer | Option | Default | Behaviour |
|---|---|---|---|
| **Master switch** | `IsEnabled` | `true` | When `false`, capture stops and dashboard returns 404 |
| **Environment guard** | `AllowedEnvironments` | `[]` (= `Development` only) | Only capture / map the dashboard in matching environments |
| **Escape hatch** | `AllowAllEnvironments` | `false` | Ignore `AllowedEnvironments` and run everywhere |
| **API key** | `ApiKey` | `null` (off) | Require the `X-HttpLens-Key` header on the API (the SignalR hub also accepts `?key=`) |
| **IP allowlist** | `AllowedIpRanges` | `[]` (all) | Restrict by IP address or CIDR range |
| **Auth policy** | `AuthorizationPolicy` | `null` (off) | Apply any registered ASP.NET Core auth policy |

### Configuration Examples

**Development only (the default — no configuration needed):**

```csharp
builder.Services.AddHttpLens();
```

**Enable Staging too (an API key or authorization policy is then required):**

```csharp
builder.Services.AddHttpLens(options =>
{
    options.AllowedEnvironments.AddRange(["Development", "Staging"]);
    options.ApiKey = builder.Configuration["HttpLens:ApiKey"];
});
```

**Run in every environment (escape hatch):**

```csharp
builder.Services.AddHttpLens(options =>
{
    options.AllowAllEnvironments = true;
    options.AuthorizationPolicy = "HttpLensAdmins";
});
```

**Protect with an API key:**

```csharp
builder.Services.AddHttpLens(options =>
{
    options.ApiKey = "my-secret-key";
});
```

Then open the dashboard at `/_httplens?key=my-secret-key`. The SPA moves the key into `sessionStorage`, removes it from the address bar and sends it on every API call via the `X-HttpLens-Key` header. Passing `?key=` directly to the JSON API is rejected.

**Restrict by IP:**

```csharp
builder.Services.AddHttpLens(options =>
{
    options.AllowedIpRanges.AddRange(["127.0.0.1", "10.0.0.0/8", "::1"]);
});
```

**Toggle at runtime via `appsettings.json`** (production is already off by default):

`appsettings.Development.json`:
```json
{ "HttpLens": { "IsEnabled": true } }
```

`appsettings.Staging.json`:
```json
{ "HttpLens": { "IsEnabled": false } }
```

Then bind in `Program.cs`:

```csharp
builder.Services.AddHttpLens(options =>
    builder.Configuration.GetSection("HttpLens").Bind(options));
```

**Combined example (recommended for shared/staging environments):**

```csharp
builder.Services.AddHttpLens(builder.Environment, options =>
{
    builder.Configuration.GetSection("HttpLens").Bind(options); // includes HttpLens:ApiKey
    options.AllowedEnvironments.AddRange(["Development", "Staging"]);
    // Outside Development, ApiKey or AuthorizationPolicy is required or MapHttpLensDashboard() throws
});
```

> The `IHostEnvironment` overload decides whether to register anything using only what the `configure` callback sets, so bind configuration **inside** the callback as shown.

### Middleware Order

Security checks are applied automatically inside `MapHttpLensDashboard()` in this order:

1. **EnabledGuard** — returns 404 if `IsEnabled = false`
2. **IpAllowlist** — returns 403 if client IP is not in `AllowedIpRanges`
3. **ApiKey** — returns 401 if the `X-HttpLens-Key` header (or `?key=` on the SignalR hub only) is missing or wrong
4. **Authorization policy** — evaluated by ASP.NET Core auth middleware
5. Endpoint handler

No `UseMiddleware` calls are needed in your `Program.cs`.

> **Note:** `MapHttpLensDashboard()` applies the enabled guard, IP allowlist, API key and authorization policy to the API and hub. The static SPA shell (HTML/JS only, no traffic data) is served without an API key so the browser can load it and prompt for one; the enabled guard, IP allowlist and authorization policy still apply to it. The path defaults to `HttpLensOptions.DashboardPath`. If you call `MapHttpLensApi()` directly, only the `authorizationPolicy` parameter (if provided) is applied — IP allowlist and API key checks are skipped.

## Polly Retry Detection

To group Polly retry attempts in the dashboard:

```csharp
builder.Services
    .AddHttpClient("MyClient")
    .AddStandardResilienceHandler()   // Polly resilience
    .Services
    .AddHttpClient("MyClient")
    .AddRetryDetection();             // HttpLens retry tracking
```

Retried requests are grouped visually — the first attempt appears as a normal row, subsequent retries appear indented beneath it.

## Export Features

- **cURL** — Click "📋 Copy" on the Export tab to copy a ready-to-paste cURL command
- **C#** — Copy a complete `HttpClient` / `HttpRequestMessage` code snippet
- **.http** — Download a `.http` file for the Visual Studio / Rider / VS Code REST Client editors (redacted values stay redacted; there is no live replay)
- **HAR** — Click "📦 HAR" to download all filtered traffic as a HAR 1.2 file (importable in Chrome DevTools)

## Lens Family Integration

Any package that registers `Lens.Abstractions.ILensDiagnosticsContributor` (from the `HttpLens.Abstractions` NuGet package) in DI is discovered by the dashboard:

```csharp
builder.Services.AddSingleton<ILensDiagnosticsContributor, MyLensContributor>();
```

`GET {DashboardPath}/api/lenses` returns one entry per contributor, and the SPA renders each as a key-value tab next to **HTTP Traffic**:

```json
[
  {
    "metadata": { "packageId": "JwtLens", "displayName": "JWT Lens", "description": "…", "version": "0.2.0" },
    "snapshot": { "packageId": "JwtLens", "timestamp": "2025-06-01T12:00:00+00:00", "data": { "tokensValidated": "3" }, "eventCount": 3 },
    "error": null
  }
]
```

`snapshot` is `null` when the contributor has nothing yet. If `GetLatestSnapshot()` throws, `snapshot` is `null` and `error` holds the exception type name (never the message). This shape is a stable contract for Lens packages.

## Benchmarks

`benchmarks/HttpLens.Benchmarks` measures handler overhead with capture disabled, enabled without bodies and enabled with bodies:

```shell
dotnet run -c Release --project benchmarks/HttpLens.Benchmarks
```

## Dark / Light Theme

Toggle between dark and light themes using the 🌙/☀️ button in the header. Preference is saved to `localStorage`.

## API Endpoints

| Endpoint | Description |
|---|---|
| `GET /_httplens/api/traffic?skip=0&take=100` | List traffic records |
| `GET /_httplens/api/traffic?method=GET&status=2&host=...&search=...` | List with server-side filtering |
| `GET /_httplens/api/traffic/{id}` | Get single record |
| `DELETE /_httplens/api/traffic` | Clear all records |
| `GET /_httplens/api/traffic/retrygroup/{groupId}` | Get all attempts in a retry group |
| `GET /_httplens/api/traffic/{id}/export/curl` | Export as cURL |
| `GET /_httplens/api/traffic/{id}/export/csharp` | Export as C# code |
| `GET /_httplens/api/traffic/{id}/export/http` | Export as a `.http` file |
| `GET /_httplens/api/traffic/export/har?ids=...` | Export as HAR 1.2 |
| `GET /_httplens/api/lenses` | Diagnostics snapshots from registered Lens packages |
| `POST /_httplens/hub/negotiate` | SignalR negotiate endpoint for live traffic updates |

## License

MIT
