"""Prints the database a SQL Server connection string names: its Database, or its Initial Catalog, or nothing.

The connection string is read from standard input, so it never stands on a command line. deploy.yml and db-move.yml
read the web app's connection setting through app-database.sh, which calls this.
"""

import sys


def database_name(connection: str) -> str:
    """
    The value of the connection string's Database or Initial Catalog keyword, or "" when it has neither, or both: two
    names for one setting leave which one SqlClient takes in doubt, so the callers' guard refuses.
    """
    parts = [part.split("=", 1) for part in connection.split(";") if "=" in part]
    keywords = {key.strip().lower(): value.strip() for key, value in parts}
    if "database" in keywords and "initial catalog" in keywords:
        return ""
    return keywords.get("database") or keywords.get("initial catalog") or ""


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", errors="backslashreplace")
    print(database_name(sys.stdin.read().strip()))
