# Project overview

## Problem

EF Core stores a full copy of the model in every migration's `*.Designer.cs`. In projects with
large models and long histories, these files dominate source size and compile time, while EF
reads the stored model of old migrations only in a few narrow cases.

## Audience

.NET teams with long-lived EF Core applications that:

- have hundreds of migrations and large models,
- must keep every historical database upgradable (on-premises customers, many tenants),
- cannot squash or rebase their migration history.

## Goals

- Smaller Designer files and faster builds, with **zero change in generated SQL**.
- Proof, not trust: a byte-for-byte SQL diff on SQL Server, SQLite and PostgreSQL.
- Reversible: every trimmed file can be restored from git history.
- Safe by default: no database connections, no edits outside Designer files, dry run available.

## Non-goals

Squashing, editing `Up()`/`Down()`, touching `__EFMigrationsHistory`, deleting Designer files,
replacing EF's scaffolder or SQL generator.

## Success criteria (v1)

- `verify` passes on all integration fixtures for all three providers.
- Trimming the integration fixtures removes most Designer lines; reported per run.
- `migrations add`/`remove` keep working after trimming.
- A `0.x` prerelease cycle on nuget.org without data-affecting bugs before `1.0`.

## Project

- License: MIT, copyright deliverIT Solutions sp. z o.o.
- Package: `EfCore.MigrationTrimmer`, command `dotnet ef-trim`, owned by the nuget.org
  organization **deliverIT**.
- Contact: contact@deliverit.pl, https://deliverit.pl
- Status: implemented as `0.1.0-preview.1`, not published.
