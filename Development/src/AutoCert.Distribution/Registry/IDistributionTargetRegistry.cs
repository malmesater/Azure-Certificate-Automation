namespace AutoCert.Distribution.Registry;

/// <summary>
/// Storage-agnostic contract for reading and writing <see cref="DistributionTarget"/>
/// registrations. The default implementation is
/// <see cref="TableStorageDistributionTargetRegistry"/> against Azure Table Storage.
/// </summary>
public interface IDistributionTargetRegistry
{
    /// <summary>
    /// Returns every registration for the given vault + certificate name, case-insensitive.
    /// Implementations are expected to normalize a stored blank <see cref="DistributionTarget.VaultName"/>
    /// (written before multi-vault support existed) to the bot's home vault before filtering, so
    /// pre-existing registrations keep matching home-vault lookups unchanged.
    /// </summary>
    Task<IReadOnlyList<DistributionTarget>> GetForCertificateAsync(string vaultName, string certificateName, CancellationToken cancellationToken = default);

    /// <summary>Returns every registration in the registry.</summary>
    Task<IReadOnlyList<DistributionTarget>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Fetches a single registration by (certificate name, id) or <c>null</c> when not found.</summary>
    Task<DistributionTarget?> GetAsync(string certificateName, string id, CancellationToken cancellationToken = default);

    /// <summary>Inserts a new registration.</summary>
    Task AddAsync(DistributionTarget target, CancellationToken cancellationToken = default);

    /// <summary>Updates an existing registration.</summary>
    Task UpdateAsync(DistributionTarget target, CancellationToken cancellationToken = default);

    /// <summary>Removes a registration. Returns <c>true</c> when a row was deleted.</summary>
    Task<bool> DeleteAsync(string certificateName, string id, CancellationToken cancellationToken = default);
}
