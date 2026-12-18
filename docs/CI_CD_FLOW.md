# ECafe CI/CD Flow

This repository uses a branch-based deployment flow.

## Branches

- `feature/*`, `bugfix/*`, `hotfix/*`: development branches.
- `dev`: development deployment branch.
- `test`: future test deployment branch.
- `preprod`: future pre-production deployment branch.
- `main`: future production branch.

## Current Deployment

Pushing to `dev` runs `Deploy Backend Dev`.

After CI succeeds, the deployment job builds both existing Docker targets on the
GitHub runner. It exports `/app` from stopped containers and verifies each
assembly, dependency manifest and runtime configuration before preparing the
source archive. Only this runner checkout's packaged `Dockerfile` is replaced
with `deploy/api/Dockerfile.prebuilt`; the repository's SDK Dockerfile remains
unchanged.

The archive includes `.deploy-publish/api` and `.deploy-publish/migrator`. The
server builds the same Compose service targets from these runtime artifacts,
without restoring or compiling .NET on the live host. Runner builds explicitly
target `linux/amd64`; SSH rejects a non-`x86_64` host before changing source or
containers, preventing incompatible native artifacts from being installed. The
host architecture still requires verification during the first real deployment.
Runtime versions, native
libraries, non-root users and entrypoints match the original image stages.
Environment files, volumes and the migration-before-API-restart sequence are
unchanged. An incomplete runner build/export stops before upload or server
changes. `ECafe.Release.json` inside each runtime image identifies its commit.

The server must be reachable by SSH before deployment can proceed. Moving
compilation does not recover an already unresponsive host. Do not repeatedly
start builds or increase timeouts as a substitute for host diagnostics. No
automatic reboot, database reset, volume deletion or Docker prune is performed.

## Pull Request Flow

Use this flow for normal work:

```bash
git checkout dev
git pull origin dev
git checkout -b feature/my-change
```

After changes:

```bash
git add .
git commit -m "Describe the change"
git push origin feature/my-change
```

Open a pull request:

```text
feature/my-change -> dev
```

The `Backend CI` workflow checks that the backend restores and builds. After the PR is merged into `dev`, the dev deployment workflow runs automatically.

## Required GitHub Secrets

For the `dev` environment or repository actions secrets:

```text
ECAFE_DEV_HOST
ECAFE_DEV_USER
ECAFE_DEV_SSH_KEY
ECAFE_DEV_PATH
```

`ECAFE_DEV_SSH_KEY` must be the private SSH key that can connect to the server as `deploy`.

## Future Environments

For `test`, `preprod`, and `prod`, create separate servers or paths and separate GitHub environments. Keep production deployment behind manual approval.
