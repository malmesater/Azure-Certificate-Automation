using System.Globalization;
using System.Text.Json;

namespace AutoCert.Distribution;

/// <summary>
/// Resolves the set of Windows services (IIS, Apache2, Remote Desktop Gateway, ...) a distribution target should update
/// after each certificate renewal. The Windows counterpart of <see cref="LinuxServices"/>, shared by
/// <see cref="AzureArcWindowsDistributor"/> and <see cref="AzureVirtualMachineWindowsDistributor"/>.
/// </summary>
/// <remarks>
/// <para>
/// Service ids are deliberately the same strings as <see cref="LinuxServices.KnownServices"/> where
/// the software is the same (<c>apache2</c>) — the target type already says which OS it is, so there
/// is nothing for a separate <c>httpd</c> spelling to disambiguate, and an operator reading the
/// registry shouldn't have to learn two names for one web server.
/// </para>
/// <para>
/// How each service gets its certificate differs, which is why this is more than a longer
/// <see cref="LinuxServices.KnownServices"/> list:
/// </para>
/// <list type="bullet">
/// <item><c>iis</c> binds by thumbprint and never needs key material, so the Azure Key Vault VM
/// extension's delivery into <c>Cert:\LocalMachine\My</c> is the whole job and the script only
/// rebinds the site.</item>
/// <item><c>apache2</c> is OpenSSL-based and reads PEM files. The extension imports the private key
/// as a CNG key with <c>CngExportPolicies.None</c> — verified on live Azure VMs, and not
/// configurable through the extension's <c>secretsManagementSettings</c> schema — so it can never be
/// exported out of the store into a PEM file. The Apache script therefore fetches the PFX from Key
/// Vault itself using the machine's own managed identity, exactly as the standalone
/// <c>agents/windows-iis/Renew-Cert.ps1</c> pull script always has. The bot still never transmits
/// certificate bytes, and this needs no RBAC beyond what the extension already requires.</item>
/// <item><c>rdgateway</c> (Remote Desktop Gateway) selects its certificate by thumbprint, exactly
/// like IIS, so the extension's store delivery is again the whole job and the script only points
/// the gateway at it and restarts the <c>TSGateway</c> service. It takes no parameters — a machine
/// has one gateway. It suits a stand-alone gateway.</item>
/// <item><c>rdsdeployment</c> is a whole Remote Desktop Services deployment — Gateway, Web Access,
/// Publishing and Redirector — set through its Connection Broker with <c>Set-RDCertificate</c>, which
/// has to pass the private key on to the other role servers. The extension's key is non-exportable,
/// so, like <c>apache2</c>, the script fetches the PFX from Key Vault itself with the machine's own
/// managed identity. Target the Connection Broker; the script changes only the roles the deployment
/// has and that are not already on the certificate.</item>
/// </list>
/// </remarks>
internal static class WindowsServices
{
    /// <summary>
    /// Key into <see cref="DistributionTarget.Parameters"/> for the JSON array of selected service
    /// ids (e.g. <c>["iis","apache2"]</c>). Same key name as
    /// <see cref="LinuxServices.ServicesParameter"/> — one target is only ever one OS, so the two
    /// never collide on a single row.
    /// </summary>
    internal const string ServicesParameter = "services";

    /// <summary>Key into <see cref="DistributionTarget.Parameters"/> for the IIS site to rebind.</summary>
    internal const string SiteNameParameter = "siteName";

    /// <summary>
    /// Key for the specific host header to scope an IIS rebind to. Blank/absent means every HTTPS
    /// binding on the site, regardless of host header.
    /// </summary>
    internal const string HostNameParameter = "hostName";

    /// <summary>
    /// Key for the Windows service name Apache is registered under. Blank uses
    /// <see cref="DefaultApacheServiceName"/>.
    /// </summary>
    internal const string ApacheServiceNameParameter = "apache2.serviceName";

    /// <summary>Key for where the full-chain PEM is written. Blank uses <see cref="DefaultApacheCertPath"/>.</summary>
    internal const string ApacheCertPathParameter = "apache2.certPath";

    /// <summary>Key for where the private-key PEM is written. Blank uses <see cref="DefaultApacheKeyPath"/>.</summary>
    internal const string ApacheKeyPathParameter = "apache2.keyPath";

    /// <summary>
    /// The service name the Apache Lounge builds install by default, and what
    /// <c>httpd.exe -k install</c> registers when given no <c>-n</c>.
    /// </summary>
    internal const string DefaultApacheServiceName = "Apache2.4";

