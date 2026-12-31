using Shared.Infrastructure.Audit;
using Microsoft.EntityFrameworkCore;
using Portal.Core.Reports;
using Portal.Infrastructure.CashRegisters;
using Portal.Infrastructure.ChangeCounts;
using Portal.Infrastructure.LotteryStocks;
using Portal.Infrastructure.MoneyCounts;
using Portal.Infrastructure.Expenses;
using Portal.Infrastructure.StoreKeys;
using Portal.Infrastructure.Closing;
using Portal.Infrastructure.Faqs;
using Portal.Infrastructure.Logbook;
using Portal.Infrastructure.Messaging;
using Portal.Infrastructure.Checklists;
using Portal.Infrastructure.Navigation;
using Portal.Infrastructure.ItChecks;
using Portal.Infrastructure.News;
using Portal.Infrastructure.StoreChecks;
using Portal.Infrastructure.OfficeHours;
using Portal.Infrastructure.Trainings;
using Portal.Infrastructure.StoreFolders;
using Portal.Infrastructure.Quiz;
using Portal.Infrastructure.Reports;
using Shared.Infrastructure.Authorization;
using Shared.Infrastructure.Messaging;

namespace Portal.Infrastructure;

/// <summary>Own schema <c>portal</c>; no cross-schema joins.</summary>
public sealed class PortalDbContext(DbContextOptions<PortalDbContext> options) : DbContext(options)
{
    public const string Schema = "portal";

