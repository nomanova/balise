# Balise

Balise analyses git repositories and shows engineering activity over time: commits, lines added and removed,
active contributors and active days, per repository and per contributor. For repositories on Bitbucket Cloud, it also
shows the cycle time of pull requests.

## Running

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). Git itself does not have to be installed.

```bash
dotnet run --project src/Balise.Web
```

Open the address shown in the console, go to **Repositories** and add an HTTPS clone URL. Private repositories
also need an access token; read-only access is enough.

On Bitbucket Cloud, create an API token with the scopes `read:repository:bitbucket` and `read:pullrequest:bitbucket`,
and enter `x-token-auth` as the username. Without the second scope, commits are still imported but pull requests are
not.

> [!WARNING]
> Balise has no authentication yet. Anyone who can reach it can see all data and change repositories, so only run
> it on a trusted network.

## Configuration

Settings are in the `Balise` section of `src/Balise.Web/appsettings.json`. They can also be set as environment
variables, such as `Balise__DataDirectory`.

| Setting | Default | Meaning |
|---|---|---|
| `DataDirectory` | `data` | Holds the database, clones and encryption keys. Relative to the web project. |
| `MaxConcurrentSyncs` | `2` | Number of repositories synced at the same time |
| `SyncInterval` | `01:00:00` | Time between automatic syncs. `00:00:00` turns them off. |
| `PullRequestHistory` | `365.00:00:00` | How far back pull requests are imported, in days. A longer period is applied at the next sync. |
| `ExcludedFilePatterns` | Lock and generated files | Files that do not count towards lines. A change is applied to all commits at the next sync. |

Access tokens are stored encrypted. The keys are in `keys` inside the data directory, separate from the database,
but are not encrypted themselves: protect that directory, and include it in backups. Without the keys, tokens
have to be entered again.

Run a single instance of Balise per data directory.

## How activity is counted

- Only commits on the default branch count, on the date and in the time zone of the author.
- Merge commits do not count.
- Binary files and excluded files do not count towards lines.
- Contributors are matched by email address, after applying the repository's
  [`.mailmap`](https://git-scm.com/docs/gitmailmap). Someone who uses two addresses appears twice until they are
  mapped there or linked in Balise.
- Identities linked in Balise count as one contributor in all repositories, under the name and address of the
  primary identity. Link them with **Link identity** on a contributor's page. This changes no commits and can be
  undone. Links are lost once none of the linked identities has commits left, such as after removing the
  repository, unless the contributor is excluded.
- Contributors who are excluded, such as bots, do not count at all, in any repository. Exclude them on the
  **Contributors** page or on their own page. The **Contributors** page also lists who is excluded and can include
  them again. This applies immediately, without a sync, and covers all linked identities. An identity that is linked follows its primary identity, and counts again
  once it is unlinked. An exclusion is kept when the contributor has no commits left.
- A project groups repositories, to filter the activity on. Manage them on the **Projects** page. A repository can be
  in several projects, so the totals of projects can overlap. Deleting a project keeps its repositories.
- A squash merge counts as one commit by the author of the squash commit.
- Renames are detected slightly differently than by the `git` command, so line counts can deviate a little.

## How cycle time is measured

The **Pull requests** page covers pull requests on Bitbucket Cloud that were merged in the selected period, by UTC date.

| Phase | From | Until |
|---|---|---|
| Coding | First commit | Pull request created, or marked as ready if it was a draft |
| Waiting for review | Ready for review | First comment, approval or change request by someone else |
| Review | First review | Last approval before the merge |
| Merging | Last approval | Merge |

- The cycle time runs from the first commit to the merge. When the first commit is not known, it starts at the creation
  of the pull request. This happens when a merge replaced the original commits, such as with a squash, before Balise
  saw the pull request open. Coding is then the time it was a draft, which is a minimum, or left out if it never was a
  draft.
- Bitbucket gives the date on which a commit was last rewritten. Balise uses the original date for commits that are on
  the default branch. For others, a rebase makes the coding time shorter.
- A phase that cannot be determined is left out. Without an approval, for example, there is no review or merging time.
- Pull requests and reviews by bots and by excluded contributors do not count, and reviews by the author do not either.
  Apps are recognised as bots. Mark other automated accounts at the bottom of the **Pull requests** page.
- Accounts are matched to contributors through the commits in their pull requests. An excluded contributor whose
  account was not matched still counts; mark the account as a bot instead.
- Bitbucket limits the number of requests per hour. When the limit is reached, the import continues at the next sync, so
  the first import of a large repository can take several hours. It starts with the oldest pull requests.

## Development

| Project | Contents |
|---|---|
| `src/Balise.Core` | Entities, git and provider access, and metric definitions |
| `src/Balise.Data` | Database, commit and pull request import, and metric queries |
| `src/Balise.Web` | Blazor user interface and background sync |
| `tests/Balise.Tests` | Tests |

```bash
dotnet test
dotnet tool restore
dotnet ef migrations add <Name> --project src/Balise.Data --startup-project src/Balise.Data
```

The repository enables the `csharp-lsp` plugin for [Claude Code](https://code.claude.com/docs). It needs the
C# language server, which you install once:

```bash
dotnet tool install --global csharp-ls
```

Migrations are applied at startup. All syncs start through `SyncService.RequestAsync`, which is also the place for
a future webhook to call.
