# Contributing

This is a Unity 6 editor package that fits necklaces to VRChat avatars. Open pull requests into `develop`. The [development notes](Documentation~/development.md) explain the code, tests, branches and publishing. Use the words from [GLOSSARY.md](GLOSSARY.md).

## Pull requests and commits become the changelog

The people who read it make avatars and do not know the code.

- **Pull request title:** one line in the release notes. Say what changes for someone using the tool, like "Move the necklace with the avatar's breathing", not "Add BreathClip and SkinMotion". GitHub copies the title when it is merged, so correct it before that.
- **Commit message:** shown in full in the beta notes. Use a subject of the same kind, then a short list of details. Put unrelated changes in separate commits.
- **Issues:** write `Closes #12` in the pull request into `develop`, once for each issue, and not in commit messages. Labels and closing are automatic.
- **Merging:** always with a merge commit, never a squash or rebase. The notes and the issue labels are read from merge commits.

## Before a pull request

- Every new file and folder that Unity imports needs its `.meta` file. Never change the GUID of an existing one. `python3 .github/release.py check` looks for this.
- Run the Unity tests for Windows, Android and iOS and write the results in the pull request. GitHub cannot run them.
- This repository is public. Leave out personal details, local paths and files from paid avatars.
