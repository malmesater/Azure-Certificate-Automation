# Features Deep Dive

Technical, "how it works" documentation for each functional area of the bot — internal design,
code components, and behavior. For how to install/configure/grant access to something, see
[Setup Guides](../setup/README.md) instead.

## In This Section

- **[Certificate Lifecycle](certificate-lifecycle/README.md)** — ACME issuance/renewal, DNS-01 challenges, Key Vault storage
- **[Distribution](distribution/README.md)** — how certificates get pushed to registered targets
- **[Entra Credential Rotation](entra-credential-rotation/README.md)** — client secret/certificate rotation internals
- **[Notifications](notifications/README.md)** — webhook events (Slack, Teams, Generic)
- **[Compliance and reporting](compliance-reporting/README.md)** — custom Log Analytics table + Workbook for inventory, renewal SLA, and lagging distribution targets
- **[Web UI](web-ui/README.md)** — Vue 3 SPA architecture, app roles, Easy Auth integration
- **[Deployment & Releases](deployment-releases/README.md)** — build/release/update pipeline, naming, versioning

## See Also

- [Applications](../../../Development/docs/applications/README.md) — per-component reference (ACME client, Distribution Engine, Entra rotation, Web UI, CLI)
- [Setup Guides](../setup/README.md) — install, configure, and grant access for each target
- [Getting Started](../getting-started/README.md) — first-time deployment walkthrough
