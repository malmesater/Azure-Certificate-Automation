using System.Reflection;
using System.Text;

namespace AutoCert.Distribution;

/// <summary>
/// Shared script-rendering/wrapping helpers used by every run-command-based distributor
/// (<see cref="AzureArcLinuxDistributor"/>, <see cref="AzureArcWindowsDistributor"/>,
/// <see cref="AzureVirtualMachineLinuxDistributor"/>, <see cref="AzureVirtualMachineWindowsDistributor"/>).
/// Extracted so the identical token-substitution/wrapper-building/path-building logic that used
/// to be duplicated across the two Arc distributors exists in exactly one place, and so the new
/// native-Azure-VM distributors can reuse it without forking the agent script templates.
/// </summary>
internal static class RunCommandScripts
{
    /// <summary>
    /// Substitutes the <c>KEYVAULT-NAME</c>/<c>CERTIFICATE-NAME</c>/<c>EXPECTED-THUMBPRINT</c>
    /// placeholder tokens <c>agents/nginx</c>/<c>agents/apache2</c>'s <c>Reload-Cert.sh</c> already
    /// use in their "CONFIGURATION - UPDATE THESE VALUES" block — the same tokens a human editing
    /// the file by hand would replace. Plain substitution (no base64 needed, unlike
    /// <see cref="RenderWindowsBindScript"/>'s <c>siteName</c>/<c>hostName</c>) — none of these
    /// three values are attacker-influenced free-form <c>Parameters</c> text: the vault/certificate
    /// names are Key Vault identifiers already constrained to a safe character set, and the
    /// thumbprint is computed by the bot itself, never taken from a registration request.
    /// </summary>
    internal static string RenderLinuxScript(string template, string keyVaultName, string certificateName, string expectedThumbprint)
        => template
            .Replace("KEYVAULT-NAME", keyVaultName, StringComparison.Ordinal)
            .Replace("CERTIFICATE-NAME", certificateName, StringComparison.Ordinal)
            .Replace("EXPECTED-THUMBPRINT", expectedThumbprint, StringComparison.Ordinal);

    /// <summary>
    /// Substitutes the placeholder tokens <c>agents/windows-iis/Bind-Cert.ps1</c>'s
    /// "CONFIGURATION - UPDATE THESE VALUES" block uses. No Key Vault name/certificate name is
    /// needed here (unlike the Linux scripts) — the Key Vault VM extension has already delivered
    /// the certificate into the local store by the time this script runs; all it needs is which
    /// site (and, optionally, which host header) to bind and which thumbprint to wait for/bind.
    /// </summary>
    /// <param name="hostName">
    /// The specific host header to scope the rebind to, or blank to rebind every HTTPS binding on
    /// the site regardless of host header (the default/legacy behavior).
    /// </param>
    /// <remarks>
    /// SEC-02: <paramref name="siteName"/>/<paramref name="hostName"/> are base64-encoded rather
    /// than substituted as text — both sit inside double-quoted PowerShell strings in the template,
    /// so a value containing <c>$(...)</c>, a backtick, or a quote would otherwise be evaluated by
    /// PowerShell rather than treated as data. Base64-encoding removes that hazard regardless of
    /// content, the same defence <see cref="BuildWindowsWrapperScript"/> already applies to the
    /// script body itself. <see cref="Registry.DistributionRegistrationService"/> also allow-lists
    /// both at registration time, as a second, independent layer.
    /// </remarks>
    internal static string RenderWindowsBindScript(string template, string siteName, string expectedThumbprint, string hostName = "")
        => template
            .Replace("IIS-SITE-NAME-BASE64", Convert.ToBase64String(Encoding.UTF8.GetBytes(siteName)), StringComparison.Ordinal)
            .Replace("EXPECTED-THUMBPRINT", expectedThumbprint, StringComparison.Ordinal)
            .Replace("IIS-HOST-NAME-BASE64", Convert.ToBase64String(Encoding.UTF8.GetBytes(hostName)), StringComparison.Ordinal);

