using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Azure;
using Azure.Security.KeyVault.Secrets;

namespace AutoCert.Distribution;

/// <summary>
/// Shared, ARM-agnostic settings-JSON logic for the Azure Key Vault VM extension
/// (<c>Microsoft.Azure.KeyVault</c>, <c>KeyVaultForWindows</c>/<c>KeyVaultForLinux</c>), used by
/// <see cref="AzureVirtualMachineWindowsDistributor"/>/<see cref="AzureArcWindowsDistributor"/> and
/// their Linux equivalents <see cref="AzureVirtualMachineLinuxDistributor"/>/
/// <see cref="AzureArcLinuxDistributor"/> (native Azure VM: <c>Microsoft.Compute/virtualMachines/extensions</c>;
/// Arc: <c>Microsoft.HybridCompute/machines/extensions</c>). The extension delivers the certificate
/// onto the machine on its own; the distributors only ever trigger <c>runCommand</c> afterward —
/// Windows to rebind IIS when a target has a site configured, Linux to reload the web server after
/// every rotation (the extension never does this itself) — see each distributor's own remarks.
/// </summary>
/// <remarks>
/// The two ARM SDKs shape the extension's <c>settings</c> payload differently — Compute's
/// <c>VirtualMachineExtensionData.Settings</c> is one <see cref="BinaryData"/> blob for the whole
/// settings object, HybridCompute's <c>MachineExtensionProperties.Settings</c> is a dictionary keyed
/// by top-level settings-object name — so this class only ever builds/parses the single
/// <see cref="SettingsKey"/> sub-object; each distributor is responsible for slotting that JSON into
/// its own SDK's shape.
/// </remarks>
internal static partial class KeyVaultExtensionSettings
{
    /// <summary>
    /// Fixed, well-known extension resource name so repeated ensure calls target the same child
    /// resource instead of creating duplicates. The literal value is deployed as an ARM child
    /// resource name on already-provisioned Windows machines — do not change it.
    /// </summary>
    internal const string WindowsExtensionName = "AzureKeyVaultForWindows";

    /// <summary>Fixed, well-known extension resource name for the Linux equivalent — see <see cref="WindowsExtensionName"/>.</summary>
    internal const string LinuxExtensionName = "AzureKeyVaultForLinux";

    internal const string Publisher = "Microsoft.Azure.KeyVault";
    internal const string WindowsExtensionType = "KeyVaultForWindows";
    internal const string LinuxExtensionType = "KeyVaultForLinux";

    /// <summary>
    /// The Windows extension's 3.x line — the newest major that still installs on Windows Server
    /// 2019 and older. Used for machines that can't run <see cref="WindowsCurrentTypeHandlerVersion"/>
    /// and whenever the machine's OS can't be determined (3.x runs everywhere the extension is
    /// supported at all, so it is the safe default). Azure keeps it on the latest 3.x.
    /// </summary>
    internal const string WindowsLegacyTypeHandlerVersion = "3.0";

    /// <summary>
    /// The Windows extension's 4.x line, per https://learn.microsoft.com/azure/virtual-machines/extensions/key-vault-windows
    /// (checked 2026-10): Windows Server 2022 and newer only. A different settings schema from 3.x —
    /// see <see cref="BuildWindowsSecretsManagementSettingsJson"/>.
    /// </summary>
    internal const string WindowsCurrentTypeHandlerVersion = "4.0";

    /// <summary>
    /// First Windows build the 4.x extension installs on: 10.0.20348 is Windows Server 2022
    /// (2019 is 17763, 2016 is 14393).
    /// </summary>
    internal const int WindowsCurrentMinimumBuild = 20348;

    /// <summary>
    /// Per https://learn.microsoft.com/azure/virtual-machines/extensions/key-vault-linux (checked
    /// 2026-09), current as of the 4.x line — confirm with <c>az vm extension image list-versions
    /// --publisher Microsoft.Azure.KeyVault --name KeyVaultForLinux --location &lt;region&gt;</c>
    /// before the first live deploy. The 4.x schema (split versioned cert/key files plus a stable
    /// symlink, no <c>requireInitialSync</c>, no <c>linkOnRenewal</c> — confirmed live 2026-09-11,
    /// the extension now fails provisioning outright with "The 'linkOnRenewal' configuration
    /// parameter is no longer supported" if it's present) is why
    /// <see cref="BuildLinuxSecretsManagementSettingsJson"/> is a separate method from the Windows
    /// one rather than a shared/parameterized one.
    /// </summary>
    internal const string LinuxTypeHandlerVersion = "4.0";

