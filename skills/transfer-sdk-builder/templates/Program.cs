using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using MyCompany.MyApp.TransferTool.Authentication;
using MyCompany.MyApp.TransferTool.Configuration;
using MyCompany.MyApp.TransferTool.Progress;
using MyCompany.MyApp.TransferTool.Transfers;
using Relativity.Transfer.SDK.Interfaces.Exceptions;
using Relativity.Transfer.SDK.Interfaces.ProgressReporting;

namespace MyCompany.MyApp.TransferTool
{
    // Set these environment variables first; never hard-code secrets, put them in a settings file, or pass
    // them on the command line (command lines are visible to other processes and in Task Scheduler):
    //   RELATIVITY_INSTANCE_URL    https://yourtenant.relativity.one (scheme and host only)
    //   RELATIVITY_CLIENT_ID       OAuth2 client with the Client Credentials flow, from the OAuth2 Client tab
    //   RELATIVITY_CLIENT_SECRET
    // Optional:
    //   RELATIVITY_FILESHARE_ROOT  \\files.example.relativity.one\T001 (lets you pass remote paths relative to it)
    //   RELATIVITY_OAUTH_SCOPE     defaults to SystemUserInfo
    //   TRANSFER_CLIENT_NAME       identifies this integration on each transfer job
    internal static class Program
    {
        private const string Usage = @"Usage:
  upload-directory   <local directory> <remote directory>
  upload-file        <local file>      <remote directory>
  upload-items       <list file>       <remote directory>
  download-directory <remote directory> <local directory>
  download-file      <remote file>      <local directory>

Remote paths are UNC paths such as \\files.example.relativity.one\T001\StructuredData\Imports,
or paths relative to RELATIVITY_FILESHARE_ROOT such as StructuredData\Imports.
Pass absolute local paths when the tool runs from a scheduler: its working directory may not be yours.

upload-items list file: one file per line, as <local file>;<destination path>, for example
  C:\Data\Custodian1\mail.pst;Custodian1\mail.pst
The destination path includes the file name and is relative to <remote directory>. A relative local
path is resolved against the list file's folder. Neither path can contain ';'. Every line is checked
before the transfer starts.

Options:
  --overwrite        replace files that already exist at the destination (default: skip them)
  --skip-top-level   directory transfers: copy the folder's contents, not the folder itself
  --workspace <id>   use workspace context instead of Staging Explorer context
  --log-file <path>  append failed and skipped files, errors and the summary to this file
  --quiet            leave out the periodic progress lines
  --verbose          list every transferred file and print stack traces

Exit codes: 0 success, 2 finished but some files failed or were skipped (other than already existing),
            1 failed, cancelled or did not start.";

        private static async Task<int> Main(string[] args)
        {
            var positional = new List<string>();
            var choices = new TransferChoices();
            bool verbose = false, quiet = false;
            string logFile = null;

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--overwrite": choices.Overwrite = true; break;
                    case "--skip-top-level": choices.SkipTopLevelDirectory = true; break;
                    case "--verbose": verbose = true; break;
                    case "--quiet": quiet = true; break;
                    case "--log-file":
                        if (++i >= args.Length) return Fail("--log-file needs a path.");
                        logFile = args[i];
                        break;
                    case "--workspace":
                        if (++i >= args.Length || !int.TryParse(args[i], out int workspaceId)) return Fail("--workspace needs a workspace artifact ID.");
                        choices.WorkspaceId = workspaceId;
                        break;
                    default:
                        if (args[i].StartsWith("--", StringComparison.Ordinal)) return Fail($"Unknown option '{args[i]}'.");
                        positional.Add(args[i]);
                        break;
                }
            }

            if (positional.Count != 3)
            {
                return Fail(null);
            }

