#!/usr/bin/env python3
"""Show on each issue how far its fix has come. A pull request names its issues with "Closes #12".

issues.py merged BEFORE AFTER   label the issues of pull requests that were just merged into develop
issues.py beta VERSION          the checked out commit was published as this beta
issues.py release VERSION       the checked out commit was published as this release: close the issues
"""
import json
import re
import subprocess
import sys

from release import REPO, pulls, releases

MERGED, BETA = "in develop", "in beta"


def gh(*args):
    return subprocess.run(["gh", *args, "--repo", REPO], check=True, capture_output=True, text=True).stdout


def named_issues(text):
    # GitHub does not read keywords in comments and code either.
    text = re.sub(r"<!--.*?-->|```.*?```|`[^`\n]*`", "", text, flags=re.S)
    return {int(number) for number in re.findall(r"\b(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?):?\s+#(\d+)\b", text, re.I)}


def open_issues(*selection):
    """The number and labels of each open issue that the selected pull requests close."""
    numbers = set()
    for _, pull, _ in pulls(*selection):
        numbers |= named_issues(json.loads(gh("pr", "view", str(pull), "--json", "body"))["body"])
    for number in sorted(numbers):
        issue = json.loads(gh("issue", "view", str(number), "--json", "state,url,labels"))
        if issue["state"] == "OPEN" and "/issues/" in issue["url"]:
            yield str(number), {label["name"] for label in issue["labels"]}


def merged(before, after):
    for number, _ in open_issues(f"{before}..{after}"):
        gh("issue", "edit", number, "--add-label", MERGED, "--remove-label", BETA)
        print(f"#{number} is in develop")


def published(version, beta):
    link = f"[{version}]({REPO}/releases/tag/{version})"
    # Running again after a failure finds the tag of this very version.
    for number, labels in open_issues("HEAD", "--not", *(tag for tag in releases() if tag != version)):
        if not beta:
            gh("issue", "edit", number, "--remove-label", f"{MERGED},{BETA}")
            gh("issue", "close", number, "--reason", "completed", "--comment", f"Released in {link}.")
        elif MERGED in labels:
            gh("issue", "comment", number, "--body", f"Ready to try in the beta {link}.")
            gh("issue", "edit", number, "--add-label", BETA, "--remove-label", MERGED)
        else:
            continue
        print(f"#{number} is in {version}")


if __name__ == "__main__":
    if len(sys.argv) == 4 and sys.argv[1] == "merged":
        merged(*sys.argv[2:])
    elif len(sys.argv) == 3 and sys.argv[1] in ("beta", "release"):
        published(sys.argv[2], beta=sys.argv[1] == "beta")
    else:
        sys.exit(__doc__)
