# Local OpenID Connect conformance tests

Run from the repository root in PowerShell 7 with Docker Desktop (Linux
containers), the .NET SDK, Node.js/npm, Python and Git. Basic OP also uses
the installed Microsoft Edge in headless mode. The first run downloads the
official Suite runner, its dependencies, and any missing Docker images.

```powershell
pwsh -NoProfile -File tests/oidc-conformance/run.ps1 -Plan Config
pwsh -NoProfile -File tests/oidc-conformance/run.ps1 -Plan Basic
```

The script publishes the current worktree, starts the official Suite and a local
OAuth2 instance, and runs the selected plan. MySQL, Redis, and MongoDB are scoped
to the Compose project. Basic OP seeds a disposable account and three
pre-registered clients in its MySQL database. Edge follows the Suite's browser
requests and uses the same login page as a user. Authorization requests and
responses are evaluated by the official Suite.

## Reproduce a failure

1. Open the latest `artifacts/oidc-conformance/results/*-Basic/runner.log`.
   It lists the module numbers, outcomes, and detailed Suite URLs. The same
   directory contains the official result ZIP and Frontend/Backend logs.
2. Change the implementation, then rerun the module by its number from the
   **full plan**. For example, the valid PKCE case is `1:35` in release v5.1.43.
   The filtered run renumbers its displayed modules.

   ```powershell
   pwsh -NoProfile -File tests/oidc-conformance/run.ps1 -Plan Basic -Rerun 1:35
   ```

3. Add `-ReuseBuild` when only the test configuration changed. Run the whole
   plan after individual failures have been resolved. Read the per-module
   outcomes and review evidence requests in the Suite before declaring a profile
   passed. The browser drives login and callbacks and attaches requested HTTP
   error-page screenshots. Review the evidence in the official Suite UI.
   Exit code 0 requires every selected module to report `PASSED`. Exit code 2
   means the runner completed but at least one result still needs attention.

The Suite UI is at <https://127.0.0.1:18443/> using a local test certificate.
Run one plan at a time because the Basic OP clients share a fixed callback
alias. Stop this project's containers with
`pwsh -NoProfile -File tests/oidc-conformance/run.ps1 -Plan Stop`.

[OpenID Foundation Conformance Suite](https://openid.net/certification/about-conformance-suite/)
