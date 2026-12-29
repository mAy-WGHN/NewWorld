using BcIntegration.Core.TimeRegistration;

namespace BcIntegration.Infrastructure.BusinessCentral;

public sealed class BcTimeEntrySource(BcClient client) : IBcTimeEntrySource
{
    public Task<IReadOnlyList<BcTimeEntry>?> GetTimeEntriesAsync(string personnelNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        client.GetTimeEntriesAsync(personnelNumber, from, to, cancellationToken);
}
