# Shunt

See @README.md for the project structure, commands, configuration and how activity is counted.

## Design rules

- **Git access:** only through `IGitClient`. Never call the `git` command; the host may not have it.
- **Database:** SQLite now, Postgres and MSSQL later. Keep queries in provider-neutral LINQ, without raw SQL.
  Store timestamps as UTC `DateTime` and group by `Commit.AuthorDate`.
- **Writes during a sync:** go through `RepositorySynchronizer.WriteAsync`, because SQLite allows one writer at a time.
- **Syncs:** always start through `SyncService.RequestAsync`, never by calling the synchronizer directly.
- **Analysis changes:** increase `AnalysisVersion` in `RepositorySynchronizer` when commits are analysed differently.
  Otherwise, stored commits keep their old figures.
- **Tokens:** never log or display them, and only store them through `ITokenProtector`.
- **Single instance:** multiple instances are deliberately out of scope for now.

## Conventions

- **Code navigation:** prefer the `LSP` tool over text search for finding C# definitions, references,
  implementations and callers, especially before renaming or changing a signature. Use text search for Razor
  files, which the C# plugin does not cover, for other non-C# files, and when no language server is available.
- Tests use real SQLite and temporary git repositories, not the EF Core in-memory provider.
- In lists that refresh during a sync, key rows by ID. `MudTable` replaces its rows on every refresh,
  which makes buttons unclickable.
