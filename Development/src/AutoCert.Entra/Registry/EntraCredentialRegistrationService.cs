using System.Text.RegularExpressions;

namespace AutoCert.Entra.Registry;

/// <summary>
/// Facade over <see cref="IEntraCredentialRegistry"/> that validates inputs, assigns
/// server-controlled fields (id, timestamps), and returns the persisted registration.
/// HTTP handlers should always go through this service rather than the low-level registry.
/// </summary>
public sealed partial class EntraCredentialRegistrationService
{
    private readonly IEntraCredentialRegistry _registry;

    public EntraCredentialRegistrationService(IEntraCredentialRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
    }

    /// <summary>Lists registrations, optionally filtered by Graph object id.</summary>
    public Task<IReadOnlyList<EntraCredentialTarget>> ListAsync(string? objectId = null, CancellationToken cancellationToken = default)
    {
        return string.IsNullOrWhiteSpace(objectId)
            ? _registry.GetAllAsync(cancellationToken)
            : _registry.GetForObjectAsync(objectId, cancellationToken);
    }

    /// <summary>Gets a single registration by (objectId, id), or null if it doesn't exist.</summary>
    public Task<EntraCredentialTarget?> GetAsync(string objectId, string id, CancellationToken cancellationToken = default)
        => _registry.GetAsync(objectId, id, cancellationToken);

