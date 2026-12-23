# Deployment

The service runs on Azure at **https://app-ppa-4l2dy2vkzm4ok.azurewebsites.net**, deployed from `main` by
`.github/workflows/deploy.yml`. Its routes are `SPEC.md`'s public surface (section 2), all `GET`:
`/health`, `/robots.txt`, and, for the tenants `tenant-a` and `tenant-b`:

- `/t/{key}/customers`, the tenant's customers;
- `/t/{key}/customers/{id}/invoices?month=yyyy-MM`, a customer's invoices of a month, in the order they were made,
  oldest first, each with its status (`draft`, `issued` or `superseded`), its issue date once issued and the invoice it
  corrects;
- `/t/{key}/invoices/{id}`, an invoice with its status, its issue date once issued, its lines, tax lines, approval and
  correction chain;
- `/t/{key}/runs/{id}`, a settlement run's month totals per site and its surplus.

Any other path, and a record that does not exist, answers 404 with a problem-details body. The routes under
`/t/{key}/` are the **data routes**: only they read the database, and each is under the per-address limit (below).
The database holds what the seed job writes on an empty one: the reference data, then each tenant's chain for
November 2026 (`month=2026-11`): an invoice issued, then superseded by its issued correction, with the run each one
prices. A customer's id comes from `/t/{key}/customers`, and an invoice's and a run's from the answers before them.

