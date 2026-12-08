using System;
using System.Linq;

namespace MyCompany.MyApp.TransferTool.Configuration
{
    /// <summary>
    /// Settings read from environment variables, so no secret is ever stored in source control
    /// or in a settings file next to the executable.
    /// </summary>
    public sealed class TransferSettings
    {
        /// <summary>The only folders under a fileshare root that Staging Area governance lets you read or write.</summary>
        public static readonly string[] StagingAreaFolders = { "ARM", "StructuredData", "ProcessingSource", "TenantVM" };

        public Uri InstanceUrl { get; private set; }
        public string ClientId { get; private set; }
        public string ClientSecret { get; private set; }
        public string Scope { get; private set; }
        public string ClientName { get; private set; }
        public string FileshareRoot { get; private set; }

        public static TransferSettings FromEnvironment()
        {
            return new TransferSettings
            {
                InstanceUrl = ParseInstanceUrl(Require("RELATIVITY_INSTANCE_URL")),
                ClientId = Require("RELATIVITY_CLIENT_ID"),
                ClientSecret = Require("RELATIVITY_CLIENT_SECRET"),
                // SystemUserInfo is the scope Relativity documents for the Client Credentials flow.
                Scope = Optional("RELATIVITY_OAUTH_SCOPE") ?? "SystemUserInfo",
                // Identifies your integration on each transfer job. Any stable, descriptive string.
                ClientName = Optional("TRANSFER_CLIENT_NAME") ?? "MyCompany.MyApp.TransferTool",
                FileshareRoot = Optional("RELATIVITY_FILESHARE_ROOT")?.TrimEnd('\\'),
            };
        }

        /// <summary>
        /// Turns a command-line remote path into a full UNC path. A path that already starts with \\
        /// is used as is; anything else is treated as relative to RELATIVITY_FILESHARE_ROOT.
        /// </summary>
        public string ResolveRemotePath(string path)
        {
            // Fileshare paths are UNC paths, so accept forward slashes (common on Linux and macOS) and normalize them.
            string trimmed = path.Trim().Replace('/', '\\').TrimEnd('\\');
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return trimmed;
            }

            if (string.IsNullOrEmpty(FileshareRoot))
            {
                throw new InvalidOperationException(
                    $"'{path}' is not a UNC path. Pass a full path such as \\\\files.example.relativity.one\\T001\\StructuredData\\Imports, " +
                    "or set RELATIVITY_FILESHARE_ROOT so relative paths can be resolved.");
            }

            return FileshareRoot + "\\" + trimmed.TrimStart('\\');
        }

        /// <summary>
        /// Returns a warning when a remote path does not sit under one of the Staging Area folders.
        /// The server rejects such paths with a "Staging governance violation" error.
        /// </summary>
        public string CheckStagingArea(string uncPath)
        {
            if (string.IsNullOrEmpty(FileshareRoot) ||
                !uncPath.StartsWith(FileshareRoot + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string firstFolder = uncPath.Substring(FileshareRoot.Length + 1).Split('\\')[0];
            return StagingAreaFolders.Any(f => string.Equals(f, firstFolder, StringComparison.OrdinalIgnoreCase))
                ? null
                : $"'{uncPath}' is not under {string.Join(", ", StagingAreaFolders)}. Relativity aiR only allows transfers in those Staging Area folders.";
        }

        private static Uri ParseInstanceUrl(string value)
        {
            if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out Uri uri) || uri.Scheme != Uri.UriSchemeHttps)
            {
                throw new InvalidOperationException(
                    "RELATIVITY_INSTANCE_URL must be an https URL such as https://contoso.relativity.one.");
            }

            // A path such as /Relativity makes the SDK call the wrong endpoints (often "Unsupported Media Type").
            if (uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query))
            {
                throw new InvalidOperationException(
                    $"RELATIVITY_INSTANCE_URL must be the scheme and host only, for example https://{uri.Host} (no /Relativity or other path).");
            }

            return new Uri(uri.GetLeftPart(UriPartial.Authority));
        }

        private static string Require(string name)
        {
            return Optional(name) ?? throw new InvalidOperationException($"Set the {name} environment variable.");
        }

        private static string Optional(string name)
        {
            string value = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }
}
