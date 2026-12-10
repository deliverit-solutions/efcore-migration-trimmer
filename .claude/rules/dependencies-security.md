# Dependencies and supply chain

This package is installed into other people's build machines. A compromised dependency
reaches every user.

- Add a package (`dotnet add package`, a new `PackageReference`/`PackageVersion`) only after
  the user agrees, with a short security card in the PR description:
  owner and publisher (verified prefix?), typosquat check, last release and maintenance,
  repository signature / provenance, MSBuild `.targets`/`.props` or analyzers it brings in,
  `dotnet list package --vulnerable --include-transitive`, license (MIT-compatible), size.
- Versions are central in `Directory.Packages.props` (Central Package Management). No version
  numbers in individual `.csproj` files.
- Lock files: `RestorePackagesWithLockFile=true`; CI restores with `--locked-mode`.
- Do not take a release younger than 7 days unless it fixes a security issue.
- Prefer the BCL and Microsoft packages. The tool's runtime dependencies should stay at:
  EF Core (design/relational), Roslyn, a CLI parser. Anything else needs a reason.
- GitHub Actions: pinned to a full commit SHA with the version in a comment
  (`uses: owner/action@<sha> # v1.2.3`); `actions/checkout` with `persist-credentials: false`.
- Never commit or print API keys. Publishing uses nuget.org Trusted Publishing from CI, so
  no NuGet key exists in the repo or on developer machines for this project.
- EF Core, the providers and the .NET SDK stay on the latest patch of the supported major.
  A new major (e.g. EF Core 12) gets its own plan in `plans/`.
- Run `dotnet list package --vulnerable --include-transitive` before every release.
