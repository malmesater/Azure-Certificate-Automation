using AutoCert.Distribution.Registry;

namespace AutoCert.Distribution.Tests;

/// <summary>
/// In-memory <see cref="IDistributionTargetRegistry"/> for unit tests. Not thread-safe;
/// callers are expected to exercise it sequentially.
/// </summary>
internal sealed class InMemoryDistributionTargetRegistry : IDistributionTargetRegistry
{
    private readonly List<DistributionTarget> _entries = new();

    public IReadOnlyList<DistributionTarget> Entries => _entries;

    public Task<IReadOnlyList<DistributionTarget>> GetAllAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<DistributionTarget>>(_entries.ToArray());

    public Task<IReadOnlyList<DistributionTarget>> GetForCertificateAsync(string vaultName, string certificateName, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<DistributionTarget>>(
            _entries.Where(e =>
                string.Equals(e.CertificateName, certificateName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.VaultName, vaultName, StringComparison.OrdinalIgnoreCase)).ToArray());

    public Task<DistributionTarget?> GetAsync(string certificateName, string id, CancellationToken cancellationToken = default)
        => Task.FromResult(_entries.FirstOrDefault(e =>
            string.Equals(e.CertificateName, certificateName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(e.Id, id, StringComparison.Ordinal)));

    public Task AddAsync(DistributionTarget target, CancellationToken cancellationToken = default)
    {
        _entries.Add(target);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(DistributionTarget target, CancellationToken cancellationToken = default)
    {
        var idx = _entries.FindIndex(e => e.Id == target.Id);
        if (idx >= 0)
        {
            _entries[idx] = target;
        }
        else
        {
            _entries.Add(target);
        }
        return Task.CompletedTask;
    }

    public Task<bool> DeleteAsync(string certificateName, string id, CancellationToken cancellationToken = default)
    {
        var removed = _entries.RemoveAll(e =>
            string.Equals(e.CertificateName, certificateName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(e.Id, id, StringComparison.Ordinal));
        return Task.FromResult(removed > 0);
    }
}