This page gives the resources and what each costs, the telemetry, the health check and the data routes' per-address
limit, the vault's demonstration value and how to check it, what the
owner set up once, what a deploy runs, how the database is moved to a new one, three measurements of the live
service, each with its date, and an estimate of what waking the database costs ("The database", under "The cold
start"). The template is `infra/` (`AGENTS.md`, "Layout").

## The resources and what each costs

Every resource is in one resource group, `rg-ppa`, and in the region Japan West, which `infra/main.bicepparam` sets
whatever the group's own region, but one: the page's Static Web App is in East Asia, which the same file sets. Static
Web Apps does not offer Japan West, and East Asia is the region nearest Japan it offers. Its region matters little:
Microsoft's FAQ says "Azure Static Web Apps is a global service. Your app's static assets are globally distributed.
When you create your app, you select a region where the managed Azure Functions app is deployed", and the page uses no
managed Functions. The template has two **profiles**, sets of skus chosen by one parameter: `free`, the
one deployed, costs nothing a month while the use stays inside the free allowances below, beyond Key Vault's charge per
operation, an estimated fraction of a cent a month at this use.

The web app's, the SQL server's and the vault's names must be unique across Azure, so the template adds a `<suffix>`
(the Static Web App's host name is Azure's own, assigned when it is created, so its name needs none):
`uniqueString()` of the resource group's id, 13 characters that differ for each subscription and group. A copy deployed
elsewhere gets its own.

| Resource | What it is | A month |
|---|---|---|
| App Service plan `plan-ppa`, F1 (Free), Linux | Hosts the one container. Free: 60 CPU-minutes a day, 1 GB of memory, no always-on, the `azurewebsites.net` host name only | $0 |
| Web app `app-ppa-<suffix>` | Runs the API's image from GHCR by digest, HTTPS only, FTP and basic-auth publishing off; its system-assigned managed identity signs in to the database, so its settings hold no database password. Its settings also give the API the Application Insights connection string and the page's origin, `Cors__PageOrigin`, `https://` and the Static Web App's host name, the one origin the API answers across origins; App Service's health check calls `/health` ("Telemetry and the health check") | in the plan |
| SQL server `sql-ppa-<suffix>` | Microsoft Entra sign-in only: its administrator is an Entra group and no SQL login works. Its firewall admits Azure services | $0 |
| SQL database `sqldb-ppa`, free tier | Serverless General Purpose, 2 vCores at most. Free each calendar month: 100,000 vCore-seconds, 32 GB of data and 32 GB of backup. Set to pause when that allowance runs out (`AutoPause`), so the overage is never billed: the database then stays paused until the next calendar month begins. This is not the short pause after idle, which the next data request ends in about a minute ("The cold start") | $0 |
| Log Analytics workspace `log-ppa` | Stores the API's telemetry, which Application Insights writes to it, and holds one saved query ("Telemetry and the health check"). 30 days kept; a daily cap of 0.16 GB keeps a 31-day month at 4.96 GB, under the free 5 GB a month | $0 |
| Application Insights `appi-ppa` | Receives the API's traces, metrics and logs; it bills through the workspace | $0 |
| Action group `ag-ppa-owner` and metric alert `alert-ppa-free-allowance-half` | The alert checks the database's `free_amount_remaining` (vCore-seconds left this month) every hour and e-mails the owner, at the address `ALERT_EMAIL` gives, when the hour's lowest value is below 50,000, half the month's allowance. The alert exists on the free profile only, since the paid profile's database has no free allowance; the action group on both | $0 (the free tier's page: an alert rule on the free amount "at no cost"), not measured on a bill yet |
| Key Vault `kv-ppa-<suffix>`, Standard | Holds one demonstration value, the secret `demo-value`: a new GUID generated at each deploy, so each deploy adds a version and no file holds it. The service needs no secret; the value shows a vault read by the app's own identity. RBAC mode with no access policy: the web app's managed identity holds Key Vault Secrets User on this vault alone, and App Service reads the value into the app setting `Demo__VaultValue` through a Key Vault reference. The API logs at start-up only whether it resolved ("The vault's demonstration value"). A deleted vault, and its name, are kept 7 days; purge protection is off | $0.03 per 10,000 operations. Estimated: one secret write per deploy, plus App Service's reads at each app start, every 24 hours and at the deploy's refresh (step 8 of "What a deploy runs"), about a thousand at most, under $0.01; not measured on a bill yet |
| Static Web App `stapp-ppa`, Free, East Asia | Serves the page at `https://ambitious-dune-0d7bcff00.6.azurestaticapps.net`, a host name Azure generated when it created the resource; a copy deployed elsewhere gets its own. It serves the built files, `staticwebapp.config.json` and `robots.txt`, from Static Web Apps' "globally distributed static content". No managed Functions (the page calls the API on App Service), staging environments off, no linked repository: `deploy.yml` uploads the page with the resource's deployment token, read at run time. Free, by Microsoft's pages: SLA "None", custom domains "2 per app", included bandwidth "100 GB" a month and overage bandwidth "Unavailable", so past 100 GB a month the page is not billed | $0 |

The database's name in the table is the first deploy's. After a move, the app's database has another name
(`sqldb-ppa-3` on 2026-12-19; "Moving the database").

Outside Azure: the image lives in GitHub's container registry as a public package, and the workflows run on
GitHub-hosted runners of a public repository; both cost nothing.

The prices, read 2026-12-16 from the Azure Retail Prices API (`https://prices.azure.com/api/retail/prices`, region
`japanwest`, USD): App Service "Free Plan - Linux", meter "F1 App", 0.0 an hour; SQL Database General Purpose -
Serverless, meter "2 vCore - Free", 0.0 an hour (past the allowance a vCore-hour would cost 0.64698, which `AutoPause`
prevents); Log Analytics "Analytics Logs Data Ingestion", 0.0 a GB for the first 5 GB, then 3.57; Key Vault Standard,
meter "Operations", 0.03 per 10,000, with no free amount. Static Web Apps has no Free meter: read 2026-12-21 from
the same API (filter `contains(productName, 'Static Web')`), its 84 rows are all the Standard sku ("Standard App", 9.0
a month in `eastasia`; "Standard Bandwidth Usage"; "Standard Azure Front Door Add-on"), so the Free plan has no price
to bill. The allowances are Microsoft's: [the free SQL
database](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-offer), [App Service's
limits](https://learn.microsoft.com/en-us/azure/azure-resource-manager/management/azure-subscription-service-limits),
[Azure Monitor's pricing](https://azure.microsoft.com/en-us/pricing/details/monitor/), and Static Web Apps' [hosting
plans](https://learn.microsoft.com/en-us/azure/static-web-apps/plans) (updated 2026-01-23) and
[quotas](https://learn.microsoft.com/en-us/azure/static-web-apps/quotas) (updated 2026-09-28).

The second profile, `paid`, is for a period of steady use and is not deployed. It makes the plan B1 and the database
Basic (5 DTUs, never paused), turns the database's free allowance off (`useFreeLimit: false`) and sets its size to 2 GB,
Basic's largest. It is chosen by the environment variable `PPA_PROFILE=paid`, which `infra/main.bicepparam` reads;
`deploy.yml` never sets it, so every deploy is `free`. Setting the parameter back to `free` would not return to the free
tier, since an existing database cannot be made free: the way back would be a database move from the Basic database to
a new free one. That move is not built, because the paid profile is never applied; the database move that is built runs
from the free tier to the free tier ("Moving the database").

## Telemetry and the health check

**What the API sends, and when.** The API sends its traces, metrics and logs to Application Insights through
OpenTelemetry (the Azure Monitor distribution, `Azure.Monitor.OpenTelemetry.AspNetCore`) when its configuration holds
`APPLICATIONINSIGHTS_CONNECTION_STRING`. The template sets that app setting from the `appi-ppa` component, so the live
app sends its telemetry; anywhere the setting is absent (the tests, a developer's machine, the CI image check) the API
registers nothing of OpenTelemetry and sends nothing (`src/PpaSettlement.Api/Infrastructure/Telemetry/`).

- **Traces:** one span per request, named by the route's template (`GET /t/{key}/customers`), and one per SQL
  command, as dependencies. The distribution samples at most 5 traces a second, its default. Requests to `/health` make
  no span.
- **Metrics:** ASP.NET Core's request metrics (`/health` included) and HttpClient's, and the exporter's standard
  metrics, `requests/duration` and `dependencies/duration`, derived from the requests and SQL commands traced, which
  Application Insights shows as its request and dependency counts, failures and durations.
- **Logs:** the API's logs at Information and above, except ASP.NET Core's own below Warning, EF Core's
  `Microsoft.EntityFrameworkCore.Infrastructure` below Warning and its `Microsoft.EntityFrameworkCore.Query` below
  Critical.
- **Customer SDK stats**, the distribution's default: every 15 minutes (the exporter's default interval, 900,000 ms,
  which `APPLICATIONINSIGHTS_SDKSTATS_EXPORT_INTERVAL` changes), counts of the telemetry the exporter sent, dropped and
  retried, to this same Application Insights component (`APPLICATIONINSIGHTS_SDKSTATS_DISABLED=true` would turn it
  off).
- **Off**, since each runs in the background for as long as the process runs, on the free plan's CPU, and nothing
  here reads it: **live metrics**, which polls its service every few seconds; and the **performance counters**
  (process CPU, memory, exception rate).

**What is sent to Microsoft, and what is not.** The telemetry above goes to this subscription's own Application
Insights component and Log Analytics workspace, and nowhere else. **Statsbeat**, the exporter's report on itself (its
version, the runtime, the operating system, the hosting resource and its send counts), which by default goes to an
Application Insights resource of Microsoft's, is off: the template sets the app setting
`APPLICATIONINSIGHTS_STATSBEAT_DISABLED=true`, which the exporter reads from the process's environment. Live metrics,
which would send to Microsoft's live metrics service, is off too.

**What it never records.**

- **Query string values:** a span carries the query with each value replaced by `Redacted`. The distribution turns that
  redaction off unless its two settings are already present, so the API sets them to keep it on. ASP.NET Core's
  Information logs, whose request lines carry the full query string, are not exported.
- **SQL parameter values:** the SqlClient instrumentation in the distribution reads no command parameter, and with its
  defaults not even the command's text. EF Core logs a parameter's value only with sensitive data logging, which is
  off, so its command logs show the SQL with its placeholders.
- **Request bodies:** no instrumentation reads one.
- **A database error's message,** which for the paused database's error 40613 names the server and the database:
  EF Core attaches the exception to its retry line (`ExecutionStrategyRetrying`, Information) and to a failed query's
  (`QueryIterationFailed`, Error), and neither category is exported at those levels. The API's own warnings for the
  same failure, the tenants' load's and the 503's, name the cause's type and the SQL error's number only. The server
  and the database themselves are in every SQL dependency span and in EF Core's connection error line, as the
  connection's target, not as an error's text.

The tests `TelemetryRecordsNoQueryValue` and `TelemetryRecordsNoSqlParameterValue` record what the exporter would send
and look for the request's query value and the tenant id the customers query takes as a parameter;
`EfCoreRetryLogIsNotExported` looks for the server and the database an injected error 40613 names.

**The saved query.** The workspace holds one saved search, in the category "API requests": "Requests per route per
hour, the last 24 whole hours: count, failures, p95 duration". For each route and each of the last 24 whole hours it
gives the requests, how many failed and the 95th-percentile duration in milliseconds, from the `AppRequests` table
that workspace-based Application Insights writes. The hour under way is left out, and the last hour is shown only from
10 minutes after it ends, since requests reach the workspace a few minutes late; a request that arrives later still is
missing from its hour's row until it lands. A route is named by its template, so both tenants' requests to a route
count together. It is in the workspace's Logs, under Queries, or from the command line, signed in with read access to
`rg-ppa`; the last command comes with the Azure CLI's `log-analytics` extension
(`az extension add --name log-analytics`):

```sh
workspace=$(az monitor log-analytics workspace show --resource-group rg-ppa --workspace-name log-ppa \
  --query customerId -o tsv)
query=$(az monitor log-analytics workspace saved-search show --resource-group rg-ppa --workspace-name log-ppa \
  --name requests-per-route-hourly --query query -o tsv)
az monitor log-analytics query --workspace "$workspace" --analytics-query "$query" -o table
```

**App Service's health check.** The web app's health check path is `/health` (`siteConfig.healthCheckPath`), which
App Service calls once a minute. `/health` is an ASP.NET Core health check with one liveness check of the host, and it
reads no database (`SPEC.md` rule R4), so the pings never wake the paused database. Microsoft's page
([Monitor App Service instances using Health check](https://learn.microsoft.com/en-us/azure/app-service/monitor-instances-health-check),
read 2026-12-16) says the free plan offers the health check, "so you can have metrics on the site's health and set up
alerts. However, because **Free** and **Shared** sites don't support scale out, unhealthy instances aren't replaced
automatically". Here it gives the health metric. The pings add 1,440 requests a day to the app. Its idle use, about
1.2 CPU-seconds an hour ("F1's daily CPU quota"), excludes the pings and the telemetry, whose cost is not
measured; the same `CpuTime` commands read it.

**The per-address limit on the data routes.** Each client address may send the data routes at most **30 requests in
each fixed window of 60 seconds**, with no queue (`SPEC.md` rule R5, `src/PpaSettlement.Api/Infrastructure/Pipeline/`). Past that,
until its window ends, a data route answers **429** with a problem-details body and `Retry-After: 60`, before the
tenant's key is looked up or the database is read; `/health` and `/robots.txt` are neither limited nor counted.

- **The address counted:** when the connection comes from App Service's front ends, a peer in `10.0.0.0/8`,
  `172.16.0.0/12` or `192.168.0.0/16`, it is the rightmost `X-Forwarded-For` entry, its port dropped; otherwise, and
  when that entry is missing or not an address, the connection's own. Measured on the live app (rule R5's Source): an
  entry the client writes does not choose the count. Not shown by that reading: whether the front end's peer falls
  inside the three ranges; if it does not, every caller sent through the same front end shares one count.
- **Where the counts live:** in the memory of the app's one instance. F1 runs one, so the limit holds for the whole
  app, and a restart (a deploy, or App Service moving the app) clears every count.
- **Finding a 429:** the refused requests are in Application Insights' requests like any other, with result code 429.
  In the workspace's Logs:

  ```kusto
  AppRequests | where ResultCode == "429"
  ```

  or from the command line, with the same `workspace` variable as the saved query's commands above:

  ```sh
  az monitor log-analytics query --workspace "$workspace" -o table \
    --analytics-query 'AppRequests | where ResultCode == "429" | summarize count() by Name, bin(TimeGenerated, 1h)'
  ```

## The vault's demonstration value

The Key Vault `kv-ppa-<suffix>` holds one secret, `demo-value`, which the service does not need: it is there to show a
vault in RBAC mode read by the app's own managed identity (`infra/modules/keyvault.bicep`).

**How it is written.** The template's secure parameter defaults to `newGuid()`, so each deploy writes a new GUID as a
new version of the secret, and no file, parameter file or deployment record holds it. The local read-only preview of
2026-12-16 showed the value masked (`*******`); a GUID a preview did show would be the preview's own `newGuid()`, not
the stored value. The deploy writes it through Azure Resource Manager, as the deploy identity under Contributor:
`Microsoft.KeyVault/vaults/secrets/write` is a control-plane action, which Contributor's `*` holds (its exclusions
touch no Key Vault action)
([Azure permissions for Security](https://learn.microsoft.com/en-us/azure/role-based-access-control/permissions/security),
[Privileged roles](https://learn.microsoft.com/en-us/azure/role-based-access-control/built-in-roles/privileged), both
read 2026-12-16).

**What RBAC mode stops, and what it does not.** In RBAC mode, reading a secret's value
(`Microsoft.KeyVault/vaults/secrets/getSecret/action`, a data action) takes a role assignment on the vault, and the
vault's access policies grant nothing; Contributor holds no data action. It does not keep the deploy identity from the
value: that identity may assign Key Vault Secrets User to any service principal, itself included, and as Contributor
it holds `Microsoft.KeyVault/vaults/write`, the vault's own settings. Microsoft's guide says that switching a vault out
of RBAC mode needs unrestricted `Microsoft.Authorization/roleAssignments/write`, which the deploy identity's
conditioned right is not
([Azure RBAC for Key Vault](https://learn.microsoft.com/en-us/azure/key-vault/general/rbac-guide), read 2026-12-16).
The value is a demonstration, so this is the right the deploy needs and no more, not a guard on it.

**How the app reads it.** The app setting `Demo__VaultValue` holds the reference
`@Microsoft.KeyVault(VaultName=kv-ppa-<suffix>;SecretName=demo-value)`, which names no version. App Service reads the
latest version with the app's system-assigned identity, which holds Key Vault Secrets User on the vault alone, and
gives the app the value in that setting, which the API reads as `Demo:VaultValue` (the same setting: `__` stands for
`:` in an environment variable). While it cannot resolve the reference, App Service gives the app the reference's own
text instead. It resolves it at the app's start, at the deploy's refresh (step 8 of "What a deploy runs"), and every
24 hours; without the refresh, App Service resolves it again at the app's next start, or within 24 hours
([Use Key Vault references](https://learn.microsoft.com/en-us/azure/app-service/app-service-key-vault-references),
read 2026-12-16).

**The start-up line.** At each start the API logs exactly one of three lines, and never the value or the setting's
text (`src/PpaSettlement.Api/Infrastructure/Vault/`):

| Line | Level | Means |
|---|---|---|
| `The vault's demonstration value resolved.` | Information | The setting holds a value that is not the reference's text: App Service resolved it |
| `The vault's demonstration value did not resolve.` | Warning | The setting holds the reference's own text: App Service could not resolve it at this start |
| `The vault's demonstration value is not set.` | Information | No such setting, as on a developer's machine or in the tests; on the live app, the template's setting is missing, a broken deploy |

The current line is the newest start's: the API reads the setting once, at its start, so after a fix (the role in
place, the reference resolved) the line changes only at the app's next start. Microsoft's page says of a newer value
that "the app is automatically updated and begins using the latest version within 24 hours", without saying whether
that starts the app again; a stop and start, a configuration change or a deploy does.

The lines reach the workspace's `AppTraces` table with the rest of the API's logs (`SeverityLevel` 1 is Information, 2
Warning), a few minutes after the start. With the `log-analytics` extension, as for the saved query:

```sh
workspace=$(az monitor log-analytics workspace show --resource-group rg-ppa --workspace-name log-ppa \
  --query customerId -o tsv)
az monitor log-analytics query --workspace "$workspace" -o table --analytics-query \
  'AppTraces | where Message has "demonstration value" | project TimeGenerated, SeverityLevel, Message
   | order by TimeGenerated desc | take 10'
```

**The reference's status**, which App Service keeps for the setting, is read without the value (the response has no
value field: [Get App Setting Key Vault Reference](https://learn.microsoft.com/en-us/rest/api/appservice/web-apps/get-app-setting-key-vault-reference),
read 2026-12-16). `Resolved` means App Service read the secret with the app's identity; any other status
(`AccessToKeyVaultDenied`, `SecretNotFound`, `VaultNotFound` and others) names why it could not. This is the deploy's
own read, signed in with read access to `rg-ppa`:

```sh
app_id=$(az webapp list --resource-group rg-ppa --query "[?starts_with(name, 'app-ppa-')].id | [0]" -o tsv)
reference="https://management.azure.com$app_id/config/configreferences/appsettings/Demo__VaultValue"
az rest --method get --url "$reference?api-version=2022-03-01" --query properties.status -o tsv
```

**When the web app or its identity is made again.** The role assignment is named from the vault, the web app's name
and the role, not from the identity, so the deploy's preview can show it before the app exists. An assignment cannot
move to another principal, so a new identity under the same app name fails the deploy's infrastructure step with
`RoleAssignmentUpdateNotPermitted`. That happens when the web app is deleted and made again, and when its
system-assigned identity is turned off and on again (`az webapp identity remove`, then `assign`) without deleting the
app. As the owner, delete only the stale assignment, the one whose principal is not the app's identity now (its
principal no longer exists, so its name reads empty, or "Unknown" in the portal), by its id; the next deploy makes it
again for the new identity:

```sh
vault_id=$(az keyvault list --resource-group rg-ppa --query "[0].id" -o tsv)
app=$(az webapp list --resource-group rg-ppa --query "[?starts_with(name, 'app-ppa-')].name | [0]" -o tsv)
current=$(az webapp identity show --resource-group rg-ppa --name "$app" --query principalId -o tsv)
az role assignment list --scope "$vault_id" --role "Key Vault Secrets User" \
  --query "[].{id: id, principalId: principalId, principalName: principalName}" -o table
# The stale one is the row whose principalId is not "$current":
az role assignment delete --ids <that row's id>
```

The app's database user needs nothing: the deploy's database step (step 7 of "What a deploy runs") compares the user
of the app's name with the identity it runs as, and replaces a user bound to an earlier identity.

**When `rg-ppa` is deleted and made again within 7 days.** The suffix comes from the group's id, which is the same
for a group of the same name in the same subscription, so the deploy meets the deleted vault, still holding its name,
and fails. The deploy identity's two roles on `rg-ppa` went with the group, so redo step 4 of "What the owner set up
once" first. Then, as the owner, purge the vault (the value is a demonstration, so nothing is lost), or recover it,
which the next deploy then updates; a recovered vault's old role assignment, if it comes back, names the deleted app's
identity, and is deleted by the step above:

```sh
az keyvault list-deleted --resource-type vault --query "[].name" -o tsv
az keyvault purge --name kv-ppa-<suffix>
# or: az keyvault recover --name kv-ppa-<suffix>
```

## What the owner set up once

These steps come before the first deploy and are not in the repository's code, since the deployment's own identity
cannot make them. The commands below make them with the Azure CLI and `gh`, each signed in as the owner. The names in
angle brackets are the ones a copy chooses: `<identity group>` and `<deploy identity>` for the deploy identity and
its group, `<admin group>` for the SQL administrators, `<region>` for the two groups' region (a group's region holds
only its own metadata; the resources go to the regions `infra/main.bicepparam` sets whatever it is), `<owner>/<repo>` for the GitHub repository.
`rg-ppa` is fixed: `deploy.yml` names it.

The rights the owner needs, by Microsoft's pages: on the subscription, Owner ("full access to manage all resources,
including the ability to assign roles") covers the Azure steps: registering the providers, creating the groups, the
identity and the budget, and assigning the roles. Contributor alone "does not allow you to assign roles"; assigning
needs `Microsoft.Authorization/roleAssignments/write`, as in Role Based Access Control Administrator
([Privileged roles](https://learn.microsoft.com/en-us/azure/role-based-access-control/built-in-roles/privileged),
[Assign Azure roles using Azure CLI](https://learn.microsoft.com/en-us/azure/role-based-access-control/role-assignments-cli),
[Resource providers](https://learn.microsoft.com/en-us/azure/azure-resource-manager/management/resource-providers-and-types),
[Create and manage budgets](https://learn.microsoft.com/en-us/azure/cost-management-billing/costs/tutorial-acm-create-budgets)).
Creating the Microsoft Entra group needs at least the Groups Administrator or User Administrator role in the tenant
([How to manage groups](https://learn.microsoft.com/en-us/entra/fundamentals/how-to-manage-groups)).

On Azure:

1. An Azure subscription, with the resource providers the deployment uses registered (once each, by
   `az provider register --namespace <namespace>`): `Microsoft.Web`, `Microsoft.Sql`, `Microsoft.KeyVault`,
   `Microsoft.OperationalInsights`, `Microsoft.Insights` and `Microsoft.ManagedIdentity`.
2. A budget on the subscription: 1 USD a month of actual cost, with e-mail alerts at 80% and 100% to the owner's
   address (one recipient). Key Vault's charge per operation, an estimated fraction of a cent a month, is expected;
   any charge beyond it is a surprise. It was made through the Budgets API
   (`az rest --method put` on the subscription's `Microsoft.Consumption/budgets/<name>`); the portal makes the same
   from Subscriptions, the subscription, Budgets, Add. A budget only alerts: it stops nothing.
3. The deploy identity: a user-assigned managed identity in a resource group of its own, so removing `rg-ppa` keeps it,
   and its one federated credential, which trusts GitHub's OIDC token for the repository's `production` environment:

   ```sh
   az group create --name <identity group> --location <region>
   az identity create --name <deploy identity> --resource-group <identity group>
   az identity federated-credential create --name github-production --identity-name <deploy identity> \
     --resource-group <identity group> --issuer https://token.actions.githubusercontent.com \
     --audiences api://AzureADTokenExchange --subject "<subject>"
   ```

   `<subject>` must be the subject GitHub issues for the repository, which
   `gh api repos/<owner>/<repo>/actions/oidc/customization/sub` decides. When it reports `use_immutable_subject: true`,
   as it does for this repository, the subject is the immutable form
   `repo:<owner>@<owner id>/<repo>@<repo id>:environment:production`, the two numbers from
   `gh api repos/<owner>/<repo> --jq '.owner.id, .id'`; otherwise it is the classic
   `repo:<owner>/<repo>:environment:production`. A credential naming the other form is refused at the sign-in
   (`AADSTS700213`), as the first deploy's first attempt was.
4. The resource group `rg-ppa`, and two roles there for the deploy identity: Contributor, and Role Based Access Control
   Administrator under a condition that lets it assign one role only, Key Vault Secrets User
   (`4633458b-17de-408a-b874-0445c86b69e6`), and only to a service principal: the template's vault module
   (`infra/modules/keyvault.bicep`) assigns it to the web app's identity. `<principal id>` is the identity's, from
   `az identity show --name <deploy identity> --resource-group <identity group> --query principalId -o tsv`:

   ```sh
   az group create --name rg-ppa --location <region>
   scope=$(az group show --name rg-ppa --query id -o tsv)
   az role assignment create --assignee-object-id <principal id> --assignee-principal-type ServicePrincipal \
     --role Contributor --scope "$scope"
   az role assignment create --assignee-object-id <principal id> --assignee-principal-type ServicePrincipal \
     --role "Role Based Access Control Administrator" --scope "$scope" --condition-version 2.0 \
     --condition "((!(ActionMatches{'Microsoft.Authorization/roleAssignments/write'})) OR (@Request[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {4633458b-17de-408a-b874-0445c86b69e6} AND @Request[Microsoft.Authorization/roleAssignments:PrincipalType] ForAnyOfAnyValues:StringEqualsIgnoreCase {'ServicePrincipal'})) AND ((!(ActionMatches{'Microsoft.Authorization/roleAssignments/delete'})) OR (@Resource[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {4633458b-17de-408a-b874-0445c86b69e6} AND @Resource[Microsoft.Authorization/roleAssignments:PrincipalType] ForAnyOfAnyValues:StringEqualsIgnoreCase {'ServicePrincipal'}))"
   ```

   The page's Static Web App needs no step of its own: Contributor on `rg-ppa` lets the deploy identity create it and
   read its deployment token (`az staticwebapp secrets list`), and `Microsoft.Web`, registered in step 1, is its
   provider. No token is stored as a secret.

5. A Microsoft Entra group, the SQL server's administrator, holding the owner and the deploy identity, so the
   deployment applies the migrations and creates the app's database user with no person in the run:

   ```sh
   az ad group create --display-name <admin group> --mail-nickname <admin group>
   az ad group member add --group <admin group> --member-id "$(az ad signed-in-user show --query id -o tsv)"
   az ad group member add --group <admin group> --member-id <principal id>
   ```

On GitHub:

6. The public repository.
7. The `production` environment, which deploys from `main` only (Settings, Environments, Deployment branches and
   tags: the branch `main`). Its secrets, which `deploy.yml` reads, each set with
   `gh secret set <name> --env production`, which asks for the value rather than taking it on the command line:

   | Secret | Its value | Read with |
   |---|---|---|
   | `AZURE_CLIENT_ID` | the deploy identity's client id | `az identity show --name <deploy identity> --resource-group <identity group> --query clientId -o tsv` |
   | `AZURE_TENANT_ID` | the Microsoft Entra tenant's id | `az account show --query tenantId -o tsv` |
   | `AZURE_SUBSCRIPTION_ID` | the subscription's id | `az account show --query id -o tsv` |
   | `SQL_ADMIN_GROUP_ID` | the admin group's object id | `az ad group show --group <admin group> --query id -o tsv` |
   | `ALERT_EMAIL` | the owner's address for the alerts, required: the deploy stops without it | the owner's own address, typed at `gh secret set ALERT_EMAIL --env production` |

   And its variable `SQL_ADMIN_GROUP_NAME`, the admin group's display name, set with
   `gh variable set SQL_ADMIN_GROUP_NAME --env production --body <admin group>`. The four ids are secrets so that no
   log of the public repository prints them; `ALERT_EMAIL` is a secret so that no committed file and no public log
   holds the address in clear (`infra/main.bicepparam` reads it from the environment into a secure parameter).
8. The container package `ppa`, public, so App Service pulls the image with no stored credential. The first push of
   the image, from a workflow of this public repository, left the package public already (a pull of its manifest with
   no sign-in answered), so this needed no step. Where a copy's package comes out private, App Service cannot pull it
   without a stored credential: make it public (GitHub, the owner's Packages, the package `ppa`, Package settings,
   Change visibility, Public), then run the deploy again on `main` (`gh workflow run deploy.yml --ref main`).

## What a deploy runs

`deploy.yml` runs on every push to `main` and by hand on `main`, one deployment at a time, in three jobs: `deploy`, the
API's steps 1 to 9, in the `production` environment; `build-page`, the page's build, step 10, with read access to the
repository alone and in no environment; and `deploy-page`, steps 11 to 13, in the `production` environment again. The
run holds one concurrency group from its first job to its last, the group the database move's run holds too ("Moving
the database"), so no job of a run joins the group again part-way through. The environment asks no approval, and
GitHub records each job in it as a deployment, the API's and the page's. A push to `main` is either a release, the
tested `integration` branch promoted, or a hotfix, a fix branched from `main` and merged straight back
(`CONTRIBUTING.md`, "Branches"). Nothing in the workflow holds a password. In order:

1. Checks the environment's values are set.
2. Builds the image of the root `Dockerfile` with the commit as a build argument, pushes it to GHCR, and keeps its
   digest.
3. Builds the migrations bundle from `src/PpaSettlement.Migrations`, the project that holds the migrations, and the
   seed job, from the locked restore, with `dotnet-ef` checked against its pinned SHA-512, and installs the Bicep CLI
   at its pin, checked against its checksum.
4. Signs in to Azure by OIDC as the deploy identity.
5. Reads the SQL server's databases and the one the app's connection setting names (only the database's name is taken
   from the setting, and the setting itself is never printed), then previews `infra/` with what-if and creates or
   updates it, keeping every free-tier database, the app on its database, and the image the app runs now, so a deploy
   after a database move stays on the moved-to database and the app does not move to the new image before the
   migrations. The template declares the database the setting
   names even when the server lacks it, so a deploy creates that database, empty, on the free tier ("The cheaper way
   back" points the setting at a new name for this). The first deploy, with no server yet, names
   `sqldb-ppa`. The one exception is the first deploy: no app exists yet, so this step
   creates it set to the new image before the migrations. On the first deploy the container did not start then, but
   only at the image switch or the first request (step 8 or 9, "The cold start"), and no data route is called until
   the smoke test. The same deployment creates or updates the page's Static Web App and sets the app's
   `Cors__PageOrigin` from its host name; the step's outputs give the page's name and host name to steps 11 and 13.

   Once the resources exist, the preview lists five of them as modified on every run, with no change made to the
   template. Its own note says that the result "may contain false positive predictions (noise)". They are:

   - the action group `ag-ppa-owner`: `emailAddress` of its receiver, since the preview shows the address, a secure
     parameter, as the expression `parameters('alertEmail')` and not as its value;
   - the Application Insights resource `appi-ppa`: `Flow_Type` and `Request_Source`;
   - the vault's role assignment for the web app's identity: `principalId`, since the preview shows the new value as a
     `reference()` to the web app and not as the id it resolves to;
   - the web app `app-ppa-<suffix>`: five settings under `siteConfig`, shown as added, `ftpsState` `"Disabled"`,
     `healthCheckPath` `"/health"`, `localMySqlEnabled` `false`, `minTlsVersion` `"1.2"` and `netFrameworkVersion`
     `"v4.6"`; another value is a change to read;
   - the page's Static Web App `stapp-ppa`: `branch`, `deploymentAuthPolicy`, `provider`, `repositoryUrl`,
     `stableInboundIP` and `trafficSplitting`, six properties the template does not declare, listed as deleted.

   Any other line marked create, modify or delete is a change to read.
6. Opens the database's firewall to the runner's address for the run, and waits for the database to answer.
7. Applies the migrations, then reads the database's snapshot settings, read-only, and prints them in one line:
   `Database <name>: is_read_committed_snapshot_on=<0 or 1>, snapshot_isolation_state=<0 to 3>`. The invoice routes
   and the approval read an invoice in one statement under READ_COMMITTED_SNAPSHOT, which Azure SQL Database has on by
   default, and the settlement and invoicing commands read at SNAPSHOT, which `snapshot_isolation_state` 1 allows (a migration sets it). A value other than 1 and 1, or a
   read that fails, prints a warning and the deploy goes on: changing the setting is the owner's call. Then it makes
   the web app's managed identity a database user with read and write only, and runs the seed job. On an empty
   database the seed writes the reference data once, then each tenant's chain through the four commands, the reading,
   settlement, invoicing and approval commands, each sent on its own: a month of readings, its run, invoice and
   approval, then one corrected reading and the correction's run, invoice and approval. The seed job sends them to the
   commands' own handlers, run inside its own process with their validators and transactions; no route of the app
   takes them, so the API stays read-only. It prints one line per step, `seed: reference data: written`, then
   `tenant-a`'s eight lines:

   ```
   seed: tenant-a readings: <count> written
   seed: tenant-a settlement: run <id>
   seed: tenant-a invoicing: invoice <id>
   seed: tenant-a approval: approval <id>
   seed: tenant-a corrected reading: 1 written
   seed: tenant-a settlement of the correction: run <id>
   seed: tenant-a invoicing of the correction: invoice <id>
   seed: tenant-a approval of the correction: approval <id>
   ```

   Then `tenant-b`'s eight lines follow, the same with its key. On a database that holds a tenant it writes nothing
   and prints `seed: reference data: the database already holds a tenant; nothing written, and the chain not
   written`.
8. The deploy's refresh: asks App Service to resolve the app's Key Vault reference again, until its status reads
   `Resolved`. The vault's read role is created after the app, so on the vault's first deploy the reference can fail
   at the app's start; without the refresh, App Service resolves it again at the app's next start, or within 24
   hours. It asks once, then reads the status, asking again only every minute while another status persists; a
   `Resolved` read before any request of this run succeeded does not count. A reference still unresolved after five
   minutes ends in a warning, never a failed deploy, since the service does not need the value. Once it reads
   `Resolved`, a new image's switch, the next step, restarts the app itself. Only on the app's first deployment, when
   the infrastructure step made the app on the new image (each run builds a new digest), does the switch change
   nothing: the app is then stopped and started here, so the earlier process is gone before the smoke test, one more
   cold start; a stop or start that fails warns at once. Then points the app at the new image by digest. Last, it
   removes the runner's firewall rule, which runs whatever happened in the steps before it.
9. Smoke-tests the live URL (`tools/ci/smoke-test.sh`): `/health` answers 200 naming this commit, a missing
   path answers 404 with `application/problem+json`, and `/t/tenant-a/customers` answers 200 with a JSON array. Then
   it walks `tenant-a`'s seeded chain from its first customer: the customer's invoices of 2026-11 answer 200 with two,
   one `superseded` and one `issued` that corrects it; the issued invoice answers 200 with its lines; the run it names
   answers 200. The log's last line names the three ids it read:

   ```
   the chain of 2026-11 walked: invoice <superseded id> superseded by issued invoice <issued id>, its run <run id>.
   ```

   Any other answer fails the step with an error line naming the path and the status, never the body. The walk reads
   `tenant-a` only: `tenant-b`'s chain is written by the same seed run, and is not read here. The script sends 4 data
   requests in all, none sent again, under the per-address limit's 30 in 60 seconds. The host it checks is the web
   app's, read from the deployment's outputs, so a copy checks its own. The step waits up to ten minutes for the new
   image's `/health`; its comment's "a free plan's cold start can take minutes" is that bound's reason, not a
   measurement. Measured, the first `/health` waited 22 seconds ("The cold start").

The page's jobs follow, after the API's smoke test, so the API already answers the page's origin when the new page
goes live. The `deploy` job hands them the web app's host name and the page's name and host name as its outputs:

10. `build-page`: checks out the commit, sets up Node at the version `src/PpaSettlement.Web/.nvmrc` names, and builds
    the page in `src/PpaSettlement.Web` (`npm ci`, then `npm run build`) with `IBM_TELEMETRY_DISABLED=true` and
    `VITE_API_ORIGIN` set to the web app's origin, which the built page reads the API at and its
    Content-Security-Policy names. The page's packages and their install scripts run with the repository's read access
    alone: no OIDC token, no Azure sign-in and none of the environment's secrets. It keeps `dist/` as the run's artifact
    `page` (`actions/upload-artifact`, kept one day, failing when the folder is empty).
11. `deploy-page`: checks out the commit for the smoke test's script, fetches the artifact into
    `src/PpaSettlement.Web/dist` (`actions/download-artifact`), signs in to Azure by OIDC, and reads the page's
    deployment token with `az staticwebapp secrets list`. The same step masks it in the log before anything else is
    done with it, and passes it to the next step alone; it is never stored. Then it signs the Azure CLI out, since no
    later step needs Azure, so the deploy action's container runs with no signed-in Azure CLI session on the runner.
12. Uploads `src/PpaSettlement.Web/dist`, the built page with its `staticwebapp.config.json` and `robots.txt`, with
    `Azure/static-web-apps-deploy`, which builds nothing itself (`skip_app_build`).
13. Smoke-tests the page (`tools/ci/page-smoke-test.sh`). Its first line names the page's URL,
    `The page is at https://<host>`. It asks for the page's `/` until it answers 200, at most 15 tries, each cut off
    after 10 seconds, 10 seconds apart, so the wait ends within 290 seconds. Then it checks that `/` is built for this
    API origin, its Content-Security-Policy meta tag naming the web app's origin in `connect-src`, that `/` carries
    `X-Robots-Tag: noindex` and the `noindex` meta tag, that `/robots.txt` answers `Disallow: /`, and that a
    deep link, `/t/tenant-a/customers`, answers 200 with the same HTML as `/`. Then it asks the API's
    `/t/tenant-a/customers` with the page's origin, which must answer 200 with `Access-Control-Allow-Origin` equal to
    it and `Retry-After` in `Access-Control-Expose-Headers`, and with `https://example.invalid`, which must answer 200
    with no `Access-Control-Allow-Origin`. A 503 is waited out once, for its `Retry-After`, and sent again: 2 data
    requests, 4 at most. Any other answer fails the step with a line naming the check. Of the answers it prints the
    statuses, the page's `X-Robots-Tag`, the API's CORS headers and, of the page's HTML, only the `connect-src`
    directive of its Content-Security-Policy; no other part of a body.

The first deploy's successful run, 2026-12-16, took 6 minutes 8 seconds; creating the infrastructure took 3 minutes
13 seconds of it.

## Moving the database

A database move puts the service on a new free-tier database with the same data: the new database is made beside the
one the app uses, migrated, filled by the copy job (`src/PpaSettlement.Move`), which compares every table on both
sides, and the app is switched to it and checked. The old database stays until a second run retires it. All of it is
`.github/workflows/db-move.yml`, dispatched by hand on `main`, in the `production` environment and in the deploy's
concurrency group, so a move and a deploy never run at once. Each workflow holds the group for its whole run: the
deploy's three jobs, the move's one. A run on another branch, which deploys or moves nothing, takes a group of its own.
Whichever starts second waits, and the one running is never cancelled half-way. GitHub keeps at most one run waiting
in the group, and one that starts waiting cancels the one already waiting: a push to `main` while a move waits
cancels the move, and a move dispatched while a deploy waits cancels that deploy, whose push then is not live until
the next deploy. So dispatch a move only when no deploy is running or waiting
(`gh run list --workflow deploy.yml --limit 3`), and push to `main` only once the move has ended. A run cancelled this
way is run again by hand: `gh workflow run deploy.yml --ref main` or the move's own dispatch.

**When.** To replace the database the app uses with a fresh free-tier one holding the same data: a database that is
damaged or set up wrongly, or to show the move itself. Once built, the way back from the paid profile would be a move
too; it is not built, because the paid profile is never deployed, only previewed ("The resources and what each
costs"), and building it would take the template giving each database its own sku, so the old Basic database is kept
as it is while the new one is made free. The move runs from the free tier to the free tier only, and refuses an app
database on another tier.

**A paused database.** The free databases pause after idle, and the copy job waits a wake-up out: the seed job's retry
policy (`RetryPolicy.Seed`), about two minutes for each database, twice the minute a resume takes. Each connect is
capped at 15 seconds and tried again within those two minutes, so a connect the waking database holds gives way to a
fresh one: the copy goes on once a connect is answered, and a database that never answers ends the job with exit 3
(exit 4 if the commit has started) after the two minutes. A
database paused for the rest of the month, its allowance spent, cannot be read until the next calendar month: the copy
then fails with exit 3, nothing committed, and the app untouched. The allowance alert's e-mail at half the allowance is
the signal; this prints the vCore-seconds left this month (100,000 at its start), the lowest of the last hour that has
a reading within a day (in Git Bash on Windows, set `MSYS_NO_PATHCONV=1` first, so the resource id is not taken for a
path):

```
az monitor metrics list --resource "$(az sql db show --resource-group rg-ppa --server sql-ppa-<suffix> --name <database> --query id -o tsv)" --metric free_amount_remaining --offset 1d --interval PT1H --aggregation Minimum --query "value[0].timeseries[0].data[?minimum != null] | [-1].minimum" -o tsv
```

Any value above 0 is enough for a move of this size: the copy, the migrations and the smoke test spend seconds of the
allowance. An empty output means no reading in the last day, which says nothing either way: read it over a week
(`--offset 7d`), or on the database's Overview page in the Azure portal.

### Before you start

- **Sign-ins.** `gh` signed in (`gh auth status`) as an account with write access to the repository, which a dispatch
  needs. The `production` environment admits `main` alone and asks no one's approval (its protection rules,
  read 2026-12-16, are the branch policy only); were a reviewer added, each run would wait for that approval. The
  `az` commands on this page need the Azure CLI signed in as the owner; the workflow itself signs in as the deploy
  identity.
- **The environment's values,** the ones a deploy needs ("What the owner set up once"): the secrets
  `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `SQL_ADMIN_GROUP_ID` and `ALERT_EMAIL`, and the
  variable `SQL_ADMIN_GROUP_NAME`. The run's check of them fails before Azure is reached, naming each one missing.
  `gh secret list --env production` and `gh variable list --env production` list them by name; a secret's value is
  never shown.
- **Right after the last deploy of `main`.** The move's and the switch's deployments apply the template at `main`'s
  head, and their gates count creates and deletes only: the move's preview must create exactly one resource, the new
  database, and the switch's must create and delete nothing, so a pending new or deleted resource stops the run, but a
  pending change to an existing resource is applied by the move's or the switch's deployment, not stopped. So run a
  move only when `main`'s head is the commit the live app runs. This prints whether it is, from the repository's root:

  ```
  test "$(curl -s https://app-ppa-<suffix>.azurewebsites.net/health | jq -r .commit | tr -d '\r')" = "$(gh api 'repos/{owner}/{repo}/commits/main' --jq .sha)" && echo "main's head is deployed" || echo "deploy main first"
  ```

- **The database the app uses.** From the repository's root, in bash with the Azure CLI and `python3`, this prints
  its name and nothing else (the setting it reads also names the server, and is never printed):

  ```
  RESOURCE_GROUP=rg-ppa APP_NAME=app-ppa-<suffix> bash tools/ci/app-database.sh
  ```

  On Windows, Git Bash's `python3` is often the Microsoft Store's alias (`command -v python3` names a path under
  `WindowsApps`), which prints "Python was not found" and no name. With a real Python on `PATH` as `python`
  (`python --version` prints a version), run these lines in the same Git Bash window before the command, or run the
  command in WSL, whose Azure CLI needs its own `az login`.

  ```
  # A shell alias would not reach the script; the export lasts for this window only.
  mkdir -p ~/bin && printf '#!/bin/sh\nexec python "$@"\n' > ~/bin/python3
  export PATH="$HOME/bin:$PATH"
  command -v python3   # must end in /bin/python3, not under WindowsApps
  ```

- **The name rules.** A database's name, the target's and any the workflows read from Azure, is letters, digits, `-`
  and `_`, starting with a letter or a digit, at most 128 characters, and not `master`, the server's own system
  database, which is never a database of the service (`tools/ci/database-name-rule.sh` holds the rule). This page's
  "expected form" and "well-formed name" mean these rules. The new database's name must also not be one that exists
  (`az sql db list --resource-group rg-ppa --server sql-ppa-<suffix> --query "[].name" -o tsv` lists them).
- **A free database's place.** The subscription allows ten free databases, and a move holds two until the old one is
  retired, so start a move with at most nine. A deleted free database's place takes up to an hour to free. This
  counts the free databases on every server of the subscription:

  ```
  az sql server list --query "[].[resourceGroup, name]" -o tsv | while read -r group server; do az sql db list --resource-group "$group" --server "$server" --query "[?useFreeLimit].name" -o tsv; done | wc -l
  ```

### The inputs and the commands

| Input | Values |
|---|---|
| `action` | `move`, `switch` or `retire` |
| `target` | The database's name: a new one for `move`; an existing one for `switch` and `retire`, matched without regard to case and then used as the server lists it |

```
gh workflow run db-move.yml --ref main -f action=move -f target=<new database>
gh workflow run db-move.yml --ref main -f action=switch -f target=<old database>
gh workflow run db-move.yml --ref main -f action=retire -f target=<old database>
gh run list --workflow db-move.yml
gh run view <run id> --log
```

### What `move` checks, and where it stops

Each check the owner reads before accepting a move, or before retiring the old database, has its own line in the run's
log, given here in quotes.

1. **The inputs and the environment.** The action is one of the three, the target a well-formed name (the name rules,
   "Before you start"), and the environment's values are set. A failure stops the run before it reaches Azure.
2. **What exists.** One SQL server `sql-ppa-*` and one web app `app-ppa-*`, the server's free-tier databases, the
   database the app's connection setting names, the image the app runs and its host. Only the database's name is read
   from the setting. Stops when there is not one of each, or the app's database is not named in the expected form; a
   listed database of another form is left out with a notice, and a database of another tier is left out and left as
   it is.
3. **The target.** The target must not exist and must not be the app's database, and the app's database must be on
   the free tier, read as its `useFreeLimit`. Stops with nothing changed.
4. **The new database's preview.** The template, with the target added to the free-tier databases and the app's
   database unchanged, is previewed. Each change has a line (`what-if: Create Microsoft.Sql/servers/databases
   sql-ppa-<suffix>/<new database>`), then the counts (`what-if counts: 1 to create, 0 to delete`) and the new
   database's sku as the template asks for it (`what-if: the new database <new database>: sku GP_S_Gen5, useFreeLimit
   true, freeLimitExhaustionBehavior AutoPause`). Unless it creates exactly that one database, on the free tier with
   `AutoPause`, and deletes nothing, the run stops before deploying anything. The deployment then creates it, and the
   database Azure made is read back (`new database <new database>: sku GP_S_Gen5, capacity 2, useFreeLimit true,
   freeLimitExhaustionBehavior AutoPause`). Azure gives the sku's name with its capacity, `GP_S_Gen5_2` (the same in
   its `currentSku.name` and `currentServiceObjectiveName`); the line strips the capacity off the name and gives it
   apart, so both lines say `GP_S_Gen5`. Another sku fails the run, leaving the new database for `retire`.
5. **The new database's schema and user.** The runner's address is let through the firewall for the run, the run waits
   for the new database to answer, applies the migrations, and makes the web app's managed identity a user with read
   and write only, as a deploy does. A failure leaves the new database without data, and the app untouched.
6. **The copy and its comparison.** The copy job refuses unless both databases stand at its own last migration and the
   new one holds no row in any of the model's tables (the migrations' history table, which the migrations fill, is not
   one of them), copies every table in one transaction, and compares each table on both sides by its row count and a
   SHA-256: each row as JSON (`FOR JSON PATH`, every stored column, nulls included), hashed with SHA-256, the row hashes
   joined in the order of the table's key and that text hashed again, so one value changed anywhere changes the
   table's hash. The joined text is built in one piece per table, which suits a database of this size, not a large one.
   It commits only when every table is equal, then compares again. The log has one `compare:` line per table, from the
   last comparison made: after the commit on exit 0 (`compare: Tenants: source 2 rows, sha256 <64 hex digits>; target 2
   rows, sha256 <64 hex digits>: equal`, then `move: every table equal (15 tables, the copy committed and compared
   again)`; 15 is the model's count of tables), before it on exit 1, after it on exit 4 when that comparison found
   a difference, and none on exit 2 or 3. Its exit code:
   - 0: every table equal, the copy committed;
   - 1: a table differs, named (`DIFFERENT`); nothing committed, the new database empty;
   - 2: refused; nothing written;
   - 3: another failure before the commit (a database that did not answer, a lost connection); nothing committed;
   - 4: the copy is committed, or its commit's outcome is unknown, and its check after the commit failed or found a
     difference: do not switch to it; retire it.

   A commit whose answer was lost on the way back (the connection dropped as it finished) is retried; the retry finds
   the new database filled, compares it with the source, and exits 0 when every table is equal, 4 otherwise. Any code
   but 0 stops the run with the app untouched. The new database then exists, so retire it before moving again under
   the same name, or move to another name. When the cause persists:
   - 2 from the migration check, the app's database at an earlier migration than `main`'s: deploy `main` first, which
     migrates it, then move again;
   - 3 from a spent allowance (the app's database paused for the month): wait for the next calendar month;
   - 3 when the commit may have been under way as the connection failed: retire the new database regardless, since it
     may hold a copy the job could not check.
7. **The switch.** Only when every step before it succeeded, the copy among them. The template is previewed with the
   app's database set to the target; unless the preview creates nothing and deletes nothing (`what-if counts: 0 to
   create, 0 to delete`), the run stops with the app untouched. A pending change to an existing resource is applied
   here, not stopped ("Before you start"). Then the app is stopped, the deployment changes the app's connection
   setting, moves the allowance alert to the new database and writes a new version of the vault's demonstration value,
   as every deployment of the template does ("The vault's demonstration value"), and the app is started, so the smoke
   test meets only a process started after the switch. The setting is read back and must name the target (`switch: the app's connection setting
   names database <new database>`). A failed deployment starts the app again, on its old database, and stops the run.
   While the app is stopped, the service answers nothing: for the switch's deployment and the start, a few minutes,
   not measured (the first deploy's whole infrastructure step took 3 minutes 13 seconds, "What a deploy runs"),
   and then the first request's cold start ("The cold start").
8. **The smoke test,** the deploy's script (step 9 of "What a deploy runs"), on the new database: `/health` answers 200
   within ten minutes of the start, a missing path answers 404 as a problem document, `/t/tenant-a/customers` answers
   200 with a JSON array (`smoke: /t/tenant-a/customers answered 200 with 1 customer(s), the app on database <new
   database>`), and the walk of the seeded chain answers as on a deploy. Its last line is the deploy's, with `smoke: `
   before it and `, the app on database <new database>` in place of its final period. A failure leaves the app on the
   new database: switch back (below).
9. **The firewall rule** is removed last, whatever happened before.

### The way back before retiring

The old database is untouched by a move. To put the app back on it:

```
gh workflow run db-move.yml --ref main -f action=switch -f target=<old database>
```

`switch` checks that the target exists, is on the free tier, is not the database the app uses, stands at the same last
migration as that database, and holds the tenants: at least one row in its `Tenants` table. It then makes the app's
database user if absent, and runs the same preview, stop, switch, start, read-back and smoke test as `move`, the app
stopped for as long. Rows written to the new database after the move do not go back with it; the API has no write
route, so there are none.

Switch back before the next deploy: a deploy migrates only the database the app uses, so after a deploy that adds a
migration, the old database stands at an earlier one and `switch` refuses it. After switching back, retire the new
database, which the app no longer uses, to free its place among the ten free databases.

### Retiring the old database

```
gh workflow run db-move.yml --ref main -f action=retire -f target=<old database>
```

It deletes the database and every row in it. The guard reads the app's connection setting at that moment and refuses,
deleting nothing, when it names the target, names no database of the expected form, or cannot be read; a target that
does not exist is refused too. A database of any tier can be retired, one restored from a backup among them.

**The way back after retiring** is a restore from the deleted database's backups, by the owner, signed in to Azure:

```
az sql db list-deleted --resource-group rg-ppa --server sql-ppa-<suffix> --query "[].{name: databaseName, deleted: deletionDate}" -o table
az sql db restore --resource-group rg-ppa --server sql-ppa-<suffix> --name <old database> --deleted-time "<its deletion time>" --dest-name <restored database>
```

Its limits, from Microsoft's pages read 2026-12-16:

- **Within the backup retention only:** a deleted database keeps its backups for its own retention, which cannot be
  changed once it is deleted, and a free-tier database's point-in-time retention is seven days, so the deletion's own
  point in time can be restored until seven days after the deletion, and not later. Its backups are
  locally redundant: no geo-restore, and no long-term retention
  ([free tier FAQ](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-tier-faq);
  [automated backups](https://learn.microsoft.com/en-us/azure/azure-sql/database/automated-backups-overview)).
- **On the same server only,** as a new database under a new name; deleting the server deletes every backup with it
  ([restore from a backup](https://learn.microsoft.com/en-us/azure/azure-sql/database/recovery-using-backups)). A
  deleted database can take several minutes to appear in the list.
- **Never on the free tier:** "You can't restore or convert an existing database to the free tier", and `az sql db
  restore` has no option for it ([free tier](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-tier);
  [az sql db restore](https://learn.microsoft.com/en-us/cli/azure/sql/db#az-sql-db-restore)). The restored database
  is "charged at normal rates, based on its service tier and compute size". It is for reading its data back, not a
  target for the app: `switch` and `move` refuse a database that is not on the free tier, and a deploy leaves it out
  of the template's list and as it is. Retire it once its data is no longer needed.
- **Its tier and size:** Microsoft's pages do not say which tier and size a deleted free database is restored at when
  the command names none. Read them as soon as the restore ends, since the database bills from then:

  ```
  az sql db show --resource-group rg-ppa --server sql-ppa-<suffix> --name <restored database> --query "{sku: sku.name, maxSizeBytes: maxSizeBytes, useFreeLimit: useFreeLimit, autoPauseDelay: autoPauseDelay}" -o table
  ```

**The cheaper way back** needs no backup: the data is synthetic, and the seed job gives a fresh database the whole
chain, the reference data and each tenant's invoices, runs and correction, the same every time. A `move` cannot give
it, since it copies the app's database rather than seeding a new one; it is a deploy of a new database plus the seed,
in two steps. The owner points the app's connection setting at a new name (the app then fails its data routes until
the deploy ends), then dispatches a deploy, which creates that database on the free tier, applies the migrations,
makes the app's user and runs the seed job; its smoke test then walks the chain on it (step 9 of "What a deploy
runs"):

```
az webapp config appsettings set --resource-group rg-ppa --name app-ppa-<suffix> --settings "ConnectionStrings__Settlement=Server=tcp:sql-ppa-<suffix>.database.windows.net,1433;Database=<new database>;Authentication=Active Directory Managed Identity;Encrypt=True" -o none
gh workflow run deploy.yml --ref main
```

The `-o none` keeps the command from printing the app's settings, the telemetry connection string among them. The
database the app used before stays, for `retire`.

A seed that fails part way (`seed: <tenant> <step> failed: ...; the steps before it are written`, and the deploy
fails) leaves a database that holds a tenant without its whole chain, and the seed writes nothing on a database that
holds a tenant, so a second deploy does not finish it. Never run the deploy again on that database: the seed would
write nothing, and the smoke test's walk, which reads `tenant-a` only, could pass while `tenant-b`'s chain is
incomplete. Every push to `main` deploys, so point the app's setting at another fresh name before the next push to
`main`, and merge nothing to `main` until then. Then start again on that database: the same two steps. Once the
app's setting names the new one, the half-seeded database is deleted with `retire`.

### What a move costs

A move costs nothing while both databases are on the free tier. The free offer allows ten free databases in a
subscription, and a move holds two until the old one is retired; a deleted free database's place takes up to an hour
to free ([free tier FAQ](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-tier-faq), read 2026-12-16).
Each free database has its own monthly allowance, and the copy, the migrations and the smoke test spend seconds of the
new one's. A retired database's backups count against its own free 32 GB of backup storage, which a database this
small stays far below; that it is not billed after the deletion is inferred, not measured on a bill. A restore is
billed: from the Azure Retail Prices API (region `japanwest`, USD, read 2026-12-16), a General Purpose serverless
database's compute is 0.64698 a vCore-hour while it runs and its storage 0.1518 a GB-month, and a Basic database 0.1819
a day. The subscription's 1 USD budget e-mails the owner at 80% and at 100% of it ("What the owner set up once"), so a
charge under 0.80 USD in a month sends no e-mail.

## The first deploy's measurements

Three questions are answered here: whether F1's daily CPU quota holds the app's start and its traffic, how long the
app takes to start after idle, and whether the free database accepts Microsoft Entra sign-in only. Each was read on
2026-12-16, the day of the first deploy, and a data route's answer while the database wakes on 2026-12-17 and
2026-12-19 too, with the command given, by an Azure CLI signed in with read access to `rg-ppa`, from bash. The
shell variables the commands use, read from the group, so they name a copy's own app and server too (here
`app-ppa-4l2dy2vkzm4ok` and the live URL above):

```sh
app=$(az webapp list --resource-group rg-ppa --query "[0].name" -o tsv)
host=https://$(az webapp list --resource-group rg-ppa --query "[0].defaultHostName" -o tsv)
sql=$(az sql server list --resource-group rg-ppa --query "[0].name" -o tsv)
```

Times are UTC. A metric's minute stamp comes one to two minutes after the request it counts, as measured on this
app's own requests: the `/health` sent at 12:01:00 is counted in the minute stamped 12:02, and the first deploy's
smoke test, three requests from 11:36:10 to 11:36:39, in the minute stamped 11:37.

### F1's daily CPU quota

**Holds, with a wide margin.** F1 gives an app 60 CPU-minutes, 3,600 CPU-seconds, a day. On its first day, read at
12:46, the app had used 8.454 CPU-seconds, 0.23% of the quota: the container's start, the deploy's smoke test, the
requests before 12:45 and the first database wake-up. With the minute stamps' lag, that reading holds nothing of the
second wake-up, whose request was sent at 12:46:06. Idle, the app uses about 0.02 CPU-seconds a minute, about 1.2
CPU-seconds an hour: 0.367 in the 19 idle minutes from 12:26. The app's `CpuTime` metric, in CPU-seconds, per day,
per hour, and over that idle spell:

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
| The hour stamped 11:00: the start, the smoke test, the first requests | 6.672 |
| The hour stamped 12:00, so far: the readings below before 12:45 and the idle spells between them | 1.782 |
| 12:26 to 12:45, no request | 0.367 |

The container's start and the smoke test (11:36:10 to 11:36:39), with the first checks after them, are counted in
the two minutes stamped 11:38 and 11:39, 5.868 CPU-seconds, the first minutes with any `CpuTime` at all. The site's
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

An earlier reading, at 12:01:00 after about 19 idle minutes, took 2.28 s.

**The container's start on the first deploy.** The infrastructure step created the app on the new image (11:32:09
to 11:35:22), yet the app used no CPU until the minutes stamped 11:38, so no container ran while the app was created.
Then the deploy set the app's image (11:35:58 to 11:36:08; on the first deploy, the image it already named), and the
smoke test's first `/health` was sent at 11:36:10.9 and answered 200 from the new image at 11:36:33.1. That 22.2
seconds is the wait the first `/health` saw. Which of the two, the image setting or the request, started the
container, and so the start's whole length, the run log does not show: not measured. The times are the step times
and the line timestamps of the run's log (`gh run view 49784031961 --log`; a copy finds its own run's id with
`gh run list --workflow deploy.yml --branch main`); the answer's line names the attempt, the first.

**The database.** The free database pauses when idle, and the first data request afterwards resumes it; `/health`
does not (after the one at 12:22:00 the database still read `Paused` at 12:22:16). Its `autoPauseDelay` reads 60
minutes, but the pauses came sooner: the first at 12:02:03, about 20 minutes after the last request before it
(stamped 11:42, so sent by 11:41), and the second from 12:45:10 to 12:45:40, about 22 minutes after the data request
of 12:23:40. Microsoft's page for the free tier states that free databases "automatically pause after 15 minutes of
inactivity", a delay that "is fixed and can't be changed"
([the free SQL database](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-offer)); why the property
reads 60 is not documented there.

This idle pause ends at the next data request. The other pause, when the month's free allowance runs out, lasts until
"the allowance resets at the start of the next calendar month" (the same page, which names no time zone for it), and
no request ends it. What a data route answers in that pause, and what a deploy meets then, are not measured.

**What a visit sends.** A visit, here one browser tab's session, that opens on Home, Features, How it works or About
sends one read of `/t/tenant-a/customers`, once its tab is visible, so the database is waking before the reader opens
the demo. Only a 503 has it sent again, each time 30 seconds after the 503 before it, at most seven for one page load
(`src/PpaSettlement.Web/src/shell/wake.ts`); a reload before it is over starts it again. A visit that opens on one of
the demo's screens does not send it: that screen's own read wakes the database.

**What a wake costs, an estimate, not a measurement:** the month's free allowance covers **about 120 separate wakes a
month, roughly four a day**, at best. The inputs:

- **The rate.** Serverless compute is billed each second as "maximum (minimum vCores, vCores used, minimum memory GB
  \* 1/3, memory GB used \* 1/3)"
  ([billing](https://learn.microsoft.com/en-us/azure/azure-sql/database/serverless-tier-billing)). For two vCores at
  most, this database's size, the minimums are 0.5 vCores and 2.05 GB
  ([resource limits](https://learn.microsoft.com/en-us/azure/azure-sql/database/resource-limits-vcore-single-databases)).
  `infra/modules/sql.bicep` sets no minimum, and 0.5 vCores is Microsoft's documented default
  ([serverless overview](https://learn.microsoft.com/en-us/azure/azure-sql/database/serverless-tier-overview)), not a
  value read from this database. All three pages were updated 2026-10-19 and read 2026-12-23. Awake and idle, then, it
  bills the larger of 0.5 and 2.05 / 3 = 0.683: about 0.683 vCore-seconds a second.
- **The time.** About 20 idle minutes before the pause, as measured above: 1,200 seconds.
- **One wake:** 0.683 × 1,200 = about 820 vCore-seconds.
- **The month:** 100,000 / 820 = about 122.

It is a best case: it counts neither the resume, nor the minutes a reader spends in the demo, nor any second that uses
more than the minimum, nor the deploys, which wake the database too. Visits less than about 20 minutes apart share one
wake, which lasts until 20 minutes after the last of them.

The first data request while the database is paused starts the resume. That took one minute the first time it was
measured (12:22:40 to 12:23:40) and 30 seconds the second (12:46:36 to 12:47:06), both on 2026-12-16. A data route
waits for the database for at most 20 seconds, then answers **503**, and the same request sent once the database is
online answers 200. The database's status, its pauses and resumes, and a data route's answer are read with the commands
below. They name the first deploy's database, `sqldb-ppa`; after a move, name the app's current one.

```sh
az sql db show --resource-group rg-ppa --server "$sql" --name sqldb-ppa \
  --query "{status:status, autoPauseDelay:autoPauseDelay}" -o json
az monitor activity-log list --resource-group rg-ppa --start-time 2026-12-16T11:30:00Z \
  --query "[?contains(operationName.value, 'databases/pause') || contains(operationName.value, 'databases/resume')].{time:eventTimestamp, operation:operationName.value, status:status.value}" -o table
curl -s -w "\n%{http_code} %{time_total}\n" "$host/t/tenant-a/customers"
```

| At | Database before | `/t/tenant-a/customers` |
|---|---|---|
| 2026-12-16 12:23:40 | Online | 200 in 2.45 s, one customer |
| 2026-12-16 12:47:21 | Online | 200 in 3.37 s |
| 2026-12-17 14:27:02 | Paused (14:27:01) | 503 in 22.97 s, `Retry-After: 30` |
| 2026-12-17 14:28:25 | not read | 200 in 2.51 s |
| 2026-12-19 22:36:18 | Paused (22:36:18) | 503 in 21.04 s, `Retry-After: 30` |
| 2026-12-19 22:37:09 | not read | 200 in 2.14 s |

The times are `curl`'s `time_total`: the whole request as the client saw it, the network included. The connect was
capped at 8 seconds (below) only from the readings of 2026-12-19 on. The database was `sqldb-ppa` on 2026-12-16,
`sqldb-ppa-2` on 2026-12-17 and `sqldb-ppa-3` on 2026-12-19. On the last two dates its status was read (every 3
minutes on 2026-12-17) until it showed `Paused`, with no data request sent before that on 2026-12-17; then a data
request was sent, and once more after the `Retry-After` wait. The 503's body is
`application/problem+json`, titled "The database is unavailable", in the words of `SPEC.md` rule R4: the database is
waking up, which takes about a minute, and if its free monthly allowance is spent it stays paused until the start of
the next calendar month. How many tries the retries made within the budget is not measured, only the answer and its
time.

`SPEC.md` rule R4 sets the answer while the database wakes. One budget of 20 seconds covers the whole request. Within
it, the route's own database operations are retried on the error a paused database returns while it resumes (error
40613), and on a connect its cap ended. Each try's connect is cut to the time left or to the cap, whichever is less,
and its command to the time left. When the budget is spent, the route answers the 503.

- **The cap on a connect** is 8 seconds for the API, whatever the connection setting holds. A waking database can hold
  a connect without answering it, as can a half-open gateway path, and SqlClient's default timeout of 15 seconds
  would leave little of the budget for a fresh attempt. EF Core's retrying strategy does not retry that
  timeout (error -2), since a command that timed out may have completed. A connect the cap ends before the connection
  opens is retried here all the same, since nothing ran on it; a -2 on an open connection, a command's, is not.
- **The sign-in token** fetch inside a connect has its own timer of the cap, started when the fetch starts, so a
  connect whose fetch starts late can run past the cap, up to about twice it; the budget's cut still ends the request
  at 20 seconds with the 503.
- **The pool** makes one connect at a time, so an open queued behind held connects waits up to the cap for each one
  ahead of it (8, 16, 24 and 32 seconds for four opens on one pool, measured against a server that never answers); the
  budget's cut still ends each request at 20 seconds with the 503.
- **The tenants** are loaded before the tenant resolver runs, since the resolver takes a failed read for no tenant,
  which would answer 404. That load is the process's, not a request's: one at a time, shared by the requests that
  arrive while it runs, under the retry budget of its own rather than any request's. A request waits for it only until
  its own deadline, then answers the same 503; if the load failed on its own budget before that deadline, the request
  starts the next one. A load that fails, or that finds no tenant (the app can start on a first deployment before the
  seed job has run), is not kept; once one finds the tenants they are answered from memory for the process's life.
- **SqlClient's own retry** of a failed connect is off (`ConnectRetryCount=0`): for a serverless endpoint it defaults
  to 5 tries 10 seconds apart, which alone outlasts the budget.

The same strategy serves the seed job and the database move's copy job, under the seed job's policy of about 2
minutes, enough to wait the resume out, each connect capped at 15 seconds, SqlClient's default, so that about five
fresh connects fit in it. The numbers and their reasons are in
`src/PpaSettlement.Data/Resilience/DatabaseResilience.cs`.

### Entra-only sign-in on the free database

**Accepted.** The SQL server allows Microsoft Entra sign-in only, its free-tier database runs on it, and the data
route, which reads the database as the web app's managed identity, answers 200 (12:23:40 and 12:47:21 above).
The second command names the first deploy's database; after a move, name the app's current one.

```sh
az sql server ad-only-auth get --resource-group rg-ppa --name "$sql" --query azureAdOnlyAuthentication
az sql db show --resource-group rg-ppa --server "$sql" --name sqldb-ppa \
  --query "{sku:currentSku.name, useFreeLimit:useFreeLimit, freeLimitExhaustionBehavior:freeLimitExhaustionBehavior}" -o json
```

Read at 12:46: `true`; the database `GP_S_Gen5_2` with `useFreeLimit` `true` and `freeLimitExhaustionBehavior`
`AutoPause`.
