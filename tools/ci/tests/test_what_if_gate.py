"""Tests of what_if_gate.py, run by CI with python3 -m unittest discover -s tools/ci/tests -t tools/ci."""

import unittest

from what_if_gate import gate

SERVER = "/subscriptions/s/resourceGroups/rg-ppa/providers/Microsoft.Sql/servers/sql-ppa-x"
SITE = "/subscriptions/s/resourceGroups/rg-ppa/providers/Microsoft.Web/sites/app-ppa-x"


def database(kind, name, sku="GP_S_Gen5", free=True, behavior="AutoPause"):
    change = {"changeType": kind, "resourceId": f"{SERVER}/databases/{name}"}
    if kind == "Create":
        change["after"] = {"sku": {"name": sku},
                           "properties": {"useFreeLimit": free, "freeLimitExhaustionBehavior": behavior}}
    return change


def preview(*changes):
    return {"status": "Succeeded", "changes": list(changes)}


class CreateTests(unittest.TestCase):
    def test_one_free_database_created_passes(self):
        lines, passed = gate(preview(database("Create", "sqldb-ppa-2"), database("NoChange", "sqldb-ppa"),
                                     {"changeType": "Modify", "resourceId": SITE}), "sqldb-ppa-2")
        self.assertTrue(passed)
        self.assertIn("what-if counts: 1 to create, 0 to delete", lines)
        self.assertIn("what-if: Create Microsoft.Sql/servers/databases sql-ppa-x/sqldb-ppa-2", lines)
        self.assertIn("what-if: the new database sqldb-ppa-2: sku GP_S_Gen5, useFreeLimit true, "
                      "freeLimitExhaustionBehavior AutoPause", lines)
        self.assertFalse(any("/subscriptions/" in line for line in lines))

    def test_a_delete_fails(self):
        _, passed = gate(preview(database("Create", "sqldb-ppa-2"), database("Delete", "sqldb-old")), "sqldb-ppa-2")
        self.assertFalse(passed)

    def test_a_second_create_fails(self):
        _, passed = gate(preview(database("Create", "sqldb-ppa-2"), database("Create", "sqldb-other")), "sqldb-ppa-2")
        self.assertFalse(passed)

    def test_another_database_created_fails(self):
        _, passed = gate(preview(database("Create", "sqldb-other")), "sqldb-ppa-2")
        self.assertFalse(passed)

    def test_overage_billed_fails(self):
        _, passed = gate(preview(database("Create", "sqldb-ppa-2", behavior="BillOverUsage")), "sqldb-ppa-2")
        self.assertFalse(passed)


class SwitchTests(unittest.TestCase):
    def test_changes_without_create_or_delete_pass(self):
        lines, passed = gate(preview(database("NoChange", "sqldb-ppa"), {"changeType": "Modify", "resourceId": SITE}),
                             None)
        self.assertTrue(passed)
        self.assertIn("what-if counts: 0 to create, 0 to delete", lines)

    def test_a_create_fails(self):
        _, passed = gate(preview(database("Create", "sqldb-ppa-3")), None)
        self.assertFalse(passed)

    def test_a_delete_fails(self):
        _, passed = gate(preview(database("Delete", "sqldb-ppa")), None)
        self.assertFalse(passed)


class FailedPreviewTests(unittest.TestCase):
    """A failed, partial or missing result refuses in both modes, though it lists no create and no delete."""

    def check_both_modes_refuse(self, result):
        for create in ("sqldb-ppa-2", None):
            lines, passed = gate(result, create)
            self.assertFalse(passed, f"{result!r} passed with create={create!r}")
            self.assertTrue(lines[-1].startswith("::error::"))

    def test_a_failed_status_refuses(self):
        self.check_both_modes_refuse({"status": "Failed", "changes": [], "error": {"code": "InvalidTemplate"}})

    def test_no_status_refuses(self):
        self.check_both_modes_refuse({"changes": []})

    def test_no_changes_refuses(self):
        self.check_both_modes_refuse({"status": "Succeeded"})
        self.check_both_modes_refuse({"status": "Succeeded", "changes": None})

    def test_changes_not_a_list_refuses(self):
        self.check_both_modes_refuse({"status": "Succeeded", "changes": {"changeType": "Create"}})

    def test_an_empty_result_refuses(self):
        self.check_both_modes_refuse({})


if __name__ == "__main__":
    unittest.main()
