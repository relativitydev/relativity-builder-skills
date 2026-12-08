using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Relativity.Transfer.SDK.Core.ProgressReporting;
using Relativity.Transfer.SDK.Interfaces.Exceptions;
using Relativity.Transfer.SDK.Interfaces.ProgressReporting;
using Relativity.Transfer.SDK.Interfaces.ProgressReporting.JobStates;
// Import just this type: the transfer engine's exception namespace is not needed otherwise.
using FileSkippedException = Relativity.TransferApi.Interfaces.Exceptions.FileSkippedException;

namespace MyCompany.MyApp.TransferTool.Progress
{
    /// <summary>
    /// Builds the progress handler passed to every transfer call, writes progress to the console and,
    /// optionally, failed and skipped files to a log file, and prints the final result.
    /// The SDK does not keep a list of failed or skipped paths: this handler is the only record of them.
    /// </summary>
    public sealed class TransferProgress : IDisposable
    {
        // Process exit codes. The usage text in Program.cs describes them to whoever runs the tool.
        public const int ExitSuccess = 0;
        public const int ExitFailed = 1;
        public const int ExitFinishedWithProblems = 2;

        private static readonly TimeSpan StatisticsInterval = TimeSpan.FromSeconds(5);

        private readonly bool _verbose;
        private readonly bool _quiet;
        private readonly StreamWriter _log;
        private readonly object _outputLock = new object();
        private readonly Dictionary<StepType, TransferStepState> _stepStates = new Dictionary<StepType, TransferStepState>();
        private DateTime _lastStatistics = DateTime.MinValue;
        private long _alreadyExisted;
        private long _otherSkips;

        /// <param name="verbose">Also list every file that transferred.</param>
        /// <param name="quiet">Leave out the periodic statistics lines (useful when output is captured by a scheduler).</param>
        /// <param name="logFilePath">Append failed and skipped files and the summary to this file; null for none.</param>
        public TransferProgress(bool verbose, bool quiet, string logFilePath)
        {
            _verbose = verbose;
            _quiet = quiet;
            if (!string.IsNullOrWhiteSpace(logFilePath))
            {
                string full = Path.GetFullPath(logFilePath);
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                // AutoFlush: a scheduled run that is stopped or killed still leaves every line written so far.
                _log = new StreamWriter(full, append: true) { AutoFlush = true };
            }
        }

        public ITransferProgressHandler CreateHandler()
        {
            // Keep these callbacks fast: they run while the transfer is in flight, possibly on several threads.
            ITransferProgressHandlerBuilder builder = TransferProgressHandlerBuilder.Instance
                .OnStatistics(PrintStatistics)
                .OnFailedItem(item => Write(ConsoleColor.Red, $"FAILED  {item.Source} -> {item.Destination}: {Describe(item.Exception)}", toLog: true))
                .OnSkippedItem(OnSkipped)
                .OnProgressSteps(PrintSteps);

            if (_verbose)
            {
                builder = builder.OnSucceededItem(item => Write(ConsoleColor.DarkGreen, $"OK      {item.Source} -> {item.Destination}", toLog: false));
            }

            return builder.Create();
        }

        /// <summary>Writes a line to the console and, when <paramref name="toLog"/> is true, to the log file.</summary>
        public void Write(ConsoleColor color, string line, bool toLog)
        {
            lock (_outputLock)
            {
                ConsoleColor previous = Console.ForegroundColor;
                Console.ForegroundColor = color;
                Console.WriteLine(line);
                Console.ForegroundColor = previous;
                if (toLog && _log != null)
                {
                    _log.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}");
                }
            }
        }