    /// <summary>
    /// Validates the supplied registration, assigns id/timestamps, persists it, and
    /// returns the stored entity.
    /// </summary>
    /// <exception cref="ArgumentException">When required fields are missing or invalid.</exception>
    public async Task<EntraCredentialTarget> RegisterAsync(EntraCredentialRegistration request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validate(request);

        var now = DateTimeOffset.UtcNow;
        var target = new EntraCredentialTarget
        {
            Id = Guid.NewGuid().ToString("n"),
            ObjectId = request.ObjectId.Trim(),
            AppId = request.AppId.Trim(),
            DisplayName = (request.DisplayName ?? string.Empty).Trim(),
            Kind = request.Kind,
            IsSubTenant = request.IsSubTenant,
            CredentialType = request.CredentialType,
            CertificateName = request.CredentialType is EntraCredentialType.Certificate or EntraCredentialType.AppProxyCertificate
                ? request.CertificateName!.Trim()
                : null,
            RotateWithinDays = request.RotateWithinDays,
            CredentialLifetimeDays = request.CredentialLifetimeDays,
            CredentialNamePrefix = NormalizeCredentialNamePrefix(request.CredentialNamePrefix),
            Scope = NormalizeScope(request.Scope),
            Enabled = request.Enabled,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        await _registry.AddAsync(target, cancellationToken).ConfigureAwait(false);
        return target;
    }

    /// <summary>
    /// Applies an edit to an existing registration and returns the updated entity, or
    /// <c>null</c> if no registration with that (objectId, id) exists. Only
    /// <see cref="EntraCredentialTarget.RotateWithinDays"/>/<see cref="EntraCredentialTarget.CredentialLifetimeDays"/>/
    /// <see cref="EntraCredentialTarget.Enabled"/> are editable — id/objectId/appId/kind/credentialType
    /// are immutable once created. Last-run and current-credential bookkeeping are
    /// orchestration-owned and carried over verbatim.
    /// </summary>
    public async Task<EntraCredentialTarget?> UpdateAsync(string objectId, string id, EntraCredentialUpdate request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateLifetime(request.CredentialLifetimeDays);
        ValidateCredentialNamePrefix(request.CredentialNamePrefix);
        ValidateScope(request.Scope);

        var existing = await _registry.GetAsync(objectId, id, cancellationToken).ConfigureAwait(false);

        if (existing is null)
        {
            return null;
        }

        var updated = new EntraCredentialTarget
        {
            Id = existing.Id,
            ObjectId = existing.ObjectId,
            AppId = existing.AppId,
            DisplayName = existing.DisplayName,
            Kind = existing.Kind,
            IsSubTenant = existing.IsSubTenant,
            CredentialType = existing.CredentialType,
            CertificateName = existing.CertificateName,
            RotateWithinDays = request.RotateWithinDays,
            CredentialLifetimeDays = request.CredentialLifetimeDays,
            CredentialNamePrefix = NormalizeCredentialNamePrefix(request.CredentialNamePrefix),
            Scope = NormalizeScope(request.Scope),
            Enabled = request.Enabled,
            CreatedAtUtc = existing.CreatedAtUtc,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            LastOutcome = existing.LastOutcome,
            LastRunUtc = existing.LastRunUtc,
            LastError = existing.LastError,
            CurrentKeyId = existing.CurrentKeyId,
            CurrentExpiresAtUtc = existing.CurrentExpiresAtUtc
        };

        await _registry.UpdateAsync(updated, cancellationToken).ConfigureAwait(false);
        return updated;
    }

    /// <summary>Deletes a single registration. Returns <c>true</c> when a row was removed.</summary>
    public Task<bool> UnregisterAsync(string objectId, string id, CancellationToken cancellationToken = default)
        => _registry.DeleteAsync(objectId, id, cancellationToken);

    private static void Validate(EntraCredentialRegistration request)
    {
        if (string.IsNullOrWhiteSpace(request.ObjectId))
        {
            throw new ArgumentException("objectId is required.", nameof(request));
        }

        if (string.IsNullOrWhiteSpace(request.AppId))
        {
            throw new ArgumentException("appId is required.", nameof(request));
        }

        if (request.RotateWithinDays <= 0)
        {
            throw new ArgumentException("rotateWithinDays must be greater than zero.", nameof(request));
        }

        if (request.CredentialType is EntraCredentialType.Certificate or EntraCredentialType.AppProxyCertificate &&
            string.IsNullOrWhiteSpace(request.CertificateName))
        {
            throw new ArgumentException($"certificateName is required when credentialType is {request.CredentialType}.", nameof(request));
        }

        if (request.CredentialType == EntraCredentialType.AppProxyCertificate && request.Kind != EntraCredentialKind.AppRegistration)
        {
            throw new ArgumentException("credentialType AppProxyCertificate only applies to App Registrations, not Enterprise Applications.", nameof(request));
        }

        ValidateLifetime(request.CredentialLifetimeDays);
        ValidateCredentialNamePrefix(request.CredentialNamePrefix);
        ValidateScope(request.Scope);
    }

    private static void ValidateLifetime(int credentialLifetimeDays)
    {
        if (!EntraCredentialTarget.AllowedCredentialLifetimeDays.Contains(credentialLifetimeDays))
        {
            throw new ArgumentException(
                $"credentialLifetimeDays must be one of: {string.Join(", ", EntraCredentialTarget.AllowedCredentialLifetimeDays)}.",
                nameof(credentialLifetimeDays));
        }
    }

    // Graph's PasswordCredential.DisplayName caps at 90 characters; the bot always appends
    // "-yyyy-MM-dd" (11 characters), so the prefix itself is capped well under that with room to
    // spare rather than right up against Graph's own limit.
    private const int MaxCredentialNamePrefixLength = 60;

    private static void ValidateCredentialNamePrefix(string? credentialNamePrefix)
    {
        if (!string.IsNullOrWhiteSpace(credentialNamePrefix) && credentialNamePrefix.Trim().Length > MaxCredentialNamePrefixLength)
        {
            throw new ArgumentException(
                $"credentialNamePrefix must be {MaxCredentialNamePrefixLength} characters or fewer.",
                nameof(credentialNamePrefix));
        }
    }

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

    private static string? NormalizeCredentialNamePrefix(string? credentialNamePrefix) =>
        string.IsNullOrWhiteSpace(credentialNamePrefix) ? null : credentialNamePrefix.Trim();
}

/// <summary>
/// Client-facing shape used to register a new <see cref="EntraCredentialTarget"/>.
/// Server assigns <c>id</c>, <c>createdAtUtc</c>, and <c>updatedAtUtc</c>.
/// </summary>
public sealed class EntraCredentialRegistration
{
    /// <summary>Graph object id of the application or service principal.</summary>
    public required string ObjectId { get; init; }

