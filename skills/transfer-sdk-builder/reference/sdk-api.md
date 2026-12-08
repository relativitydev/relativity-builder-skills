# Relativity Transfer SDK API reference (version 4.11.1)

Checked against the public types of `Relativity.Transfer.SDK` 4.11.1 from nuget.org (reflection over the
package's assemblies plus its XML documentation) and by compiling every snippet in this skill. If you
move to a newer version, rebuild and treat any new `CS0618` (obsolete) warning as something to fix.

## Package

| | |
|---|---|
| Package | `Relativity.Transfer.SDK` on nuget.org (license acceptance required) |
| Target | `netstandard2.0`: works from .NET 10, .NET 8 and .NET Framework 4.6.2 or later |
| Platforms | Windows, Linux, macOS |
| Network | HTTPS only; outbound TCP 443 is the only port needed |
| Main namespaces | `Relativity.Transfer.SDK` (builders), `Relativity.Transfer.SDK.Interfaces.*` (clients, options, paths, results, exceptions), `Relativity.Transfer.SDK.Core.ProgressReporting` (progress builder) |

Relativity retired older SDK versions on July 1, 2026, and they no longer work. Use the latest version
nuget.org lists.

## Which namespace holds what

| Namespace | Types |
|---|---|
| `Relativity.Transfer.SDK` | `TransferClientBuilder`, `TransferJobBuilder` |
| `Relativity.Transfer.SDK.Interfaces` | `ITransferFullPathClient`, `ITransferJobClient`, `IReferenceTokenClient`, `ITransferDiagnosticClient`, `ReferenceTokenValidationResult` |
| `Relativity.Transfer.SDK.Interfaces.Authentication` | `IRelativityAuthenticationProvider`, `RelativityCredentials` |
| `Relativity.Transfer.SDK.Interfaces.Builder` | The builder chain interfaces, for example `IRequiredWorkspaceContext<T>`, `ITransferFullPathClientBuilder` |
| `Relativity.Transfer.SDK.Interfaces.Options` | `UploadDirectoryOptions`, `UploadFileOptions`, `UploadListOfItemsOptions`, `DownloadDirectoryOptions`, `DownloadFileOptions`, `CloudUploadOptions`, `R1ToR1TransferOptions`, `ThroughputCheckUploadDirectoryOptions`, `OptionsBase` |
| `Relativity.Transfer.SDK.Interfaces.Options.Policies` | `TransferRetryPolicyDefinition`, `TransferRetryPolicyType`, `IFileExclusionPolicy`, `IFileReference`, `NoFileExclusionPolicy` |
| `Relativity.Transfer.SDK.Interfaces.Paths` | `DirectoryPath`, `FilePath`, `TransferEntity`, `CloudLocation`, `FileshareHost` |
| `Relativity.Transfer.SDK.Interfaces.ProgressReporting` | `ITransferProgressHandler`, `TransferJobResult`, `TransferJobStatistics`, `TransferItemState`, `StepProgress`, `StepType`, `TransferStepState`, `DiagnosticJobResult` |
| `Relativity.Transfer.SDK.Interfaces.ProgressReporting.JobStates` | `TransferJobCompleted`, `TransferJobCompletedWithWarnings`, `TransferJobFailed`, `TransferJobCancelled`, `TransferJobInProgress` |
| `Relativity.Transfer.SDK.Interfaces.Exceptions` | Every exception in the table below, and `TransferJobErrorCode` |
| `Relativity.Transfer.SDK.Core.ProgressReporting` | `TransferProgressHandlerBuilder` |
| `Relativity.TransferApi.Interfaces.Policies` | `IFileOverwritingPolicy`, `AlwaysOverwritePathPolicy`, `NeverOverwritePathPolicy` (also a second `IFileExclusionPolicy`: import single types with `using X = ...;`) |
| `Relativity.TransferApi.Interfaces.Dto` | `IReadOnlyReference` (`AbsolutePath`, `IsFile`, `SystemProperties`, `CustomProperties`) |
| `Relativity.TransferApi.Interfaces` | `FailureCategory` |

## Authentication

```csharp
public interface IRelativityAuthenticationProvider              // Relativity.Transfer.SDK.Interfaces.Authentication
{
    Uri BaseAddress { get; }                                     // https://tenant.relativity.one
    Task<RelativityCredentials> GetCredentialsAsync(CancellationToken cancellationToken);
}
public class RelativityCredentials { public RelativityCredentials(string accessToken, Uri baseAddress); }
```

The SDK only takes an OAuth2 access token; it has no username and password option. It calls
`GetCredentialsAsync` again when it needs a new token, so the provider must always return a valid one
(the template's provider caches the token and renews it before it expires).

## Builders (`Relativity.Transfer.SDK.TransferClientBuilder`)

| Entry point | Chain | Builds |
|---|---|---|
| `FullPathWorkflow` | `.WithAuthentication(p).WithClientName(name).WithStagingExplorerContext()` or `.WithWorkspaceContext(id)`, then `.Build()` | `ITransferFullPathClient` |
| `JobBasedWorkflow` | same chain | `ITransferJobClient` |
| `ReferenceTokenWorkflow` | `.WithAuthentication(p).Build()` | `IReferenceTokenClient` (aiR-to-aiR tokens) |
| `DiagnosticWorkflow` | same chain as `FullPathWorkflow` | `ITransferDiagnosticClient` (throughput check) |
| `Instance` | **Obsolete**: use `FullPathWorkflow` | |

- `WithClientName`: any stable string that identifies your integration on its transfer jobs.
- `WithStagingExplorerContext()`: requires the instance permission **Access RelativityOne Staging Explorer**.
- `WithWorkspaceContext(workspaceId)`: requires **Allow Import** and **Allow Export** in that workspace.

`TransferJobBuilder` (job-based workflow registration):

```csharp
new TransferJobBuilder(authProvider)                 // Staging Explorer context
new TransferJobBuilder(authProvider, workspaceId)    // workspace context
    .NewJob().CreateUploadDirectoryJobAsync(jobId, DirectoryPath destination)
    .NewJob().CreateDownloadDirectoryJobAsync(jobId, DirectoryPath source)
    .FromExistingJob(existingJobId).CreateUploadJobAsync(newJobId)
    .FromExistingJob(existingJobId).CreateDownloadJobAsync(newJobId)
```

## Clients

Every transfer method returns `Task<TransferJobResult>`. Overloads let you leave out `options` and the
progress handler; the full form is shown. `transferJobId` is a new `Guid` per transfer.

**`ITransferFullPathClient`**

| Method | Arguments |
|---|---|
| `UploadDirectoryAsync` | `Guid, DirectoryPath source, DirectoryPath destination, UploadDirectoryOptions, ITransferProgressHandler, CancellationToken` |
| `UploadFileAsync` | `Guid, FilePath source, DirectoryPath destination, UploadFileOptions, ITransferProgressHandler, CancellationToken` |
| `UploadItemsAsync` | `Guid, IAsyncEnumerable<TransferEntity> sources, DirectoryPath destinationRoot, UploadListOfItemsOptions, ITransferProgressHandler, CancellationToken` |
| `DownloadDirectoryAsync` | `Guid, DirectoryPath source, DirectoryPath destination, DownloadDirectoryOptions, ITransferProgressHandler, CancellationToken` |
| `DownloadFileAsync` | `Guid, FilePath source, DirectoryPath destination, DownloadFileOptions, ITransferProgressHandler, CancellationToken` |
| `CloudUploadAsync` | `Guid, CloudLocation source, DirectoryPath destination, CloudUploadOptions, ITransferProgressHandler, CancellationToken` (all six required) |
| `R1ToR1TransferAsync` | `Guid, string referenceToken, DirectoryPath source, R1ToR1TransferOptions, ITransferProgressHandler, CancellationToken` (aiR-to-aiR; the API keeps the former "R1ToR1" name) |

**`ITransferJobClient`** (the path on the Relativity side comes from the registered job)

| Method | Arguments |
|---|---|
| `UploadDirectoryAsync` | `Guid, DirectoryPath source, UploadDirectoryOptions, ITransferProgressHandler, CancellationToken` |
| `UploadItemsAsync` | `Guid, IAsyncEnumerable<TransferEntity> sources, UploadListOfItemsOptions, ITransferProgressHandler, CancellationToken` |
| `DownloadDirectoryAsync` | `Guid, DirectoryPath destination, DownloadDirectoryOptions, ITransferProgressHandler, CancellationToken` |

**`IReferenceTokenClient`**: `Task<string> CreateAsync(string destinationPath, CancellationToken)`,
`Task<ReferenceTokenValidationResult> ValidateAsync(string referenceToken, CancellationToken)` (`IsValid`,
`ErrorMessage`, `CustomerName`), `Task RevokeAsync(string referenceToken, CancellationToken)`.

**`ITransferDiagnosticClient`**: `Task<DiagnosticJobResult> RunThroughputCheckUploadAsync(Guid, FileshareHost, ThroughputCheckUploadDirectoryOptions, ITransferProgressHandler, CancellationToken)`.
`DiagnosticJobResult` has `IsSuccess`, `AverageTransferRate`, `FailureReason`, `CorrelationId`.

## Paths (`Relativity.Transfer.SDK.Interfaces.Paths`)

| Type | Holds |
|---|---|
| `DirectoryPath(string)`, `FilePath(string)` | Local absolute paths, or UNC paths on the Relativity aiR fileshare |
| `TransferEntity(PathBase Source, PathBase RelativeDestination)` | One item for `UploadItemsAsync`: `Source` is an absolute local file; `RelativeDestination` is a relative path that includes the file name (`file.txt` or `folder1\file.txt`) and is joined to the destination root |
| `CloudLocation(string)` | An Azure SAS URL used as the source of a cloud upload |
| `FileshareHost(string)` | `\\server` only, with no share or folder segments (throughput check) |

`InvalidPathException` is thrown for paths that are not well formed (extra or trailing slashes),
contain characters the SDK does not support, or are not absolute where an absolute path is needed (every
path except `TransferEntity.RelativeDestination`).

## Options (`Relativity.Transfer.SDK.Interfaces.Options`)

Settings on every options class (`OptionsBase`):

| Property | Type | Default | Notes |
|---|---|---|---|
| `TransferRetryPolicyDefinition` | `TransferRetryPolicyDefinition` | No retry | `NoRetryPolicy()`, `LinearPolicy(TimeSpan deltaBackoff, int maxAttempts)`, `ExponentialPolicy(TimeSpan deltaBackoff, int maxAttempts)` |
| `CustomOverwritePolicy` | `IFileOverwritingPolicy` | null (existing files are skipped) | `AlwaysOverwritePathPolicy`, `NeverOverwritePathPolicy`, or your own (namespace `Relativity.TransferApi.Interfaces.Policies`) |
| `OverwritePolicy` | `bool` | false | **Obsolete**: use `CustomOverwritePolicy` |
| `MaxHttpConnections` | `uint` | `Environment.ProcessorCount * 8` | Must be 1 to the default, or the SDK throws `ArgumentOutOfRangeException`. Ignored by cloud transfers |
| `NetworkTimeout` | `TimeSpan?` | null (SDK default) | Timeout for each HTTP request |
| `JournalPath` | `string` | null (SDK default) | Where the SDK keeps its transfer journal |

| Class | Extra properties |
|---|---|
| `UploadDirectoryOptions` | `SkipTopLevelDirectory`, `SkipTransferringEmptyDirectories`, `ExclusionPolicy` (`IFileExclusionPolicy`, default no exclusion), `CalculateShaHashes`, `MaximumSpeed` |
| `UploadFileOptions` | `CalculateShaHashes`, `MaximumSpeed` |
| `UploadListOfItemsOptions` | `ExclusionPolicy`, `CalculateShaHashes`, `MaximumSpeed` |
| `DownloadDirectoryOptions` | `SkipTopLevelDirectory`, `SkipTransferringEmptyDirectories`, `ExclusionPolicy`, `MaximumSpeed` |
| `DownloadFileOptions` | `MaximumSpeed` |
| `CloudUploadOptions` | `SkipTopLevelDirectory`, `JobCancellationToken` |
| `R1ToR1TransferOptions` | `SkipTopLevelDirectory`, `JobCancellationToken` |
| `ThroughputCheckUploadDirectoryOptions` | `FilesCount` (default 500), `FileSize` in bytes (default 512000), plus the upload directory options |

- `MaximumSpeed` is in Mbps; the minimum allowed value is 34.
- `CalculateShaHashes` adds SHA1 and SHA256 to the MD5 computed for each file.
- `JobCancellationToken` cancels the job **on the server** (the SDK calls the cancel endpoint and waits until
  the job is cancelled). The method's own `CancellationToken` only stops the SDK on your machine.
- **Exclusion policy:** `IFileExclusionPolicy.ShouldExcludeAsync(IFileReference file)` returns `Task<bool>`;
  `true` leaves the file out. `IFileReference` has `AbsolutePath` (the SDK's documentation says it can be a
  local or a UNC fileshare path, depending on the direction) and `SystemProperties`
  (`IReadOnlyDictionary<string, object>`). Excluded files are counted in `TransferJobStatistics.Excluded`.
  If every file in a directory is excluded, the directory is not created at the destination.
- **Overwrite policy:** `IFileOverwritingPolicy.ShouldOverwriteAsync(IReadOnlyReference source,
  IReadOnlyReference destination)` returns `Task<bool>`; it is asked about files that already exist.
- **Name clash:** `IFileExclusionPolicy` exists in both `Relativity.Transfer.SDK.Interfaces.Options.Policies`
  (the one the options take) and `Relativity.TransferApi.Interfaces.Policies`. Don't import both namespaces;
  alias the single type you need from the second, as the template does.

## Progress (`Relativity.Transfer.SDK.Core.ProgressReporting.TransferProgressHandlerBuilder`)

```csharp
ITransferProgressHandler handler = TransferProgressHandlerBuilder.Instance
    .OnStatistics(Action<TransferJobStatistics>)
    .OnSucceededItem(Action<TransferItemState>)
    .OnFailedItem(Action<TransferItemState>)
    .OnSkippedItem(Action<TransferItemState>)
    .OnProgressSteps(Action<IReadOnlyCollection<StepProgress>>)
    .Create();
```

- `TransferJobStatistics`: `CurrentBytesTransferred`, `CurrentItemsTransferred`, `CurrentItemsFailed`,
  `CurrentItemsSkipped`, `TotalBytes?`, `TotalItems?`, `CurrentTransferRateMbps`, `AverageTransferRateMbps`,
  `EstimatedTime?`, `Excluded` (`TotalItems`, `TotalBytes`), `JobState`, `Elapsed`.
- `TransferItemState`: `Source`, `Destination`, `Exception` (the reason for a failure or skip), `Elapsed`, `Timestamp`.
- `StepProgress`: `StepType`, `State` (`TransferStepState`: InQueue, InProgress, Completed,
  CompletedWithWarnings, Failed, Canceled, Fatal), `PercentageProgress`. `Name` is **obsolete** (use
  `StepType`); `StepType.Synchronization` is deprecated with no replacement.
- The SDK does not keep a list of failed or skipped paths. Record them in `OnFailedItem` and `OnSkippedItem`.
  Keep callbacks quick.

## Results

`TransferJobResult`: `CorrelationId` (the job ID), `State`, `TotalBytes`, `TotalFilesTransferred`,
`TotalFilesFailed`, `TotalFilesSkipped`, `TotalEmptyDirectoriesTransferred/Failed/Skipped` (nullable),
`Elapsed`, `ProgressSteps`, `FailureCategory?`.

`State` is one of `TransferJobCompleted`, `TransferJobCompletedWithWarnings`, `TransferJobFailed`,
`TransferJobCancelled` (namespace `...ProgressReporting.JobStates`); match it with `is`. `State.Status` is a
display string.

`FailureCategory` (`Relativity.TransferApi.Interfaces`): Other, NoDataAccess, Network, Disk,
RelOneInfrastructure, ClientConfiguration, Unknown. On a result, it is the category of the most frequent
failure.

## Exceptions (`Relativity.Transfer.SDK.Interfaces.Exceptions`)

All derive from `TransferSdkException`, which has `FailureCategory`. The SDK often wraps the real cause, so
log the whole `InnerException` chain.

| Exception | Meaning |
|---|---|
| `UnauthorizedException` | Relativity or Azure rejected the request, usually HTTP 401 |
| `FailedToAcquireCredentialsException` | Your `IRelativityAuthenticationProvider` threw; see the inner exception |
| `BackendServiceException` | A Relativity service returned an error; check `StatusCode` and `Message`. A path outside the Staging Area gives "Staging area '<folder>' is not approved for use as destination/source."; 403 otherwise usually means a missing permission |
| `InvalidPathException` | A path is malformed or not absolute |
| `RegisterTransferException` | Registering a job with the given ID and path failed |
| `TransferJobDoesNotExistException` | No transfer job exists with the given ID |
| `TransferJobTimeoutException` | The job did not start within the expected time |
| `TransferJobInternalErrorException` | The job failed on the server and could not be retried |
| `ItemFailedException`, `ItemSkippedException` | Per item, reported through the progress handler, with a `TransferJobErrorCode` (PathContainsNotSupportedCharacters, PathAlreadyExists, PathDoesNotExist, PathTransferFailed) |
| `Relativity.TransferApi.Interfaces.Exceptions.FileSkippedException` | Not in the SDK's docs, but what `OnSkippedItem` receives against Relativity aiR for a file that already exists ("The file was skipped.", no error code). The job then ends `TransferJobCompletedWithWarnings` |

## Known build and runtime quirks

- **NU1902 for OpenTelemetry.Api 1.7.0** comes from the SDK's own dependencies. The fix is in 1.15.3, but the
  SDK is built on OpenTelemetry 1.7.0, so overriding just that package mixes versions the SDK was not built
  with. Leave it and raise it with Relativity if your policy blocks it.
- **Newtonsoft.Json 10.0.2** (high severity advisory) also comes in through the SDK's Azure Storage
  dependencies. Pin `Newtonsoft.Json` 13.0.3 in your project, as the template and Relativity's samples do.
- **.NET Framework builds** show warning MSB3245 for `Mono.Posix`, from the SDK's `Mono.Posix.NETStandard`
  dependency. Test a real transfer before relying on a .NET Framework build.
- **Don't scan the SDK's assemblies with reflection** (for example DI auto-registration that calls
  `GetTypes()` on every loaded assembly). `Relativity.Transfer.SDK.Azure.dll` references
  `Relativity.Transfer.Engine`, which the package does not ship, so `GetTypes()` throws
  `ReflectionTypeLoadException`. Scan only your own assemblies.