            using (var progress = new TransferProgress(verbose, quiet, logFile))
            using (var cancellation = new CancellationTokenSource())
            {
                // The first Ctrl+C stops the transfer on this machine instead of killing the process mid-file.
                // A second Ctrl+C is not intercepted, so it ends the process if cancelling hangs.
                int cancelPresses = 0;
                ConsoleCancelEventHandler onCancel = (_, e) =>
                {
                    if (Interlocked.Increment(ref cancelPresses) > 1)
                    {
                        return;
                    }

                    e.Cancel = true;
                    progress.Write(ConsoleColor.Yellow, "Cancelling... (press Ctrl+C again to force quit)", toLog: true);
                    cancellation.Cancel();
                };
                Console.CancelKeyPress += onCancel;

                progress.Write(ConsoleColor.Gray, "Starting: " + string.Join(" ", positional), toLog: true);
                try
                {
                    TransferSettings settings = TransferSettings.FromEnvironment();
                    using (var authentication = new ClientCredentialsAuthenticationProvider(
                        settings.InstanceUrl, settings.ClientId, settings.ClientSecret, settings.Scope))
                    {
                        var commands = new TransferCommands(settings, authentication, choices, progress);
                        TransferJobResult result = await RunAsync(commands, positional, cancellation.Token).ConfigureAwait(false);
                        return result == null ? TransferProgress.ExitFailed : progress.PrintResult(result);
                    }
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    progress.Write(ConsoleColor.Red, "Cancelled.", toLog: true);
                    return TransferProgress.ExitFailed;
                }
                catch (Exception ex)
                {
                    // Any other cancellation (a timeout inside the SDK, for example) lands here with its real message.
                    PrintError(progress, ex, verbose);
                    return TransferProgress.ExitFailed;
                }
                finally
                {
                    Console.CancelKeyPress -= onCancel;
                }
            }
        }

        private static Task<TransferJobResult> RunAsync(TransferCommands commands, IReadOnlyList<string> a, CancellationToken token)
        {
            switch (a[0].ToLowerInvariant())
            {
                case "upload-directory": return commands.UploadDirectoryAsync(a[1], a[2], token);
                case "upload-file": return commands.UploadFileAsync(a[1], a[2], token);
                case "upload-items": return commands.UploadItemsAsync(a[1], a[2], token);
                case "download-directory": return commands.DownloadDirectoryAsync(a[1], a[2], token);
                case "download-file": return commands.DownloadFileAsync(a[1], a[2], token);
                default:
                    Console.Error.WriteLine($"Unknown command '{a[0]}'.{Environment.NewLine}{Usage}");
                    return Task.FromResult<TransferJobResult>(null);
            }
        }

        private static int Fail(string message)
        {
            if (message != null) Console.Error.WriteLine(message);
            Console.Error.WriteLine(Usage);
            return TransferProgress.ExitFailed;
        }

        private static void PrintError(TransferProgress progress, Exception ex, bool verbose)
        {
            progress.Write(ConsoleColor.Red, "Transfer did not run to completion:", toLog: true);

            // The SDK wraps the real cause in inner exceptions, so print the whole chain.
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                progress.Write(ConsoleColor.Red, $"  {e.GetType().Name}: {e.Message}", toLog: true);
            }

            string hint = Hint(ex);
            if (hint != null)
            {
                progress.Write(ConsoleColor.Yellow, "Hint: " + hint, toLog: true);
            }

            if (verbose)
            {
                progress.Write(ConsoleColor.DarkGray, ex.ToString(), toLog: true);
            }
        }

        private static string Hint(Exception ex)
        {
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                switch (e)
                {
                    case FailedToAcquireCredentialsException _:
                        return "Getting a new token failed during the transfer; the inner message says why.";
                    case UnauthorizedException _:
                        return "Relativity or Azure rejected the request (usually 401). Check the OAuth2 client, and that its Context User is active.";
                    case BackendServiceException b when b.Message.Contains("is not approved for use"):
                        // "Staging area 'X' is not approved for use as destination/source." X is the first folder after the share.
                        return "The remote path is outside the Staging Area. The first folder after the fileshare root must be ARM, StructuredData, " +
                               "ProcessingSource or TenantVM. If the server named 'Files', take \\Files out of the path or RELATIVITY_FILESHARE_ROOT.";
                    case BackendServiceException b when b.StatusCode == HttpStatusCode.Forbidden:
                        return "The OAuth2 client's user lacks permission. Staging Explorer context needs 'Access RelativityOne Staging Explorer'; " +
                               "workspace context needs 'Allow Import' and 'Allow Export' in that workspace.";
                    case BackendServiceException b when b.StatusCode == HttpStatusCode.UnsupportedMediaType:
                        return "RELATIVITY_INSTANCE_URL is probably wrong: use the scheme and host only, with no /Relativity suffix.";
                    case InvalidPathException _:
                        return "A path is malformed: check for doubled or trailing slashes, unsupported characters, or a relative local path.";
                    case TransferJobTimeoutException _:
                        return "The job did not start in time. Try again later; if it keeps happening, contact Relativity Support with the job ID.";
                }
            }

            return null;
        }
    }
}
