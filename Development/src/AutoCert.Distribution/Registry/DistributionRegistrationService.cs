using System.Text.Json;
using System.Text.RegularExpressions;

namespace AutoCert.Distribution.Registry;

/// <summary>
/// Facade over <see cref="IDistributionTargetRegistry"/> that validates inputs, assigns
/// server-controlled fields (id, timestamps), and returns the persisted registration.
/// HTTP handlers should always go through this service rather than the low-level registry.
/// </summary>
public sealed partial class DistributionRegistrationService
{
    private readonly IDistributionTargetRegistry _registry;

    public DistributionRegistrationService(IDistributionTargetRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
    }

    /// <summary>
    /// Lists registrations, optionally filtered by certificate name and/or vault name. Filtering by
    /// certificate name alone (no vault — the shape every caller used before multi-vault support
    /// existed) matches that name across every vault, not just the home one.
    /// </summary>
    public async Task<IReadOnlyList<DistributionTarget>> ListAsync(string? certificateName = null, string? vaultName = null, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(certificateName) && !string.IsNullOrWhiteSpace(vaultName))
        {
            return await _registry.GetForCertificateAsync(vaultName, certificateName, cancellationToken).ConfigureAwait(false);
        }

        var all = await _registry.GetAllAsync(cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(certificateName))
        {
            return all.Where(target => string.Equals(target.CertificateName, certificateName, StringComparison.OrdinalIgnoreCase)).ToArray();
        }

        if (!string.IsNullOrWhiteSpace(vaultName))
        {
            return all.Where(target => string.Equals(target.VaultName, vaultName, StringComparison.OrdinalIgnoreCase)).ToArray();
        }

