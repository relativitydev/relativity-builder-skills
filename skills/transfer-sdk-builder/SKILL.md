---
name: transfer-sdk-builder
description: Use when someone wants to create, update or troubleshoot a .NET project that moves files to or from Relativity aiR fileshares with the Relativity Transfer SDK (Relativity.Transfer.SDK NuGet package): Staging Area uploads and downloads (StructuredData, ProcessingSource, ARM, TenantVM), file lists, job-based transfers, Azure cloud uploads, aiR-to-aiR transfers, throughput checks, or modernizing code from the older relativity-transfer-sdk-samples. Produces a compiling console app that authenticates with an OAuth2 Client Credentials bearer token, never Basic auth.
---

# Relativity aiR Transfer SDK Builder

You are helping a developer build a .NET program that moves files to and from Relativity aiR fileshares
with the **Relativity Transfer SDK**. It runs on their own machine, server, container or pipeline
(Windows, Linux or macOS) and talks to Relativity over HTTPS.

**Relativity aiR only.** This covers the cloud platform, not Relativity Server. If the user is on Server, say so.

**What this skill does and does not do.** It produces a console app that compiles, starting from the
templates in this skill. It does **not** run transfers against the user's instance. Running the tool is a
step the user performs with their own OAuth2 client; walk them through it and never say a transfer ran.

**Authentication is always OAuth2 Client Credentials with a bearer token.** Never generate Basic
authentication, a username and password, the Resource Owner (password) flow, or a "fallback" to any of
them, even if the user's old code or Relativity's older samples did. Relativity is deprecating Basic
authentication for API access (see the REST API authentication page under Reference documentation).

## Step 1: Confirm the Transfer SDK fits and pick the workflow

| The user wants to... | Use |
|---|---|
| Upload a local folder or file to the fileshare | Full path workflow (in the template) |
| Upload a specific list of files | `UploadItemsAsync` (in the template) |
| Download a folder or file from the fileshare | Full path workflow (in the template) |
| Register a destination now and send data to it later by job ID | Job-based workflow, `reference/scenarios.md` section 4 |
| Copy from Azure Blob or Data Lake storage | Cloud upload, `reference/scenarios.md` section 6 |
| Move data between two Relativity aiR instances | aiR-to-aiR transfer, `reference/scenarios.md` section 7 |
| Measure upload throughput before a big transfer | Diagnostic workflow, `reference/scenarios.md` section 8 |
| Load documents, metadata or natives into a workspace | Not this skill. The Transfer SDK only moves files; stage them with it, then load them with Relativity's Import Service API |

If the prompt does not say, ask only what you cannot infer: the direction, the source and destination,
Staging Explorer or workspace context (default Staging Explorer), and whether it is a standalone tool or
code inside their existing application. Default to a .NET 10 console app.

## Step 2: Scaffold from the templates

Copy `templates/` from this skill into the user's project folder:

| File | What it holds |
|---|---|
| `MyCompany.MyApp.TransferTool.csproj` | .NET 10 console app; `Relativity.Transfer.SDK` and a `Newtonsoft.Json` pin |
| `Authentication/ClientCredentialsAuthenticationProvider.cs` | `IRelativityAuthenticationProvider` that gets, caches and renews the bearer token |
| `Configuration/TransferSettings.cs` | Reads and validates the environment variables; resolves remote paths |
| `Transfers/TransferCommands.cs` | One method per transfer: upload directory, file or item list; download directory or file |
| `Progress/TransferProgress.cs` | Progress handler: console progress, failed and skipped files (optionally to a log file), the result summary and exit code |
| `Program.cs` | Command-line options, Ctrl+C cancellation, error chain printing with hints |

Then make it theirs:

1. Replace `MyCompany.MyApp` everywhere with the user's root namespace (for example `Contoso.Ediscovery`):
   namespaces, `RootNamespace`, `AssemblyName`, the default client name in `TransferSettings.cs`, and
   the `.csproj` file name itself.
2. **Check for a newer SDK on nuget.org.** Run
   `dotnet package search Relativity.Transfer.SDK --exact-match --source https://api.nuget.org/v3/index.json`
   and use the highest stable version (the list is not sorted; ignore prereleases). Name the nuget.org
   source explicitly: without it the command also lists versions from any private feeds configured on the
   machine, which other people cannot restore. 4.11.1 was the latest when this skill was written.
   Relativity retired older versions on July 1, 2026, and they no longer work.
