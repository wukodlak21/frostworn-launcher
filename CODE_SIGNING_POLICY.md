# Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

## What is signed

Only the Frostworn Launcher (`FrostwornLauncher.exe`) built from this repository by GitHub Actions
(`.github/workflows/build.yml`) is signed. Binaries from other projects are never signed with this certificate.

## Team roles

| Role | Members |
|---|---|
| Committers and reviewers | [wukodlak21](https://github.com/wukodlak21) |
| Approvers | [wukodlak21](https://github.com/wukodlak21) |

- Changes from people outside the team are reviewed by a committer before they are merged.
- Every signing request is approved manually by an approver.
- All team members use multi-factor authentication for GitHub and SignPath.

## Privacy

See [PRIVACY.md](PRIVACY.md).
