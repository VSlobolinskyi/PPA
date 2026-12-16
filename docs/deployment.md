# Deployment

The service runs on Azure at **https://app-ppa-4l2dy2vkzm4ok.azurewebsites.net**, deployed from `main` by
`.github/workflows/deploy.yml`. It first answered there on 2026-12-16, deployed from v0.2.0. Its routes are `SPEC.md`'s
public surface (section 2); today `/health` and `/t/{key}/customers` (the tenants `tenant-a` and `tenant-b`) answer,
and any other path answers 404 with a problem-details body.

This page gives the resources and what each costs, what the owner set up once, what a deploy runs, and three
measurements taken on the first deploy. The template is `infra/` (`AGENTS.md`, "Layout").

## The resources and what each costs

Every resource is in one resource group, `rg-ppa`, and in the region Japan West (`infra/main.bicepparam`). The free
profile, the one deployed, costs nothing a month while the use stays inside the free allowances below.

| Resource | What it is | A month |
|---|---|---|
| App Service plan `plan-ppa`, F1 (Free), Linux | Hosts the one container. Free: 60 CPU-minutes a day, 1 GB of memory, no always-on, the `azurewebsites.net` host name only | $0 |
| Web app `app-ppa-<suffix>` | Runs the API's image from GHCR by digest, HTTPS only, FTP and basic-auth publishing off; its system-assigned managed identity signs in to the database, so its settings hold no secret | in the plan |
| SQL server `sql-ppa-<suffix>` | Microsoft Entra sign-in only: its administrator is an Entra group and no SQL login works. Its firewall admits Azure services | $0 |
| SQL database `sqldb-ppa`, free tier | Serverless General Purpose, 2 vCores at most. Free each month: 100,000 vCore-seconds, 32 GB of data and 32 GB of backup. Set to pause when that allowance runs out (`AutoPause`), so the overage is never billed: the database is then unavailable until the month resets | $0 |
| Log Analytics workspace `log-ppa` | Holds the telemetry for 30 days. A daily cap of 0.16 GB keeps a 31-day month at 4.96 GB, under the free 5 GB a month | $0 |
| Application Insights `appi-ppa` | The telemetry's front end; it bills through the workspace | $0 |

Outside Azure: the image lives in GitHub's container registry as a public package, and the workflows run on
GitHub-hosted runners of a public repository; both cost nothing.

