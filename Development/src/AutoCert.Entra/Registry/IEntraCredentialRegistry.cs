namespace AutoCert.Entra.Registry;

/// <summary>
/// Storage-agnostic contract for reading and writing <see cref="EntraCredentialTarget"/>
/// registrations. The default implementation is
/// <see cref="TableStorageEntraCredentialRegistry"/> against Azure Table Storage.
/// </summary>
public interface IEntraCredentialRegistry
{
    /// <summary>Returns every registration for the given Graph object id.</summary>
    Task<IReadOnlyList<EntraCredentialTarget>> GetForObjectAsync(string objectId, CancellationToken cancellationToken = default);

    /// <summary>Returns every registration in the registry.</summary>
    Task<IReadOnlyList<EntraCredentialTarget>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Fetches a single registration by (objectId, id) or <c>null</c> when not found.</summary>
    Task<EntraCredentialTarget?> GetAsync(string objectId, string id, CancellationToken cancellationToken = default);

    /// <summary>Inserts a new registration.</summary>
    Task AddAsync(EntraCredentialTarget target, CancellationToken cancellationToken = default);

    /// <summary>Updates an existing registration.</summary>
    Task UpdateAsync(EntraCredentialTarget target, CancellationToken cancellationToken = default);

    /// <summary>Removes a registration. Returns <c>true</c> when a row was deleted.</summary>
    Task<bool> DeleteAsync(string objectId, string id, CancellationToken cancellationToken = default);
}
