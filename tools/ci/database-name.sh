# The rule for a database's name, in one place, sourced by app-database.sh, read-databases.sh and db-move.yml's check of
# its input: letters, digits, '-' and '_', starting with a letter or a digit, at most 128 characters, and not master,
# the server's own system database, which is never a database of the service.

# Exits 0 when $1 is a database's name of that form.
valid_database_name() {
  [[ "$1" =~ ^[A-Za-z0-9][A-Za-z0-9_-]{0,127}$ ]] && [ "${1,,}" != "master" ]
}
