# Contributing

Thanks for your interest in Azure Certificate Automation. Bug reports and questions are all welcome.
Azure Certificate is allowed to use for everyone.

## How this repository is maintained

Development happens in a separate repository, and this one is updated from it on every release:
the `main` branch here always holds exactly the latest release, one commit per version, with a
matching tag and [GitHub Release](https://github.com/malmesater/Azure-Certificate-Automation/releases).

That has one practical consequence for pull requests: they are not merged here directly. An
accepted change is applied in the development repository, credited to you, and appears here with
the next release. Your pull request is closed with a note saying which release it went into.

## Reporting a bug

Open an issue with:

- the AutoCert version (shown in the web UI's footer),
- what you did, what you expected, and what happened instead,
- the relevant log lines from Application Insights, with subscription ids, tenant ids, domain
  names and any secrets removed.

Security problems are the exception — see [SECURITY.md](SECURITY.md).

## Pull requests

- Keep a pull request to one change, and describe why it is needed.
- Build and test before you open it:

  ```powershell
  dotnet test Development/AutoCert.slnx
  cd Development/src/AutoCert.App/ClientApp; npm ci; npm run build
  ```

- If you change a Bicep template, recompile the committed ARM JSON with
  `.\Deployment\tools\Build-ArmTemplates.ps1` — it compiles against the settings templates, so
  none of your own settings end up in the commit.
- Update the documentation under `Deployment/docs/` when behaviour changes, and add a line under
  `[Unreleased]` in [CHANGELOG.md](CHANGELOG.md).
- Code, comments and documentation are written in English.

By contributing you agree that your contribution is licensed under the
[Apache License 2.0](LICENSE), like the rest of the project.
