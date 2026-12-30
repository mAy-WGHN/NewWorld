using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Shared.Authorization;
using Shared.Infrastructure.Diagnostics;
using Shared.Infrastructure.Messaging;
using Shared.Testing;

namespace Shared.Infrastructure.Tests;

/// <summary>Error handling and logs: nothing of the content of a request or an exception message reaches an answer or a log.</summary>
public sealed class DiagnosticsTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Secret = "Erika Muster 10042";

    private static InvalidOperationException Thrown()
    {
        try
        {
            throw new InvalidOperationException(Secret, new TimeoutException(Secret));
        }
        catch (InvalidOperationException ex)
        {
            return ex;
        }
    }

    private static DefaultHttpContext Context()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/internal/employees/10042/stamps";
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task<(int Status, string Body)> HandleAsync(Exception exception, CapturingLogger<SafeExceptionHandler> log)
    {
        var context = Context();
        (await new SafeExceptionHandler(log).TryHandleAsync(context, exception, CancellationToken.None)).ShouldBeTrue();
        context.Response.Body.Position = 0;
        return (context.Response.StatusCode, await new StreamReader(context.Response.Body).ReadToEndAsync());
    }

    [Fact]
    public void Details_name_types_and_stack_but_never_a_message()
    {
        var details = ExceptionDetails.Describe(Thrown());

        details.ShouldContain(nameof(InvalidOperationException));
        details.ShouldContain("caused by TimeoutException");
        details.ShouldContain(nameof(Thrown));
        details.ShouldNotContain(Secret);
    }

    [Fact]
    public async Task An_unexpected_error_is_500_and_logged_without_message_or_path()
    {
        var log = new CapturingLogger<SafeExceptionHandler>();

        var (status, body) = await HandleAsync(Thrown(), log);

        status.ShouldBe(500);
        body.ShouldContain("InternalError");
        body.ShouldNotContain(Secret);
        var line = log.Lines.ShouldHaveSingleItem();
        line.ShouldContain(nameof(InvalidOperationException));
        line.ShouldNotContain(Secret);
        line.ShouldNotContain("10042");
    }

    [Fact]
    public async Task An_unreadable_request_keeps_its_status_and_is_not_logged_as_an_error()
    {
        var log = new CapturingLogger<SafeExceptionHandler>();

        var (status, body) = await HandleAsync(new BadHttpRequestException(Secret, 413), log);

        status.ShouldBe(413);
        body.ShouldNotContain(Secret);
        log.Lines.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_duplicate_in_the_database_is_409()
    {
        await using var db = await TestDb.CreateAsync(postgres);
        var id = Guid.NewGuid();
        db.Things.Add(new Thing { Id = id, Name = "a" });
        await db.SaveChangesAsync();
        await using var other = TestDb.Reopen(db);
        other.Things.Add(new Thing { Id = id, Name = "b" });
        var duplicate = await Should.ThrowAsync<DbUpdateException>(() => other.SaveChangesAsync());

        var (status, body) = await HandleAsync(duplicate, new CapturingLogger<SafeExceptionHandler>());

        status.ShouldBe(409);
        body.ShouldContain("Conflict");
    }

    [Theory]
    [InlineData(401, true)]
    [InlineData(403, true)]
    [InlineData(200, false)]
    [InlineData(404, false)]
    public async Task Only_refused_calls_are_logged_with_the_employee_id(int status, bool logged)
    {
        var log = new CapturingLogger<AccessDeniedLogger>();
        var employee = Guid.NewGuid();
        var context = Context();
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(AppClaimTypes.EmployeeId, employee.ToString()), new Claim("name", Secret)], "test"));

        await new AccessDeniedLogger(c =>
        {
            c.Response.StatusCode = status;
            return Task.CompletedTask;
        }, log).InvokeAsync(context);

        log.Lines.Count.ShouldBe(logged ? 1 : 0);
        if (logged)
        {
            log.Lines[0].ShouldContain(employee.ToString());
            log.Lines[0].ShouldNotContain(Secret);
            log.Lines[0].ShouldNotContain("10042");
        }
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public async Task A_message_waiting_for_minutes_is_reported_as_backlog(int minutes, bool reported)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 3, 29, 1, 30, 0, TimeSpan.Zero));
        await using var db = await TestDb.CreateAsync(postgres);
        new Outbox<TestDbContext>(db).Publish(new ThingChanged(Guid.NewGuid(), Guid.NewGuid(), time.GetUtcNow(), Guid.NewGuid(), Secret));
        await db.SaveChangesAsync();
        var log = new CapturingLogger<OutboxDispatcher<TestDbContext>>();

        time.Advance(TimeSpan.FromMinutes(minutes));
        await new OutboxDispatcher<TestDbContext>(db, new RecordingTransport(), time, log).ReportBacklogAsync();

        log.Lines.Count.ShouldBe(reported ? 1 : 0);
        log.Lines.ShouldAllBe(l => !l.Contains(Secret));
    }
}