    /// <summary>
    /// Default disk location the extension installs certificates to on Linux when no
    /// <c>certificateStoreLocation</c> is specified.
    /// </summary>
    internal const string DefaultLinuxCertificateStoreLocation = "/var/lib/waagent/Microsoft.Azure.KeyVault.Store";

    /// <summary>Top-level settings-object key both ARM SDKs use for this extension's configuration.</summary>
    internal const string SettingsKey = "secretsManagementSettings";

    private const string PollingIntervalInSeconds = "3600";

    /// <summary>
    /// Versionless Key Vault secret URI for a certificate — the PFX is stored as a secret, the same
    /// convention <c>agents/windows-iis/Renew-Cert.ps1</c> already uses. Versionless so the
    /// extension's own <c>linkOnRenewal</c> setting tracks new versions automatically between
    /// distributor runs.
    /// </summary>
    internal static string BuildSecretUri(string keyVaultName, string certificateName)
        => $"https://{keyVaultName}.vault.azure.net/secrets/{certificateName}";

    /// <summary>
    /// Adds <paramref name="secretUri"/> to <paramref name="existingUris"/> if not already observed
    /// (case-insensitive), preserving order — a VM can host several certificates observed by the
    /// same extension instance, so an ensure call for one certificate must never drop another
    /// target's URI.
    /// </summary>
    internal static IReadOnlyList<string> MergeObservedCertificate(IReadOnlyList<string> existingUris, string secretUri)
        => existingUris.Contains(secretUri, StringComparer.OrdinalIgnoreCase)
            ? existingUris
            : [.. existingUris, secretUri];

    /// <summary>
    /// A Linux observed certificate's secret URI plus the OS user/group (if any) granted read
    /// access to its private key via the extension's <c>acls</c> mechanism.
    /// </summary>
    internal readonly record struct LinuxObservedCertificate(string SecretUri, string? ServiceUser);

    /// <summary>
    /// Replaces any existing entry for <paramref name="certificate"/>'s <c>SecretUri</c>
    /// (case-insensitive) and appends it — unlike <see cref="MergeObservedCertificate"/>, this
    /// always refreshes rather than add-if-missing, since <see cref="LinuxObservedCertificate.ServiceUser"/>
    /// can legitimately change on a later registration edit (e.g. an operator fixing a blank
    /// <c>serviceUser</c> after noticing the reload script failed with "permission denied") and
    /// that change needs to actually reach the extension's ACL configuration.
    /// </summary>
    internal static IReadOnlyList<LinuxObservedCertificate> MergeLinuxObservedCertificate(
        IReadOnlyList<LinuxObservedCertificate> existing,
        LinuxObservedCertificate certificate)
    {
        var withoutThisCertificate = existing.Where(c => !string.Equals(c.SecretUri, certificate.SecretUri, StringComparison.OrdinalIgnoreCase));
        return [.. withoutThisCertificate, certificate];
    }

    /// <summary>
    /// Whether the machine can run <see cref="WindowsCurrentTypeHandlerVersion"/> (Windows Server
    /// 2022 or newer), judged from whatever OS details Azure reports for it — pass every hint that
    /// is available (OS version, OS name/SKU, image SKU). A Windows build number (<c>10.0.20348…</c>)
    /// is the most reliable and wins; a Windows Server year in a name (<c>Windows Server 2019
    /// Datacenter</c>, <c>2022-datacenter-azure-edition</c>) is the fallback. Returns <c>null</c>
    /// when nothing identifiable is reported — typically a deallocated VM or a machine whose agent
    /// hasn't reported yet.
    /// </summary>
    internal static bool? SupportsWindowsCurrentExtension(params string?[] osHints)
    {
        foreach (var hint in osHints)
        {
            if (!string.IsNullOrWhiteSpace(hint)
                && WindowsBuildRegex().Match(hint) is { Success: true } build
                && int.TryParse(build.Groups[1].Value, CultureInfo.InvariantCulture, out var buildNumber))
            {
                return buildNumber >= WindowsCurrentMinimumBuild;
            }
        }

        foreach (var hint in osHints)
        {
            if (!string.IsNullOrWhiteSpace(hint)
                && WindowsServerYearRegex().Match(hint) is { Success: true } year
                && int.TryParse(year.Groups[1].Value, CultureInfo.InvariantCulture, out var yearNumber))
            {
                return yearNumber >= 2022;
            }
        }

        return null;
    }

