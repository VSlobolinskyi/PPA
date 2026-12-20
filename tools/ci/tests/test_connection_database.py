"""Tests of connection_database.py, run by CI with python3 -m unittest discover -s tools/ci/tests -t tools/ci."""

import unittest

from connection_database import database_name


class DatabaseNameTests(unittest.TestCase):
    def test_the_apps_setting_names_its_database(self):
        setting = ("Server=tcp:sql-ppa-x.database.windows.net,1433;Database=sqldb-ppa;"
                   "Authentication=Active Directory Managed Identity;Encrypt=True")
        self.assertEqual(database_name(setting), "sqldb-ppa")

    def test_keywords_are_read_without_regard_to_case_or_spaces(self):
        self.assertEqual(database_name("server=x; DATABASE = sqldb-ppa-2 ;encrypt=true"), "sqldb-ppa-2")

    def test_initial_catalog_names_it_too(self):
        self.assertEqual(database_name("Data Source=x;Initial Catalog=sqldb-ppa"), "sqldb-ppa")

    def test_both_keywords_name_none(self):
        self.assertEqual(database_name("Server=x;Database=sqldb-ppa;Initial Catalog=sqldb-other"), "")
        self.assertEqual(database_name("Server=x;Initial Catalog=sqldb-ppa;database=sqldb-ppa"), "")

    def test_a_string_without_a_database_names_none(self):
        self.assertEqual(database_name("Server=tcp:x,1433;Encrypt=True"), "")
        self.assertEqual(database_name(""), "")


if __name__ == "__main__":
    unittest.main()
