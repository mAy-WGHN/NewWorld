namespace Portal.Infrastructure.Navigation;

/// <summary>An area of the portal that is hidden for everybody (the path as the frontend knows it, for example <c>working-time</c>). Hiding is no security: the services still decide.</summary>
public sealed class HiddenAreaRecord
{
    public required string Path { get; set; }
    public DateTimeOffset HiddenAt { get; set; }
    public Guid? HiddenBy { get; set; }
}