    /// <summary>
    /// Substitutes the placeholder tokens <c>agents/windows-apache2/Reload-Cert.ps1</c>'s
    /// "CONFIGURATION - UPDATE THESE VALUES" block uses.
    /// </summary>
    /// <remarks>
    /// The vault/certificate names and thumbprint are substituted as plain text for the same reason
    /// <see cref="RenderLinuxScript"/> does: none are attacker-influenced free-form text — the first
    /// two are Key Vault identifiers constrained to a safe character set, and the thumbprint is
    /// computed by the bot. <paramref name="serviceName"/>, <paramref name="certPath"/> and
    /// <paramref name="keyPath"/> are operator-supplied <see cref="DistributionTarget.Parameters"/>
    /// text that lands inside double-quoted PowerShell strings, so they are base64-encoded — the
    /// same SEC-02 defence <see cref="RenderWindowsBindScript"/> applies to <c>siteName</c>, with
    /// <c>Registry.DistributionRegistrationService</c>'s allow-list as the independent second layer.
    /// </remarks>
    internal static string RenderWindowsApacheScript(
        string template,
        string keyVaultName,
        string certificateName,
        string expectedThumbprint,
        string serviceName,
        string certPath,
        string keyPath)
        => template
            .Replace("KEYVAULT-NAME", keyVaultName, StringComparison.Ordinal)
            .Replace("CERTIFICATE-NAME", certificateName, StringComparison.Ordinal)
            .Replace("EXPECTED-THUMBPRINT", expectedThumbprint, StringComparison.Ordinal)
            .Replace("APACHE-SERVICE-NAME-BASE64", Convert.ToBase64String(Encoding.UTF8.GetBytes(serviceName)), StringComparison.Ordinal)
            .Replace("APACHE-CERT-PATH-BASE64", Convert.ToBase64String(Encoding.UTF8.GetBytes(certPath)), StringComparison.Ordinal)
            .Replace("APACHE-KEY-PATH-BASE64", Convert.ToBase64String(Encoding.UTF8.GetBytes(keyPath)), StringComparison.Ordinal);

    /// <summary>
    /// Substitutes the only placeholder <c>agents/windows-rdgateway/Update-Cert.ps1</c> has: the
    /// thumbprint to select as the Remote Desktop Gateway certificate. Like IIS, the gateway needs
    /// no operator-supplied text, and the thumbprint is computed by the bot itself.
    /// </summary>
    internal static string RenderWindowsRdGatewayScript(string template, string expectedThumbprint)
        => template.Replace("EXPECTED-THUMBPRINT", expectedThumbprint, StringComparison.Ordinal);

    /// <summary>
    /// Substitutes the three placeholders <c>agents/windows-rds/Update-Cert.ps1</c> has. The script
    /// fetches the certificate from Key Vault itself (like the Apache script), so it needs the vault
    /// and certificate names as well as the thumbprint to expect. None is operator-supplied free text:
    /// the first two are Key Vault identifiers constrained to a safe character set and the thumbprint
    /// is computed by the bot, so plain substitution is safe — the same reasoning as
    /// <see cref="RenderLinuxScript"/>.
    /// </summary>
    internal static string RenderWindowsRdsScript(string template, string keyVaultName, string certificateName, string expectedThumbprint)
        => template
            .Replace("KEYVAULT-NAME", keyVaultName, StringComparison.Ordinal)
            .Replace("CERTIFICATE-NAME", certificateName, StringComparison.Ordinal)
            .Replace("EXPECTED-THUMBPRINT", expectedThumbprint, StringComparison.Ordinal);

    /// <summary>
    /// On-machine path for a Linux target's install script. Includes the web-server suffix (not
    /// just the certificate name) so registering the same certificate against both an nginx and
    /// an apache2 target on the same machine can't overwrite one script with the other's content.
    /// </summary>
    /// <remarks>
    /// SEC-03: <paramref name="certificateName"/> is validated against
    /// <c>^[A-Za-z0-9-]{1,127}$</c> at the registry boundary
    /// (<c>Registry.DistributionRegistrationService.Validate</c>) before a target is ever
    /// persisted — this is no longer just an assumption borrowed from Key Vault's own naming
    /// rules. <see cref="BuildLinuxWrapperScript"/> also single-quotes the resulting path
    /// regardless, as a second, independent layer.
    /// </remarks>
    internal static string BuildLinuxScriptPath(string baseDirectory, string certificateName, string webServerSuffix)
        => $"{baseDirectory}/renew-{certificateName}-{webServerSuffix}.sh";