    /// <summary>
    /// Default on-disk location for Apache's full-chain PEM, one directory per certificate
    /// (<c>{0}</c> is the certificate name). Defaulted rather than required so an operator points
    /// <c>SSLCertificateFile</c>/<c>SSLCertificateKeyFile</c> at these once and never touches the
    /// vhost again — the same "stable path that survives every renewal" property the Linux targets
    /// get for free from the extension's own symlink.
    /// </summary>
    internal const string DefaultApacheCertPath = "C:\\ProgramData\\AutoCert\\apache2\\{0}\\fullchain.pem";

    /// <inheritdoc cref="DefaultApacheCertPath"/>
    internal const string DefaultApacheKeyPath = "C:\\ProgramData\\AutoCert\\apache2\\{0}\\privkey.pem";

    /// <summary>Every service id this bot knows how to update on Windows today.</summary>
    internal static readonly IReadOnlyList<string> KnownServices = ["iis", "apache2", "rdgateway", "rdsdeployment"];

    /// <summary>
    /// Resolves the effective list of services for a Windows target, in precedence order:
    /// (1) an explicit <see cref="ServicesParameter"/> JSON array always wins, even on a legacy
    /// <c>*.windows.iis</c>-typed row — this is what lets an existing target be edited to add Apache
    /// without being deleted and recreated; (2) else a legacy per-web-server
    /// <see cref="DistributionTarget.TargetType"/> implies <c>iis</c>, but only when a site name is
    /// actually configured — which is exactly the condition those distributors tested inline before
    /// this type existed, so a legacy row behaves identically either way; (3) else empty, meaning
    /// extension-only delivery with no <c>runCommand</c> at all.
    /// </summary>
    internal static IReadOnlyList<string> ResolveServices(DistributionTarget target)
    {
        if (target.Parameters.TryGetValue(ServicesParameter, out var json) && !string.IsNullOrWhiteSpace(json))
        {
            var parsed = TryParseServices(json);
            if (parsed is not null)
            {
                return parsed;
            }
        }

        var isLegacyIisType =
            string.Equals(target.TargetType, WellKnownTargetTypes.ArcWindowsIis, StringComparison.OrdinalIgnoreCase)
            || string.Equals(target.TargetType, WellKnownTargetTypes.AzureVmWindowsIis, StringComparison.OrdinalIgnoreCase);

        if (isLegacyIisType
            && target.Parameters.TryGetValue(SiteNameParameter, out var siteName)
            && !string.IsNullOrWhiteSpace(siteName))
        {
            return ["iis"];
        }

        return [];
    }

    /// <summary>Resolves a target's Apache service name, falling back to <see cref="DefaultApacheServiceName"/>.</summary>
    internal static string ResolveApacheServiceName(DistributionTarget target)
        => target.Parameters.TryGetValue(ApacheServiceNameParameter, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : DefaultApacheServiceName;

    /// <summary>Resolves a target's full-chain PEM path, falling back to the per-certificate default.</summary>
    internal static string ResolveApacheCertPath(DistributionTarget target)
        => target.Parameters.TryGetValue(ApacheCertPathParameter, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : string.Format(CultureInfo.InvariantCulture, DefaultApacheCertPath, target.CertificateName);

    /// <summary>Resolves a target's private-key PEM path, falling back to the per-certificate default.</summary>
    internal static string ResolveApacheKeyPath(DistributionTarget target)
        => target.Parameters.TryGetValue(ApacheKeyPathParameter, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : string.Format(CultureInfo.InvariantCulture, DefaultApacheKeyPath, target.CertificateName);

    /// <summary>
    /// Serializes a service list for <see cref="DistributionTarget.Parameters"/>'s
    /// <see cref="ServicesParameter"/> entry — the write-side inverse of
    /// <see cref="ResolveServices"/>'s parameter-parsing branch.
    /// </summary>
    internal static string SerializeServices(IReadOnlyList<string> services)
        => JsonSerializer.Serialize(services);

    /// <summary>
    /// Parses a <see cref="ServicesParameter"/> JSON array into a de-duplicated, lowercased,
    /// order-preserving list. Returns <c>null</c> (rather than throwing) for malformed JSON or a
    /// non-array value, so a corrupt parameter falls back to legacy-type inference in
    /// <see cref="ResolveServices"/> instead of failing the whole distribution.
    /// </summary>
    private static IReadOnlyList<string>? TryParseServices(string json)
    {
        try
        {
            var raw = JsonSerializer.Deserialize<string[]>(json);
            if (raw is null)
            {
                return null;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>(raw.Length);
            foreach (var entry in raw)
            {
                var trimmed = entry?.Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(trimmed) || !seen.Add(trimmed))
                {
                    continue;
                }

                result.Add(trimmed);
            }

            return result;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