    public DbSet<PersonRecord> People => Set<PersonRecord>();
    public DbSet<StoreRecord> Stores => Set<StoreRecord>();
    public DbSet<MainStoreCopyRecord> MainStoreCopies => Set<MainStoreCopyRecord>();
    public DbSet<FaqRecord> Faqs => Set<FaqRecord>();
    public DbSet<FaqImageRecord> FaqImages => Set<FaqImageRecord>();
    public DbSet<FaqAttachmentRecord> FaqAttachments => Set<FaqAttachmentRecord>();
    public DbSet<ReportRecord> Reports => Set<ReportRecord>();
    public DbSet<ReportLocationRecord> ReportLocations => Set<ReportLocationRecord>();
    public DbSet<ReportRecipientRecord> ReportRecipients => Set<ReportRecipientRecord>();
    public DbSet<LogbookDistrictRecord> LogbookDistricts => Set<LogbookDistrictRecord>();
    public DbSet<LogbookDistrictLeaderRecord> LogbookDistrictLeaders => Set<LogbookDistrictLeaderRecord>();
    public DbSet<LogbookRegionRecord> LogbookRegions => Set<LogbookRegionRecord>();
    public DbSet<LogbookRegionLeaderRecord> LogbookRegionLeaders => Set<LogbookRegionLeaderRecord>();
    public DbSet<LogbookStoreAssignmentRecord> LogbookStoreAssignments => Set<LogbookStoreAssignmentRecord>();
    public DbSet<LogbookTemplateRecord> LogbookTemplates => Set<LogbookTemplateRecord>();
    public DbSet<LogbookReportRecord> LogbookReports => Set<LogbookReportRecord>();
    public DbSet<LogbookCommentRecord> LogbookComments => Set<LogbookCommentRecord>();
    public DbSet<LogbookReminderRecord> LogbookReminders => Set<LogbookReminderRecord>();
    public DbSet<LogbookWeekStatRecord> LogbookWeekStats => Set<LogbookWeekStatRecord>();
    public DbSet<LogbookReminderSettingsRecord> LogbookReminderSettings => Set<LogbookReminderSettingsRecord>();
    public DbSet<CashRegisterRecord> CashRegisters => Set<CashRegisterRecord>();
    public DbSet<CashRegisterEventRecord> CashRegisterEvents => Set<CashRegisterEventRecord>();
    public DbSet<ExpenseOptionRecord> ExpenseOptions => Set<ExpenseOptionRecord>();
    public DbSet<ExpenseEntryRecord> ExpenseEntries => Set<ExpenseEntryRecord>();
    public DbSet<ExpenseCostCenterRecord> ExpenseCostCenters => Set<ExpenseCostCenterRecord>();
    public DbSet<StoreRegisters.StoreCodeRecord> StoreCodes => Set<StoreRegisters.StoreCodeRecord>();
    public DbSet<StoreKeyRecord> StoreKeys => Set<StoreKeyRecord>();
    public DbSet<StoreKeyTransferRecord> StoreKeyTransfers => Set<StoreKeyTransferRecord>();
    public DbSet<CashRegisterPhotoRecord> CashRegisterPhotos => Set<CashRegisterPhotoRecord>();
    public DbSet<ChangeCountRecord> ChangeCounts => Set<ChangeCountRecord>();
    public DbSet<LotteryStockRecord> LotteryStocks => Set<LotteryStockRecord>();
    public DbSet<MoneyCountRecord> MoneyCounts => Set<MoneyCountRecord>();
    public DbSet<ClosingModuleRecord> ClosingModules => Set<ClosingModuleRecord>();
    public DbSet<ClosingModuleItemRecord> ClosingModuleItems => Set<ClosingModuleItemRecord>();
    public DbSet<ClosingStoreModuleRecord> ClosingStoreModules => Set<ClosingStoreModuleRecord>();
    public DbSet<ClosingRunRecord> ClosingRuns => Set<ClosingRunRecord>();
    public DbSet<ClosingRunCheckRecord> ClosingRunChecks => Set<ClosingRunCheckRecord>();
    public DbSet<ClosingRunSignatureRecord> ClosingRunSignatures => Set<ClosingRunSignatureRecord>();
    public DbSet<QuizSegmentRecord> QuizSegments => Set<QuizSegmentRecord>();
    public DbSet<QuizQuestionRecord> QuizQuestions => Set<QuizQuestionRecord>();
    public DbSet<QuizOptionRecord> QuizOptions => Set<QuizOptionRecord>();
    public DbSet<QuizAssignmentRecord> QuizAssignments => Set<QuizAssignmentRecord>();
    public DbSet<QuizRunRecord> QuizRuns => Set<QuizRunRecord>();
    public DbSet<QuizRunSegmentRecord> QuizRunSegments => Set<QuizRunSegmentRecord>();
    public DbSet<QuizRunQuestionRecord> QuizRunQuestions => Set<QuizRunQuestionRecord>();
    public DbSet<QuizRunOptionRecord> QuizRunOptions => Set<QuizRunOptionRecord>();
    public DbSet<QuizSettingsRecord> QuizSettings => Set<QuizSettingsRecord>();
    public DbSet<QuizAppealRecord> QuizAppeals => Set<QuizAppealRecord>();
    public DbSet<QuizFailureShareRecord> QuizFailureShares => Set<QuizFailureShareRecord>();
    public DbSet<QuizReminderRecord> QuizReminders => Set<QuizReminderRecord>();
    public DbSet<HiddenAreaRecord> HiddenAreas => Set<HiddenAreaRecord>();
    public DbSet<StoreFolderRecord> StoreFolders => Set<StoreFolderRecord>();
    public DbSet<ChecklistGroupRecord> ChecklistGroups => Set<ChecklistGroupRecord>();
    public DbSet<ChecklistGroupMemberRecord> ChecklistGroupMembers => Set<ChecklistGroupMemberRecord>();
    public DbSet<ChecklistTemplateItemRecord> ChecklistTemplateItems => Set<ChecklistTemplateItemRecord>();
    public DbSet<ChecklistRecord> Checklists => Set<ChecklistRecord>();
    public DbSet<ChecklistItemRecord> ChecklistItems => Set<ChecklistItemRecord>();
    public DbSet<ChecklistSettingsRecord> ChecklistSettings => Set<ChecklistSettingsRecord>();
    public DbSet<PersonRolesRecord> PersonRoles => Set<PersonRolesRecord>();
    public DbSet<OfficeHourDepartmentRecord> OfficeHourDepartments => Set<OfficeHourDepartmentRecord>();
    public DbSet<OfficeHourTopicRecord> OfficeHourTopics => Set<OfficeHourTopicRecord>();
    public DbSet<OfficeHourTopicPersonRecord> OfficeHourTopicPersons => Set<OfficeHourTopicPersonRecord>();
    public DbSet<OfficeHourRuleRecord> OfficeHourRules => Set<OfficeHourRuleRecord>();
    public DbSet<OfficeHourCancelledRecord> OfficeHourCancelled => Set<OfficeHourCancelledRecord>();
    public DbSet<OfficeHourAwayRecord> OfficeHourAway => Set<OfficeHourAwayRecord>();
    public DbSet<OfficeHourRequestRecord> OfficeHourRequests => Set<OfficeHourRequestRecord>();
    public DbSet<NewsPostRecord> NewsPosts => Set<NewsPostRecord>();
    public DbSet<NewsReadRecord> NewsReads => Set<NewsReadRecord>();
    public DbSet<ItCheckRecord> ItChecks => Set<ItCheckRecord>();
    public DbSet<StoreCheckRecord> StoreChecks => Set<StoreCheckRecord>();
    public DbSet<StoreCheckPhotoRecord> StoreCheckPhotos => Set<StoreCheckPhotoRecord>();
    public DbSet<StoreCheckTemplateRecord> StoreCheckTemplates => Set<StoreCheckTemplateRecord>();
    public DbSet<ItCheckImageRecord> ItCheckImages => Set<ItCheckImageRecord>();
    public DbSet<ItCheckSettingsRecord> ItCheckSettings => Set<ItCheckSettingsRecord>();
    public DbSet<ItCheckReminderRecord> ItCheckReminders => Set<ItCheckReminderRecord>();
    public DbSet<TrainingCourseRecord> TrainingCourses => Set<TrainingCourseRecord>();
    public DbSet<TrainingQuestionRecord> TrainingQuestions => Set<TrainingQuestionRecord>();
    public DbSet<TrainingOptionRecord> TrainingOptions => Set<TrainingOptionRecord>();
    public DbSet<TrainingAssignmentRecord> TrainingAssignments => Set<TrainingAssignmentRecord>();
    public DbSet<TrainingRunRecord> TrainingRuns => Set<TrainingRunRecord>();
    public DbSet<TrainingSignatureRecord> TrainingSignatures => Set<TrainingSignatureRecord>();
    public DbSet<TrainingReminderRecord> TrainingReminders => Set<TrainingReminderRecord>();
    public DbSet<CashRegisterReminderSettingsRecord> CashRegisterReminderSettings => Set<CashRegisterReminderSettingsRecord>();
    public DbSet<CashRegisterReminderRecord> CashRegisterReminders => Set<CashRegisterReminderRecord>();

