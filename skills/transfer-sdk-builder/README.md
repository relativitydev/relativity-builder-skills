# transfer-sdk-builder

Builds a .NET program that uploads and downloads files to and from Relativity aiR fileshares with the
Relativity Transfer SDK, authenticated with an OAuth2 Client Credentials bearer token.

> **Relativity aiR only.** Not for Relativity Server.

## What you get

A .NET 10 console app, built from `templates/`, that:

- uploads a folder, a file, or a list of files, and downloads a folder or a file
- gets its bearer token from an OAuth2 client (Client Credentials flow) and renews it during long
  transfers, with the client ID and secret read from environment variables
- reports progress, lists every failed or skipped file with the reason (optionally to a log file),
  prints the job ID, and returns an exit code you can script against or schedule
- supports overwrite, workspace context and Ctrl+C cancellation, and prints the SDK's whole error chain
  with a hint for the common failures

It builds from nuget.org alone and also compiles for .NET 8 or .NET Framework 4.8 if you need to match
an existing application.

The skill also carries a checked reference of the SDK's current API (`reference/sdk-api.md`) and
compiled snippets (`reference/scenarios.md`) for the job-based workflow, workspace context, Azure cloud
uploads, aiR-to-aiR transfers with reference tokens, throughput checks, and exclusion and per file
overwrite policies.

**It does not run any transfer for you.** The skill builds the tool and walks you through creating the
OAuth2 client and running a first small transfer against your instance.

## What it saves you from

- Basic auth or password-based code, which Relativity is deprecating for API access
- Tokens that expire halfway through a long transfer
- Secrets checked into `appsettings.json`
- Obsolete members from older samples (`OverwritePolicy`, `StepProgress.Name`), retired SDK versions, and
  a vulnerable transitive Newtonsoft.Json
- "Staging area is not approved", `Forbidden` and "Unsupported Media Type" errors from a wrong path,
  missing permission or instance URL with `/Relativity` on the end
- Treating a "completed" job as a success when some files failed, or a nightly run as a failure because
  files it already sent were skipped

## Using it

```
/relativity-builder-skills:transfer-sdk-builder
```

Or just describe it, for example "Create a Transfer SDK app that uploads a folder to StructuredData every
night." See the [repository README](../../README.md) for installation, and [`SKILL.md`](SKILL.md) for the
instructions themselves.
