using Shared.Infrastructure.Audit;
using Access.Contracts;
using BcIntegration.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Portal.Core;
using Portal.Core.Faqs;
using Portal.Infrastructure.Faqs;
using Portal.Infrastructure.Messaging;
using Shared.Infrastructure.Authorization;
using Shared.Infrastructure.Messaging;
using Shared.Infrastructure.Persistence;
using Shared.Messaging;
using Workforce.Contracts;

namespace Portal.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>Connection string name of this service's database (provided by Aspire / user secrets, never in appsettings).</summary>
    public const string ConnectionName = "portal";

    public static IServiceCollection AddPortalInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var connectionString = configuration.GetConnectionString(ConnectionName)
            ?? throw new InvalidOperationException($"ConnectionStrings:{ConnectionName} is not configured.");

        services.AddAudit<PortalAuditPersonLookup>(AuditExclusions.Configure);
        services.AddDbContext<PortalDbContext>((sp, options) => PortalDbContext.Configure(options, connectionString).UseAudit(sp));
        services.AddHealthChecks().AddDbContextCheck<PortalDbContext>("database");

        services.AddMessaging<PortalDbContext>(configuration, environment);
        services.AddPermissionCachePersistence<PortalDbContext>();

        services.AddScoped<Logbook.LogbookStructureStore>();
        services.AddScoped<Logbook.LogbookTemplateStore>();
        services.AddSingleton(configuration.GetSection(Portal.Core.Logbook.LogbookOptions.ConfigurationSection).Get<Portal.Core.Logbook.LogbookOptions>() ?? new Portal.Core.Logbook.LogbookOptions());
        services.AddSingleton<Portal.Core.PortalCalendar>();
        services.AddScoped<Logbook.LogbookReportService>();
        services.AddScoped<Logbook.LogbookReviewService>();
        services.AddScoped<Logbook.LogbookNotifier>();
        services.AddScoped<Logbook.LogbookReminderService>();
        services.AddScoped<Logbook.LogbookEvaluationService>();
        services.AddScoped<Logbook.LogbookRetentionService>();
        services.AddPostgresAdvisoryLock<PortalDbContext>(); // the reminders run on one instance at a time
        services.AddHostedService<Logbook.LogbookReminderBackgroundService>();
        services.AddSingleton<Quiz.IQuizCatalog, Quiz.QuizCatalog>();
        services.AddSingleton<Portal.Core.Quiz.IQuizRandom, Quiz.CryptoQuizRandom>();
        services.AddScoped<OfficeHours.OfficeHourNotifier>();
        services.AddScoped<News.NewsNotifier>();
        services.AddScoped<ItChecks.ItCheckNotifier>();
        services.AddScoped<ItChecks.ItCheckService>();
        services.AddHostedService<ItChecks.ItCheckBackgroundService>();
        services.AddScoped<Trainings.TrainingNotifier>();
        services.AddScoped<Trainings.TrainingService>();
        services.AddHostedService<Trainings.TrainingBackgroundService>();
        services.AddScoped<OfficeHours.OfficeHourService>();
        services.AddHostedService<OfficeHours.OfficeHourBackgroundService>();
        services.AddScoped<Checklists.ChecklistNotifier>();
        services.AddScoped<Checklists.ChecklistService>();
        services.AddHostedService<Checklists.ChecklistBackgroundService>();
        services.AddScoped<Quiz.QuizNotifier>();
        services.AddScoped<Quiz.QuizAssignmentService>();
        services.AddScoped<Quiz.QuizReminderService>();
        services.AddHostedService<Quiz.QuizAssignmentBackgroundService>();
        services.AddScoped<CashRegisters.CashRegisterNotifier>();
        services.AddScoped<StoreKeys.StoreKeyNotifier>();
        services.AddScoped<ChangeCounts.ChangeCountNotifier>();
        services.AddScoped<ChangeCounts.ChangeCountService>();
        services.AddScoped<LotteryStocks.LotteryStockService>();
        services.AddScoped<MoneyCounts.MoneyCountService>();
        services.AddScoped<Closing.ClosingService>();
        services.AddScoped<CashRegisters.CashRegisterReminderService>();
        services.AddHostedService<CashRegisters.CashRegisterReminderBackgroundService>();
        var demoSeed = configuration.GetSection(Logbook.LogbookDemoSeedOptions.ConfigurationSection).Get<Logbook.LogbookDemoSeedOptions>() ?? new Logbook.LogbookDemoSeedOptions();
        if (demoSeed.IsActive)
        {
            services.AddSingleton(demoSeed); // local demo only, the AppHost sets it
            services.AddHostedService<Logbook.LogbookDemoSeedService>();
        }

        // FAQ images: files outside the application folder (never in the web root); relative paths count from the content root.
        var imagePath = configuration["Portal:Faq:ImagePath"] is { Length: > 0 } configured ? configured : Path.Combine("var", "uploads", "faq");
        services.AddSingleton<IFaqImageStorage>(_ => new FileSystemFaqImageStorage(Path.GetFullPath(imagePath, environment.ContentRootPath)));
        // Photos of the seals of the cash registers: files outside the application folder, only reachable through the API.
        var photoPath = configuration["Portal:CashRegisters:PhotoPath"] is { Length: > 0 } photos ? photos : Path.Combine("var", "uploads", "cash-registers");
        services.AddSingleton<Portal.Core.CashRegisters.ICashRegisterPhotoStorage>(_ => new CashRegisters.FileSystemCashRegisterPhotoStorage(Path.GetFullPath(photoPath, environment.ContentRootPath)));
        // Screenshots of the IT check: files outside the application folder, only reachable through the API.
        var itCheckPath = configuration["Portal:ItChecks:ImagePath"] is { Length: > 0 } itChecks ? itChecks : Path.Combine("var", "uploads", "it-checks");
        services.AddSingleton<ItChecks.IItCheckImageStorage>(_ => new ItChecks.FileSystemItCheckImageStorage(Path.GetFullPath(itCheckPath, environment.ContentRootPath)));
        // Photos of the Filialcheck: files outside the application folder, only reachable through the API.
        var storeCheckPath = configuration["Portal:StoreChecks:PhotoPath"] is { Length: > 0 } storeChecks ? storeChecks : Path.Combine("var", "uploads", "store-checks");
        services.AddSingleton<StoreChecks.IStoreCheckPhotoStorage>(_ => new StoreChecks.FileSystemStoreCheckPhotoStorage(Path.GetFullPath(storeCheckPath, environment.ContentRootPath)));
        // PDF files of the trainings: outside the application folder, only reachable through the API.
        var trainingPath = configuration["Portal:Trainings:DocumentPath"] is { Length: > 0 } trainings ? trainings : Path.Combine("var", "uploads", "trainings");
        services.AddSingleton<Portal.Core.Trainings.ITrainingDocumentStorage>(_ => new Trainings.FileSystemTrainingDocumentStorage(Path.GetFullPath(trainingPath, environment.ContentRootPath)));
        var attachmentPath = configuration["Portal:Faq:AttachmentPath"] is { Length: > 0 } attachments ? attachments : Path.Combine("var", "uploads", "faq-files");
        services.AddSingleton<IFaqAttachmentStorage>(_ => new FileSystemFaqAttachmentStorage(Path.GetFullPath(attachmentPath, environment.ContentRootPath)));

        // Register the privileges of this API with Access (only if Access is configured).
        if (configuration["Access:BaseUrl"] is { Length: > 0 })
        {
            // the fixed privileges and one per quiz segment (read from the database when registering, again after a segment was added)
            services.AddCatalogRegistration(configuration, PortalPrivileges.AppKey, Quiz.PortalCatalog.BuildAsync);
        }

        // Permission copy from Access (decision 13). Subscription "portal" on the PermissionsChanged topic.
        services.AddMessageHandler<PortalDbContext, PermissionsChanged, PermissionsChangedConsumer>(
            MessageSource.Subscription(MessagingNames.For(typeof(PermissionsChanged)), "portal"));

        // Copies of employees and stores (read-only) and erasure: subscriptions "portal". The Portal API has no business functions yet;
        // these copies prove the event distribution to a third consumer.
        services.AddMessageHandler<PortalDbContext, EmployeeChanged, EmployeeChangedHandler>(
            MessageSource.Subscription(MessagingNames.For(typeof(EmployeeChanged)), "portal"));
        services.AddMessageHandler<PortalDbContext, EmployeeHired, EmployeeHiredHandler>(
            MessageSource.Subscription(MessagingNames.For(typeof(EmployeeHired)), "portal"));
        services.AddMessageHandler<PortalDbContext, EmployeeLeft, EmployeeLeftHandler>(
            MessageSource.Subscription(MessagingNames.For(typeof(EmployeeLeft)), "portal"));
        services.AddMessageHandler<PortalDbContext, StoreChanged, StoreChangedHandler>(
            MessageSource.Subscription(MessagingNames.For(typeof(StoreChanged)), "portal"));
        services.AddPersonDataErasers();
        services.AddMessageHandler<PortalDbContext, EmployeeDataErasureRequested, EmployeeDataErasureRequestedHandler>(
            MessageSource.Subscription(MessagingNames.For(typeof(EmployeeDataErasureRequested)), "portal"));
        services.AddMessageHandler<PortalDbContext, EmployeeAvailabilityChanged, EmployeeAvailabilityChangedHandler>(
            MessageSource.Subscription(MessagingNames.For(typeof(EmployeeAvailabilityChanged)), "portal"));
        return services;
    }

    /// <summary>Applies the migrations in Development/Testing, or in any environment with <c>--migrate</c> (then <c>true</c>: the program ends, see <see cref="DatabaseInitializer"/>).</summary>
    public static Task<bool> MigratePortalDatabaseAsync(this IServiceProvider services, IHostEnvironment environment, string[] args) =>
        DatabaseInitializer.MigrateOrExitAsync<PortalDbContext>(services, environment, args);
}
