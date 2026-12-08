using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using MyCompany.MyApp.TransferTool.Configuration;
using MyCompany.MyApp.TransferTool.Progress;
using Relativity.Transfer.SDK;
using Relativity.Transfer.SDK.Interfaces;
using Relativity.Transfer.SDK.Interfaces.Authentication;
using Relativity.Transfer.SDK.Interfaces.Builder;
using Relativity.Transfer.SDK.Interfaces.Options;
using Relativity.Transfer.SDK.Interfaces.Options.Policies;
using Relativity.Transfer.SDK.Interfaces.Paths;
using Relativity.Transfer.SDK.Interfaces.ProgressReporting;
// Import just this type: Relativity.TransferApi.Interfaces.Policies also has an IFileExclusionPolicy, which
// would clash with the one the options take (Relativity.Transfer.SDK.Interfaces.Options.Policies).
using AlwaysOverwritePathPolicy = Relativity.TransferApi.Interfaces.Policies.AlwaysOverwritePathPolicy;

namespace MyCompany.MyApp.TransferTool.Transfers
{
    /// <summary>Choices from the command line that apply to every transfer.</summary>
    public sealed class TransferChoices
    {
        /// <summary>Workspace context instead of Staging Explorer context.</summary>
        public int? WorkspaceId { get; set; }

        /// <summary>Replace files that already exist at the destination (the SDK skips them by default).</summary>
        public bool Overwrite { get; set; }

        /// <summary>Directory transfers: copy the folder's contents, not the folder itself.</summary>
        public bool SkipTopLevelDirectory { get; set; }
    }

    /// <summary>
    /// One method per transfer. Each checks its local paths, builds a full path workflow client, sets
    /// the options, and returns the SDK's result. Every call gets a new job ID, written to the console
    /// and the log file before the transfer starts, because it identifies the transfer job in Relativity.
    /// </summary>
    public sealed class TransferCommands
    {
        private readonly TransferSettings _settings;
        private readonly IRelativityAuthenticationProvider _authentication;
        private readonly TransferChoices _choices;
        private readonly TransferProgress _output;
        private readonly ITransferProgressHandler _progress;

        public TransferCommands(TransferSettings settings, IRelativityAuthenticationProvider authentication,
            TransferChoices choices, TransferProgress output)
        {
            _settings = settings;
            _authentication = authentication;
            _choices = choices;
            _output = output;
            _progress = output.CreateHandler();
        }

        public async Task<TransferJobResult> UploadDirectoryAsync(string localDirectory, string remoteDirectory, CancellationToken cancellationToken)
        {
            DirectoryPath source = new DirectoryPath(RequireLocalDirectory(localDirectory));
            DirectoryPath destination = Remote(remoteDirectory);
            var options = new UploadDirectoryOptions
            {
                SkipTopLevelDirectory = _choices.SkipTopLevelDirectory,
                // ExclusionPolicy = new MyExclusionPolicy(), // see the skill's scenarios reference
            };
            Configure(options);

            ITransferFullPathClient client = await CreateClientAsync(cancellationToken).ConfigureAwait(false);
            Guid jobId = Start("Uploading directory", source, destination);
            return await client.UploadDirectoryAsync(jobId, source, destination, options, _progress, cancellationToken).ConfigureAwait(false);
        }

