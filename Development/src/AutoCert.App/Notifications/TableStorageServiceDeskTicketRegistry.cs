using Azure;
using Azure.Data.Tables;

namespace AutoCert.App.Notifications;

/// <summary>
/// Azure Table Storage-backed <see cref="IServiceDeskTicketRegistry"/>. Partition key is the
/// service desk target id, row key the correlation key — so one row per open problem per target,
/// and clearing a problem is a point delete rather than a scan.
/// </summary>
internal sealed class TableStorageServiceDeskTicketRegistry(TableClient tableClient) : IServiceDeskTicketRegistry
{
    private const string TicketIdColumn = "TicketId";
    private const string OpenedAtColumn = "OpenedAtUtc";

    private volatile bool _tableEnsured;

    public async Task<ServiceDeskTicketRecord?> GetAsync(string targetId, string correlationKey, CancellationToken cancellationToken = default)
    {
        await EnsureTableAsync(cancellationToken);

        try
        {
            var entity = await tableClient.GetEntityAsync<TableEntity>(Key(targetId), Key(correlationKey), cancellationToken: cancellationToken);

            return new ServiceDeskTicketRecord(
                targetId,
                correlationKey,
                entity.Value.GetString(TicketIdColumn),
                entity.Value.GetDateTimeOffset(OpenedAtColumn) ?? DateTimeOffset.UtcNow);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task UpsertAsync(ServiceDeskTicketRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        await EnsureTableAsync(cancellationToken);

        var entity = new TableEntity(Key(record.TargetId), Key(record.CorrelationKey))
        {
            [TicketIdColumn] = record.TicketId,
            [OpenedAtColumn] = record.OpenedAtUtc
        };

        await tableClient.UpsertEntityAsync(entity, TableUpdateMode.Replace, cancellationToken);
    }

    public async Task RemoveAsync(string targetId, string correlationKey, CancellationToken cancellationToken = default)
    {
        await EnsureTableAsync(cancellationToken);

        await tableClient.DeleteEntityAsync(Key(targetId), Key(correlationKey), cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Table Storage rejects <c>/</c>, <c>\</c>, <c>#</c>, <c>?</c> and control characters in keys,
    /// and a correlation key is built from certificate and object names that can contain them.
    /// </summary>
    private static string Key(string value)
    {
        Span<char> buffer = value.Length <= 256 ? stackalloc char[value.Length] : new char[value.Length];

        for (var i = 0; i < value.Length; i++)
        {
            var character = value[i];

            buffer[i] = character is '/' or '\\' or '#' or '?' || char.IsControl(character) ? '_' : character;
        }

        return new string(buffer);
    }

    private async Task EnsureTableAsync(CancellationToken cancellationToken)
    {
        if (_tableEnsured)
        {
            return;
        }

        await tableClient.CreateIfNotExistsAsync(cancellationToken);

        _tableEnsured = true;
    }
}