    [GeneratedRegex(@"(?:^|\D)10\.0\.(\d{4,5})(?:\D|$)")]
    private static partial Regex WindowsBuildRegex();

    [GeneratedRegex(@"\b(2008|2012|2016|2019|2022|2025)\b")]
    private static partial Regex WindowsServerYearRegex();

    /// <summary>
    /// Picks the Windows extension's <c>typeHandlerVersion</c> for a machine: 4.0 when the OS
    /// supports it (<paramref name="supportsCurrent"/>), else the legacy 3.0 line. Never goes
    /// backwards — Azure rejects an extension downgrade, so a machine whose extension is already
    /// on 4.x stays on it whatever the OS hints say.
    /// </summary>
    internal static string ResolveWindowsTypeHandlerVersion(bool? supportsCurrent, string? existingTypeHandlerVersion)
    {
        var existingMajor = int.TryParse(existingTypeHandlerVersion?.Split('.')[0], CultureInfo.InvariantCulture, out var major) ? major : 0;

        return existingMajor >= 4 || supportsCurrent == true
            ? WindowsCurrentTypeHandlerVersion
            : WindowsLegacyTypeHandlerVersion;
    }

    /// <summary>
    /// Builds the Windows <c>secretsManagementSettings</c> JSON object — not wrapped in the outer
    /// settings envelope, each distributor embeds it per its own SDK's shape. The 3.x and 4.x
    /// extensions take different schemas, so the shape follows <paramref name="typeHandlerVersion"/>.
    /// </summary>
    internal static string BuildWindowsSecretsManagementSettingsJson(IEnumerable<string> observedCertificateUris, string typeHandlerVersion = WindowsLegacyTypeHandlerVersion)
    {
        if (typeHandlerVersion.StartsWith("4.", StringComparison.Ordinal))
        {
            // 4.x: every observed certificate is an object, and linkOnRenewal/requireInitialSync/
            // keyExportable are gone (linking always happens, and the extension only reports
            // success once everything installed) — sending the removed ones fails provisioning.
            var current = new JsonObject
            {
                ["pollingIntervalInS"] = PollingIntervalInSeconds,
                ["observedCertificates"] = new JsonArray([.. observedCertificateUris.Select(uri => (JsonNode)new JsonObject
                {
                    ["url"] = uri,
                    ["certificateStoreName"] = "MY",
                    ["certificateStoreLocation"] = "LocalMachine"
                })])
            };

            return current.ToJsonString();
        }

        var settings = new JsonObject
        {
            ["pollingIntervalInS"] = PollingIntervalInSeconds,
            ["certificateStoreName"] = "MY",
            ["certificateStoreLocation"] = "LocalMachine",
            ["linkOnRenewal"] = true,
            ["requireInitialSync"] = true,
            ["observedCertificates"] = new JsonArray([.. observedCertificateUris.Select(uri => (JsonNode)uri)])
        };

        return settings.ToJsonString();
    }

    /// <summary>
    /// Builds the Linux <c>secretsManagementSettings</c> JSON object. Deliberately a separate method
    /// from <see cref="BuildWindowsSecretsManagementSettingsJson"/> rather than a shared/parameterized
    /// one — the 4.x Linux schema genuinely differs: <c>certificateStoreLocation</c> is a filesystem
    /// path (there is no Linux equivalent of <c>certificateStoreName</c>/<c>"LocalMachine"</c>), and
    /// both <c>requireInitialSync</c> and <c>linkOnRenewal</c> were removed in the 4.x line —
    /// including either one now fails provisioning outright rather than being silently ignored
    /// (confirmed live 2026-09-11 for <c>linkOnRenewal</c>). Certificate rotation on Linux is
    /// implicit: the extension re-syncs every <c>pollingIntervalInS</c> and each distributor's own
    /// forced re-invocation (<see cref="NewForceUpdateTag"/>) handles the rest.
    /// </summary>
    /// <param name="observedCertificates">
    /// Each observed certificate's secret URI, paired with the OS user/group (if any) to grant
    /// read access to its private key via the extension's own <c>acls</c> mechanism — see
    /// <see cref="LinuxObservedCertificate"/>. Without an ACL entry the private key stays root-only
    /// (mode 600), which silently breaks a web server that doesn't run as root.
    /// </param>
    internal static string BuildLinuxSecretsManagementSettingsJson(IEnumerable<LinuxObservedCertificate> observedCertificates)
    {
        var settings = new JsonObject
        {
            ["pollingIntervalInS"] = PollingIntervalInSeconds,
            ["certificateStoreLocation"] = DefaultLinuxCertificateStoreLocation,
            ["observedCertificates"] = new JsonArray([.. observedCertificates.Select(cert => (JsonNode)BuildLinuxObservedCertificateJson(cert))])
        };

        return settings.ToJsonString();
    }

