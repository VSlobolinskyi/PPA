#!/usr/bin/env bash
# What the deployment and the database move start from: the SQL server sql-ppa-* and the web app app-ppa-* in the
# resource group (none or one of each; more fails), the server's free-tier databases, and the one the app's connection
# setting names. deploy.yml and db-move.yml run it before each preview, so the template keeps every free-tier database
# and the app on its own.
#
# From the environment: RESOURCE_GROUP; DEFAULT_DATABASE, the database named when no server or app exists yet (the
# first deployment). Written to GITHUB_OUTPUT: server, app-name (each empty when none exists), databases (the names,
# comma-separated) and app-database.
#
# With --list, it prints the server's free-tier databases, comma-separated, and nothing else, and writes no output:
# db-move.yml's switch reads them so.
set -eo pipefail
here="$(dirname "$0")"
# shellcheck source=database-name-rule.sh
. "$here/database-name-rule.sh"
mode="${1:-}"
if [ -n "$mode" ] && [ "$mode" != "--list" ]; then
  echo "usage: read-databases.sh [--list]" >&2
  exit 2
fi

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

# The free-tier databases only: the template declares each listed one on the free tier, which a database of another
# tier (one restored from a backup is never free) would refuse. Any other database is left as it is: the deployment
# is incremental, so a database the template does not declare stays.
listed=()
if [ -n "$server" ]; then
  list="$(az sql db list --resource-group "$RESOURCE_GROUP" --server "$server" \
    --query "[?name != 'master' && useFreeLimit].name" -o tsv)"
  if [ -n "$list" ]; then
    mapfile -t listed <<< "$list"
  fi
fi
databases=()
for database in "${listed[@]}"; do
  if valid_database_name "$database"; then
    databases+=("$database")
  else
    echo "::notice::The database '$database' is left out of the template's list: its name is not of the expected form. The deployment leaves it as it is." >&2
  fi
done
if [ "$mode" = "--list" ]; then
  (IFS=,; echo "${databases[*]}")
  exit 0
fi
app_database="${DEFAULT_DATABASE:-}"
if [ -n "$app" ]; then
  app_database="$(APP_NAME="$app" bash "$here/app-database.sh")"
fi
if [ "${#databases[@]}" -eq 0 ] && [ -n "$app_database" ]; then
  databases=("$app_database")
fi
joined="$(IFS=,; echo "${databases[*]}")"
echo "The server's free-tier databases: $joined. The app uses $app_database."
{
  echo "server=$server"
  echo "app-name=$app"
  echo "databases=$joined"
  echo "app-database=$app_database"
} >> "$GITHUB_OUTPUT"