    /// <summary>Client id (appId) of the application/service principal.</summary>
    public required string AppId { get; init; }

    /// <summary>Optional display name, captured for the UI without another Graph round-trip.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Whether <see cref="ObjectId"/> is an application or a service-principal-only object.</summary>
    public required EntraCredentialKind Kind { get; init; }

    /// <summary>
    /// Whether <see cref="ObjectId"/> lives in the configured sub-tenant rather than the bot's own
    /// home tenant — see <see cref="EntraSubTenantOptions"/>. Defaults to <see langword="false"/>.
    /// </summary>
    public bool IsSubTenant { get; init; }

    /// <summary>Whether this registration rotates a client secret or a certificate.</summary>
    public required EntraCredentialType CredentialType { get; init; }

    /// <summary>
    /// Name of the Key Vault certificate (from the Certificates page) to attach as a keyCredential.
    /// Required when <see cref="CredentialType"/> is <see cref="EntraCredentialType.Certificate"/>; ignored otherwise.
    /// </summary>
    public string? CertificateName { get; init; }

    /// <summary>Rotate the credential when it is within this many days of its expiry.</summary>
    public int RotateWithinDays { get; init; } = 30;

    /// <summary>
    /// How long a newly-added client secret credential is valid for, in days. Only meaningful
    /// when <see cref="CredentialType"/> is <see cref="EntraCredentialType.Secret"/>. Must be one
    /// of <see cref="EntraCredentialTarget.AllowedCredentialLifetimeDays"/>.
    /// </summary>
    public int CredentialLifetimeDays { get; init; } = 180;

    /// <summary>Optional secret name prefix — see <see cref="EntraCredentialTarget.CredentialNamePrefix"/>.</summary>
    public string? CredentialNamePrefix { get; init; }

    /// <summary>Optional scope name (Phase 40 Part 2) — see <see cref="EntraCredentialTarget.Scope"/>.</summary>
    public string? Scope { get; init; }

    /// <summary>Registrations are enabled by default; disabled entries are skipped by the rotation orchestrator.</summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>
/// Client-facing shape used to edit an existing <see cref="EntraCredentialTarget"/>. Unlike
/// <see cref="EntraCredentialRegistration"/>, this has no <c>objectId</c>/<c>appId</c>/<c>kind</c>/
/// <c>credentialType</c> — those are immutable once a target is created.
/// </summary>
public sealed class EntraCredentialUpdate
{
    /// <summary>Rotate the credential when it is within this many days of its expiry.</summary>
    public int RotateWithinDays { get; init; } = 30;

    /// <summary>
    /// How long a newly-added client secret credential is valid for, in days. Only meaningful
    /// when the target's credential type is <see cref="EntraCredentialType.Secret"/>. Must be one
    /// of <see cref="EntraCredentialTarget.AllowedCredentialLifetimeDays"/>.
    /// </summary>
    public int CredentialLifetimeDays { get; init; } = 180;

    /// <summary>Optional secret name prefix — see <see cref="EntraCredentialTarget.CredentialNamePrefix"/>.</summary>
    public string? CredentialNamePrefix { get; init; }

    /// <summary>Optional scope name (Phase 40 Part 2) — see <see cref="EntraCredentialTarget.Scope"/>.</summary>
    public string? Scope { get; init; }

    /// <summary>Disabled targets are visible in the registry but skipped by the rotation orchestrator.</summary>
    public bool Enabled { get; init; } = true;
}
