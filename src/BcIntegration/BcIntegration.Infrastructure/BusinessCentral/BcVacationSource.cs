using BcIntegration.Core.Vacation;

namespace BcIntegration.Infrastructure.BusinessCentral;

public sealed class BcVacationSource(BcClient client) : IBcVacationSource
{
    public Task<IReadOnlyList<BcVacationAccount>?> GetAccountsAsync(string personnelNumber, CancellationToken cancellationToken) =>
        client.GetVacationAccountsAsync(personnelNumber, cancellationToken);

    public Task<IReadOnlyList<BcVacationRequest>?> GetRequestsAsync(string personnelNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        client.GetVacationRequestsAsync(personnelNumber, from, to, cancellationToken);
}
