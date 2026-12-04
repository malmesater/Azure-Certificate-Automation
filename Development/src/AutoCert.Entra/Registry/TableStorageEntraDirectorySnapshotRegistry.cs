using System.Text.Json;

using Azure.Data.Tables;

namespace AutoCert.Entra.Registry;

/// <summary>
/// Azure Table Storage-backed implementation of <see cref="IEntraDirectorySnapshotRegistry"/>.
/// </summary>
/// <remarks>
/// <para>Partition key is <see cref="EntraCredentialKind"/> (so App Registrations and Enterprise
/// Applications live in separate partitions, mirroring the two HTTP endpoints that read them).
/// Row key is the lowercased Graph object id — one row per object, upserted/removed wholesale on
/// every sync via <see cref="ReplaceAllAsync"/> so the table never accumulates objects that no
/// longer exist in the tenant.</para>
/// </remarks>
public sealed class TableStorageEntraDirectorySnapshotRegistry : IEntraDirectorySnapshotRegistry
{
    /// <summary>Azure Table Storage's own limit on transactional batch size.</summary>
    private const int MaxBatchSize = 100;

    private readonly TableClient _tableClient;
    private volatile bool _tableEnsured;

    /// <summary>Creates a new registry over the supplied <see cref="TableClient"/>.</summary>
    public TableStorageEntraDirectorySnapshotRegistry(TableClient tableClient)
    {
        ArgumentNullException.ThrowIfNull(tableClient);
        _tableClient = tableClient;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EntraDirectorySnapshotEntry>> GetAsync(EntraCredentialKind kind, CancellationToken cancellationToken = default)
    {
        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);

        var partitionKey = kind.ToString();
        var results = new List<EntraDirectorySnapshotEntry>();

        await foreach (var entity in _tableClient.QueryAsync<TableEntity>(x => x.PartitionKey == partitionKey, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            results.Add(FromEntity(entity));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task ReplaceAllAsync(EntraCredentialKind kind, IReadOnlyList<EntraDirectorySnapshotEntry> entries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);

        await EnsureTableAsync(cancellationToken).ConfigureAwait(false);

        var partitionKey = kind.ToString();
        var existingRowKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await foreach (var entity in _tableClient.QueryAsync<TableEntity>(x => x.PartitionKey == partitionKey, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            existingRowKeys.Add(entity.RowKey);
        }

        var currentRowKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var actions = new List<TableTransactionAction>();

        foreach (var entry in entries)
        {
            var rowKey = NormalizeRowKey(entry.ObjectId);
            currentRowKeys.Add(rowKey);
            actions.Add(new TableTransactionAction(TableTransactionActionType.UpsertReplace, ToEntity(entry, partitionKey, rowKey)));
        }

        foreach (var staleRowKey in existingRowKeys)
        {
            if (!currentRowKeys.Contains(staleRowKey))
            {
                actions.Add(new TableTransactionAction(TableTransactionActionType.Delete, new TableEntity(partitionKey, staleRowKey)));
            }
        }

        for (var i = 0; i < actions.Count; i += MaxBatchSize)
        {
            var batch = actions.Skip(i).Take(MaxBatchSize).ToArray();

            if (batch.Length > 0)
            {
                await _tableClient.SubmitTransactionAsync(batch, cancellationToken).ConfigureAwait(false);
            }
        }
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

    private static string NormalizeRowKey(string objectId) => objectId.ToLowerInvariant();

    private static TableEntity ToEntity(EntraDirectorySnapshotEntry entry, string partitionKey, string rowKey)
    {
        return new TableEntity(partitionKey, rowKey)
        {
            ["ObjectId"] = entry.ObjectId,
            ["AppId"] = entry.AppId,
            ["DisplayName"] = entry.DisplayName,
            ["IsOwnedByBot"] = entry.IsOwnedByBot,
            ["IsAppProxy"] = entry.IsAppProxy,
            ["ApplicationType"] = entry.ApplicationType?.ToString(),
            ["IsSubTenant"] = entry.IsSubTenant,
            ["TenantName"] = entry.TenantName,
            ["SecretsJson"] = JsonSerializer.Serialize(entry.Secrets),
            ["CertificatesJson"] = JsonSerializer.Serialize(entry.Certificates),
            ["OwnersJson"] = JsonSerializer.Serialize(entry.Owners),
            ["SyncedAtUtc"] = entry.SyncedAtUtc
        };
    }

    private static EntraDirectorySnapshotEntry FromEntity(TableEntity entity)
    {
        return new EntraDirectorySnapshotEntry(
            Enum.TryParse<EntraCredentialKind>(entity.PartitionKey, out var kind) ? kind : EntraCredentialKind.AppRegistration,
            entity.GetString("ObjectId") ?? entity.RowKey,
            entity.GetString("AppId") ?? string.Empty,
            entity.GetString("DisplayName") ?? string.Empty,
            entity.GetBoolean("IsOwnedByBot") ?? false,
            entity.GetBoolean("IsAppProxy") ?? false,
            DeserializeCredentials(entity.GetString("SecretsJson")),
            DeserializeCredentials(entity.GetString("CertificatesJson")),
            entity.GetDateTimeOffset("SyncedAtUtc") ?? DateTimeOffset.MinValue,
            Enum.TryParse<EntraApplicationType>(entity.GetString("ApplicationType"), out var applicationType) ? applicationType : null,
            entity.GetBoolean("IsSubTenant") ?? false,
            entity.GetString("TenantName") ?? "This tenant",
            DeserializeOwners(entity.GetString("OwnersJson")));
    }

    private static IReadOnlyList<EntraOwnerSummary> DeserializeOwners(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<IReadOnlyList<EntraOwnerSummary>>(json) ?? [];
    }

    private static IReadOnlyList<EntraCredentialSummary> DeserializeCredentials(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<IReadOnlyList<EntraCredentialSummary>>(json) ?? [];
    }
}