        public async Task<TransferJobResult> UploadFileAsync(string localFile, string remoteDirectory, CancellationToken cancellationToken)
        {
            FilePath source = new FilePath(RequireLocalFile(localFile));
            DirectoryPath destination = Remote(remoteDirectory);
            var options = new UploadFileOptions();
            Configure(options);

            ITransferFullPathClient client = await CreateClientAsync(cancellationToken).ConfigureAwait(false);
            Guid jobId = Start("Uploading file", source, destination);
            return await client.UploadFileAsync(jobId, source, destination, options, _progress, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Uploads the files named in a list file. Each line is "local file;destination path", the same
        /// format as Relativity's samples. The destination path includes the file name and is relative to
        /// <paramref name="remoteDirectory"/>. Every line is checked first, so a bad line stops the run
        /// before anything is sent; the list is then streamed to the SDK, so it can be very long.
        /// </summary>
        public async Task<TransferJobResult> UploadItemsAsync(string listFile, string remoteDirectory, CancellationToken cancellationToken)
        {
            string list = RequireLocalFile(listFile);
            DirectoryPath destination = Remote(remoteDirectory);
            int count = await CheckItemListAsync(list, cancellationToken).ConfigureAwait(false);
            var options = new UploadListOfItemsOptions();
            Configure(options);

            ITransferFullPathClient client = await CreateClientAsync(cancellationToken).ConfigureAwait(false);
            Guid jobId = Start($"Uploading {count} files listed in {list}", null, destination);
            return await client.UploadItemsAsync(jobId, ReadItems(list, cancellationToken), destination, options, _progress, cancellationToken).ConfigureAwait(false);
        }

        public async Task<TransferJobResult> DownloadDirectoryAsync(string remoteDirectory, string localDirectory, CancellationToken cancellationToken)
        {
            DirectoryPath source = Remote(remoteDirectory);
            DirectoryPath destination = new DirectoryPath(EnsureLocalDirectory(localDirectory));
            var options = new DownloadDirectoryOptions
            {
                SkipTopLevelDirectory = _choices.SkipTopLevelDirectory,
            };
            Configure(options);

            ITransferFullPathClient client = await CreateClientAsync(cancellationToken).ConfigureAwait(false);
            Guid jobId = Start("Downloading directory", source, destination);
            return await client.DownloadDirectoryAsync(jobId, source, destination, options, _progress, cancellationToken).ConfigureAwait(false);
        }

        public async Task<TransferJobResult> DownloadFileAsync(string remoteFile, string localDirectory, CancellationToken cancellationToken)
        {
            FilePath source = new FilePath(RemotePath(remoteFile));
            DirectoryPath destination = new DirectoryPath(EnsureLocalDirectory(localDirectory));
            var options = new DownloadFileOptions();
            Configure(options);

            ITransferFullPathClient client = await CreateClientAsync(cancellationToken).ConfigureAwait(false);
            Guid jobId = Start("Downloading file", source, destination);
            return await client.DownloadFileAsync(jobId, source, destination, options, _progress, cancellationToken).ConfigureAwait(false);
        }

        private async Task<ITransferFullPathClient> CreateClientAsync(CancellationToken cancellationToken)
        {
            // Get a token now, after the local paths have been checked, so a bad client ID or secret fails
            // here with the token endpoint's own message. The provider caches it for the SDK.
            await _authentication.GetCredentialsAsync(cancellationToken).ConfigureAwait(false);

            IRequiredWorkspaceContext<ITransferFullPathClientBuilder> builder = TransferClientBuilder.FullPathWorkflow
                .WithAuthentication(_authentication)
                .WithClientName(_settings.ClientName);

            // Staging Explorer context needs the instance-level "Access RelativityOne Staging Explorer" permission.
            // Workspace context needs "Allow Import" and "Allow Export" in that workspace instead.
            return (_choices.WorkspaceId.HasValue
                    ? builder.WithWorkspaceContext(_choices.WorkspaceId.Value)
                    : builder.WithStagingExplorerContext())
                .Build();
        }

        private void Configure(OptionsBase options)
        {
            // By default the SDK skips files that already exist at the destination. CustomOverwritePolicy
            // replaces the boolean OverwritePolicy, which is obsolete. Implement IFileOverwritingPolicy to
            // decide per file instead.
            if (_choices.Overwrite)
            {
                options.CustomOverwritePolicy = new AlwaysOverwritePathPolicy();
            }

            // The SDK's default is no retry. Retry transient failures a few times with growing delays.
            options.TransferRetryPolicyDefinition = TransferRetryPolicyDefinition.ExponentialPolicy(TimeSpan.FromSeconds(2), 3);

            // Other settings on every options class (all optional):
            //   MaxHttpConnections  lower it (minimum 1) behind firewalls or NAT devices with few ports.
            //                       Must be between 1 and Environment.ProcessorCount * 8, or the SDK throws.
            //   NetworkTimeout      per HTTP request timeout; null keeps the SDK default.
            //   JournalPath         where the SDK writes its transfer journal; null keeps the default.
            // Upload options also have MaximumSpeed (Mbps, minimum 34) and CalculateShaHashes (SHA1 and
            // SHA256 alongside MD5). Download options have MaximumSpeed.
        }

        private DirectoryPath Remote(string path)
        {
            return new DirectoryPath(RemotePath(path));
        }

        /// <summary>Resolves a remote path to a full UNC path and warns when it is outside the Staging Area.</summary>
        private string RemotePath(string path)
        {
            string unc = _settings.ResolveRemotePath(path);
            string warning = _settings.CheckStagingArea(unc);
            if (warning != null)
            {
                _output.Write(ConsoleColor.Yellow, "Warning: " + warning, toLog: true);
            }

            return unc;
        }

        private Guid Start(string what, PathBase source, PathBase destination)
        {
            // Logged before the SDK call, so the job ID is on record even if the transfer throws.
            Guid jobId = Guid.NewGuid();
            _output.Write(ConsoleColor.Gray, $"{what} (job {jobId})", toLog: true);
            if (source != null) _output.Write(ConsoleColor.Gray, $"  from {source}", toLog: true);
            if (destination != null) _output.Write(ConsoleColor.Gray, $"  to   {destination}", toLog: true);
            return jobId;
        }

        private static async Task<int> CheckItemListAsync(string listFile, CancellationToken cancellationToken)
        {
            int count = 0;
            await foreach (TransferEntity _ in ReadItems(listFile, cancellationToken).ConfigureAwait(false))
            {
                count++;
            }

            return count > 0 ? count : throw new InvalidDataException($"{listFile} does not list any files.");
        }

        private static async IAsyncEnumerable<TransferEntity> ReadItems(string listFile,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            string listFolder = Path.GetDirectoryName(listFile);
            using (var reader = new StreamReader(listFile))
            {
                string line;
                int lineNumber = 0;
                while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    lineNumber++;
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        yield return ParseItem(line, listFolder, $"{listFile} line {lineNumber}");
                    }
                }
            }
        }

