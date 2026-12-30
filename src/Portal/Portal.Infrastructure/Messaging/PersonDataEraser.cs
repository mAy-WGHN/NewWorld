using Microsoft.Extensions.DependencyInjection;

namespace Portal.Infrastructure.Messaging;

/// <summary>
/// What one feature keeps about a person, removed or made anonymous on <c>EmployeeDataErasureRequested</c>. Runs in the transaction of the message.
/// A new feature that stores anything about people adds one implementation in its folder; it is registered by itself.
/// </summary>
public interface IPersonDataEraser
{
    Task EraseAsync(Guid employeeId, CancellationToken cancellationToken);
}

public static class PersonDataEraserRegistration
{
    public static IServiceCollection AddPersonDataErasers(this IServiceCollection services)
    {
        foreach (var eraser in typeof(IPersonDataEraser).Assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && t.IsAssignableTo(typeof(IPersonDataEraser))))
        {
            services.AddScoped(typeof(IPersonDataEraser), eraser);
        }

        return services;
    }
}
