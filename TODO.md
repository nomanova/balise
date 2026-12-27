# TODO

Balise measures activity: how much was committed, where and by whom. An engineering performance analytics platform
also shows how work flows, how reliably it ships and what slows it down. This list closes that gap.

The phases are in the suggested order. Items within a phase are roughly in order of value.

## Principles

- Measure teams and systems, not individuals. No leaderboards or single productivity scores.
- Show measures of speed next to measures of quality, so that one is not improved at the cost of the other.
- Every metric states its definition, its sources and what it leaves out.
- Prefer medians and percentiles over averages, because durations are heavily skewed.

## 1. Foundations

Needed before Balise holds more sensitive data or serves more people.

- [ ] **Authentication:** sign in through OpenID Connect.
- [ ] **Roles and visibility:** administrators, team leads and members, and who can see figures per person.
- [ ] **Teams:** group contributors, with start and end dates so that history stays correct when people move.
  Projects only group repositories.
- [ ] **Provider connections:** connect to an Azure DevOps organisation or Bitbucket workspace once, instead of adding a
  URL and token per repository. Discover its repositories automatically.
- [ ] **Provider abstraction:** a common model for pull requests, reviews, pipelines and deployments, with incremental
  import, rate limiting and backfill. Pull requests and reviews from Bitbucket Cloud
  and Azure DevOps are done. Other providers are not planned.
- [x] **Provider accounts:** match accounts to contributors, building on linked identities.
- [ ] **Webhooks:** request a sync on a push or pull request event, through `SyncService.RequestAsync`.
- [ ] **Postgres and MSSQL:** support larger installations.

## 2. More insight from git

Possible with the existing clones, without provider access. Most items need an `AnalysisVersion` increase.

- [ ] **Changes per file:** store path, lines added and lines removed per commit. The items below that look at files
  depend on this.
- [ ] **Commit messages:** store the subject and trailers, to recognise reverts, issue keys and co-authors.
- [ ] **Co-authors:** credit everyone in `Co-authored-by`, without counting the commit twice in totals.
- [ ] **Hotspots:** files that change often and are large or complex.
- [ ] **Knowledge distribution:** ownership per directory, and areas that depend on one person.
- [ ] **Rework:** share of changed lines that were written recently, such as in the last three weeks.
- [ ] **Type of work:** new code, refactoring, tests, documentation and configuration, based on paths and messages.
- [ ] **Languages:** activity per language.
- [ ] **Releases:** read tags, to show release frequency and the time from commit to release.

## 3. Pull requests and reviews

The largest gain in insight. Squash merges hide the original commits, so this has to come from the provider.

- [x] **Cycle time:** from first commit to merge, split at the pull request, the first response and the last
  approval.
- [x] **Time to first review**
- [ ] **Review rounds:** how often a pull request goes back to the author.
- [ ] **Pull request size**, and how it relates to cycle time.
- [ ] **Work in progress:** open, stale and unreviewed pull requests, as a list to act on.
- [ ] **Review load:** how reviews are spread over a team, and who reviews whose work.
- [x] **Merged without review**
- [ ] **Abandoned pull requests**

## 4. Delivery performance

The [DORA metrics](https://dora.dev/guides/dora-metrics/), per service and team.

- [ ] **Deployments:** import them from the provider or accept them through an API. Tags can serve as a fallback.
- [ ] **Incidents:** import them from an incident tool or issue tracker, and link them to deployments.
- [ ] **Deployment frequency**
- [ ] **Change lead time:** from commit to running in production.
- [ ] **Change fail rate**
- [ ] **Failed deployment recovery time**
- [ ] **Deployment rework rate:** unplanned deployments made to fix a problem in production.
- [ ] **Pipeline health:** duration, queue time, success rate and flaky tests.

## 5. Planning and investment

- [ ] **Issue tracker integration:** Azure Boards and Jira, linked through issue keys in branches, commits and pull
  requests, and through the work item links of Azure DevOps.
- [ ] **Start of the work:** measure from the moment the work item became active until the pull request. Git does not
  show work before the first commit.
- [ ] **Issue flow:** cycle time, throughput, work in progress and time spent blocked.
- [ ] **Investment balance:** share of effort going to features, maintenance, bugs and unplanned work.
- [ ] **Forecasts:** likely completion dates based on past throughput, shown as a range.

## 6. Quality and developer experience

- [ ] **Test coverage and static analysis:** import results and show them over time.
- [ ] **Developer surveys:** short, periodic and anonymous, with a minimum group size for results. Show them next to
  the measured figures.
- [ ] **AI-assisted work:** share of changes made with AI tools, from commit trailers and tool usage data, compared on
  cycle time, rework and failures. Trailers alone undercount this.

## 7. From figures to action

- [ ] **Comparison with the previous period** on every figure.
- [ ] **Team dashboard:** flow, delivery and quality on one page.
- [ ] **Drill-down:** from every figure to the commits, pull requests or deployments behind it.
- [ ] **Annotations:** mark events such as a reorganisation or a new process on the charts.
- [ ] **Goals:** a team sets a target for a metric and follows its progress.
- [ ] **Working agreements and alerts:** for example, warn when a pull request waits more than a day for review.
- [ ] **Digests:** a weekly summary by email, Slack or Teams.
- [ ] **Unusual changes:** point out when a metric moves outside its normal range.
- [ ] **Export and API:** CSV export and a read-only API for other reporting tools.

## 8. Operations and privacy

- [ ] **Container image**, with health checks and a documented backup procedure.
- [ ] **Audit log:** changes to repositories, exclusions, links and access.
- [ ] **Privacy controls:** pseudonymised contributors, retention periods and removal of personal data on request.
- [ ] **Daily aggregates:** precomputed figures, once queries on commits become too slow.
- [ ] **Multiple instances:** deliberately out of scope for now.

## Suggested next milestone

Provider connections and teams. Authentication should come first if more people get access.
