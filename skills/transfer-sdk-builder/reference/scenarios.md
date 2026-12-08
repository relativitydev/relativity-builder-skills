# Transfer SDK scenarios beyond the template

Each snippet compiles against `Relativity.Transfer.SDK` 4.11.1 with `TreatWarningsAsErrors` on (and only
NU1902, the OpenTelemetry.Api advisory from the SDK's dependencies, suppressed), so none of them uses an
obsolete member. They assume:

- `auth`: the template's `ClientCredentialsAuthenticationProvider` (an `IRelativityAuthenticationProvider`)
- `clientName`: your integration's name
- `progress`: an `ITransferProgressHandler`, for example `new TransferProgress(false, false, null).CreateHandler()`
  from the template
- `ct`: a `CancellationToken`

Usings for the whole file:

```csharp
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Relativity.Transfer.SDK;
using Relativity.Transfer.SDK.Interfaces;
using Relativity.Transfer.SDK.Interfaces.Authentication;
using Relativity.Transfer.SDK.Interfaces.Options;
using Relativity.Transfer.SDK.Interfaces.Options.Policies;
using Relativity.Transfer.SDK.Interfaces.Paths;
using Relativity.Transfer.SDK.Interfaces.ProgressReporting;
using Relativity.Transfer.SDK.Interfaces.ProgressReporting.JobStates;
// Alias these two: Relativity.TransferApi.Interfaces.Policies also has an IFileExclusionPolicy.
using IFileOverwritingPolicy = Relativity.TransferApi.Interfaces.Policies.IFileOverwritingPolicy;
using IReadOnlyReference = Relativity.TransferApi.Interfaces.Dto.IReadOnlyReference;
```

## 1. Choose which files go: exclusion policy

Works on directory uploads and downloads and on item lists. `ShouldExcludeAsync` runs for every file, so
keep it fast. Return `true` to leave the file out.

```csharp
public sealed class ExtensionAllowList : IFileExclusionPolicy
{
    private readonly string[] _allowed;
    public ExtensionAllowList(params string[] allowed) { _allowed = allowed; }

    public Task<bool> ShouldExcludeAsync(IFileReference file)
    {
        string extension = Path.GetExtension(file.AbsolutePath);
        return Task.FromResult(!_allowed.Contains(extension, StringComparer.OrdinalIgnoreCase));
    }
}
```

If every file in a directory is excluded, that directory is not created at the destination.

## 2. Decide per file whether to replace it: overwrite policy

By default a file that already exists at the destination is skipped. `AlwaysOverwritePathPolicy` replaces
them all; for a per file decision implement `IFileOverwritingPolicy`. (The boolean `OverwritePolicy` is
obsolete.)

```csharp
public sealed class OverwriteLoadFilesOnly : IFileOverwritingPolicy
{
    // Called for a file that already exists at the destination. Return true to replace it.
    public Task<bool> ShouldOverwriteAsync(IReadOnlyReference source, IReadOnlyReference destination)
    {
        string extension = Path.GetExtension(source.AbsolutePath);
        return Task.FromResult(extension.Equals(".dat", StringComparison.OrdinalIgnoreCase)
                               || extension.Equals(".opt", StringComparison.OrdinalIgnoreCase));
    }
}
```

## 3. Tune retries, speed and connections

```csharp
var options = new UploadDirectoryOptions
{
    ExclusionPolicy = new ExtensionAllowList(".pdf", ".msg", ".dat", ".opt"),
    CustomOverwritePolicy = new OverwriteLoadFilesOnly(),
    TransferRetryPolicyDefinition = TransferRetryPolicyDefinition.LinearPolicy(TimeSpan.FromSeconds(5), 4),
    MaxHttpConnections = 8,          // 1 up to Environment.ProcessorCount * 8; lower it behind restrictive firewalls or NAT
    MaximumSpeed = 200,              // Mbps, minimum 34
    NetworkTimeout = TimeSpan.FromMinutes(2),
    CalculateShaHashes = true,       // SHA1 and SHA256 alongside MD5
    SkipTopLevelDirectory = true,    // copy the folder's contents, not the folder itself
    SkipTransferringEmptyDirectories = true,
};
```

## 4. Job-based workflow

Use it when one step decides where data goes and a later step (or another process) sends or fetches it by
job ID, without passing the fileshare path around. Directories and item lists only.

```csharp
var destination = new DirectoryPath(@"\\files.example.relativity.one\T001\StructuredData\Custodian42");
var jobBuilder = new TransferJobBuilder(auth);   // new TransferJobBuilder(auth, workspaceId) for workspace context

// 1. Register a job that owns the destination path.
Guid firstJobId = Guid.NewGuid();
await jobBuilder.NewJob().CreateUploadDirectoryJobAsync(firstJobId, destination);

// 2. Upload. The job client takes only the source; the destination comes from the job.
ITransferJobClient jobClient = TransferClientBuilder.JobBasedWorkflow
    .WithAuthentication(auth)
    .WithClientName(clientName)
    .WithStagingExplorerContext()
    .Build();
TransferJobResult first = await jobClient.UploadDirectoryAsync(firstJobId,
    new DirectoryPath(@"C:\Collections\Batch1"), new UploadDirectoryOptions(), progress, ct);

// 3. A later upload to the same place: base a new job on the first one.
Guid secondJobId = Guid.NewGuid();
await jobBuilder.FromExistingJob(firstJobId).CreateUploadJobAsync(secondJobId);
TransferJobResult second = await jobClient.UploadDirectoryAsync(secondJobId,
    new DirectoryPath(@"C:\Collections\Batch2"), new UploadDirectoryOptions(), progress, ct);

// 4. Download what an earlier job uploaded.
Guid downloadJobId = Guid.NewGuid();
await jobBuilder.FromExistingJob(firstJobId).CreateDownloadJobAsync(downloadJobId);
TransferJobResult download = await jobClient.DownloadDirectoryAsync(downloadJobId,
    new DirectoryPath(@"C:\Restore"), new DownloadDirectoryOptions(), progress, ct);

// Or register a download of any directory directly:
await jobBuilder.NewJob().CreateDownloadDirectoryJobAsync(Guid.NewGuid(), destination);
```

Always register the job (step 1 or 3) before calling the job client with that ID.

## 5. Workspace context

Use it when the OAuth2 client's user should work through a workspace's permissions (**Allow Import** and
**Allow Export** in that workspace) instead of the instance-level **Access RelativityOne Staging Explorer**
permission. The template's `--workspace <id>` flag does this.

```csharp
ITransferFullPathClient client = TransferClientBuilder.FullPathWorkflow
    .WithAuthentication(auth)
    .WithClientName(clientName)
    .WithWorkspaceContext(workspaceId)
    .Build();
```

The destination must be a fileshare associated with the workspace (through its resource pool). Relativity's
[UploadToFileSharePathBasedOnWorkspaceId sample](https://github.com/relativitydev/relativity-transfer-sdk-samples/blob/main/Source/Relativity.Transfer.SDK.Samples.Repository/FullPathWorkflow/UploadToFileSharePathBasedOnWorkspaceId.cs)
shows looking those fileshares up by workspace ID.

## 6. Cloud upload from Azure storage

Copies from Azure storage into a Relativity aiR fileshare as a job that runs on Relativity's side: your code
starts it and waits for the result. The source is a SAS URL with **Read** and **List** permissions (`sp=rl`).
Relativity's Transfer Service documentation asks for a SAS token valid for at least 7 days, and the
OAuth2 client's user must not be in the System Administrators group.

```csharp
string sasUrl = Environment.GetEnvironmentVariable("AZURE_SOURCE_SAS_URL"); // a secret: never log it

ITransferFullPathClient client = TransferClientBuilder.FullPathWorkflow
    .WithAuthentication(auth)
    .WithClientName(clientName)
    .WithStagingExplorerContext()
    .Build();

using (var stopJob = new CancellationTokenSource())
{
    var options = new CloudUploadOptions
    {
        SkipTopLevelDirectory = false,
        JobCancellationToken = stopJob.Token, // cancel this to cancel the job on the server
    };
    TransferJobResult result = await client.CloudUploadAsync(Guid.NewGuid(), new CloudLocation(sasUrl),
        new DirectoryPath(@"\\files.example.relativity.one\T001\StructuredData\FromAzure"), options, progress, ct);
}
```

`MaxHttpConnections` has no effect on cloud transfers.

## 7. aiR-to-aiR transfer between two instances

Copies a directory from one Relativity aiR instance (the Sender) to another (the Receiver), server side.
Each party authenticates to its own instance with its own OAuth2 client; the Sender never gets
credentials for the Receiver's instance, only a reference token.

Rules from Relativity's documentation:

- Both instances must be the same environment type (no prod-com to prod-gov). Cross-region is fine.
- The destination directory must already exist, in a Staging Area folder.
- The reference token is valid for 7 days; the transfer must finish within that window.
- Only the Receiver can revoke a token. After a **completed** transfer it is revoked automatically once the
  post-transfer QC finishes, so don't revoke it then. Revoke it after a failed or cancelled transfer.
- Both parties need admin-level Staging Area permissions and API access.

```csharp
// RECEIVER (destination instance): create a token for the destination directory.
IReferenceTokenClient receiverTokens = TransferClientBuilder.ReferenceTokenWorkflow
    .WithAuthentication(receiverAuth)
    .Build();
string referenceToken = await receiverTokens.CreateAsync(@"\\files.dest.relativity.one\T002\StructuredData\Incoming", ct);
// Send referenceToken to the Sender over a secure channel.

// SENDER (source instance): check who issued the token before sending anything.
IReferenceTokenClient senderTokens = TransferClientBuilder.ReferenceTokenWorkflow
    .WithAuthentication(senderAuth)
    .Build();
ReferenceTokenValidationResult check = await senderTokens.ValidateAsync(referenceToken, ct);
if (!check.IsValid)
{
    throw new InvalidOperationException("Reference token is not valid: " + check.ErrorMessage);
}
Console.WriteLine("Token issued by " + check.CustomerName); // confirm this is the party you expect

ITransferFullPathClient sender = TransferClientBuilder.FullPathWorkflow
    .WithAuthentication(senderAuth)
    .WithClientName(clientName)
    .WithStagingExplorerContext()
    .Build();
var options = new R1ToR1TransferOptions { JobCancellationToken = CancellationToken.None };
TransferJobResult result = await sender.R1ToR1TransferAsync(Guid.NewGuid(), referenceToken,
    new DirectoryPath(@"\\files.source.relativity.one\T001\StructuredData\Outgoing"), options, progress, ct);

// RECEIVER: revoke only after a failed or cancelled transfer.
if (result.State is TransferJobFailed || result.State is TransferJobCancelled)
{
    await receiverTokens.RevokeAsync(referenceToken, CancellationToken.None);
}
```

If `R1ToR1TransferAsync` throws, the job may already be running on the server: check its status before
revoking the token. In real use the two roles usually run in different organizations; the snippet shows
both only to keep the order clear.

**QC report.** `R1ToR1TransferAsync` returns before the post-transfer QC is done, and the SDK has no
client for QC yet. Use the Transfer Service REST API on the source instance:

```csharp
using (var http = new HttpClient())
{
    http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearerToken);
    http.DefaultRequestHeaders.Add("X-CSRF-Header", "-");
    HttpResponseMessage response = await http.GetAsync(
        new Uri(sourceInstanceUrl, $"/transfer-service/api/v2/transfer/jobs/{jobId}/qc"));
    // 404 = the report is not generated yet (it can take a few minutes after the job finishes).
    // 200 = {"sasUrl": "..."} pointing at a CSV report with file, size, status and error_code columns.
}
```

`bearerToken` is `(await auth.GetCredentialsAsync(ct)).AccessToken` from the Sender's provider.

## 8. Throughput check

Uploads generated test files to a fileshare host and reports the rate, to check a network before a large
transfer.

```csharp
ITransferDiagnosticClient diagnostics = TransferClientBuilder.DiagnosticWorkflow
    .WithAuthentication(auth)
    .WithClientName(clientName)
    .WithStagingExplorerContext()
    .Build();
var options = new ThroughputCheckUploadDirectoryOptions { FilesCount = 500, FileSize = 512000 }; // the defaults
DiagnosticJobResult result = await diagnostics.RunThroughputCheckUploadAsync(Guid.NewGuid(),
    new FileshareHost(@"\\files.example.relativity.one"), options, progress, ct);   // host only, no share or folder
Console.WriteLine(result.IsSuccess ? $"Average transfer rate: {result.AverageTransferRate}" : "Check failed: " + result.FailureReason);
```

## 9. Running unattended

For a scheduled task, service or pipeline:

- **Credentials.** The task runs in its own session, so variables set with `$env:` in a terminal are not
  there. Load the secret from a secret store when the task starts and put it in the process environment
  only for that run. Never put it in the task's arguments: command lines are visible to other processes
  and in the Task Scheduler UI.
  - **Windows Task Scheduler:** have the task run a small PowerShell wrapper that reads an encrypted
    credential file and then starts the tool. Create the file once, signed in as the task's account
    (`Export-Clixml` encrypts the secret with Windows DPAPI, so only that account on that machine can
    read it back):
    ```powershell
    # Once, as the task's account: user name = client ID, password = client secret
    Get-Credential -Message "Relativity OAuth2 client" | Export-Clixml C:\TransferTool\relativity-client.xml

    # run-transfer.ps1, the script the task runs
    $env:RELATIVITY_INSTANCE_URL = "https://yourtenant.relativity.one"
    $env:RELATIVITY_FILESHARE_ROOT = "\\files.t001.ctus000001.r1.kcura.com\T001"
    $client = Import-Clixml C:\TransferTool\relativity-client.xml
    $env:RELATIVITY_CLIENT_ID = $client.UserName
    $env:RELATIVITY_CLIENT_SECRET = $client.GetNetworkCredential().Password
    & C:\TransferTool\MyCompany.MyApp.TransferTool.exe upload-directory D:\Exports\Today StructuredData\Nightly --log-file C:\TransferTool\logs\nightly.log --quiet
    exit $LASTEXITCODE
    ```
  - **Azure VMs and pipelines:** Azure Key Vault (read with a managed identity), or the pipeline's secret
    variables mapped into the step's environment.
  - **Linux services:** a systemd `EnvironmentFile` owned by the service account with mode 0600, or
    systemd credentials (`LoadCredential=`).
  - **Fallback only:** a user-level environment variable for the task's account. It is stored unencrypted
    in that account's profile (on Windows, the registry), where any process running as that account or an
    administrator can read it. If you use it, set it from a hidden prompt so the secret stays out of
    PowerShell history:
    `[Environment]::SetEnvironmentVariable("RELATIVITY_CLIENT_SECRET", [System.Net.NetworkCredential]::new("", (Read-Host "Client secret" -AsSecureString)).Password, "User")`
- **Paths.** Pass absolute local paths. A scheduled task does not start in the folder you expect, and
  relative paths are resolved against wherever it does start.
- **Output.** Use `--log-file <absolute path>` and `--quiet`. The log gets the job ID (before the transfer
  starts), every failed and skipped file with its reason, any error chain, and the summary, flushed line
  by line. It is the only record of which files did not move.
- **Exit codes.** Alert on anything but 0. What each code means is in SKILL.md, Step 7.
- **Files that already exist.** By default they are skipped (and counted, without affecting the exit
  code). Decide what a recurring run should do:
  - send each run to its own folder, such as `StructuredData\Nightly\2026-12-08`, so nothing collides
    (the simplest option, and later steps can find each batch);
  - pass `--overwrite` to replace everything that exists;
  - or implement `IFileOverwritingPolicy` (section 2) to replace only some files.
- Log the job ID for every run, before calling the SDK, so it is on record even if the call throws;
  Relativity Support asks for it. It is the `Guid` you pass in, and `TransferJobResult.CorrelationId` after.
- Use one `ClientCredentialsAuthenticationProvider` per process so the token is reused between transfers.
- If you host the SDK in an app that registers services by scanning assemblies, exclude the SDK's
  assemblies (see "Known build and runtime quirks" in `sdk-api.md`).