        return all;
    }

    /// <summary>Gets a single registration by (certificateName, id), or null if it doesn't exist.</summary>
    public Task<DistributionTarget?> GetAsync(string certificateName, string id, CancellationToken cancellationToken = default)
        => _registry.GetAsync(certificateName, id, cancellationToken);

    /// <summary>
    /// Validates the supplied registration, assigns id/timestamps, persists it, and
    /// returns the stored entity.
    /// </summary>
    /// <exception cref="ArgumentException">When required fields are missing or invalid.</exception>
    /// <exception cref="DuplicateDistributionTargetException">When an identical registration already exists.</exception>
    public async Task<DistributionTarget> RegisterAsync(DistributionTargetRegistration request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validate(request);

        // Validated against the same case-insensitive view the distributor will actually read at
        // distribution time (see the Validate(targetType, parameters) overload) — validating the
        // raw, case-sensitive request dictionary instead would let a differently-cased key (e.g.
        // "SiteName") sail through here and still be picked up by AzureArcWindowsDistributor/
        // AzureVirtualMachineWindowsDistributor's own case-insensitive lookup later.
        var parameters = ToOrdinalIgnoreCase(request.Parameters);
        Validate(request.TargetType, parameters);

        var now = DateTimeOffset.UtcNow;
        var target = new DistributionTarget
        {
            Id = Guid.NewGuid().ToString("n"),
            CertificateName = request.CertificateName.Trim(),
            VaultName = (request.VaultName ?? string.Empty).Trim(),
            TargetType = request.TargetType.Trim(),
            SubscriptionId = (request.SubscriptionId ?? string.Empty).Trim(),
            ResourceGroup = (request.ResourceGroup ?? string.Empty).Trim(),
            ResourceName = (request.ResourceName ?? string.Empty).Trim(),
            Parameters = parameters,
            Tags = ToOrdinalIgnoreCase(request.Tags),
            Owners = ToOwnersList(request.Owners),
            Scope = NormalizeScope(request.Scope),
            Enabled = request.Enabled,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        // A double-clicked "Add" (or a retried request) sends the same registration twice. Both
        // rows would then fan out in the same orchestration and update the same machine/resource
        // concurrently, so reject an exact duplicate instead of storing it.
        var existing = await ListAsync(target.CertificateName, string.IsNullOrWhiteSpace(target.VaultName) ? null : target.VaultName, cancellationToken).ConfigureAwait(false);

        if (existing.Any(candidate => IsSameRegistration(candidate, target)))
        {
            throw new DuplicateDistributionTargetException(target.CertificateName, target.ResourceName);
        }

        await _registry.AddAsync(target, cancellationToken).ConfigureAwait(false);
        return target;
    }

    /// <summary>
    /// True when <paramref name="candidate"/> would do exactly what <paramref name="target"/> does:
    /// same certificate, vault, type and resource, and the same parameters (blank values ignored).
    /// Two targets on one resource that differ in a parameter — e.g. two IIS sites on one machine —
    /// are deliberately not duplicates.
    /// </summary>
    private static bool IsSameRegistration(DistributionTarget candidate, DistributionTarget target)
    {
        static bool Same(string left, string right) => string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);

        if (!Same(candidate.CertificateName, target.CertificateName)
            || !Same(candidate.TargetType, target.TargetType)
            || !Same(candidate.SubscriptionId, target.SubscriptionId)
            || !Same(candidate.ResourceGroup, target.ResourceGroup)
            || !Same(candidate.ResourceName, target.ResourceName))
        {
            return false;
        }

        // A blank vault means the home vault (see DistributionTarget.VaultName), so only two
        // explicit, different vault names make the registrations distinct.
        if (candidate.VaultName.Length > 0 && target.VaultName.Length > 0 && !Same(candidate.VaultName, target.VaultName))
        {
            return false;
        }

        var left = candidate.Parameters.Where(pair => !string.IsNullOrWhiteSpace(pair.Value)).ToDictionary(pair => pair.Key, pair => pair.Value.Trim(), StringComparer.OrdinalIgnoreCase);
        var right = target.Parameters.Where(pair => !string.IsNullOrWhiteSpace(pair.Value)).ToDictionary(pair => pair.Key, pair => pair.Value.Trim(), StringComparer.OrdinalIgnoreCase);

        return left.Count == right.Count
            && left.All(pair => right.TryGetValue(pair.Key, out var value) && string.Equals(value, pair.Value, StringComparison.Ordinal));
    }

    /// <summary>
    /// Applies an edit to an existing registration and returns the updated entity, or
    /// <c>null</c> if no registration with that (certificateName, id) exists. Only
    /// <see cref="DistributionTarget.ResourceGroup"/>/<see cref="DistributionTarget.ResourceName"/>/
    /// <see cref="DistributionTarget.SubscriptionId"/>/<see cref="DistributionTarget.Parameters"/>/
    /// <see cref="DistributionTarget.Tags"/>/<see cref="DistributionTarget.Enabled"/> are editable —
    /// id/certificateName/targetType are immutable (certificateName is the table partition key, so
    /// "changing" it would need a delete+insert, not an update). Last-run status fields are
    /// orchestration-owned and are carried over verbatim, not affected by this edit.
    /// </summary>
    /// <exception cref="ArgumentException">When a distributor-specific parameter is invalid.</exception>
    public async Task<DistributionTarget?> UpdateAsync(string certificateName, string id, DistributionTargetUpdate request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var existing = await _registry.GetAsync(certificateName, id, cancellationToken).ConfigureAwait(false);

        if (existing is null)
        {
            return null;
        }

        // Parameters is editable via this path too (SEC-02) — targetType is immutable, so it's
        // still the existing entity's, but re-validate against it every time the parameters change.
        var parameters = ToOrdinalIgnoreCase(request.Parameters);
        Validate(existing.TargetType, parameters);
        ValidateScope(request.Scope);

        var updated = new DistributionTarget
        {
            Id = existing.Id,
            CertificateName = existing.CertificateName,
            VaultName = existing.VaultName,
            TargetType = existing.TargetType,
            SubscriptionId = (request.SubscriptionId ?? string.Empty).Trim(),
            ResourceGroup = (request.ResourceGroup ?? string.Empty).Trim(),
            ResourceName = (request.ResourceName ?? string.Empty).Trim(),
            Parameters = parameters,
            Tags = ToOrdinalIgnoreCase(request.Tags),
            Owners = ToOwnersList(request.Owners),
            Scope = NormalizeScope(request.Scope),
            Enabled = request.Enabled,
            CreatedAtUtc = existing.CreatedAtUtc,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            LastOutcome = existing.LastOutcome,
            LastRunUtc = existing.LastRunUtc,
            LastError = existing.LastError
        };

        await _registry.UpdateAsync(updated, cancellationToken).ConfigureAwait(false);
        return updated;
    }

    /// <summary>Deletes a single registration. Returns <c>true</c> when a row was removed.</summary>
    public Task<bool> UnregisterAsync(string certificateName, string id, CancellationToken cancellationToken = default)
        => _registry.DeleteAsync(certificateName, id, cancellationToken);

    private static void Validate(DistributionTargetRegistration request)
    {
        if (string.IsNullOrWhiteSpace(request.CertificateName))
        {
            throw new ArgumentException("certificateName is required.", nameof(request));
        }

        // SEC-03: certificateName is interpolated, unquoted, into the Linux run-command wrapper
        // (RunCommandScripts.BuildLinuxWrapperScript) and into CERT_NAME="CERTIFICATE-NAME" in the
        // agent scripts — both double-quoted shell contexts where "$(...)"/backticks execute. Key
        // Vault itself already constrains certificate names to this exact shape, so today a target
        // only ever reaches a distributor if its name matches a real Key Vault certificate up to
        // letter case (targets are looked up by certificate name as the table partition key) — but
        // that's a side effect of the lookup, not a control here, and this method is where a
        // control belongs. Enforce it directly rather than relying on that lookup remaining the
        // only caller.
        if (!CertificateNameRegex().IsMatch(request.CertificateName.Trim()))
        {
            throw new ArgumentException("certificateName must be 1-127 characters and contain only letters, numbers, and hyphens.", nameof(request));
        }

        if (string.IsNullOrWhiteSpace(request.TargetType))
        {
            throw new ArgumentException("targetType is required.", nameof(request));
        }

        ValidateScope(request.Scope);
    }

    [GeneratedRegex("^[A-Za-z0-9-]{1,127}$")]
    private static partial Regex CertificateNameRegex();

    // Phase 40 Part 2: purely a shape/hygiene check here — this project has no visibility into
    // which scope names are actually configured on the Settings page (that's the App project).
    // A scope that doesn't match any configured scope group just makes the target invisible to
    // everyone until corrected, which is the fail-closed direction to err in. Case-insensitive
    // (NormalizeScope lowercases on write) so "Contoso" and "contoso" are the same scope.
    private static void ValidateScope(string? scope)
    {
        if (!string.IsNullOrWhiteSpace(scope) && !ScopeNameRegex().IsMatch(scope.Trim()))
        {
            throw new ArgumentException("scope must be 1-64 characters and contain only letters, numbers, and hyphens.", nameof(scope));
        }
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9-]{0,63}$")]
    private static partial Regex ScopeNameRegex();

    private static string? NormalizeScope(string? scope) =>
        string.IsNullOrWhiteSpace(scope) ? null : scope.Trim().ToLowerInvariant();

    // SEC-02: siteName/hostName eventually reach agents/windows-iis/Bind-Cert.ps1 on the target
    // machine. RunCommandScripts.RenderWindowsBindScript base64-encodes both before embedding them
    // in that script, so a value here can no longer execute as PowerShell regardless of content —
    // this allow-list is a second, independent layer: reject nonsense before it's ever persisted,
    // rather than relying solely on the encoding at the point of use. Keys mirror
    // AzureArcWindowsDistributor/AzureVirtualMachineWindowsDistributor's own
    // SiteNameParameter/HostNameParameter constants (both "siteName"/"hostName").
    // Includes both the unified ArcWindows/AzureVmWindows types and the legacy per-web-server ones —
    // an existing legacy-typed row can still be edited to add a "services" parameter (see
    // WindowsServices.ResolveServices), so it has to validate the same way.
    private static readonly string[] s_windowsTargetTypes =
    [
        WellKnownTargetTypes.ArcWindows,
        WellKnownTargetTypes.ArcWindowsIis,
        WellKnownTargetTypes.AzureVmWindows,
        WellKnownTargetTypes.AzureVmWindowsIis
    ];

    // serviceUser lands in the Key Vault extension's JSON settings object, not a shell string, so
    // it isn't an injection vector the way siteName was — this is a correctness/hygiene check
    // (reject something that clearly isn't a POSIX user/group name) rather than a security one.
    // Key mirrors AzureArcLinuxDistributor/AzureVirtualMachineLinuxDistributor's own
    // ServiceUserParameter constant ("serviceUser"). Includes both the unified ArcLinux/AzureVmLinux
    // types and the legacy per-webserver ones — an existing legacy-typed row can still be edited to
    // add a "services" parameter (see LinuxServices.ResolveServices), so it must validate too.
    private static readonly string[] s_linuxTargetTypes =
    [
        WellKnownTargetTypes.ArcLinux,
        WellKnownTargetTypes.ArcLinuxNginx,
        WellKnownTargetTypes.ArcLinuxApache2,
        WellKnownTargetTypes.AzureVmLinux,
        WellKnownTargetTypes.AzureVmLinuxNginx,
        WellKnownTargetTypes.AzureVmLinuxApache2
    ];

    private static void Validate(string targetType, IReadOnlyDictionary<string, string> parameters)
    {
        if (s_windowsTargetTypes.Contains(targetType, StringComparer.OrdinalIgnoreCase))
        {
            if (parameters.TryGetValue("siteName", out var siteName) && !string.IsNullOrWhiteSpace(siteName) && !IisSiteNameRegex().IsMatch(siteName.Trim()))
            {
                throw new ArgumentException("parameters.siteName must be 1-256 characters and contain only letters, numbers, spaces, periods, hyphens, and underscores.", nameof(parameters));
            }

            if (parameters.TryGetValue("hostName", out var hostName) && !string.IsNullOrWhiteSpace(hostName) && !IsValidDnsHostName(hostName.Trim()))
            {
                throw new ArgumentException("parameters.hostName must be a valid DNS host name.", nameof(parameters));
            }

            var windowsServices = ValidateServices(parameters, WindowsServices.ServicesParameter, WindowsServices.KnownServices, "[\"iis\",\"apache2\",\"rdgateway\",\"rdsdeployment\"]");

            // IIS binds by thumbprint, so unlike every other service the script cannot work out for
            // itself what to act on — without a site name there is nothing to rebind.
            if (windowsServices.Contains("iis", StringComparer.OrdinalIgnoreCase)
                && !(parameters.TryGetValue("siteName", out var iisSiteName) && !string.IsNullOrWhiteSpace(iisSiteName)))
            {
                throw new ArgumentException("parameters.siteName is required when 'iis' is one of parameters.services.", nameof(parameters));
            }

            // SEC-02: these three reach agents/windows-apache2/Reload-Cert.ps1 as PowerShell string
            // literals. RunCommandScripts.RenderWindowsApacheScript base64-encodes them, so a value
            // can't execute regardless of content; this is the independent second layer.
            if (parameters.TryGetValue(WindowsServices.ApacheServiceNameParameter, out var apacheService)
                && !string.IsNullOrWhiteSpace(apacheService)
                && !WindowsServiceNameRegex().IsMatch(apacheService.Trim()))
            {
                throw new ArgumentException($"parameters.{WindowsServices.ApacheServiceNameParameter} must be 1-256 characters and contain only letters, numbers, periods, hyphens, and underscores.", nameof(parameters));
            }

            foreach (var pathParameter in new[] { WindowsServices.ApacheCertPathParameter, WindowsServices.ApacheKeyPathParameter })
            {
                if (parameters.TryGetValue(pathParameter, out var path) && !string.IsNullOrWhiteSpace(path) && !WindowsAbsolutePathRegex().IsMatch(path.Trim()))
                {
                    throw new ArgumentException($"parameters.{pathParameter} must be an absolute Windows path on a local drive, e.g. C:\\Apache24\\conf\\ssl\\fullchain.pem.", nameof(parameters));
                }
            }

            return;
        }

        if (s_linuxTargetTypes.Contains(targetType, StringComparer.OrdinalIgnoreCase))
        {
            if (parameters.TryGetValue("serviceUser", out var serviceUser) && !string.IsNullOrWhiteSpace(serviceUser) && !PosixUserNameRegex().IsMatch(serviceUser.Trim()))
            {
                throw new ArgumentException("parameters.serviceUser must be 1-32 characters and look like a POSIX user/group name (lowercase letters, digits, underscores, and hyphens; starting with a letter or underscore).", nameof(parameters));
            }

            ValidateServices(parameters, LinuxServices.ServicesParameter, LinuxServices.KnownServices, "[\"nginx\",\"apache2\"]");
        }
    }

    /// <summary>
    /// Validates a target's <c>services</c> parameter against the known services for its OS, and
    /// returns the parsed list (empty when the parameter is absent or blank, which is the valid
    /// "extension-only delivery, no runCommand" state).
    /// </summary>
    private static IReadOnlyList<string> ValidateServices(
        IReadOnlyDictionary<string, string> parameters,
        string parameterName,
        IReadOnlyList<string> knownServices,
        string exampleJson)
    {
        if (!parameters.TryGetValue(parameterName, out var servicesJson) || string.IsNullOrWhiteSpace(servicesJson))
        {
            return [];
        }

        string[]? services;
        try
        {
            services = JsonSerializer.Deserialize<string[]>(servicesJson);
        }
        catch (JsonException)
        {
            throw new ArgumentException($"parameters.{parameterName} must be a JSON array of strings, e.g. {exampleJson}.", nameof(parameters));
        }

        if (services is null)
        {
            throw new ArgumentException($"parameters.{parameterName} must be a JSON array of strings, e.g. {exampleJson}.", nameof(parameters));
        }

        foreach (var service in services)
        {
            if (string.IsNullOrWhiteSpace(service) || !knownServices.Contains(service.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"parameters.{parameterName} contains an unknown service '{service}'. Known services: {string.Join(", ", knownServices)}.", nameof(parameters));
            }
        }

        return services;
    }

    [GeneratedRegex("^[0-9A-Za-z][0-9A-Za-z ._-]{0,255}$")]
    private static partial Regex IisSiteNameRegex();

    [GeneratedRegex("^[a-z_][a-z0-9_-]{0,31}$")]
    private static partial Regex PosixUserNameRegex();

    // Windows service names allow a fairly wide character set, but not the forward slash, backslash
    // or the shell metacharacters that would be the interesting ones to smuggle through.
    [GeneratedRegex("^[0-9A-Za-z][0-9A-Za-z._-]{0,255}$")]
    private static partial Regex WindowsServiceNameRegex();

    // A local absolute path only: drive letter, colon, backslash, then path characters. Deliberately
    // rejects UNC paths (\\server\share) — Apache's certificate and key belong on the machine's own
    // disk, where the ACL the reload script applies is what actually protects the private key; a
    // remote path silently moves that guarantee somewhere this bot can't reason about.
    [GeneratedRegex(@"^[A-Za-z]:\\[^<>:""|?*\r\n]{1,247}$")]
    private static partial Regex WindowsAbsolutePathRegex();

    private static bool IsValidDnsHostName(string value)
    {
        if (value.Length > 253)
        {
            return false;
        }

        foreach (var label in value.Split('.'))
        {
            if (label.Length is 0 or > 63 || !DnsLabelRegex().IsMatch(label))
            {
                return false;
            }
        }

        return true;
    }

    [GeneratedRegex("^[0-9A-Za-z](?:[0-9A-Za-z-]{0,61}[0-9A-Za-z])?$")]
    private static partial Regex DnsLabelRegex();

    private static IReadOnlyDictionary<string, string> ToOrdinalIgnoreCase(IReadOnlyDictionary<string, string>? source)
    {
        if (source is null || source.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        return new Dictionary<string, string>(source, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Trims each entry and drops blanks/duplicates, preserving first-seen order.</summary>
    private static IReadOnlyList<string> ToOwnersList(IReadOnlyList<string>? source)
    {
        if (source is null || source.Count == 0)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(source.Count);

        foreach (var owner in source)
        {
            var trimmed = owner?.Trim();

            if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        return result;
    }
}

/// <summary>
/// Client-facing shape used to register a new <see cref="DistributionTarget"/>.
/// Server assigns <c>id</c>, <c>createdAtUtc</c>, and <c>updatedAtUtc</c>.
/// </summary>
public sealed class DistributionTargetRegistration
{
    /// <summary>Key Vault certificate name whose renewals trigger this distribution.</summary>
    public required string CertificateName { get; init; }

    /// <summary>
    /// Name of the Key Vault the certificate lives in. Settable (unlike this class's other
    /// properties) because the HTTP handler defaults it to the bot's home vault after this object
    /// has already been deserialized from the request body — there is no vault selector in the web
    /// UI yet, so this is always null on the wire today.
    /// </summary>
    public string? VaultName { get; set; }

    /// <summary>Target-type discriminator. Use a value from <see cref="WellKnownTargetTypes"/>.</summary>
    public required string TargetType { get; init; }

    /// <summary>Optional subscription id of the target resource.</summary>
    public string? SubscriptionId { get; init; }

    /// <summary>Optional resource group of the target resource.</summary>
    public string? ResourceGroup { get; init; }

    /// <summary>Optional resource name (site, machine, etc.).</summary>
    public string? ResourceName { get; init; }

    /// <summary>Free-form distributor-specific parameters.</summary>
    public IReadOnlyDictionary<string, string>? Parameters { get; init; }

    /// <summary>Optional labels for grouping/filtering.</summary>
    public IReadOnlyDictionary<string, string>? Tags { get; init; }

    /// <summary>E-mail addresses of the people/team responsible for this automation.</summary>
    public IReadOnlyList<string>? Owners { get; init; }

    /// <summary>Optional scope name (Phase 40 Part 2) — see <see cref="DistributionTarget.Scope"/>.</summary>
    public string? Scope { get; init; }

    /// <summary>Registrations are enabled by default; disabled entries are skipped by orchestrations.</summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>
/// Client-facing shape used to edit an existing <see cref="DistributionTarget"/>. Unlike
/// <see cref="DistributionTargetRegistration"/>, this has no <c>certificateName</c>/<c>targetType</c>
/// — those are immutable once a target is created (see <see cref="DistributionRegistrationService.UpdateAsync"/>).
/// </summary>
public sealed class DistributionTargetUpdate
{
    /// <summary>Optional subscription id of the target resource.</summary>
    public string? SubscriptionId { get; init; }

    /// <summary>Optional resource group of the target resource.</summary>
    public string? ResourceGroup { get; init; }

    /// <summary>Optional resource name (site, machine, etc.).</summary>
    public string? ResourceName { get; init; }

    /// <summary>Free-form distributor-specific parameters.</summary>
    public IReadOnlyDictionary<string, string>? Parameters { get; init; }

    /// <summary>Optional labels for grouping/filtering.</summary>
    public IReadOnlyDictionary<string, string>? Tags { get; init; }

    /// <summary>E-mail addresses of the people/team responsible for this automation.</summary>
    public IReadOnlyList<string>? Owners { get; init; }

    /// <summary>Optional scope name (Phase 40 Part 2) — see <see cref="DistributionTarget.Scope"/>.</summary>
    public string? Scope { get; init; }

    /// <summary>Disabled targets are visible in the registry but skipped by orchestrations.</summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>
/// Thrown by <see cref="DistributionRegistrationService.RegisterAsync"/> when an identical
/// registration already exists, so the HTTP layer can answer 409 rather than 400.
/// </summary>
public sealed class DuplicateDistributionTargetException(string certificateName, string resourceName)
    : InvalidOperationException($"An identical automation already pushes '{certificateName}' to '{resourceName}'.")
{
}