    private static JsonObject BuildLinuxObservedCertificateJson(LinuxObservedCertificate certificate)
    {
        var node = new JsonObject { ["url"] = certificate.SecretUri };

        if (!string.IsNullOrWhiteSpace(certificate.ServiceUser))
        {
            node["acls"] = new JsonArray(new JsonObject { ["user"] = certificate.ServiceUser });
        }

        return node;
    }

    /// <summary>
    /// Builds the extension's top-level <c>authenticationSettings</c> object, required for
    /// Arc-enabled machines (optional for native Azure VMs with a system-assigned identity) per
    /// https://learn.microsoft.com/azure/virtual-machines/extensions/key-vault-linux — Arc doesn't
    /// expose the standard Azure Instance Metadata Service endpoint, only its own local HIMDS one.
    /// </summary>
    internal static string BuildArcAuthenticationSettingsJson()
        => new JsonObject { ["msiEndpoint"] = "http://localhost:40342/metadata/identity" }.ToJsonString();

    /// <summary>
    /// Windows equivalent of <see cref="BuildArcAuthenticationSettingsJson"/>. The Windows extension
    /// takes the full token endpoint (<c>…/oauth2/token</c>, like its documented
    /// <c>169.254.169.254/metadata/identity/oauth2/token</c> example) where the Linux one takes the
    /// base path. Without it <c>KeyVaultForWindows</c> 4.x asks the Azure IMDS address, which does
    /// not exist on an Arc machine, and fails provisioning with "Failed to download one or more
    /// certificates … AcquireToken … WinHTTP:12002" (a timeout). Confirmed live 2026-10-25 on a
    /// Windows Server 2025 Arc machine: the same settings with this added went Failed → Succeeded.
    /// </summary>
    internal static string BuildArcWindowsAuthenticationSettingsJson()
        => new JsonObject { ["msiEndpoint"] = "http://localhost:40342/metadata/identity/oauth2/token" }.ToJsonString();

