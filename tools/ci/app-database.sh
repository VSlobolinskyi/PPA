#!/usr/bin/env bash
# Prints the name of the database the web app's connection setting names, and nothing else: the setting, which names
# the server too, is never printed. deploy.yml and db-move.yml run it.
#
# From the environment: RESOURCE_GROUP and APP_NAME; DEFAULT_DATABASE, printed when the app has no connection setting
# (without it, a missing setting fails). It fails, printing no name, when the name is not of the form
# database-name-rule.sh gives.
set -eo pipefail
here="$(dirname "$0")"
# shellcheck source=database-name-rule.sh
. "$here/database-name-rule.sh"

setting="$(az webapp config appsettings list --resource-group "$RESOURCE_GROUP" --name "$APP_NAME" \
  --query "[?name=='ConnectionStrings__Settlement'].value | [0]" -o tsv)"
if [ -z "$setting" ] && [ -n "${DEFAULT_DATABASE:-}" ]; then
  database="$DEFAULT_DATABASE"
else
  database="$(printf '%s' "$setting" | python3 "$here/connection_database.py")"
fi
if ! valid_database_name "$database"; then
  echo "::error::The app's connection setting names no database of the expected form: '$database'" >&2
  exit 1
fi
echo "$database"
