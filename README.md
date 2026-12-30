# Balise

Balise analyses git repositories and shows engineering activity over time: commits, lines added and removed,
active contributors and active days, per repository and per contributor. For repositories on Bitbucket Cloud and
Azure DevOps Services, it also shows the cycle time of pull requests. With Jira Cloud connected, it shows when the
work on their issues started.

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

On Azure DevOps, create a personal access token with the scope **Code (Read)**. Any username works.

To connect Jira Cloud, create an [API token with scopes](https://id.atlassian.com/manage-profile/security/api-tokens)
for Jira, with only the scope `read:jira-work`. Enter it on the **Jira** page with the site address and the email address
of the account. The account needs to be able to see the issues.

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

The **Pull requests** page covers pull requests on Bitbucket Cloud and Azure DevOps Services that were merged in the
selected period, by UTC date.

| Phase | From | Until |
|---|---|---|
| First commit to pull request | First commit | Pull request created, or marked as ready if it was a draft |
| Time to first response | Ready for review | First comment, approval or change request by someone else |
| First response to last approval | First response | Last approval before the merge |
| Last approval to merge | Last approval | Merge |

- Work before the first commit is not visible in git, so the first phase is not the time spent on coding. It is short
  when people commit once they are done. The time to the first response includes the time the reviewer needed.
- The cycle time runs from the first commit to the merge. When the first commit is not known, it starts at the creation
  of the pull request. This happens when a merge replaced the original commits, such as with a squash, before Balise
  saw the pull request open. The first phase is then the time it was a draft, which is a minimum, or left out if it
  never was a draft. Azure DevOps keeps the original commits, so there this does not happen.
- Bitbucket gives the date on which a commit was last rewritten. Balise uses the original date for commits that are on
  the default branch. For others, a rebase makes the first phase shorter.
- A phase that cannot be determined is left out. Without an approval, for example, the last two phases are not known.
- Pull requests and reviews by bots and by excluded contributors do not count, and reviews by the author do not either.
  Apps are recognised as bots. Mark other automated accounts at the bottom of the **Pull requests** page.
- Accounts are matched to contributors through the commits in their pull requests on Bitbucket, and through the email
  address they sign in with on Azure DevOps. An excluded contributor whose account was not matched still counts; mark
  the account as a bot instead.
- On Azure DevOps, **Approved with suggestions** counts as an approval, and **Wait for author** and **Rejected** as a
  change request.
- With Jira connected, **Work started to pull request** runs from the first time that the issue got one of the chosen
  statuses until the pull request was ready for review. An issue created in such a status starts at its creation. This
  phase overlaps with the next one, and is not part of the cycle time.
- Issues are found by their key in the title of a pull request, such as `WEB-12`. Only the first pull request of an
  issue counts, in any repository, leaving out declined ones. The phase is also not known when the issue only got the
  status after the pull request was ready, or was moved to another Jira project.
- Balise stores the key, type and status history of these issues, not their title or description. Changing which
  statuses count applies immediately.
- Pull requests merged before the import period, set with `PullRequestHistory`, do not count. Some are still imported
  because they were updated later, such as by a comment.
- Providers limit the number of requests. When the limit is reached, the import continues at the next sync, so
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