The prices, read 2026-12-16 from the Azure Retail Prices API (`https://prices.azure.com/api/retail/prices`, region
`japanwest`, USD): App Service "Free Plan - Linux", meter "F1 App", 0.0 an hour; SQL Database General Purpose -
Serverless, meter "2 vCore - Free", 0.0 an hour (past the allowance a vCore-hour would cost 0.64698, which `AutoPause`
prevents); Log Analytics "Analytics Logs Data Ingestion", 0.0 a GB for the first 5 GB, then 3.57. The allowances are
Microsoft's: [the free SQL database](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-offer), [App
Service's limits](https://learn.microsoft.com/en-us/azure/azure-resource-manager/management/azure-subscription-service-limits)
and [Azure Monitor's pricing](https://azure.microsoft.com/en-us/pricing/details/monitor/).

`infra/main.bicep` has a second profile, `paid` (the plan B1 and a Basic database), for a period of steady use. It
changes the two skus only; it is not deployed.

## What the owner set up once

These steps come before the first deploy and are not in the repository's code, since the deployment's own identity
cannot make them.

On Azure:

1. An Azure subscription, with the resource providers for App Service, SQL, Key Vault, Log Analytics and Application
   Insights registered.
2. A monthly budget of 1 USD with e-mail alerts at 80% and 100%: the setup costs nothing, so any charge is a surprise.
3. The deploy identity: a user-assigned managed identity in a resource group of its own, so removing `rg-ppa` keeps it.
   Its one federated credential trusts GitHub's OIDC token for this repository's `production` environment, by the
   subject `repo:<owner>@<owner id>/<repo>@<repo id>:environment:production`. That is GitHub's immutable subject form,
   which this repository issues (its OIDC subject setting `use_immutable_subject`, read with
   `gh api repos/<owner>/<repo>/actions/oidc/customization/sub`); a credential naming the classic
   `repo:<owner>/<repo>:environment:production` is refused at the sign-in, as the first deploy's first attempt was.
4. The resource group `rg-ppa`, and two roles there for the deploy identity: Contributor, and Role Based Access Control
   Administrator under a condition that lets it assign one role only, Key Vault Secrets User, to a service principal
   only (for a later vault; nothing assigns it yet).
5. A Microsoft Entra group, the SQL server's administrator, holding the owner and the deploy identity, so the
   deployment applies the migrations and creates the app's database user with no person in the run.

On GitHub:

6. The public repository.
7. The `production` environment, which deploys from `main` only. Its secrets: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`,
   `AZURE_SUBSCRIPTION_ID` and `SQL_ADMIN_GROUP_ID`, which `deploy.yml` reads, and `ALERT_EMAIL`, kept for an alert
   still to come; its variable `SQL_ADMIN_GROUP_NAME`. The four ids are secrets so that no log of the public
   repository prints them.
8. The container package `ppa`, public, so App Service pulls the image with no stored credential. The first push of
   the image, from a workflow of this public repository, left the package public already (a pull of its manifest with
   no sign-in answered), so this needed no step.

## What a deploy runs

`deploy.yml` runs on every push to `main` (a release or a hotfix, `CONTRIBUTING.md`, "Branches") and by hand on
`main`, one deployment at a time, in one job in the `production` environment. Nothing in it holds a password. In order:

1. Checks the environment's values are set.
2. Builds the image of the root `Dockerfile` with the commit as a build argument, pushes it to GHCR, and keeps its
   digest.
3. Builds the migrations bundle and the seed job from the locked restore, with `dotnet-ef` checked against its pinned
   SHA-512, and installs the Bicep CLI at its pin, checked against its checksum.
4. Signs in to Azure by OIDC as the deploy identity.
5. Previews `infra/` with what-if, then creates or updates it, keeping the image the app runs now so the app does not
   move to the new image before the migrations.
6. Opens the database's firewall to the runner's address for the run, and waits for the database to answer.
7. Applies the migrations, makes the web app's managed identity a database user with read and write only, and runs the
   seed job, which writes the reference data once, on an empty database.
8. Points the app at the new image by digest, and removes the runner's firewall rule, whatever happened before.
9. Smoke-tests the live URL: `/health` answers 200 naming this commit, a missing path answers 404 with
   `application/problem+json`, and `/t/tenant-a/customers` answers 200 with a JSON array.

The first deploy's successful run, 2026-12-16, took 6 minutes 8 seconds; creating the infrastructure took 3 minutes
13 seconds of it.

## The first deploy's measurements

Three questions were open until the service ran: whether F1's daily CPU quota holds the app's start and its traffic,
how long the app takes to start after idle, and whether the free database accepts Microsoft Entra sign-in only. Each
was read on 2026-12-16 with the command given, by an Azure CLI signed in with read access to `rg-ppa`, from bash. The
shell variables the commands use:

```sh
app=app-ppa-4l2dy2vkzm4ok
host=https://app-ppa-4l2dy2vkzm4ok.azurewebsites.net
sql=$(az sql server list --resource-group rg-ppa --query "[0].name" -o tsv)
```

Times are UTC. The metrics' minute stamps run about a minute behind the requests they count.

### F1's daily CPU quota

**Holds, with a wide margin.** F1 gives an app 60 CPU-minutes, 3,600 CPU-seconds, a day. On its first day, by 12:46,
the app had used 8.454 CPU-seconds, 0.23% of the quota: the container's start, the deploy's smoke test, about two
dozen requests, and two database wake-ups. Idle, it uses about 0.02 CPU-seconds a minute, about 1.2 CPU-seconds an hour:
0.367 in the 19 idle minutes from 12:26. The app's `CpuTime` metric, in CPU-seconds, per day, per hour, and over that
idle spell:

```sh
az monitor metrics list --resource "$app" --resource-group rg-ppa --resource-type Microsoft.Web/sites \
  --metric CpuTime --interval P1D --start-time 2026-12-16T00:00:00Z --end-time 2026-12-17T00:00:00Z \
  --query 'value[0].timeseries[0].data[].{day:timeStamp, cpuSeconds:total}' -o table
az monitor metrics list --resource "$app" --resource-group rg-ppa --resource-type Microsoft.Web/sites \
  --metric CpuTime --interval PT1H --start-time 2026-12-16T00:00:00Z --end-time 2026-12-17T00:00:00Z \
  --query 'value[0].timeseries[0].data[?total > `0`].{hour:timeStamp, cpuSeconds:total}' -o table
az monitor metrics list --resource "$app" --resource-group rg-ppa --resource-type Microsoft.Web/sites \
  --metric CpuTime Requests --interval PT1M --start-time 2026-12-16T12:26:00Z --end-time 2026-12-16T12:45:00Z \
  --query 'value[].{metric:name.value, total:sum(timeseries[0].data[].total)}' -o table
```

| Read at 12:46 | CPU-seconds |
|---|---|
| The day, 2026-12-16 | 8.454 |
| The hour from 11:00: the start, the smoke test, the first requests | 6.672 |
| The hour from 12:00, so far: the readings below and the idle spells between them | 1.782 |
| 12:26 to 12:45, no request | 0.367 |

The two minutes stamped 11:38 and 11:39, the start, the smoke test and the first checks after it, took 5.868
CPU-seconds. The site's
usage API, which reports each quota a Free app has used, lists `CpuTime` with a limit of -1 and a current value of 0
for this Linux app: it tracks no daily CPU limit here, so the quota is read from the metric against Microsoft's
published 60 minutes. What F1 does at the quota is not documented.

```sh
az rest --method get \
  --url "https://management.azure.com$(az webapp show --resource-group rg-ppa --name "$app" --query id -o tsv)/usages?api-version=2024-04-01" \
  --query "value[?name.value=='CpuTime'].{current:currentValue, limit:limit, unit:unit}" -o table
```

### The cold start

**The app stays loaded: a first request after 20 idle minutes takes about two seconds more than a warm one at
most.** F1 has no always-on, yet the process kept running through every idle spell (its `CpuTime` never fell to zero
in them). Each reading is the first request after the spell, timed from a client far from Japan West, where a warm
`/health` takes about 2.0 seconds, 1.2 of them to connect:

```sh
curl -s -o /dev/null -w "%{http_code} %{time_total}\n" "$host/health"
```

| At | Idle before it | `/health` | Then, warm |
|---|---|---|---|
| 12:22:00 | 21 minutes (from 12:01:02) | 200 in 2.67 s | 200 in 2.04 s, 2.00 s |
| 12:45:00 | 21 minutes (from 12:24:03) | 200 in 3.74 s | 200 in 2.04 s |

An earlier reading, at 12:01:00 after about 19 idle minutes, took 2.28 s. The container's own start, when the deploy
pointed the app at the new image, took 22.2 seconds: the smoke test's first `/health` was sent at 11:36:10.9 and
answered 200 from the new image at 11:36:33.1.

**The database.** The free database pauses when idle: its `autoPauseDelay` reads 60 minutes, but the first pause came
at 12:02:03, about 20 minutes after the last request of the deploy's checks (11:41 or before), and it was paused again
by 12:46, 23 minutes after the data request of 12:23:40. The first data request while it is paused waits about 17
seconds, then answers **404**, `application/problem+json`, "No Tenant has the key tenant-a.": the tenant lookup reads
the database's wake-up error as a missing tenant. That request starts the database's resume, which took one minute
(started 12:22:40, done 12:23:40), and the same request then answers 200:

```sh
az sql db show --resource-group rg-ppa --server "$sql" --name sqldb-ppa \
  --query "{status:status, autoPauseDelay:autoPauseDelay}" -o json
az monitor activity-log list --resource-group rg-ppa --start-time 2026-12-16T11:30:00Z \
  --query "[?contains(operationName.value, 'databases/pause') || contains(operationName.value, 'databases/resume')].{time:eventTimestamp, operation:operationName.value, status:status.value}" -o table
curl -s -w "\n%{http_code} %{time_total}\n" "$host/t/tenant-a/customers"
```

| At | Database before | `/t/tenant-a/customers` | Database after |
|---|---|---|---|
| 12:22:29 | Paused | 404 in 16.73 s | Resuming |
| 12:23:40 | Online | 200 in 2.45 s, one customer | |
| 12:46:06 | Paused | 404 in 17.10 s | Resuming |
| 12:47:21 | Online | 200 in 3.37 s | |

`SPEC.md` rule R4 sets the answer while the database wakes: retry within the request for at most 20 seconds, then 503
with `Retry-After: 30`. That rule is not built yet; until it is, a 404 from a data route after an idle spell means the
database is waking, and the request answers within a minute.

### Entra-only sign-in on the free database

**Accepted.** The SQL server allows Microsoft Entra sign-in only, its free-tier database runs on it, and the data
route, which reads the database as the web app's managed identity, answers 200 (12:23:40 and 12:47:21 above).

```sh
az sql server ad-only-auth get --resource-group rg-ppa --name "$sql" --query azureAdOnlyAuthentication
az sql db show --resource-group rg-ppa --server "$sql" --name sqldb-ppa \
  --query "{sku:currentSku.name, useFreeLimit:useFreeLimit, freeLimitExhaustionBehavior:freeLimitExhaustionBehavior}" -o json
```

Read at 12:46: `true`; the database `GP_S_Gen5_2` with `useFreeLimit` `true` and `freeLimitExhaustionBehavior`
`AutoPause`.