    /// <summary>Provider settings shared by runtime and design time (migrations).</summary>
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, string connectionString) => options
        .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", Schema))
        .UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ConfigureMessaging();
        modelBuilder.ConfigureAudit();
        modelBuilder.ConfigurePermissionCache();
        modelBuilder.Entity<PersonRecord>(b =>
        {
            b.ToTable("people");
            b.HasKey(p => p.EmployeeId);
            b.HasIndex(p => p.HomeStoreId);
        });
        modelBuilder.Entity<MainStoreCopyRecord>(b =>
        {
            b.ToTable("main_store_copies");
            b.HasKey(m => m.EmployeeId);
            b.Property(m => m.EmployeeId).ValueGeneratedNever();
        });
        modelBuilder.Entity<StoreRecord>(b =>
        {
            b.ToTable("stores");
            b.HasKey(s => s.StoreId);
        });
        modelBuilder.Entity<ReportRecord>(b =>
        {
            b.ToTable("reports");
            b.HasKey(x => x.Id);
            b.Property(x => x.Status).HasConversion(new LowerCaseEnumConverter<ReportStatus>()).HasMaxLength(255);
            b.Property(x => x.Source).HasConversion(new LowerCaseEnumConverter<ReportSource>()).HasMaxLength(255);
            b.Property(x => x.Category).HasConversion(new LowerCaseEnumConverter<ReportCategory>()).HasMaxLength(255);
            b.Property(x => x.Severity).HasConversion(new LowerCaseEnumConverter<ReportSeverity>()).HasMaxLength(255);
            b.Property(x => x.Device).HasMaxLength(120);
            b.Property(x => x.NoticedAt).HasColumnType("timestamp without time zone").HasConversion(new NullableUnspecifiedDateTimeConverter());
            b.Property(x => x.CreatedAt).HasColumnType("timestamp without time zone").HasConversion(new UnspecifiedDateTimeConverter());
            b.Property(x => x.UpdatedAt).HasColumnType("timestamp without time zone").HasConversion(new UnspecifiedDateTimeConverter());
            b.HasIndex(x => x.CreatedAt);
            b.HasIndex(x => x.ParentReportId);
            b.HasMany(x => x.Locations).WithOne().HasForeignKey(l => l.ReportId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ReportLocationRecord>(b =>
        {
            b.ToTable("report_locations");
            b.HasKey(x => new { x.ReportId, x.LocationId });
            b.HasIndex(x => x.LocationId);
        });
        modelBuilder.Entity<ReportRecipientRecord>(b =>
        {
            b.ToTable("report_recipients");
            b.HasKey(x => new { x.Category, x.EmployeeId });
            b.Property(x => x.Category).HasConversion(new LowerCaseEnumConverter<ReportCategory>()).HasMaxLength(255);
        });
        modelBuilder.Entity<LogbookDistrictRecord>(b =>
        {
            b.ToTable("logbook_districts");
            b.HasKey(d => d.Id);
            b.Property(d => d.Id).ValueGeneratedNever();
            b.Property(d => d.Name).HasMaxLength(120);
        });
        modelBuilder.Entity<LogbookDistrictLeaderRecord>(b =>
        {
            b.ToTable("logbook_district_leaders");
            b.HasKey(l => new { l.DistrictId, l.EmployeeId });
            b.HasIndex(l => l.EmployeeId);
            b.HasOne<LogbookDistrictRecord>().WithMany().HasForeignKey(l => l.DistrictId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<LogbookRegionRecord>(b =>
        {
            b.ToTable("logbook_regions");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.Property(r => r.Name).HasMaxLength(120);
            b.HasIndex(r => r.DistrictId);
            b.HasOne<LogbookDistrictRecord>().WithMany().HasForeignKey(r => r.DistrictId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<LogbookRegionLeaderRecord>(b =>
        {
            b.ToTable("logbook_region_leaders");
            b.HasKey(l => new { l.RegionId, l.EmployeeId });
            b.HasIndex(l => l.EmployeeId);
            b.HasOne<LogbookRegionRecord>().WithMany().HasForeignKey(l => l.RegionId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<LogbookStoreAssignmentRecord>(b =>
        {
            b.ToTable("logbook_store_assignments");
            b.HasKey(s => s.StoreId);
            b.Property(s => s.StoreId).ValueGeneratedNever();
            b.HasIndex(s => s.DistrictId);
            b.HasIndex(s => s.RegionId);
        });
        modelBuilder.Entity<LogbookTemplateRecord>(b =>
        {
            b.ToTable("logbook_templates");
            b.HasKey(t => t.Version);
            b.Property(t => t.Version).ValueGeneratedNever();
            b.Property(t => t.SectionsJson).HasColumnType("jsonb");
        });
        modelBuilder.Entity<LogbookReportRecord>(b =>
        {
            b.ToTable("logbook_reports");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.Property(r => r.Phase).HasConversion<string>().HasMaxLength(20);
            b.Property(r => r.State).HasConversion<string>().HasMaxLength(20);
            b.Property(r => r.AnswersJson).HasColumnType("jsonb");
            b.HasIndex(r => new { r.StoreId, r.Week }).IsUnique();
            b.HasIndex(r => r.Week);
        });
        modelBuilder.Entity<LogbookCommentRecord>(b =>
        {
            b.ToTable("logbook_comments");
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.Sequence).UseIdentityByDefaultColumn();
            b.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
            b.Property(c => c.Level).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(c => c.ReportId);
            b.HasOne<LogbookReportRecord>().WithMany().HasForeignKey(c => c.ReportId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<LogbookWeekStatRecord>(b =>
        {
            b.ToTable("logbook_week_stats");
            b.HasKey(s => new { s.StoreId, s.Week });
            b.HasIndex(s => s.Week);
        });
        modelBuilder.Entity<LogbookReminderRecord>(b =>
        {
            b.ToTable("logbook_reminders");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.Property(r => r.Kind).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(r => new { r.StoreId, r.Week });
            // an automatic point is sent once per store and week (manual reminders have no point)
            b.HasIndex(r => new { r.StoreId, r.Week, r.PointIndex }).IsUnique().HasFilter("point_index IS NOT NULL");
        });
        modelBuilder.Entity<LogbookReminderSettingsRecord>(b =>
        {
            b.ToTable("logbook_reminder_settings");
            b.HasKey(s => s.Id);
            b.Property(s => s.Id).ValueGeneratedNever();
            b.Property(s => s.DueDay).HasConversion<string>().HasMaxLength(12);
            b.Property(s => s.PointsJson).HasColumnType("jsonb");
        });
        modelBuilder.Entity<CashRegisterRecord>(b =>
        {
            b.ToTable("cash_registers");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.Property(r => r.Name).HasMaxLength(100);
            b.Property(r => r.Kind).HasConversion<string>().HasMaxLength(20).HasDefaultValue(Portal.Core.CashRegisters.CashRegisterKind.Register);
            b.Property(r => r.IsActive).HasDefaultValue(true);
            b.HasIndex(r => new { r.StoreId, r.Name }).IsUnique();
        });
        modelBuilder.Entity<ChangeCountRecord>(b =>
        {
            b.ToTable("change_counts");
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.RollsJson).HasColumnType("jsonb");
            b.Property(c => c.DifferencesJson).HasColumnType("jsonb");
            b.Property(c => c.OtherAmount).HasPrecision(12, 2);
            b.HasIndex(c => new { c.StoreId, c.Day, c.CountedAt });
            b.HasIndex(c => new { c.RegisterId, c.Day, c.CountedAt });
        });
        modelBuilder.Entity<LotteryStockRecord>(b =>
        {
            b.ToTable("lottery_stocks");
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.ValuesJson).HasColumnType("jsonb");
            b.HasIndex(c => new { c.StoreId, c.Day, c.CountedAt });
        });
        modelBuilder.Entity<MoneyCountRecord>(b =>
        {
            b.ToTable("money_counts");
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.ValuesJson).HasColumnType("jsonb");
            b.HasIndex(c => new { c.StoreId, c.Day, c.CountedAt });
            b.HasIndex(c => new { c.RegisterId, c.Day, c.CountedAt });
        });
        modelBuilder.Entity<CashRegisterReminderSettingsRecord>(b =>
        {
            b.ToTable("cash_register_reminder_settings");
            b.HasKey(s => s.Id);
            b.Property(s => s.Id).ValueGeneratedNever();
        });
        modelBuilder.Entity<CashRegisterReminderRecord>(b =>
        {
            b.ToTable("cash_register_reminders");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.HasIndex(r => r.Day).IsUnique();
        });
        modelBuilder.Entity<QuizSegmentRecord>(b =>
        {
            b.ToTable("quiz_segments");
            b.HasKey(s => s.Id);
            b.Property(s => s.Id).ValueGeneratedNever();
            b.Property(s => s.Key).HasMaxLength(30);
            b.Property(s => s.Name).HasMaxLength(80);
            b.HasIndex(s => s.Key).IsUnique();
        });
        modelBuilder.Entity<QuizQuestionRecord>(b =>
        {
            b.ToTable("quiz_questions");
            b.HasKey(q => q.Id);
            b.Property(q => q.Id).ValueGeneratedNever();
            b.Property(q => q.Text).HasMaxLength(1000);
            b.Property(q => q.Kind).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(q => new { q.SegmentId, q.IsActive });
            b.HasMany(q => q.Options).WithOne().HasForeignKey(o => o.QuestionId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<QuizOptionRecord>(b =>
        {
            b.ToTable("quiz_options");
            b.HasKey(o => o.Id);
            b.Property(o => o.Id).ValueGeneratedNever();
            b.Property(o => o.Text).HasMaxLength(500);
        });
        modelBuilder.Entity<ChecklistGroupRecord>(b =>
        {
            b.ToTable("checklist_groups");
            b.HasKey(g => g.Id);
            b.Property(g => g.Id).ValueGeneratedNever();
            b.Property(g => g.Name).HasMaxLength(100);
            b.Property(g => g.RoleName).HasMaxLength(100);
            b.HasIndex(g => g.Name).IsUnique();
            b.HasMany(g => g.Members).WithOne().HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<OfficeHourDepartmentRecord>(b =>
        {
            b.ToTable("oh_departments");
            b.HasKey(d => d.Id);
            b.Property(d => d.Id).ValueGeneratedNever();
            b.Property(d => d.Name).HasMaxLength(100);
            b.Property(d => d.RoleName).HasMaxLength(100);
            b.HasIndex(d => d.Name).IsUnique();
        });
        modelBuilder.Entity<OfficeHourTopicRecord>(b =>
        {
            b.ToTable("oh_topics");
            b.HasKey(t => t.Id);
            b.Property(t => t.Id).ValueGeneratedNever();
            b.Property(t => t.Name).HasMaxLength(100);
            b.HasIndex(t => new { t.DepartmentId, t.Name }).IsUnique();
            b.HasMany(t => t.Persons).WithOne().HasForeignKey(p => p.TopicId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<OfficeHourTopicPersonRecord>(b =>
        {
            b.ToTable("oh_topic_persons");
            b.HasKey(p => new { p.TopicId, p.EmployeeId });
        });
        modelBuilder.Entity<OfficeHourRuleRecord>(b =>
        {
            b.ToTable("oh_rules");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.Property(r => r.Frequency).HasConversion<string>().HasMaxLength(20);
            b.Property(r => r.Mode).HasConversion<string>().HasMaxLength(20);
            b.Property(r => r.Weekday).HasConversion<int>();
            b.HasIndex(r => new { r.DepartmentId, r.TopicId });
        });
        modelBuilder.Entity<OfficeHourCancelledRecord>(b =>
        {
            b.ToTable("oh_cancelled");
            b.HasKey(c => new { c.RuleId, c.Date });
        });
        modelBuilder.Entity<OfficeHourAwayRecord>(b =>
        {
            b.ToTable("oh_away");
            b.HasKey(a => a.Id);
            b.Property(a => a.Id).ValueGeneratedNever();
            b.HasIndex(a => a.EmployeeId);
        });
        modelBuilder.Entity<OfficeHourRequestRecord>(b =>
        {
            b.ToTable("oh_requests");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.Property(r => r.Note).HasMaxLength(1000);
            b.Property(r => r.CallbackNumber).HasMaxLength(40);
            b.Property(r => r.DecisionReason).HasMaxLength(500);
            b.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(r => new { r.DepartmentId, r.Status, r.SlotStart });
            b.HasIndex(r => new { r.RequesterId, r.SlotStart });
            // one confirmed request per slot: parallel confirmations cannot both win
            b.HasIndex(r => new { r.RuleId, r.SlotStart }).IsUnique().HasFilter("status = 'Confirmed'");
        });
        modelBuilder.Entity<StoreCheckRecord>(b =>
        {
            b.ToTable("store_checks");
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.Type).HasConversion<string>().HasMaxLength(20);
            b.Property(c => c.ContentJson).HasColumnType("jsonb");
            b.Property(c => c.Version).IsConcurrencyToken();
            b.HasIndex(c => new { c.StoreId, c.VisitDate });
            b.HasIndex(c => c.AuditorId);
        });
        modelBuilder.Entity<StoreCheckTemplateRecord>(b =>
        {
            b.ToTable("store_check_templates");
            b.HasKey(t => t.Version);
            b.Property(t => t.Version).ValueGeneratedNever();
            b.Property(t => t.SectionsJson).HasColumnType("jsonb");
        });
        modelBuilder.Entity<StoreCheckPhotoRecord>(b =>
        {
            b.ToTable("store_check_photos");
            b.HasKey(i => i.Id);
            b.Property(i => i.Id).ValueGeneratedNever();
            b.Property(i => i.ItemKey).HasMaxLength(40);
            b.Property(i => i.Extension).HasMaxLength(10);
            b.HasIndex(i => i.CheckId);
            b.HasOne<StoreCheckRecord>().WithMany().HasForeignKey(i => i.CheckId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ItCheckRecord>(b =>
        {
            b.ToTable("it_checks");
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.Scan).HasConversion<string>().HasMaxLength(20);
            b.Property(c => c.Updates).HasConversion<string>().HasMaxLength(20);
            b.Property(c => c.Review).HasConversion<string>().HasMaxLength(20);
            b.Property(c => c.Note).HasMaxLength(1000);
            b.Property(c => c.ReviewNote).HasMaxLength(1000);
            b.HasIndex(c => new { c.EmployeeId, c.Month }).IsUnique();
            b.HasIndex(c => c.Month);
        });
        modelBuilder.Entity<ItCheckImageRecord>(b =>
        {
            b.ToTable("it_check_images");
            b.HasKey(i => i.Id);
            b.Property(i => i.Id).ValueGeneratedNever();
            b.Property(i => i.Extension).HasMaxLength(10);
            b.HasIndex(i => i.UploadedBy);
        });
        modelBuilder.Entity<ItCheckSettingsRecord>(b =>
        {
            b.ToTable("it_check_settings");
            b.HasKey(s => s.Id);
            b.Property(s => s.Id).ValueGeneratedNever();
        });
        modelBuilder.Entity<ItCheckReminderRecord>(b =>
        {
            b.ToTable("it_check_reminders");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.HasIndex(r => new { r.EmployeeId, r.Month });
        });
        modelBuilder.Entity<TrainingCourseRecord>(b =>
        {
            b.ToTable("training_courses");
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.Name).HasMaxLength(80);
            b.Property(c => c.Description).HasMaxLength(1000);
            b.Property(c => c.OwnerRole).HasMaxLength(100);
            b.Property(c => c.DocumentName).HasMaxLength(200);
            b.Ignore(c => c.HasDocument);
            b.HasIndex(c => c.Name).IsUnique();
            b.HasIndex(c => c.OwnerRole);
        });
        modelBuilder.Entity<TrainingQuestionRecord>(b =>
        {
            b.ToTable("training_questions");
            b.HasKey(q => q.Id);
            b.Property(q => q.Id).ValueGeneratedNever();
            b.Property(q => q.Text).HasMaxLength(1000);
            b.Property(q => q.Kind).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(q => q.CourseId);
            b.HasMany(q => q.Options).WithOne().HasForeignKey(o => o.QuestionId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<TrainingOptionRecord>(b =>
        {
            b.ToTable("training_options");
            b.HasKey(o => o.Id);
            b.Property(o => o.Id).ValueGeneratedNever();
            b.Property(o => o.Text).HasMaxLength(500);
        });
        modelBuilder.Entity<TrainingAssignmentRecord>(b =>
        {
            b.ToTable("training_assignments");
            b.HasKey(a => a.Id);
            b.Property(a => a.Id).ValueGeneratedNever();
            b.Property(a => a.Reason).HasConversion<string>().HasMaxLength(20);
            b.Property(a => a.State).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(a => new { a.CourseId, a.EmployeeId });
            b.HasIndex(a => a.EmployeeId);
        });
        modelBuilder.Entity<TrainingRunRecord>(b =>
        {
            b.ToTable("training_runs");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.Property(r => r.Snapshot).HasColumnType("jsonb");
            b.HasIndex(r => r.AssignmentId);
            b.HasIndex(r => new { r.EmployeeId, r.CourseId });
        });
        modelBuilder.Entity<TrainingSignatureRecord>(b =>
        {
            b.ToTable("training_signatures");
            b.HasKey(s => s.Id);
            b.Property(s => s.Id).ValueGeneratedNever();
            b.HasIndex(s => s.AssignmentId);
            b.HasIndex(s => s.EmployeeId);
        });
        modelBuilder.Entity<TrainingReminderRecord>(b =>
        {
            b.ToTable("training_reminders");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.HasIndex(r => r.AssignmentId);
        });
        modelBuilder.Entity<NewsPostRecord>(b =>
        {
            b.ToTable("news_posts");
            b.HasKey(p => p.Id);
            b.Property(p => p.Id).ValueGeneratedNever();
            b.Property(p => p.Title).HasMaxLength(200);
            b.Property(p => p.ContentJson).HasColumnType("jsonb");
            b.Property(p => p.Scope).HasConversion<string>().HasMaxLength(10);
            b.Property(p => p.Status).HasConversion<string>().HasMaxLength(10);
            b.HasIndex(p => new { p.Status, p.Scope, p.PeriodStart });
            b.HasIndex(p => p.CreatedBy);
        });
        modelBuilder.Entity<NewsReadRecord>(b =>
        {
            b.ToTable("news_reads");
            b.HasKey(r => new { r.PostId, r.EmployeeId });
            b.HasIndex(r => r.EmployeeId);
        });
        modelBuilder.Entity<PersonRolesRecord>(b =>
        {
            b.ToTable("person_roles");
            b.HasKey(r => r.EmployeeId);
            b.Property(r => r.EmployeeId).ValueGeneratedNever();
        });
        modelBuilder.Entity<ChecklistGroupMemberRecord>(b =>
        {
            b.ToTable("checklist_group_members");
            b.HasKey(m => new { m.GroupId, m.EmployeeId });
        });
        modelBuilder.Entity<ClosingModuleRecord>(b =>
        {
            b.ToTable("closing_modules");
            b.HasKey(m => m.Id);
            b.Property(m => m.Id).ValueGeneratedNever();
            b.Property(m => m.Name).HasMaxLength(100);
            b.Property(m => m.Kind).HasMaxLength(20);
            b.Property(m => m.EmbeddedKey).HasMaxLength(50);
            b.HasMany(m => m.Items).WithOne().HasForeignKey(i => i.ModuleId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ClosingModuleItemRecord>(b =>
        {
            b.ToTable("closing_module_items");
            b.HasKey(i => i.Id);
            b.Property(i => i.Id).ValueGeneratedNever();
            b.Property(i => i.Title).HasMaxLength(200);
            b.Property(i => i.Hint).HasMaxLength(500);
        });
        modelBuilder.Entity<ClosingStoreModuleRecord>(b =>
        {
            b.ToTable("closing_store_modules");
            b.HasKey(s => new { s.StoreId, s.ModuleId });
            b.HasOne<ClosingModuleRecord>().WithMany().HasForeignKey(s => s.ModuleId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ClosingRunRecord>(b =>
        {
            b.ToTable("closing_runs");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.Property(r => r.SnapshotJson).HasColumnType("jsonb");
            b.HasIndex(r => new { r.StoreId, r.Day }).IsUnique();
        });
        modelBuilder.Entity<ClosingRunCheckRecord>(b =>
        {
            b.ToTable("closing_run_checks");
            b.HasKey(c => new { c.RunId, c.ItemId });
            b.HasOne<ClosingRunRecord>().WithMany().HasForeignKey(c => c.RunId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ClosingRunSignatureRecord>(b =>
        {
            b.ToTable("closing_run_signatures");
            b.HasKey(s => s.RunId);
            b.HasOne<ClosingRunRecord>().WithMany().HasForeignKey(s => s.RunId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(s => s.SignedBy);
        });
        modelBuilder.Entity<ChecklistTemplateItemRecord>(b =>
        {
            b.ToTable("checklist_template_items");
            b.HasKey(i => i.Id);
            b.Property(i => i.Id).ValueGeneratedNever();
            b.Property(i => i.Title).HasMaxLength(200);
            b.Property(i => i.Description).HasMaxLength(1000);
            b.Property(i => i.Kind).HasConversion<string>().HasMaxLength(20);
            b.Property(i => i.Responsible).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(i => new { i.Kind, i.Position });
        });
        modelBuilder.Entity<ChecklistRecord>(b =>
        {
            b.ToTable("checklists");
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(c => new { c.EmployeeId, c.Kind }).IsUnique();
            b.HasMany(c => c.Items).WithOne().HasForeignKey(i => i.ChecklistId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ChecklistItemRecord>(b =>
        {
            b.ToTable("checklist_items");
            b.HasKey(i => i.Id);
            b.Property(i => i.Id).ValueGeneratedNever();
            b.Property(i => i.Title).HasMaxLength(200);
            b.Property(i => i.Description).HasMaxLength(1000);
            b.Property(i => i.Note).HasMaxLength(500);
            b.Property(i => i.Responsible).HasConversion<string>().HasMaxLength(20);
            b.Property(i => i.State).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(i => new { i.State, i.DueOn });
        });
        modelBuilder.Entity<ChecklistSettingsRecord>(b =>
        {
            b.ToTable("checklist_settings");
            b.HasKey(s => s.Id);
            b.Property(s => s.Id).ValueGeneratedNever();
        });
        modelBuilder.Entity<StoreFolderRecord>(b =>
        {
            b.ToTable("store_folders");
            b.HasKey(f => f.StoreId);
            b.Property(f => f.StoreId).ValueGeneratedNever();
            b.Property(f => f.Url).HasMaxLength(2000);
        });
        modelBuilder.Entity<HiddenAreaRecord>(b =>
        {
            b.ToTable("hidden_areas");
            b.HasKey(a => a.Path);
            b.Property(a => a.Path).HasMaxLength(100);
        });
        modelBuilder.Entity<QuizReminderRecord>(b =>
        {
            b.ToTable("quiz_reminders");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).ValueGeneratedNever();
            b.Property(x => x.Kind).HasMaxLength(20);
            b.HasIndex(x => new { x.AssignmentId, x.Kind, x.Key }).IsUnique();
            b.HasOne<QuizAssignmentRecord>().WithMany().HasForeignKey(x => x.AssignmentId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<QuizFailureShareRecord>(b =>
        {
            b.ToTable("quiz_failure_shares");
            b.HasKey(s => s.Id);
            b.Property(s => s.Id).ValueGeneratedNever();
            b.HasIndex(s => new { s.EmployeeId, s.SegmentId }).IsUnique();
        });
        modelBuilder.Entity<QuizAppealRecord>(b =>
        {
            b.ToTable("quiz_appeals");
            b.HasKey(a => a.Id);
            b.Property(a => a.Id).ValueGeneratedNever();
            b.Property(a => a.Reason).HasMaxLength(1000);
            b.Property(a => a.DecisionReason).HasMaxLength(1000);
            b.Property(a => a.State).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(a => a.RunQuestionId).IsUnique();
            b.HasIndex(a => new { a.SegmentId, a.State });
            b.HasOne<QuizRunRecord>().WithMany().HasForeignKey(a => a.RunId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<QuizSettingsRecord>(b =>
        {
            b.ToTable("quiz_settings");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).ValueGeneratedNever();
        });
        modelBuilder.Entity<QuizAssignmentRecord>(b =>
        {
            b.ToTable("quiz_assignments");
            b.HasKey(a => a.Id);
            b.Property(a => a.Id).ValueGeneratedNever();
            b.Property(a => a.Reason).HasConversion<string>().HasMaxLength(20);
            b.Property(a => a.State).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(a => new { a.EmployeeId, a.State });
        });
        modelBuilder.Entity<QuizRunRecord>(b =>
        {
            b.ToTable("quiz_runs");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.HasIndex(r => new { r.EmployeeId, r.StartedAt });
            b.HasIndex(r => r.AssignmentId);
            b.HasMany(r => r.Segments).WithOne().HasForeignKey(s => s.RunId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(r => r.Questions).WithOne().HasForeignKey(q => q.RunId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<QuizRunSegmentRecord>(b =>
        {
            b.ToTable("quiz_run_segments");
            b.HasKey(s => s.Id);
            b.Property(s => s.Id).ValueGeneratedNever();
            b.Property(s => s.SegmentName).HasMaxLength(80);
        });
        modelBuilder.Entity<QuizRunQuestionRecord>(b =>
        {
            b.ToTable("quiz_run_questions");
            b.HasKey(q => q.Id);
            b.Property(q => q.Id).ValueGeneratedNever();
            b.Property(q => q.Text).HasMaxLength(1000);
            b.Property(q => q.Kind).HasConversion<string>().HasMaxLength(20);
            b.Property(q => q.Grade).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(q => q.QuestionId);
            b.HasMany(q => q.Options).WithOne().HasForeignKey(o => o.RunQuestionId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<QuizRunOptionRecord>(b =>
        {
            b.ToTable("quiz_run_options");
            b.HasKey(o => o.Id);
            b.Property(o => o.Id).ValueGeneratedNever();
            b.Property(o => o.Text).HasMaxLength(500);
        });
        modelBuilder.Entity<CashRegisterPhotoRecord>(b =>
        {
            b.ToTable("cash_register_photos");
            b.HasKey(p => p.Id);
            b.Property(p => p.Id).ValueGeneratedNever();
            b.Property(p => p.Extension).HasMaxLength(10);
        });
        modelBuilder.Entity<CashRegisterEventRecord>(b =>
        {
            b.ToTable("cash_register_events");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.RegisterName).HasMaxLength(100);
            b.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(e => new { e.StoreId, e.At });
        });
        modelBuilder.Entity<ExpenseOptionRecord>(b =>
        {
            b.ToTable("expense_options");
            b.HasKey(o => o.Id);
            b.Property(o => o.Id).ValueGeneratedNever();
            b.Property(o => o.Kind).HasConversion<string>().HasMaxLength(20);
            b.Property(o => o.Name).HasMaxLength(100);
            b.Property(o => o.IsActive).HasDefaultValue(true);
            b.HasIndex(o => new { o.Kind, o.SortOrder });
        });
        modelBuilder.Entity<ExpenseEntryRecord>(b =>
        {
            b.ToTable("expense_entries");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.Description).HasMaxLength(500);
            b.Property(e => e.Amount).HasPrecision(12, 2);
            b.HasIndex(e => new { e.EmployeeId, e.Date });
        });
        modelBuilder.Entity<ExpenseCostCenterRecord>(b =>
        {
            b.ToTable("expense_cost_centers");
            b.HasKey(c => c.EmployeeId);
            b.Property(c => c.EmployeeId).ValueGeneratedNever();
            b.Property(c => c.CostCenter).HasMaxLength(10);
        });
        modelBuilder.Entity<StoreRegisters.StoreCodeRecord>(b =>
        {
            b.ToTable("store_codes");
            b.HasKey(c => c.StoreId);
            b.Property(c => c.StoreId).ValueGeneratedNever();
            b.Property(c => c.Code).HasMaxLength(StoreRegisters.StoreCodeRecord.MaxLength);
            b.HasIndex(c => c.Code).IsUnique();
        });
        modelBuilder.Entity<StoreKeyRecord>(b =>
        {
            b.ToTable("store_keys");
            b.HasKey(k => k.Id);
            b.Property(k => k.Id).ValueGeneratedNever();
            b.Property(k => k.Name).HasMaxLength(100);
            b.Property(k => k.IsActive).HasDefaultValue(true);
            b.HasIndex(k => new { k.StoreId, k.Name }).IsUnique();
            b.HasIndex(k => k.HolderId);
        });
        modelBuilder.Entity<StoreKeyTransferRecord>(b =>
        {
            b.ToTable("store_key_transfers");
            b.HasKey(t => t.Id);
            b.Property(t => t.Id).ValueGeneratedNever();
            b.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(t => new { t.KeyId, t.RequestedAt });
            b.HasIndex(t => t.ToId);
            // one open handover per key: the database keeps it even when two requests meet
            b.HasIndex(t => t.KeyId).IsUnique().HasFilter("status = 'Pending'");
        });
        modelBuilder.Entity<FaqRecord>(b =>
        {
            b.ToTable("faqs");
            b.HasKey(f => f.Id);
            b.Property(f => f.Title).HasMaxLength(255);
            b.Property(f => f.ContentJson).HasColumnType("jsonb");
            b.HasIndex(f => new { f.Archived, f.SortOrder });
        });
        modelBuilder.Entity<FaqAttachmentRecord>(b =>
        {
            b.ToTable("faq_attachments");
            b.HasKey(a => a.Id);
            b.Property(a => a.FileName).HasMaxLength(255);
            b.Property(a => a.Extension).HasMaxLength(8);
            b.HasIndex(a => a.FaqId);
            // Deleting an entry deletes its attachments (the endpoint removes the files).
            b.HasOne<FaqRecord>().WithMany().HasForeignKey(a => a.FaqId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<FaqImageRecord>(b =>
        {
            b.ToTable("faq_images");
            b.HasKey(i => i.Id);
            b.Property(i => i.Extension).HasMaxLength(8);
            // Deleting an entry leaves its images orphaned (they can be deleted separately).
            b.HasOne<FaqRecord>().WithMany().HasForeignKey(i => i.FaqId).OnDelete(DeleteBehavior.SetNull);
        });
    }
}
