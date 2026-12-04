# Azure Certificate Automation — Internal Documentation

Internal architecture documentation — what each component is and how it works internally.
Setup and operation docs live in
[`Deployment/docs/`](../../Deployment/docs/README.md) instead.

## Contents

- **[applications/](applications/README.md)** — what each bot application is and how it works internally
  - [ACME Client](applications/acme-client.md)
  - [Distribution Engine](applications/distribution-engine.md)
  - [Entra ID Credential Rotation](applications/entra-credential-rotation.md)
  - [Web UI Dashboard](applications/web-ui.md)
- **[functions/](functions/README.md)** — every Azure Function entry point (timer + HTTP)

## See also

- [CONTRIBUTING.md](../../CONTRIBUTING.md) — building, testing and pull requests
- [CHANGELOG.md](../../CHANGELOG.md) — version history
- [Deployment/docs/](../../Deployment/docs/README.md) — customer-facing setup/operation docs
- [Deployment/docs/features/](../../Deployment/docs/features/README.md) — feature deep-dives (how the
  product behaves, as opposed to how the code is structured)
