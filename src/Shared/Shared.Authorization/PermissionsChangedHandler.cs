namespace Shared.Authorization;

/// <summary>
/// Applies a <c>PermissionsChanged</c> snapshot to the local cache and persists it. The message itself
/// (Access.Contracts, phase 2) is mapped to <see cref="PermissionSnapshot"/> by the consuming API.
/// </summary>
public sealed class PermissionsChangedHandler(IPermissionCache cache, IPermissionStore store)
{
    public async Task HandleAsync(PermissionSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        // The store first, and whatever the cache says: the save may have failed or been rolled back after the cache was already
        // updated, and the redelivery must still persist the snapshot. Both ignore older versions.
        await store.SaveAsync(snapshot, cancellationToken);
        cache.Apply(snapshot);
    }

    /// <summary>Data erasure: removes the person from the cache and the database copy.</summary>
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken = default)
    {
        cache.Remove(employeeId);
        await store.DeleteAsync(employeeId, cancellationToken);
    }
}
