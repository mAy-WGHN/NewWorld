using Notifications.Core;
using Shared.Infrastructure.Audit;
using Notifications.Api;
using Notifications.Infrastructure;
using Shared.Authorization;
using Shared.Infrastructure.Diagnostics;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddSafeExceptionHandling();
builder.Services.AddNotificationsInfrastructure(builder.Configuration, builder.Environment);
builder.Services.AddSharedAuthorization();

// Authority (the address of Access) and audience come from configuration only. Without them (local runs, tests) no JWT scheme is added;
// tests register the test auth handler instead.
if (builder.Configuration.GetSection(SharedJwtAuthentication.ConfigurationSection).Exists())
{
    builder.Services.AddSharedJwtAuthentication(builder.Configuration);
}
else
{
    builder.Services.AddAuthentication();
}

var app = builder.Build();

// `dotnet <dll> --migrate` applies the migrations and ends (deployment step); otherwise Development/Testing migrate at start.
if (await app.Services.MigrateNotificationsDatabaseAsync(app.Environment, args))
{
    return;
}

app.UseAccessDeniedLogging();
app.UseSafeExceptionHandling();
app.UseAuthentication();
app.UseAuthorization();
app.MapDefaultEndpoints();
app.MapNotificationEndpoints();
app.MapTemplateEndpoints();
app.MapAuditEndpoints<NotificationsDbContext>("notifications", NotificationPrivileges.AuditRead, NotificationPrivileges.AuditReadValues);

app.Run();
