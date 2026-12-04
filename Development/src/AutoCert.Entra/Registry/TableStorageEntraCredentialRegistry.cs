using Azure;
using Azure.Data.Tables;

namespace AutoCert.Entra.Registry;

/// <summary>
/// Azure Table Storage-backed implementation of <see cref="IEntraCredentialRegistry"/>.
/// </summary>
/// <remarks>
/// <para>Partition key is the lowercased Graph object id so all registrations for one
/// application/service principal live in the same partition. Row key is the target id
/// (a GUID string) — mirrors <c>TableStorageDistributionTargetRegistry</c>'s scheme.</para>
/// </remarks>
public sealed class TableStorageEntraCredentialRegistry : IEntraCredentialRegistry
{
    private readonly TableClient _tableClient;
    private volatile bool _tableEnsured;

    /// <summary>Creates a new registry over the supplied <see cref="TableClient"/>.</summary>
    public TableStorageEntraCredentialRegistry(TableClient tableClient)
    {
        ArgumentNullException.ThrowIfNull(tableClient);
        _tableClient = tableClient;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EntraCredentialTarget>> GetForObjectAsync(string objectId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);

        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);

        var partitionKey = NormalizePartitionKey(objectId);
        var results = new List<EntraCredentialTarget>();

        await foreach (var entity in _tableClient.QueryAsync<TableEntity>(x => x.PartitionKey == partitionKey, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            results.Add(FromEntity(entity));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EntraCredentialTarget>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);

        var results = new List<EntraCredentialTarget>();

        await foreach (var entity in _tableClient.QueryAsync<TableEntity>(cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            results.Add(FromEntity(entity));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<EntraCredentialTarget?> GetAsync(string objectId, string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var response = await _tableClient.GetEntityAsync<TableEntity>(NormalizePartitionKey(objectId), id, cancellationToken: cancellationToken).ConfigureAwait(false);
            return FromEntity(response.Value);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task AddAsync(EntraCredentialTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);
        await _tableClient.AddEntityAsync(ToEntity(target), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task UpdateAsync(EntraCredentialTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);

        // Update, not upsert — see TableStorageDistributionTargetRegistry.UpdateAsync's remarks for
        // the full rationale. EntraCredentialActivities writes a target's last-run status back
        // through here from a rotation orchestration, so an upsert resurrected any target deleted
        // while that orchestration was still in flight.
        await _tableClient.UpdateEntityAsync(ToEntity(target), ETag.All, TableUpdateMode.Replace, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(string objectId, string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);

        var response = await _tableClient.DeleteEntityAsync(NormalizePartitionKey(objectId), id, cancellationToken: cancellationToken).ConfigureAwait(false);
        return response.Status is >= 200 and < 300;
    }

    private async ValueTask EnsureTableAsync(CancellationToken cancellationToken)
    {
        if (_tableEnsured)
        {
            return;
        }

        await _tableClient.CreateIfNotExistsAsync(cancellationToken).ConfigureAwait(false);
        _tableEnsured = true;
    }

    private static string NormalizePartitionKey(string objectId) => objectId.ToLowerInvariant();

    private static TableEntity ToEntity(EntraCredentialTarget target)
    {
        return new TableEntity(NormalizePartitionKey(target.ObjectId), target.Id)
        {
            ["ObjectId"] = target.ObjectId,
            ["AppId"] = target.AppId,
            ["DisplayName"] = target.DisplayName,
            ["Kind"] = target.Kind.ToString(),
            ["IsSubTenant"] = target.IsSubTenant,
            ["CredentialType"] = target.CredentialType.ToString(),
            ["CertificateName"] = target.CertificateName,
            ["RotateWithinDays"] = target.RotateWithinDays,
            ["CredentialLifetimeDays"] = target.CredentialLifetimeDays,
            ["CredentialNamePrefix"] = target.CredentialNamePrefix,
            ["Scope"] = target.Scope,
            ["Enabled"] = target.Enabled,
            ["CreatedAtUtc"] = target.CreatedAtUtc,
            ["UpdatedAtUtc"] = target.UpdatedAtUtc,
            ["LastOutcome"] = target.LastOutcome?.ToString(),
            ["LastRunUtc"] = target.LastRunUtc,
            ["LastError"] = target.LastError,
            ["CurrentKeyId"] = target.CurrentKeyId,
            ["CurrentExpiresAtUtc"] = target.CurrentExpiresAtUtc,
            ["PendingRemovalKeyId"] = target.PendingRemovalKeyId,
            ["PendingRemovalExpiresAtUtc"] = target.PendingRemovalExpiresAtUtc
        };
    }

    private static EntraCredentialTarget FromEntity(TableEntity entity)
    {
        return new EntraCredentialTarget
        {
            Id = entity.RowKey,
            ObjectId = entity.GetString("ObjectId") ?? entity.PartitionKey,
            AppId = entity.GetString("AppId") ?? string.Empty,
            DisplayName = entity.GetString("DisplayName") ?? string.Empty,
            Kind = Enum.TryParse<EntraCredentialKind>(entity.GetString("Kind"), out var kind) ? kind : EntraCredentialKind.AppRegistration,
            IsSubTenant = entity.GetBoolean("IsSubTenant") ?? false,
            CredentialType = Enum.TryParse<EntraCredentialType>(entity.GetString("CredentialType"), out var credentialType) ? credentialType : EntraCredentialType.Secret,
            CertificateName = entity.GetString("CertificateName"),
            RotateWithinDays = entity.GetInt32("RotateWithinDays") ?? 30,
            CredentialLifetimeDays = entity.GetInt32("CredentialLifetimeDays") ?? EntraCredentialTarget.DefaultCredentialLifetimeDays,
            CredentialNamePrefix = entity.GetString("CredentialNamePrefix"),
            Scope = entity.GetString("Scope"),
            Enabled = entity.GetBoolean("Enabled") ?? true,
            CreatedAtUtc = entity.GetDateTimeOffset("CreatedAtUtc") ?? DateTimeOffset.UtcNow,
            UpdatedAtUtc = entity.GetDateTimeOffset("UpdatedAtUtc") ?? DateTimeOffset.UtcNow,
            LastOutcome = Enum.TryParse<EntraCredentialOutcome>(entity.GetString("LastOutcome"), out var lastOutcome) ? lastOutcome : null,
            LastRunUtc = entity.GetDateTimeOffset("LastRunUtc"),
            LastError = entity.GetString("LastError"),
            CurrentKeyId = entity.GetString("CurrentKeyId"),
            CurrentExpiresAtUtc = entity.GetDateTimeOffset("CurrentExpiresAtUtc"),
            PendingRemovalKeyId = entity.GetString("PendingRemovalKeyId"),
            PendingRemovalExpiresAtUtc = entity.GetDateTimeOffset("PendingRemovalExpiresAtUtc")
        };
    }
}
