# Balise

See @README.md for the project structure, commands, configuration and how activity is counted.

## Design rules

- **Git access:** only through `IGitClient`. Never call the `git` command; the host may not have it.
- **Provider access:** only through `IPullRequestProvider`. Requests are limited per hour, so read no more than needed,
  and save progress so that an import can stop at any point.
- **Jira access:** only through `IJiraClient`. Store no more of an issue than the figures need.
- **Database:** SQLite now, Postgres and MSSQL later. Keep queries in provider-neutral LINQ, without raw SQL.
  Store timestamps as UTC `DateTime` and group by `Commit.AuthorDate`.
- **Writes during a sync:** go through `DatabaseWriter.WriteAsync`, because SQLite allows one writer at a time.
  This includes other writes to contributors and commits, which can coincide with a sync.
- **Linked identities:** a commit keeps the contributor it was made with. Resolve `PrimaryContributorId` when
  reading, and only change links through `ContributorService`, which keeps them one level deep.
- **Excluded contributors:** `IsExcluded` only has meaning on the primary identity. Linked identities follow it.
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
