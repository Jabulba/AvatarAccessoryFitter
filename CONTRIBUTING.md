# Contributing

Open pull requests against `develop`. The [development notes](Documentation~/development.md) explain how the fitter works and [how to run the Unity tests](Documentation~/development.md#run-the-tests). Use the names in the [glossary](GLOSSARY.md) and the labels people see in Unity.

## Write for avatar creators

The release workflow uses your pull request title in the release notes. Describe what changes for someone fitting a necklace. For example, "Move the necklace with the avatar's breathing" tells the reader what they'll see in VRChat.

Beta notes include each commit's subject and body. Write the subject the same way as the pull request title. Add a short list of details in the body. Keep unrelated changes in separate commits.

## Before you open a pull request

- Give every new file and folder that Unity imports its own `.meta` file. Preserve existing GUIDs. Run `python3 .github/release.py check` to check the metadata and build a test package.
- Run the Unity EditMode tests for Windows, Android and iOS. Include the results in your pull request. GitHub only checks the package because the tests use private avatar files.
- Check the diff for personal details, local paths and files from paid avatars. This repository is public.

## Link issues and merge

Put `Closes #12` in the pull request description, using the actual issue number. Write one line per issue in plain text. Leave issue numbers out of commit messages.

Choose **Create a merge commit**. Squashing or rebasing removes the merge record that the release workflow uses to find titles and linked issues. The workflow [labels and closes issues](Documentation~/development.md#branches) as the fix reaches each branch and release.
