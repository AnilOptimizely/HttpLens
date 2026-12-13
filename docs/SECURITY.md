# HttpLens Security Guide

Since 2.0, HttpLens is **safe by default**. With no configuration it only captures traffic and maps the dashboard in the `Development` environment, never stores credentials, and refuses to expose an unauthenticated dashboard anywhere else. Every relaxation is an explicit opt-in.

## Security Architecture

```
Startup → Environment guard (AllowedEnvironments / AllowAllEnvironments)
        → Unauthenticated-dashboard check (throws outside Development without ApiKey / AuthorizationPolicy)
Request → IsEnabled Guard (404)
        → IP Allowlist (403)
        → API Key Auth (401, API and hub only)
        → ASP.NET Core Authorization Policy (401/403)
        → Endpoint Handler
```

Each request layer short-circuits — if `IsEnabled = false`, the IP check never runs; if the IP check fails, the API key check never runs; and so on.

## Defaults at a glance

| Concern | 2.0 default |
|---|---|
| Environments | `Development` only (`AllowedEnvironments = []`). No `IHostEnvironment` registered → nothing captured. |
| Dashboard outside Development | `MapHttpLensDashboard()` throws unless `ApiKey` or `AuthorizationPolicy` is set; re-checked per request (404 if the key is removed by a reload) |
| API key transport | `X-HttpLens-Key` header for the JSON API; `?key=` accepted only by the SignalR hub |
| API key comparison | SHA-256 + `CryptographicOperations.FixedTimeEquals` (constant time) |
| Sensitive headers | Stored as `[REDACTED]` (`Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, `X-Api-Key`) |
| Sensitive body fields | JSON properties / form fields such as `access_token`, `refresh_token`, `id_token`, `client_secret`, `password` stored as `[REDACTED]` |
| Sensitive query parameters | `code`, `access_token`, `api_key`, `key`, `sig`, … stored as `[REDACTED]` |
| Streaming / binary bodies | Never captured or buffered (`text/event-stream`, NDJSON, images, `application/octet-stream`, …) |

## Security Layers

### Environment Guard (`AllowedEnvironments`, `AllowAllEnvironments`)

`AllowedEnvironments` lists the host environments in which HttpLens is active. **When empty (the default) only `Development` is allowed.** Set `AllowAllEnvironments = true` to opt out of the guard entirely.

The guard is applied in every place HttpLens can act:

- `AddHttpLens(IHostEnvironment, ...)` registers nothing when the environment is not allowed. The decision uses only the values set inside the `configure` callback; options bound elsewhere (for example a separate `services.Configure<HttpLensOptions>(...)` or appsettings binding outside the callback) are not seen. Bind configuration inside the callback, or use the non-environment overload, which evaluates the guard when the handler is attached.
- `AddHttpLens(...)` always registers services, but only attaches the capture handler to `IHttpClientFactory` clients and only starts the `DiagnosticListener` interceptor when the registered `IHostEnvironment` is allowed. With no `IHostEnvironment` registered (e.g. a bare `ServiceCollection`), capture is off unless `AllowAllEnvironments = true`.
- `MapHttpLensDashboard()` maps nothing when the environment is not allowed, so every dashboard route returns 404.

```csharp
// Development (default)
builder.Services.AddHttpLens();

// Development + Staging
builder.Services.AddHttpLens(options =>
{
    options.AllowedEnvironments.AddRange(["Development", "Staging"]);
    options.ApiKey = builder.Configuration["HttpLens:ApiKey"];
});

// Everywhere (escape hatch)
builder.Services.AddHttpLens(options =>
{
    options.AllowAllEnvironments = true;
    options.AuthorizationPolicy = "HttpLensAccess";
});
```

> **Note:** The environment guard is evaluated at startup. Changing `AllowedEnvironments` at runtime (e.g. via `appsettings.json` reload) has no effect — the app must be restarted.

### No unauthenticated dashboard outside Development

When the dashboard is allowed in a non-Development environment, `MapHttpLensDashboard()` throws `InvalidOperationException` at startup unless `ApiKey` or `AuthorizationPolicy` is configured. This prevents shipping an open dashboard (including `DELETE /api/traffic`) by accident.

### Master Switch (`IsEnabled`)

Controls whether HttpLens is active at all. When `false`, the delegating handler becomes a pass-through (no traffic is captured) and all dashboard/API routes return 404.

`IsEnabled` is backed by `IOptionsMonitor<HttpLensOptions>`, so it reloads at runtime when `reloadOnChange: true` is set on the configuration source.

```csharp
builder.Services.AddHttpLens(options =>
    builder.Configuration.GetSection("HttpLens").Bind(options));
```

### API Key (`ApiKey`)

When `ApiKey` is set to a non-empty string:

- Every JSON API request must send the key in the `X-HttpLens-Key` header. `?key=` on the API is **rejected**, so keys do not end up in access logs, browser history or `Referer` headers.
- The SignalR hub (`{DashboardPath}/hub`) also accepts `?key=`, because browsers cannot set custom headers on WebSocket / Server-Sent Events connections.
- The static SPA shell (HTML/JS/CSS, no traffic data) is served without the key so the browser can load it.

Requests that omit or provide the wrong key receive `401 Unauthorized` with a JSON error body. Keys are compared in constant time.

```csharp
builder.Services.AddHttpLens(options =>
{
    options.ApiKey = "my-secret-key";
});
```

Open the dashboard once with `/_httplens?key=my-secret-key`. The SPA moves the key into `sessionStorage`, removes it from the address bar and sends it as `X-HttpLens-Key` on every API call.

> **Note:** an empty `ApiKey` is treated the same as `null` (no key required) **in Development only**. Outside Development, if `ApiKey` becomes empty at runtime (for example a configuration reload removes it) and no `AuthorizationPolicy` was mapped, the API and SignalR hub return 404 instead of opening up.

`ApiKey` supports runtime reloading via `IOptionsMonitor<T>`.

### IP Allowlist (`AllowedIpRanges`)

Restricts dashboard access (SPA, API and hub) to a list of IP addresses or CIDR ranges. When empty (the default), all IP addresses are allowed.

| Format | Example |
|---|---|
| Exact IPv4 | `127.0.0.1` |
| Exact IPv6 | `::1` |
| IPv4 CIDR | `10.0.0.0/8`, `192.168.1.0/24` |
| IPv6 CIDR | `::1/128` |

IPv4-mapped IPv6 addresses (e.g. `::ffff:127.0.0.1`) are normalised to IPv4 before matching.

```csharp
builder.Services.AddHttpLens(options =>
{
    options.AllowedIpRanges.AddRange(["127.0.0.1", "::1", "10.0.0.0/8"]);
});
```

Requests from IPs not in the allowlist receive `403 Forbidden`. `AllowedIpRanges` supports runtime reloading.

### Authorization Policy (`AuthorizationPolicy`)

Applies a named ASP.NET Core authorization policy to all HttpLens routes (SPA, API and hub). The policy must be registered via `AddAuthorization()`.

```csharp
builder.Services.AddAuthorization(options =>
    options.AddPolicy("HttpLensAccess", policy => policy.RequireRole("Admin")));

builder.Services.AddHttpLens(options =>
{
    options.AllowedEnvironments.AddRange(["Development", "Staging"]);
    options.AuthorizationPolicy = "HttpLensAccess";
});
```

> **Note:** `AuthorizationPolicy` is read when `MapHttpLensDashboard()` is called and is not reloaded at runtime.

### Redaction (`SensitiveHeaders`, `SensitiveBodyKeys`, `SensitiveQueryKeys`)

HttpLens never stores credentials. Before a record is stored:

- Values of `SensitiveHeaders` are replaced with `[REDACTED]`.
- JSON bodies (`application/json`, `text/json`, `*+json`) are parsed and the values of any property in `SensitiveBodyKeys` — at any depth, including inside arrays — are replaced with `[REDACTED]`. Truncated JSON falls back to a best-effort pattern scan.
- `application/x-www-form-urlencoded` bodies have matching field values redacted.
- Query parameters in `SensitiveQueryKeys` are redacted in the stored request URI.

All matching is case-insensitive and uses `Lens.Abstractions.IRedactor`. The application itself always receives the real, unmodified response. Add your own keys as needed:

```csharp
builder.Services.AddHttpLens(options =>
{
    options.SensitiveHeaders.Add("X-Tenant-Secret");
    options.SensitiveBodyKeys.Add("ssn");
    options.SensitiveQueryKeys.Add("session");
});
```

Redaction carries through to every export (cURL, C#, `.http`, HAR).

## Middleware Execution Order

Security checks are applied automatically inside `MapHttpLensDashboard()`. No `UseMiddleware` calls are needed:

| Order | Check | Trigger condition | Response |
|---|---|---|---|
| 1 | Enabled guard | `IsEnabled = false` | 404 Not Found |
| 2 | IP allowlist | Client IP not in `AllowedIpRanges` | 403 Forbidden |
| 3 | API key (API and hub only) | Key missing or wrong | 401 Unauthorized (JSON body) |
| 4 | Authorization policy | Policy not satisfied | 401 / 403 (ASP.NET Core) |
| 5 | Endpoint handler | — | 200 OK |

## Runtime Configuration

| Option | Reload support |
|---|---|
| `IsEnabled` | ✅ Runtime reload |
| `ApiKey` | ✅ Runtime reload (removing it outside Development fails closed with 404) |
| `AllowedIpRanges` | ✅ Runtime reload |
| `SensitiveHeaders` / `SensitiveBodyKeys` / `SensitiveQueryKeys` | ✅ Runtime reload |
| `AllowedEnvironments` / `AllowAllEnvironments` | ❌ Startup only |
| `AuthorizationPolicy` | ❌ `MapHttpLensDashboard()` time only |

## Testing Security

`TestServer` hosts default to the **Production** environment, so HttpLens is inactive in them unless you set the environment:

```csharp
private static IHostBuilder CreateHost(Action<HttpLensOptions>? configure = null) =>
    new HostBuilder().ConfigureWebHost(web =>
    {
        web.UseTestServer();
        web.UseEnvironment("Development");
        web.ConfigureServices(services =>
        {
            services.AddRouting();
            services.AddHttpLens(configure);
        });
        web.Configure(app =>
        {
            app.UseRouting();
            app.UseEndpoints(endpoints => endpoints.MapHttpLensDashboard());
        });
    });

[Fact]
public async Task ApiKey_MissingKey_Returns401()
{
    using var host = await CreateHost(o => o.ApiKey = "secret").StartAsync();
    var response = await host.GetTestClient().GetAsync("/_httplens/api/traffic");
    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
}
```

## Troubleshooting

| Symptom | Likely cause | Fix |
|---|---|---|
| Dashboard returns 404 / nothing captured | Not running in `Development`, `IsEnabled = false`, or `AllowedEnvironments` excludes the environment | Check `ASPNETCORE_ENVIRONMENT`; add it to `AllowedEnvironments` or set `AllowAllEnvironments = true` |
| `InvalidOperationException` at startup mentioning `ApiKey` | Dashboard allowed outside Development without authentication | Set `ApiKey` or `AuthorizationPolicy` on `HttpLensOptions`, or on `LensOptions` when the dashboard is mapped by `MapLens()` |
| API returns 401 | `ApiKey` configured but not sent in the header | Open the dashboard with `?key=<your-key>` once, or send `X-HttpLens-Key` |
| Dashboard returns 403 | Client IP not in `AllowedIpRanges` | Add the client IP or CIDR range; localhost may appear as `::1` |
| App crashes at startup with policy error | `AuthorizationPolicy` names an unregistered policy | Register it with `AddAuthorization(o => o.AddPolicy(...))` |
| Response body shows `[REDACTED]` | The field is in `SensitiveBodyKeys` | Intended; remove the key from the set only if the value is not a secret |
