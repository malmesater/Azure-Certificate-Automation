using AutoCert.App.Providers;

namespace AutoCert.App.Tests;

internal sealed class TestDnsProvider(
    string name,
    IReadOnlyList<DnsZone>? zoneDefinitions = null,
    Exception? exception = null,
    TimeSpan? propagationDelay = null,
    bool supportsCustomDomainProvisioning = false) : IDnsProvider
{
    public string Name { get; } = name;

    public TimeSpan PropagationDelay { get; } = propagationDelay ?? TimeSpan.Zero;

    public bool SupportsCustomDomainProvisioning { get; } = supportsCustomDomainProvisioning;

    public List<(string RelativeRecordName, string TargetHostName)> CreatedCnameRecords { get; } = [];

    public List<(string RelativeRecordName, string[] Values)> CreatedTxtRecords { get; } = [];

    public Task<IReadOnlyList<DnsZone>> ListZonesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (exception is not null)
        {
            throw exception;
        }

        return Task.FromResult<IReadOnlyList<DnsZone>>(zoneDefinitions?.Select(CreateZone).ToArray() ?? []);
    }

    public Task CreateTxtRecordAsync(DnsZone zone, string relativeRecordName, string[] values, CancellationToken cancellationToken = default)
    {
        CreatedTxtRecords.Add((relativeRecordName, values));
        return Task.CompletedTask;
    }

    public Task DeleteTxtRecordAsync(DnsZone zone, string relativeRecordName, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task CreateCnameRecordAsync(DnsZone zone, string relativeRecordName, string targetHostName, CancellationToken cancellationToken = default)
    {
        CreatedCnameRecords.Add((relativeRecordName, targetHostName));
        return Task.CompletedTask;
    }

    private DnsZone CreateZone(DnsZone zoneDefinition)
    {
        return new DnsZone(this)
        {
            Id = zoneDefinition.Id,
            Name = zoneDefinition.Name,
            NameServers = zoneDefinition.NameServers
        };
    }
}
