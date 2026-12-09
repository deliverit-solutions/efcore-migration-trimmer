# Security policy

## Supported versions

The project has not been released yet. Once it is, only the latest published version
receives fixes.

## What counts as a security issue

Besides the usual (code execution, path traversal, leaking credentials), we treat these as
security issues:

- a trimmed migration set that generates **different SQL** without `trim` or `verify`
  reporting it,
- the tool modifying files outside the migration Designer files and its manifest, or
  touching the working tree during `--dry-run` or `verify`,
- the tool opening a database connection.

## Reporting a vulnerability

Please **do not open a public issue.** Report it privately, either through GitHub
(**Security → Report a vulnerability** on this repository) or by email to
**contact@deliverit.pl**.

Include the tool version, EF Core and provider versions, the command you ran and, if
possible, a minimal made-up reproduction. Do not send proprietary schemas or migrations.

We will acknowledge the report, keep you informed and credit you in the release notes
unless you prefer otherwise.
