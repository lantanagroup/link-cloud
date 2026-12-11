"""Services may share one App Configuration label.

Link.UI and Automation.UI both select "Link Automation UI". The schema check used to
reject that, and the tagger kept only the last service in serviceMeta. Both have to
keep working when two services load the same labeled rows.

Run with:
    python -m unittest discover Scripts/AzureAppConfig/tests
"""

import os
import sys
import tempfile
import textwrap
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

import apply_appconfig_tags as tags  # noqa: E402
import config_findings as findings_mod  # noqa: E402
import validate_app_config_schema as schema  # noqa: E402


class SharedLabel(unittest.TestCase):
    def test_label_owners_keeps_every_service_on_a_shared_label(self):
        catalog = textwrap.dedent("""
            serviceMeta:
              AutomationUI: { label: "Link Automation UI", runtime: "dotnet" }
              LinkUI: { label: "Link Automation UI", runtime: "dotnet" }
              Account: { label: "Account", runtime: "dotnet" }
            """)
        with tempfile.NamedTemporaryFile("w", suffix=".yaml", delete=False, encoding="utf-8") as handle:
            handle.write(catalog)
            path = handle.name
        try:
            owners = tags.label_owners(path)
        finally:
            os.remove(path)

        self.assertEqual({"AutomationUI", "LinkUI"}, owners["Link Automation UI"])
        self.assertEqual({"Account"}, owners["Account"])

    def test_shared_label_row_is_tagged_for_both_readers_only(self):
        owners = {
            "Link Automation UI": {"AutomationUI", "LinkUI"},
            "Account": {"Account"},
        }
        inventory = [{
            "key": "Automation:TestRail:Enabled",
            "runtime": "dotnet",
            "consumers": ["AutomationUI", "LinkUI", "Account"],
        }]

        def row(label):
            return {"key": "Automation:TestRail:Enabled", "label": label}

        self.assertEqual(
            {"AutomationUI", "LinkUI"},
            tags.consumers_for_row(row("Link Automation UI"), inventory, owners))
        self.assertEqual(
            {"AutomationUI", "LinkUI", "Account"},
            tags.consumers_for_row(row(None), inventory, owners))
        self.assertEqual(
            {"Account"},
            tags.consumers_for_row(row("Account"), inventory, owners))
        self.assertEqual(set(), tags.consumers_for_row(row("Nobody"), inventory, owners))

    def test_shared_label_excludes_a_service_that_does_not_consume_the_key(self):
        owners = {"Link Automation UI": {"AutomationUI", "LinkUI"}}
        inventory = [{
            "key": "DataProtection:ApplicationName",
            "runtime": "dotnet",
            "consumers": ["AutomationUI"],
        }]
        row = {"key": "DataProtection:ApplicationName", "label": "Link Automation UI"}

        tagged = tags.consumers_for_row(row, inventory, owners)

        self.assertEqual({"AutomationUI"}, tagged)
        self.assertNotIn("LinkUI", tagged)

    def test_schema_allows_a_shared_label_and_still_rejects_a_colon(self):
        shared = {
            "serviceMeta": {
                "AutomationUI": {"label": "Link Automation UI", "runtime": "dotnet"},
                "LinkUI": {"label": "Link Automation UI", "runtime": "dotnet"},
            }
        }
        errors = [f for f in schema.check_service_meta(shared, {}) if f.severity == "ERROR"]
        self.assertEqual([], errors)

        colon = {
            "serviceMeta": {
                "Account": {"label": "Account:Production", "runtime": "dotnet"},
            }
        }
        findings = schema.check_service_meta(colon, {})
        self.assertTrue(any(f.severity == "ERROR" and ":" in f.message for f in findings))

    def test_catalog_shares_the_link_automation_ui_label(self):
        catalog = findings_mod.load_yaml_file("app-config.yaml")
        meta = catalog["serviceMeta"]
        self.assertEqual("Link Automation UI", meta["AutomationUI"]["label"])
        self.assertEqual(meta["AutomationUI"]["label"], meta["LinkUI"]["label"])
        errors = [f for f in schema.validate("app-config.yaml") if f.severity == "ERROR"]
        self.assertEqual([], [f.format() for f in errors])
