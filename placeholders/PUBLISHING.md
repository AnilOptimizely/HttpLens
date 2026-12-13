# Publishing the placeholder packages

The packages under `packages/` reserve Lens-family IDs on nuget.org at version `0.0.1-placeholder`. They are published by the manual GitHub Actions workflow [`publish-placeholders.yml`](../.github/workflows/publish-placeholders.yml) using nuget.org [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing), so no long-lived API key is needed.

> `README.md` in this folder is packed into every placeholder package as its nuget.org readme, so publishing notes live here instead.

## One-time setup: nuget.org Trusted Publishing policy

Signed in to nuget.org as the package owner (`AnilP`), open your username menu > **Trusted Publishing** and add a policy:

| Field | Value |
|---|---|
| Repository Owner | `AnilOptimizely` |
| Repository | `HttpLens` |
| Workflow File | `publish-placeholders.yml` (file name only, no `.github/workflows/` path) |
| Environment | *(leave empty; the workflow does not use an environment)* |

The policy's scope must allow **pushing new packages** (not only new versions of existing ones), and any package glob must match the placeholder IDs (for example `*`, or the specific IDs). Unpublished IDs such as `ErrorLens`, `EndpointLens`, `BindingLens`, `WebPolicyLens`, `AuthLens` and `HeadlessLens` are rejected otherwise.

A policy for `release.yml` does not cover this workflow; nuget.org matches the workflow file name exactly.

## Running the workflow

The workflow only runs via `workflow_dispatch`, which GitHub allows only once the workflow file is on the default branch (`main`).

1. On GitHub, open **Actions > Publish placeholders > Run workflow**.
2. Run it first with **dry_run** checked (the default). It packs every project under `placeholders/packages/` and uploads the `.nupkg` files as the `placeholder-packages` artifact, without logging in to nuget.org. Check that the job lists the expected packages.
3. Run it again with **dry_run** unchecked. It exchanges the GitHub OIDC token for a short-lived nuget.org API key (`NuGet/login@v1`) and runs `dotnet nuget push --skip-duplicate`.

`--skip-duplicate` makes re-runs safe: IDs already published at `0.0.1-placeholder` are skipped and only new IDs are pushed. New packages can take a few minutes to be validated and indexed on nuget.org.

To reserve another ID, add `packages/<Id>/<Id>.csproj` (see `generate-placeholder-projects.ps1`), merge to `main`, and run the workflow again.

## Fallback: local API-key scripts

If Trusted Publishing is unavailable, the original local scripts still work. They need a nuget.org API key with push rights for new packages:

```powershell
cd placeholders
./pack-placeholders.ps1
$env:NUGET_API_KEY = "<api key>"
./publish-placeholders.ps1
```

Prefer the workflow; use a short-lived, narrowly scoped key for this fallback and delete it afterwards.