    /// <summary>
    /// Extracts the <c>observedCertificates</c> array from a previously-built
    /// <c>secretsManagementSettings</c> JSON blob. Returns an empty list for null/malformed input —
    /// a distributor that can't parse a machine's prior settings should treat that as "nothing
    /// observed yet" rather than fail the whole distribution.
    /// </summary>
    internal static IReadOnlyList<string> ParseObservedCertificates(string? secretsManagementSettingsJson)
    {
        if (string.IsNullOrWhiteSpace(secretsManagementSettingsJson))
        {
            return [];
        }

        try
        {
            var node = JsonNode.Parse(secretsManagementSettingsJson);
            if (node?["observedCertificates"] is not JsonArray array)
            {
                return [];
            }

            // 3.x stores bare URI strings, 4.x stores { "url": ... } objects — read both, so a
            // machine moving from one to the other keeps every certificate it already observes.
            return [.. array
                .Select(item => item switch
                {
                    JsonObject entry => entry["url"]?.GetValue<string>(),
                    JsonValue value => value.GetValue<string>(),
                    _ => null
                })
                .Where(uri => !string.IsNullOrWhiteSpace(uri))!];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Linux equivalent of <see cref="ParseObservedCertificates"/> — each entry is an object
    /// (<c>{ "url": ..., "acls": [{ "user": ... }] }</c>), not a bare URI string, so the
    /// <c>ServiceUser</c> an earlier ensure call configured survives round-tripping through the
    /// machine's actual extension settings rather than being silently dropped on the next merge.
    /// </summary>
    internal static IReadOnlyList<LinuxObservedCertificate> ParseLinuxObservedCertificates(string? secretsManagementSettingsJson)
    {
        if (string.IsNullOrWhiteSpace(secretsManagementSettingsJson))
        {
            return [];
        }

        try
        {
            var node = JsonNode.Parse(secretsManagementSettingsJson);
            if (node?["observedCertificates"] is not JsonArray array)
            {
                return [];
            }

            var result = new List<LinuxObservedCertificate>(array.Count);
            foreach (var item in array)
            {
                if (item is not JsonObject entry || entry["url"]?.GetValue<string>() is not { } url || string.IsNullOrWhiteSpace(url))
                {
                    continue;
                }

                var serviceUser = entry["acls"] is JsonArray { Count: > 0 } acls && acls[0] is JsonObject firstAcl
                    ? firstAcl["user"]?.GetValue<string>()
                    : null;

                result.Add(new LinuxObservedCertificate(url, serviceUser));
            }

            return result;
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Drops any URI from <paramref name="observedUris"/> whose secret can no longer be fetched
    /// from the bot's own Key Vault — deleted, disabled, or otherwise unreachable — before it gets
    /// merged/written back. Self-healing for stale entries left behind by a deleted, renamed, or
    /// revoked certificate: observed live, <c>KeyVaultForWindows</c> fails its <em>entire</em>
    /// provisioning ("Failed to download one or more certificates and retries exhausted") when even
    /// one observed certificate can't be fetched — not just that one entry — which silently blocks
    /// delivery of every other, perfectly valid certificate on the same machine until the stale
    /// entry is removed.
    /// </summary>
    /// <remarks>
    /// Pruning on <em>any</em> fetch failure (not just a definitive "not found") is deliberate and
    /// safe, not just "not found": a target that still legitimately wants an entry re-adds it via
    /// <see cref="MergeObservedCertificate"/> on its own very next distribution run regardless, so
    /// the worst case of an overly-eager prune (e.g. a transient error) is that target's binding
    /// getting refreshed one cycle later — versus the alternative of one bad entry permanently
    /// wedging every certificate on the machine.
    /// </remarks>
    internal static async Task<IReadOnlyList<string>> PruneUnreachableObservedCertificatesAsync(
        SecretClient secretClient,
        IReadOnlyList<string> observedUris,
        CancellationToken cancellationToken)
    {
        if (observedUris.Count == 0)
        {
            return observedUris;
        }

        var reachable = new List<string>(observedUris.Count);
        foreach (var uri in observedUris)
        {
            var secretName = uri.TrimEnd('/').Split('/')[^1];
            try
            {
                await secretClient.GetSecretAsync(secretName, cancellationToken: cancellationToken).ConfigureAwait(false);
                reachable.Add(uri);
            }
            catch (RequestFailedException)
            {
                // Dropped — see remarks above.
            }
        }

        return reachable;
    }

    /// <summary>
    /// Linux equivalent of <see cref="PruneUnreachableObservedCertificatesAsync"/>, preserving each
    /// surviving entry's <see cref="LinuxObservedCertificate.ServiceUser"/>.
    /// </summary>
    internal static async Task<IReadOnlyList<LinuxObservedCertificate>> PruneUnreachableLinuxObservedCertificatesAsync(
        SecretClient secretClient,
        IReadOnlyList<LinuxObservedCertificate> observed,
        CancellationToken cancellationToken)
    {
        if (observed.Count == 0)
        {
            return observed;
        }

        var reachable = new List<LinuxObservedCertificate>(observed.Count);
        foreach (var certificate in observed)
        {
            var secretName = certificate.SecretUri.TrimEnd('/').Split('/')[^1];
            try
            {
                await secretClient.GetSecretAsync(secretName, cancellationToken: cancellationToken).ConfigureAwait(false);
                reachable.Add(certificate);
            }
            catch (RequestFailedException)
            {
                // Dropped — see PruneUnreachableObservedCertificatesAsync's remarks above.
            }
        }

        return reachable;
    }

    /// <summary>
    /// A fresh value on every distribution attempt forces the VM's/machine's extension handler to
    /// re-invoke immediately rather than waiting for the next <c>pollingIntervalInS</c> cycle — the
    /// standard, documented mechanism for forcing any Azure VM/Arc extension to re-run. Not yet
    /// verified against a live deployment that <c>KeyVaultForWindows</c> specifically re-syncs
    /// promptly on a forced re-invocation rather than only on install — <c>Bind-Cert.ps1</c>'s own
    /// wait loop is the ground-truth backstop for that assumption being wrong or slow.
    /// </summary>
    internal static string NewForceUpdateTag() => DateTimeOffset.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture);
}