        private static TransferEntity ParseItem(string line, string listFolder, string where)
        {
            string[] parts = line.Split(';');
            if (parts.Length != 2 || parts[0].Trim().Length == 0 || parts[1].Trim().Length == 0)
            {
                throw new InvalidDataException($"{where}: expected '<local file>;<destination path>' (paths cannot contain ';').");
            }

            // The SDK needs an absolute source path. Resolve a relative one against the list file's folder,
            // not the working directory, so the list means the same thing when a scheduler runs it.
            string local = Path.GetFullPath(Path.Combine(listFolder, parts[0].Trim()));
            if (!File.Exists(local))
            {
                throw new FileNotFoundException($"{where}: local file not found: {local}", local);
            }

            // The destination is joined to the remote directory by the SDK, so it must stay relative.
            string destination = parts[1].Trim().Replace('/', '\\');
            if (destination.StartsWith("\\", StringComparison.Ordinal) || destination.Contains(":") ||
                Array.IndexOf(destination.Split('\\'), "..") >= 0)
            {
                throw new InvalidDataException($"{where}: the destination '{destination}' must be a relative path such as Custodian1\\mail.pst.");
            }

            return new TransferEntity(new FilePath(local), new FilePath(destination));
        }

        private static string RequireLocalDirectory(string path)
        {
            string full = Path.GetFullPath(path);
            return Directory.Exists(full) ? full : throw new DirectoryNotFoundException($"Local directory not found: {full}");
        }

        private static string RequireLocalFile(string path)
        {
            string full = Path.GetFullPath(path);
            return File.Exists(full) ? full : throw new FileNotFoundException($"Local file not found: {full}", full);
        }

        private static string EnsureLocalDirectory(string path)
        {
            string full = Path.GetFullPath(path);
            Directory.CreateDirectory(full);
            return full;
        }
    }
}
