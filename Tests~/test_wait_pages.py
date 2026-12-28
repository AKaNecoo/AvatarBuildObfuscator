import subprocess
import unittest
from pathlib import Path
from unittest.mock import Mock

from Tools.wait_pages import wait_for_upload


class PagesAttemptTests(unittest.TestCase):
    upload = dict(name="github-pages-20-2", id=81, expired=False)

    def wait(self, fetch):
        wait_for_upload(self.upload["name"], "81", fetch, lambda _: None)

    def test_retries_only_for_visibility_or_transient_errors(self):
        old = dict(self.upload, name="github-pages-20-1", id=80)
        fetch = Mock(side_effect=[subprocess.TimeoutExpired("gh", 15), [], [old], [old, self.upload]])
        self.wait(fetch)
        self.assertEqual(fetch.call_count, 4)

    def test_refuses_duplicate_wrong_or_expired_upload(self):
        for items in ([self.upload] * 2, [dict(self.upload, id=80)], [dict(self.upload, expired=True)]):
            with self.subTest(items=items), self.assertRaises(RuntimeError):
                self.wait(lambda: items)

    def test_missing_upload_times_out(self):
        fetch = Mock(return_value=[])
        with self.assertRaises(TimeoutError):
            self.wait(fetch)
        self.assertLessEqual(fetch.call_count, 10)

    def test_requires_upload_id(self):
        with self.assertRaises(ValueError):
            wait_for_upload("pages", "", lambda: [self.upload])

    def test_workflow_scopes_both_actions_to_the_same_attempt(self):
        workflow = (Path(__file__).resolve().parents[1] / ".github/workflows/package-ci.yml").read_text("utf8")
        pages = workflow.split("  publish-vpm:", 1)[1]
        self.assertIn("PAGES_ARTIFACT: github-pages-${{ github.run_id }}-${{ github.run_attempt }}", pages)
        self.assertIn("actions: read", pages)
        self.assertIn("steps.upload.outputs.artifact_id", pages)
        self.assertLess(pages.index(" name: ${{ env.PAGES_ARTIFACT }}"), pages.index("python Tools/wait_pages.py"))
        self.assertLess(pages.index("python Tools/wait_pages.py"), pages.index("artifact_name: ${{ env.PAGES_ARTIFACT }}"))