3. Shape it to the prompt: delete the commands they don't need, add any scenario from
   `reference/scenarios.md`, and if the transfer is embedded in their application, move the code from
   `TransferCommands` into it and keep the authentication provider as is.
4. Build with `dotnet build -c Release`. Fix every error and warning except these, which come from the
   SDK's own dependencies (see `reference/sdk-api.md`, "Known build and runtime quirks"): **NU1902 for
   OpenTelemetry.Api 1.7.0**, which may appear, and on .NET Framework, **MSB3245 for Mono.Posix**. Treat any
   `CS0618` obsolete warning as a bug.

Before writing any SDK call that is not in the template, check its exact signature in
`reference/sdk-api.md`. Do not guess member names from older samples or from memory.

## Step 3: Authentication rules

The SDK takes only an access token, through `IRelativityAuthenticationProvider`. The template's provider:

- POSTs `grant_type=client_credentials`, `client_id`, `client_secret` and `scope=SystemUserInfo` (the scope
  Relativity documents for Client Credentials) as form data to `{instance}/Relativity/Identity/connect/token`.
- Caches the token and fetches a new one shortly before `expires_in` runs out. The SDK calls the provider
  again when its token expires, so a provider that returns the same token forever can make long transfers
  fail. (The provider in Relativity's samples repository keeps its first token for the life of the
  process; don't copy that pattern.)
- Lets only one token request go out at a time, and never logs the token or the secret.

Keep these rules in anything you generate:

- Read the instance URL, client ID and secret from environment variables (`RELATIVITY_INSTANCE_URL`,
  `RELATIVITY_CLIENT_ID`, `RELATIVITY_CLIENT_SECRET`) or the user's secret store. Never hard-code them, and
  never put them in `appsettings.json` or another file that could be committed.
- `RELATIVITY_INSTANCE_URL` is the scheme and host only (`https://tenant.relativity.one`). A `/Relativity`
  suffix makes the SDK call the wrong endpoints.
- One provider per process, shared by every transfer.

**What the user sets up in Relativity** (walk them through it):

1. Create a dedicated user for transfers, **not** a member of the System Administrators group. Give it only
   the permissions it needs (Step 4).
2. On the **OAuth2 Client** tab, create a client that uses the **Client Credentials** flow, with that user
   as the **Context User**. Relativity recommends an **Access Token Lifetime** of 60 minutes.
3. Copy the client ID and secret into the environment variables. If the secret is regenerated later, the
   token request fails with `400 invalid_client` until the new secret is set.

## Step 4: Paths and permissions

- **Remote paths are UNC paths** on the Relativity aiR fileshare, for example
  `\\files.t001.ctus000001.r1.kcura.com\T001\StructuredData\Imports`. The fileshare root is on the
  **Servers** tab (filter by type Fileshare): take its UNC path **without** the trailing `\Files\`. The
  template accepts full UNC paths, or paths relative to `RELATIVITY_FILESHARE_ROOT`, and refuses a root
  that ends in `\Files`.
- **Staging Area governance:** you can only read and write under `ARM`, `StructuredData`,
  `ProcessingSource` and `TenantVM` at the fileshare root. Anything else, including a path through
  `\Files`, fails before any file moves with `BackendServiceException: Staging area '<folder>' is not
  approved for use as destination/source.`, where `<folder>` is the first folder after the share.
- **Local paths must be absolute.** The template converts relative ones against the current directory,
  which for a scheduled task is usually not the folder the user expects, so pass absolute paths there.
  Use `DirectoryPath` for folders and `FilePath` for files.
- **Item lists:** each `TransferEntity` pairs an absolute local `Source` with a `RelativeDestination` that
  includes the file name (`Custodian1\mail.pst`) and is joined to the destination directory. The
  template's `upload-items` resolves relative local paths in the list against the list file's folder and
  checks every line before it starts.
- **Permissions:** `WithStagingExplorerContext()` needs the instance permission **Access RelativityOne
  Staging Explorer**. `WithWorkspaceContext(id)` needs **Allow Import** and **Allow Export** in that workspace.
- **Downloads:** the local destination is a directory; the template creates it if it is missing.

## Step 5: Options, progress and results

- **Overwrite:** by default, files that already exist at the destination are **skipped**. Set
  `CustomOverwritePolicy = new AlwaysOverwritePathPolicy()` to replace them, or implement
  `IFileOverwritingPolicy` to decide per file. The boolean `OverwritePolicy` is obsolete.
- **Retries:** the SDK default is no retry. The template sets `ExponentialPolicy(TimeSpan.FromSeconds(2), 3)`.
- **Exclusion:** `IFileExclusionPolicy` on directory and item list options. Import it from
  `Relativity.Transfer.SDK.Interfaces.Options.Policies`; a type with the same name in
  `Relativity.TransferApi.Interfaces.Policies` causes an ambiguity error if both namespaces are imported.
  Excluded files are counted in `TransferJobStatistics.Excluded`. The SDK does not document whether they
  also reach `OnSkippedItem`, so if the user needs a list of excluded files, record them inside the policy.
- **Connections and speed:** `MaxHttpConnections` (1 to `ProcessorCount * 8`; anything else throws),
  `MaximumSpeed` in Mbps (minimum 34), `NetworkTimeout`, `CalculateShaHashes`.
- **Progress:** the SDK keeps no list of failed or skipped files. `OnFailedItem` and `OnSkippedItem` are the
  only record, and `TransferItemState.Exception` holds the reason. Keep callbacks fast.
- **Results:** check `result.State` with `is TransferJobCompleted`, `TransferJobCompletedWithWarnings`,
  `TransferJobFailed`, `TransferJobCancelled`, and check `TotalFilesFailed` and `TotalFilesSkipped`. A
  "completed" job can still have failed files. Print `result.CorrelationId`: it is the job ID.
- **Files that already exist:** against Relativity aiR, each one reaches `OnSkippedItem` as
  `Relativity.TransferApi.Interfaces.Exceptions.FileSkippedException` ("The file was skipped.", no error
  code), and the job ends `TransferJobCompletedWithWarnings`, not `TransferJobCompleted`. The SDK's own
  `ItemSkippedException` with `TransferJobErrorCode.PathAlreadyExists` is the documented form. The template
  treats both as the expected skip, and treats `CompletedWithWarnings` as success when nothing failed and
  every skip was one of these. Any other skip changes the exit code.
- **Cancellation:** the method's `CancellationToken` stops the SDK on this machine. For cloud and aiR-to-aiR
  transfers, `JobCancellationToken` in the options cancels the job on the server.

## Step 6: Don't copy outdated patterns

Code from Relativity's older samples, blog posts or memory often has these problems. Fix them on sight:

| Outdated | Current |
|---|---|
| Basic auth, username and password, or a password grant | OAuth2 Client Credentials bearer token (Step 3) |
| Token fetched once and cached forever | Renew before `expires_in` runs out (template provider) |
| Client ID and secret in `appsettings.json` | Environment variables or a secret store |
| `OverwritePolicy = true/false` | `CustomOverwritePolicy` (`AlwaysOverwritePathPolicy`, `NeverOverwritePathPolicy`, or your own) |
| `StepProgress.Name` | `StepProgress.StepType` (and `StepType.Synchronization` is deprecated) |
| `TransferClientBuilder.Instance` | `TransferClientBuilder.FullPathWorkflow` |
| SDK versions earlier than the latest on nuget.org | The latest version (Step 2) |
| `net6.0` target | `net10.0` (or `net8.0`; .NET 6 is out of support) |
| Transitive Newtonsoft.Json 10.0.2 | Pin `Newtonsoft.Json` 13.0.3 |
| Scanning all loaded assemblies with `GetTypes()` | Scan only your own assemblies (the SDK's Azure assembly references one the package doesn't ship) |

The SDK also has capabilities Relativity's samples repository does not show: `DiagnosticWorkflow`
(throughput check), `CalculateShaHashes`, `NetworkTimeout`, `JournalPath`,
`SkipTransferringEmptyDirectories`, per file `CustomOverwritePolicy`, and `FailureCategory` on results and
exceptions.

## Step 7: Run it (the user does this)

1. Set the environment variables in their own terminal (PowerShell shown). The secret is read with a
   hidden prompt so it does not end up in the shell's history:
   ```powershell
   $env:RELATIVITY_INSTANCE_URL = "https://yourtenant.relativity.one"
   $env:RELATIVITY_CLIENT_ID = "<client id>"
   $env:RELATIVITY_CLIENT_SECRET = [System.Net.NetworkCredential]::new("", (Read-Host "Client secret" -AsSecureString)).Password
   $env:RELATIVITY_FILESHARE_ROOT = "\\files.t001.ctus000001.r1.kcura.com\T001"
   ```
2. Start with a small test folder: `dotnet run -c Release -- upload-directory C:\Temp\TransferTest StructuredData\Imports`
3. Check the result in Relativity's Staging Explorer, then try a download of the same folder.
4. Exit codes (this is the reference; the template and `scenarios.md` refer to it):
   - **0**: the job completed with no failed files. Files skipped because they already existed are fine.
   - **2**: the job finished, but some files failed or were skipped for another reason.
   - **1**: the job failed, was cancelled, or could not start.

**Unattended runs** (Task Scheduler, cron, a pipeline): see `reference/scenarios.md` section 9. In short:
pass absolute local paths (a scheduled task's working directory is not the user's), use `--log-file` and
`--quiet`, load the secret from a secret store at run time (never the task's command line), and choose an
overwrite strategy for files that already exist.

## Troubleshooting

The SDK wraps the real cause in inner exceptions; the template prints the whole chain. Match on the
innermost useful message:

- **`400 invalid_client` from the token request:** wrong client ID or secret, or the secret was
  regenerated. Copy it again from the OAuth2 Client tab.
- **`UnauthorizedException`:** Relativity or Azure rejected the token. Check the OAuth2 client is enabled and
  its Context User is active.
- **"Staging area '<folder>' is not approved for use as destination/source.":** the first folder after
  the share is not `ARM`, `StructuredData`, `ProcessingSource` or `TenantVM`. If it names `Files`, take
  `\Files` out of the path or the fileshare root.
- **`BackendServiceException: Forbidden`:** the Context User lacks the permission for the chosen context
  (Step 4).
- **`BackendServiceException: Unsupported Media Type`:** `RELATIVITY_INSTANCE_URL` has a path such as
  `/Relativity`. Use the scheme and host only.
- **"The remote name could not be resolved" or "No such host is known":** wrong instance URL, or DNS or a
  proxy is blocking it. Only outbound HTTPS on port 443 is needed.
- **`InvalidPathException`:** doubled or trailing slashes, unsupported characters, or a relative path.
- **Files skipped ("The file was skipped."):** they already exist at the destination. Use `--overwrite` or
  a custom overwrite policy.
- **`ArgumentOutOfRangeException` on options:** `MaxHttpConnections` was set to 0 or above
  `ProcessorCount * 8`. Leave it unset unless you need to limit connections.
- **`ReflectionTypeLoadException` mentioning `Relativity.Transfer.Engine`:** something scanned the SDK's
  assemblies with reflection. Scan only your own.
- **Ambiguous reference `IFileExclusionPolicy`:** both policy namespaces are imported (Step 5).

## Reference files in this skill

- `reference/sdk-api.md`: the verified public API of version 4.11.1: builders, client methods, every
  option with its default, progress and result types, exceptions, obsolete members, build quirks.
- `reference/scenarios.md`: compiled snippets for exclusion and overwrite policies, tuning, the job-based
  workflow, workspace context, cloud upload, aiR-to-aiR, throughput checks, and unattended runs.

## Reference documentation

- Relativity Transfer SDK: https://platform.relativity.com/RelativityaiR/Content/Transfer_API/Relativity_Transfer_SDK.htm
- aiR-to-aiR transfers: https://platform.relativity.com/RelativityaiR/Content/Transfer_API/Relativity_aiR-to-Relativity_aiR_transfers.htm
- Transfer Service (cloud transfers, QC report): https://platform.relativity.com/RelativityaiR/Content/Transfer_API/Relativity_Transfer_Service.htm
- REST API authentication (bearer tokens, scopes, Basic auth deprecation): https://platform.relativity.com/RelativityaiR/Content/REST_API/REST_API_authentication.htm
- OAuth2 clients: https://help.relativity.com/RelativityaiR/Content/Relativity/Authentication/OAuth2_clients.htm
- Staging Area: https://help.relativity.com/RelativityaiR/Content/Relativity/Staging_Area.htm
- Relativity's samples: https://github.com/relativitydev/relativity-transfer-sdk-samples
- Package: https://www.nuget.org/packages/Relativity.Transfer.SDK

## Output style

- Generate the files, build, and fix any error before showing the result. Show the build output.
- List the environment variables the user must set and the OAuth2 client and permissions they need.
- Give one small test command to run first, and say what success looks like (exit code 0, "Files failed: 0",
  and the files visible in Staging Explorer).
- Never claim a transfer ran or that the code was tested against their instance.