    /// <summary>
    /// On-machine path for a Windows target's install script. Per-certificate (not per-machine) —
    /// one machine can host several certificates (e.g. several IIS sites) without collisions.
    /// </summary>
    internal static string BuildWindowsScriptPath(string baseDirectory, string certificateName, string suffix)
        => $"{baseDirectory}\\renew-{certificateName}-{suffix}.ps1";

    /// <summary>
    /// Builds the run-command payload for a Linux target: create the target directory, write the
    /// rendered script (base64-encoded to avoid any quoting/escaping hazard from embedding
    /// arbitrary bash — containing its own <c>$()</c>, quotes, etc. — inside another script), make
    /// it executable, then run it. The wrapper's own exit code is the real script's exit code,
    /// since running it is the wrapper's last command.
    /// </summary>
    /// <remarks>
    /// SEC-03: <paramref name="scriptDirectory"/>/<paramref name="scriptPath"/> are single-quoted
    /// wherever they're interpolated, regardless of the fact that <c>certificateName</c> (the only
    /// attacker-reachable component of <paramref name="scriptPath"/>, via
    /// <see cref="BuildLinuxScriptPath"/>) is validated at the registry boundary
    /// (<c>Registry.DistributionRegistrationService.Validate</c>) before ever reaching here. Belt
    /// and suspenders: a value that reached this method some other way, without going through that
    /// validation, still can't break out of the single-quoted path.
    /// </remarks>
    internal static string BuildLinuxWrapperScript(string scriptDirectory, string scriptPath, string renderedScript)
    {
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(renderedScript));

        return string.Join(
            '\n',
            "set -euo pipefail",
            $"mkdir -p '{scriptDirectory}'",
            $"echo '{base64}' | base64 -d > '{scriptPath}'",
            $"chmod +x '{scriptPath}'",
            $"'{scriptPath}'");
    }

    /// <summary>
    /// Builds the run-command payload for a Windows target: create the target directory, write
    /// the rendered script (base64-encoded to avoid any quoting/escaping hazard from embedding
    /// arbitrary PowerShell — containing its own quotes, <c>$()</c>, etc. — inside another
    /// script), then run it. The wrapper's own exit code is the real script's exit code, since
    /// running it is the wrapper's last command.
    /// </summary>
    internal static string BuildWindowsWrapperScript(string scriptDirectory, string scriptPath, string renderedScript)
    {
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(renderedScript));

        return string.Join(
            '\n',
            "$ErrorActionPreference = 'Stop'",
            $"New-Item -ItemType Directory -Force -Path '{scriptDirectory}' | Out-Null",
            $"$scriptBytes = [Convert]::FromBase64String('{base64}')",
            $"[System.IO.File]::WriteAllBytes('{scriptPath}', $scriptBytes)",
            $"& '{scriptPath}'",
            "exit $LASTEXITCODE");
    }

    /// <summary>
    /// Loads an embedded script/template resource as text, optionally normalizing CRLF to LF
    /// (relevant for shell scripts — a CRLF shebang line is parsed by the Linux kernel as an
    /// interpreter path with a trailing <c>\r</c>, which doesn't exist).
    /// </summary>
    internal static string LoadTemplate(Assembly assembly, string logicalName, bool normalizeToLf = false)
    {
        using var stream = assembly.GetManifestResourceStream(logicalName)
            ?? throw new InvalidOperationException($"Embedded resource '{logicalName}' not found — check AutoCert.Distribution.csproj's EmbeddedResource items.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var content = reader.ReadToEnd();

        return normalizeToLf ? content.Replace("\r\n", "\n", StringComparison.Ordinal) : content;
    }

    /// <summary>Truncates an error/output detail string to a maximum length for inclusion in a failure message.</summary>
    internal static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : string.Concat(value.AsSpan(0, maxLength), "... (truncated)");
}
