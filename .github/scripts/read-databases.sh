#!/usr/bin/env bash
# What the deployment and the database move start from: the SQL server sql-ppa-* and the web app app-ppa-* in the
# resource group (none or one of each; more fails), the server's databases, and the one the app's connection setting
# names. deploy.yml and db-move.yml run it before each preview, so the template keeps every database and the app on
# its own.
#
# From the environment: RESOURCE_GROUP; DEFAULT_DATABASE, the database named when no server or app exists yet (the
# first deployment). Written to GITHUB_OUTPUT: server, app-name (each empty when none exists), databases (the names,
# comma-separated) and app-database.
set -eo pipefail
here="$(dirname "$0")"

# Read first, so a failure of the Azure CLI fails the step rather than reading as no server.
list="$(az sql server list --resource-group "$RESOURCE_GROUP" --query "[?starts_with(name, 'sql-ppa-')].name" -o tsv)"
servers=()
if [ -n "$list" ]; then
  mapfile -t servers <<< "$list"
fi
list="$(az webapp list --resource-group "$RESOURCE_GROUP" --query "[?starts_with(name, 'app-ppa-')].name" -o tsv)"
apps=()
if [ -n "$list" ]; then
  mapfile -t apps <<< "$list"
fi
if [ "${#servers[@]}" -gt 1 ] || [ "${#apps[@]}" -gt 1 ]; then
  echo "::error::The resource group holds ${#servers[@]} SQL servers named sql-ppa-* and ${#apps[@]} web apps named app-ppa-*; the template makes one of each."
  exit 1
fi
server="${servers[0]:-}"
app="${apps[0]:-}"

databases=()
if [ -n "$server" ]; then
  list="$(az sql db list --resource-group "$RESOURCE_GROUP" --server "$server" --query "[?name != 'master'].name" -o tsv)"
  if [ -n "$list" ]; then
    mapfile -t databases <<< "$list"
  fi
fi
app_database="${DEFAULT_DATABASE:-}"
if [ -n "$app" ]; then
  app_database="$(APP_NAME="$app" bash "$here/app-database.sh")"
fi
if [ "${#databases[@]}" -eq 0 ] && [ -n "$app_database" ]; then
  databases=("$app_database")
fi
for database in "${databases[@]}"; do
  if [[ ! "$database" =~ ^[A-Za-z0-9][A-Za-z0-9_-]{0,127}$ ]]; then
    echo "::error::A database name read from Azure is not of the expected form: $database"
    exit 1
  fi
done
joined="$(IFS=,; echo "${databases[*]}")"
echo "The server's databases: $joined. The app uses $app_database."
{
  echo "server=$server"
  echo "app-name=$app"
  echo "databases=$joined"
  echo "app-database=$app_database"
} >> "$GITHUB_OUTPUT"