        /// <summary>Prints the summary and returns the process exit code (one of the Exit constants above).</summary>
        public int PrintResult(TransferJobResult result)
        {
            bool finished = result.State is TransferJobCompleted || result.State is TransferJobCompletedWithWarnings;
            // Files skipped because they already exist at the destination do not count against a clean run.
            // The SDK ends such a job as CompletedWithWarnings, so that state is clean too when nothing failed
            // and every skip the job counted was one of those.
            long alreadyExisted = Interlocked.Read(ref _alreadyExisted);
            bool clean = finished &&
                result.TotalFilesFailed == 0 &&
                (result.TotalEmptyDirectoriesFailed ?? 0) == 0 &&
                Interlocked.Read(ref _otherSkips) == 0 &&
                result.TotalFilesSkipped <= alreadyExisted;
            int exitCode = clean ? ExitSuccess : finished ? ExitFinishedWithProblems : ExitFailed;

            string summary = string.Join(Environment.NewLine, new[]
            {
                $"Transfer {result.State?.Status ?? "finished"} (exit code {exitCode})",
                $"  Job ID:            {result.CorrelationId}",
                $"  Files transferred: {result.TotalFilesTransferred}",
                $"  Files failed:      {result.TotalFilesFailed}",
                $"  Files skipped:     {result.TotalFilesSkipped} ({alreadyExisted} already existed)",
                $"  Empty folders:     {result.TotalEmptyDirectoriesTransferred ?? 0} transferred, {result.TotalEmptyDirectoriesFailed ?? 0} failed",
                $"  Bytes:             {result.TotalBytes:N0}",
                $"  Elapsed:           {result.Elapsed:hh\\:mm\\:ss}",
                result.FailureCategory.HasValue ? $"  Failure category:  {result.FailureCategory}" : null,
            }.Where(x => x != null));

            Write(clean ? ConsoleColor.Green : finished ? ConsoleColor.Yellow : ConsoleColor.Red, Environment.NewLine + summary, toLog: true);
            if (alreadyExisted > 0)
            {
                Write(ConsoleColor.Yellow, "Files that already exist at the destination are skipped unless you pass --overwrite.", toLog: false);
            }

            return exitCode;
        }

        private void OnSkipped(TransferItemState item)
        {
            // A file that already exists at the destination is the expected skip when overwriting is off.
            // Count it separately so a recurring run that re-sends old files does not look like a failure.
            if (IsAlreadyExists(item.Exception))
            {
                Interlocked.Increment(ref _alreadyExisted);
                Write(ConsoleColor.Yellow, $"SKIPPED {item.Source} -> {item.Destination}: already exists at the destination", toLog: true);
            }
            else
            {
                Interlocked.Increment(ref _otherSkips);
                Write(ConsoleColor.Yellow, $"SKIPPED {item.Source} -> {item.Destination}: {Describe(item.Exception)}", toLog: true);
            }
        }

        private static bool IsAlreadyExists(Exception ex)
        {
            // Against Relativity aiR, a file that already exists comes back as the transfer engine's
            // FileSkippedException ("The file was skipped.", no error code). The SDK's own ItemSkippedException
            // carries PathAlreadyExists instead. Treat both as "already exists".
            return ex is FileSkippedException ||
                   (ex is ItemSkippedException skipped && skipped.ErrorCode == TransferJobErrorCode.PathAlreadyExists);
        }

        private void PrintStatistics(TransferJobStatistics s)
        {
            if (_quiet || DateTime.UtcNow - _lastStatistics < StatisticsInterval)
            {
                return;
            }

            _lastStatistics = DateTime.UtcNow;
            string total = s.TotalBytes.HasValue ? $" of {s.TotalBytes.Value:N0}" : string.Empty;
            string eta = s.EstimatedTime.HasValue ? $", about {s.EstimatedTime.Value:hh\\:mm\\:ss} left" : string.Empty;
            Write(ConsoleColor.Cyan,
                $"  {s.CurrentBytesTransferred:N0}{total} bytes, {s.CurrentItemsTransferred} files done, " +
                $"{s.CurrentItemsFailed} failed, {s.CurrentItemsSkipped} skipped, {s.CurrentTransferRateMbps:F1} Mbps{eta}",
                toLog: false);
        }

        private void PrintSteps(IReadOnlyCollection<StepProgress> steps)
        {
            // Steps report the job's phases. Print only state changes. (StepProgress.Name is obsolete: use StepType.)
            foreach (StepProgress step in steps.Where(x => x.StepType != StepType.Internal))
            {
                lock (_stepStates)
                {
                    if (_stepStates.TryGetValue(step.StepType, out TransferStepState last) && last == step.State)
                    {
                        continue;
                    }

                    _stepStates[step.StepType] = step.State;
                }

                if (!_quiet)
                {
                    Write(ConsoleColor.DarkCyan, $"  step {step.StepType}: {step.State}", toLog: false);
                }
            }
        }

        private static string Describe(Exception ex)
        {
            return ex == null ? "no reason given" : $"{ex.GetType().Name}: {ex.Message}";
        }

        public void Dispose()
        {
            _log?.Dispose();
        }
    }
}
