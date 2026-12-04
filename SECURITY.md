# Security policy

AutoCert holds credentials that matter: an ACME account key, DNS provider credentials, and the
access needed to replace certificates on your Azure resources and rotate Entra ID credentials.
Security reports are taken seriously and handled before anything else.

## Reporting a vulnerability

Please **do not open a public issue**. Report it privately through GitHub instead:
**Security → Report a vulnerability** on this repository
([direct link](https://github.com/malmesater/Azure-Certificate-Automation/security/advisories/new)).

Include what you found, how to reproduce it, and which version you tested. Reports are answered
as soon as possible. A fix is released as soon as it is ready, and the advisory is published together
with it, crediting you unless you prefer otherwise.

## Supported versions

Only the latest release receives security fixes. Updating is one command
(`.\Deployment\Update.ps1`) and leaves your settings untouched.

## How AutoCert protects what it holds

See [Deployment/docs/security/](Deployment/docs/security/README.md) for the trust boundaries, where
each secret is stored, and the controls at each boundary.
