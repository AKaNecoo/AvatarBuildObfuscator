"""Wait for this attempt's upload before deploying the public VPM index."""
import json
import os
import subprocess
import time


def wait_for_upload(name, expected_id, fetch, sleep=time.sleep):
    if not name or not expected_id.isdecimal() or int(expected_id) <= 0:
        raise ValueError("Missing Pages upload name or ID")
    for delay in (1, 2, 4, 8, 12, 15, 0):
        try:
            matches = [a for a in fetch() if a["name"] == name]
        except (subprocess.CalledProcessError, subprocess.TimeoutExpired):
            if not delay:
                raise
        else:
            if matches:
                if len(matches) != 1 or matches[0]["id"] != int(expected_id) or matches[0]["expired"]:
                    raise RuntimeError(f"Ambiguous, unexpected or expired Pages artifact: {name}")
                return
        if delay:
            sleep(delay)
    raise TimeoutError(f"Pages artifact {name} did not become visible")


def current_uploads():
    endpoint = "repos/{GITHUB_REPOSITORY}/actions/runs/{GITHUB_RUN_ID}/artifacts".format(**os.environ)
    response = subprocess.check_output(
        ["gh", "api", "--method", "GET", endpoint, "-f", "name=" + os.environ["PAGES_ARTIFACT"]],
        timeout=15)
    return json.loads(response)["artifacts"]


if __name__ == "__main__":
    wait_for_upload(os.environ["PAGES_ARTIFACT"], os.environ["PAGES_ARTIFACT_ID"], current_uploads)
