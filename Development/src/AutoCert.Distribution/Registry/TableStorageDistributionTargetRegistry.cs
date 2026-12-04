using System.Text.Json;

using Azure;
using Azure.Data.Tables;

namespace AutoCert.Distribution.Registry;

/// <summary>
/// Azure Table Storage-backed implementation of <see cref="IDistributionTargetRegistry"/>.
/// </summary>
/// <remarks>
/// <para>Partition key is the lowercased certificate name so all registrations for one
/// certificate live in the same partition and can be read with a single point-query.
/// Row key is the target id (a GUID string).</para>
/// <para><see cref="DistributionTarget.Parameters"/> and <see cref="DistributionTarget.Tags"/>
/// are stored as JSON strings because Table Storage has no native dictionary type.</para>
/// </remarks>
public sealed class TableStorageDistributionTargetRegistry : IDistributionTargetRegistry
{
    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly TableClient _tableClient;
    private readonly string _legacyDefaultVaultName;
    private volatile bool _tableEnsured;

    /// <summary>
    /// Creates a new registry over the supplied <see cref="TableClient"/>.
    /// </summary>
    /// <param name="legacyDefaultVaultName">
    /// The bot's home vault name — substituted for a stored <see cref="DistributionTarget.VaultName"/>
    /// that is blank (every registration written before multi-vault support existed), so those rows
    /// keep matching home-vault lookups without a data migration. Optional only for callers (tests)
    /// that don't exercise vault filtering at all.
    /// </param>
    public TableStorageDistributionTargetRegistry(TableClient tableClient, string? legacyDefaultVaultName = null)
    {
        ArgumentNullException.ThrowIfNull(tableClient);
        _tableClient = tableClient;
        _legacyDefaultVaultName = legacyDefaultVaultName ?? string.Empty;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DistributionTarget>> GetForCertificateAsync(string vaultName, string certificateName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultName);
        ArgumentException.ThrowIfNullOrWhiteSpace(certificateName);

        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);

        var partitionKey = NormalizePartitionKey(certificateName);
        var results = new List<DistributionTarget>();

        // The partition key is deliberately still just the certificate name (unchanged from before
        // multi-vault support), not a vault+name composite — changing it would silently strand every
        // pre-existing registration under a partition key this query would never look for. Two
        // different vaults' same-named certificates sharing one partition is fine: the vault filter
        // below still keeps their fan-out sets correctly separate, it just costs a client-side filter
        // instead of a narrower server-side query — negligible for how rarely that name collision happens.
        await foreach (var entity in _tableClient.QueryAsync<TableEntity>(x => x.PartitionKey == partitionKey, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            var target = FromEntity(entity);

            if (string.Equals(target.VaultName, vaultName, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(target);
            }
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DistributionTarget>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);

        var results = new List<DistributionTarget>();

        await foreach (var entity in _tableClient.QueryAsync<TableEntity>(cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            results.Add(FromEntity(entity));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<DistributionTarget?> GetAsync(string certificateName, string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(certificateName);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var response = await _tableClient.GetEntityAsync<TableEntity>(NormalizePartitionKey(certificateName), id, cancellationToken: cancellationToken).ConfigureAwait(false);
            return FromEntity(response.Value);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task AddAsync(DistributionTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);
        await _tableClient.AddEntityAsync(ToEntity(target), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task UpdateAsync(DistributionTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);

        // Deliberately an update, not an upsert: this must never re-create a row that was deleted
        // meanwhile. The distribution activities write a target's last-run status back through here
        // on every attempt and on every poll of a long-running one (see AutoCert.App's
        // DistributionActivities.DistributeToTarget/CheckDistributionStatus), each carrying the
        // orchestration's own serialized copy of the target. As an upsert, that resurrected any
        // target deleted while one of its orchestrations was still in flight — complete with its
        // original id and field values — most visibly right after a deploy, when dehydrated
        // orchestrations resume and poll again. ETag.All means "whichever version is stored", so
        // concurrent status writes still don't fight each other; only a row that no longer exists
        // is rejected, as a 404 the caller already handles.
        await _tableClient.UpdateEntityAsync(ToEntity(target), ETag.All, TableUpdateMode.Replace, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(string certificateName, string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(certificateName);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);

        var response = await _tableClient.DeleteEntityAsync(NormalizePartitionKey(certificateName), id, cancellationToken: cancellationToken).ConfigureAwait(false);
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

    private static string NormalizePartitionKey(string certificateName) => certificateName.ToLowerInvariant();

    private static TableEntity ToEntity(DistributionTarget target)
    {
        return new TableEntity(NormalizePartitionKey(target.CertificateName), target.Id)
        {
            ["CertificateName"] = target.CertificateName,
            ["VaultName"] = target.VaultName,
            ["TargetType"] = target.TargetType,
            ["SubscriptionId"] = target.SubscriptionId,
            ["ResourceGroup"] = target.ResourceGroup,
            ["ResourceName"] = target.ResourceName,
            ["ParametersJson"] = JsonSerializer.Serialize(target.Parameters, s_jsonOptions),
            ["TagsJson"] = JsonSerializer.Serialize(target.Tags, s_jsonOptions),
            ["OwnersJson"] = JsonSerializer.Serialize(target.Owners, s_jsonOptions),
            ["Scope"] = target.Scope,
            ["Enabled"] = target.Enabled,
            ["CreatedAtUtc"] = target.CreatedAtUtc,
            ["UpdatedAtUtc"] = target.UpdatedAtUtc,
            ["LastOutcome"] = target.LastOutcome?.ToString(),
            ["LastRunUtc"] = target.LastRunUtc,
            ["LastError"] = target.LastError
        };
    }

    private DistributionTarget FromEntity(TableEntity entity)
    {
        var vaultName = entity.GetString("VaultName");

        return new DistributionTarget
        {
            Id = entity.RowKey,
            CertificateName = entity.GetString("CertificateName") ?? entity.PartitionKey,
            VaultName = string.IsNullOrEmpty(vaultName) ? _legacyDefaultVaultName : vaultName,
            TargetType = entity.GetString("TargetType") ?? string.Empty,
            SubscriptionId = entity.GetString("SubscriptionId") ?? string.Empty,
            ResourceGroup = entity.GetString("ResourceGroup") ?? string.Empty,
            ResourceName = entity.GetString("ResourceName") ?? string.Empty,
            Parameters = DeserializeDictionary(entity.GetString("ParametersJson")),
            Tags = DeserializeDictionary(entity.GetString("TagsJson")),
            Owners = DeserializeOwners(entity.GetString("OwnersJson")),
            Scope = entity.GetString("Scope"),
            Enabled = entity.GetBoolean("Enabled") ?? true,
            CreatedAtUtc = entity.GetDateTimeOffset("CreatedAtUtc") ?? DateTimeOffset.UtcNow,
            UpdatedAtUtc = entity.GetDateTimeOffset("UpdatedAtUtc") ?? DateTimeOffset.UtcNow,
            LastOutcome = Enum.TryParse<DistributionOutcome>(entity.GetString("LastOutcome"), out var lastOutcome) ? lastOutcome : null,
            LastRunUtc = entity.GetDateTimeOffset("LastRunUtc"),
            LastError = entity.GetString("LastError")
        };
    }

    private static IReadOnlyDictionary<string, string> DeserializeDictionary(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json, s_jsonOptions) ?? [];
        return new Dictionary<string, string>(dict, StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<string> DeserializeOwners(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<IReadOnlyList<string>>(json, s_jsonOptions) ?? [];
    }
}
