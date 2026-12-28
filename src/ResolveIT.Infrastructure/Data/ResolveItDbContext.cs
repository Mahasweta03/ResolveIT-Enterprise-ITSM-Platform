using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.ValueGeneration;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data;

public class ResolveItDbContext : IdentityDbContext<ApplicationUser>
{
    public ResolveItDbContext(DbContextOptions<ResolveItDbContext> options) : base(options) { }

    public DbSet<Team> Teams => Set<Team>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<TeamMember> TeamMembers => Set<TeamMember>();
    public DbSet<IncidentAssignment> IncidentAssignments => Set<IncidentAssignment>();
    public DbSet<JobCategory> JobCategories => Set<JobCategory>();
    public DbSet<Incident> Incidents => Set<Incident>();
    public DbSet<IncidentCategory> IncidentCategories => Set<IncidentCategory>();
    public DbSet<IncidentSla> IncidentSlas => Set<IncidentSla>();
    public DbSet<IncidentComment> IncidentComments => Set<IncidentComment>();
    public DbSet<IncidentHistory> IncidentHistory => Set<IncidentHistory>();
    public DbSet<IncidentAttachment> IncidentAttachments => Set<IncidentAttachment>();
    public DbSet<EngineerTask> EngineerTasks => Set<EngineerTask>();
    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<EscalationHistory> EscalationHistories => Set<EscalationHistory>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<AiFeedback> AIFeedback => Set<AiFeedback>();
    public DbSet<AiRequestMetric> AIRequestMetrics => Set<AiRequestMetric>();
    public DbSet<ProblemRecord> ProblemRecords => Set<ProblemRecord>();
    public DbSet<ProblemIncidentLink> ProblemIncidentLinks => Set<ProblemIncidentLink>();
    public DbSet<ChangeRequest> ChangeRequests => Set<ChangeRequest>();
    public DbSet<ChangeApproval> ChangeApprovals => Set<ChangeApproval>();
    public DbSet<TicketSequence> TicketSequences => Set<TicketSequence>();
    public DbSet<KnowledgeDocument> KnowledgeDocuments => Set<KnowledgeDocument>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<AiIndexingJob> AIIndexingJobs => Set<AiIndexingJob>();
    public DbSet<AiIndexedRecord> AIIndexedRecords => Set<AiIndexedRecord>();
    public DbSet<AiConversation> AIConversations => Set<AiConversation>();
    public DbSet<AiInvestigation> AIInvestigations => Set<AiInvestigation>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(ResolveItDbContext).Assembly);
        builder.Entity<TicketSequence>().HasKey(x => x.Name);
        builder.Entity<IncidentAttachment>().Property(x => x.FileName).HasMaxLength(260).IsRequired();
        builder.Entity<IncidentAttachment>().Property(x => x.ContentType).HasMaxLength(100).IsRequired();
        builder.Entity<IncidentAttachment>().Property(x => x.UploadedByUserId).HasMaxLength(450).IsRequired();
        builder.Entity<IncidentAttachment>().HasOne(x => x.Incident).WithMany().HasForeignKey(x => x.IncidentId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<EngineerTask>().Property(x => x.Title).HasMaxLength(300).IsRequired();
        builder.Entity<EngineerTask>().Property(x => x.AssignedToUserId).HasMaxLength(450).IsRequired();
        builder.Entity<EngineerTask>().Property(x => x.CreatedByUserId).HasMaxLength(450).IsRequired();
        builder.Entity<EngineerTask>().HasOne(x => x.Incident).WithMany().HasForeignKey(x => x.IncidentId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProblemRecord>().Property(x => x.ApprovedByUserId).HasMaxLength(450);
        builder.Entity<ApplicationUser>().Property(x => x.DisplayName).HasMaxLength(200);
        var employeeId = builder.Entity<ApplicationUser>().Property(x => x.EmployeeId).HasMaxLength(100).IsRequired().ValueGeneratedOnAdd();
        employeeId.Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore); // Later changes are never written.
        builder.Entity<ApplicationUser>().HasIndex(x => x.EmployeeId).IsUnique();
        if (Database.IsInMemory())
            employeeId.HasValueGenerator<InMemoryEmployeeIdGenerator>();
        else
        {
            builder.HasSequence<int>("EmployeeNumbers").StartsAt(1001);
            employeeId.HasDefaultValueSql("CONCAT('EMP-', NEXT VALUE FOR EmployeeNumbers)");
        }
        builder.Entity<ApplicationUser>().Property(x => x.Department).HasMaxLength(120);
        builder.Entity<ApplicationUser>().Property(x => x.JobTitle).HasMaxLength(120);
        builder.Entity<ApplicationUser>().HasOne(x => x.DepartmentRecord).WithMany(department => department.Users)
            .HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.SetNull);
        foreach (var entity in builder.Model.GetEntityTypes())
            foreach (var property in entity.GetProperties())
                if (property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?))
                    property.SetColumnType("datetime2");

        Seed(builder);
    }

    /// <summary>The database in memory has no sequences.</summary>
    private sealed class InMemoryEmployeeIdGenerator : ValueGenerator<string>
    {
        private static int _last = 1000;
        public override bool GeneratesTemporaryValues => false;
        public override string Next(EntityEntry entry) => $"EMP-{Interlocked.Increment(ref _last)}";
    }

    private static void Seed(ModelBuilder builder)
    {
        var seedTimestamp = new DateTime(2026, 12, 9, 8, 38, 52, 781, DateTimeKind.Utc);
        var teamId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        builder.Entity<Team>().HasData(new Team { Id = teamId, Name = "IT Operations", Description = "Core IT support", IsActive = true,
            CreatedAtUtc = seedTimestamp.AddTicks(7170), UpdatedAtUtc = seedTimestamp.AddTicks(7173) });
        builder.Entity<TicketSequence>().HasData(new TicketSequence { Name = "Incident", NextNumber = 1001 });
        builder.Entity<Team>().HasData(
            new Team { Id = Guid.Parse("20000000-0000-0000-0000-000000000001"), Name = "Application Support", Description = "Application and software support", IsActive = true, CreatedAtUtc = seedTimestamp, UpdatedAtUtc = seedTimestamp },
            new Team { Id = Guid.Parse("20000000-0000-0000-0000-000000000002"), Name = "Database Support", Description = "Database operations and support", IsActive = true, CreatedAtUtc = seedTimestamp, UpdatedAtUtc = seedTimestamp },
            new Team { Id = Guid.Parse("20000000-0000-0000-0000-000000000003"), Name = "Network Support", Description = "Network operations and support", IsActive = true, CreatedAtUtc = seedTimestamp, UpdatedAtUtc = seedTimestamp },
            new Team { Id = Guid.Parse("20000000-0000-0000-0000-000000000004"), Name = "Infrastructure Support", Description = "Infrastructure and platform support", IsActive = true, CreatedAtUtc = seedTimestamp, UpdatedAtUtc = seedTimestamp },
            new Team { Id = Guid.Parse("20000000-0000-0000-0000-000000000005"), Name = "Security Support", Description = "Security operations and support", IsActive = true, CreatedAtUtc = seedTimestamp, UpdatedAtUtc = seedTimestamp });
        builder.Entity<IncidentCategory>().HasData(
            new IncidentCategory { CategoryId = Guid.Parse("10000000-0000-0000-0000-000000000001"), CategoryName = "Application", Description = "Application and software issues", IsActive = true },
            new IncidentCategory { CategoryId = Guid.Parse("10000000-0000-0000-0000-000000000002"), CategoryName = "Database", Description = "Database availability and performance", IsActive = true },
            new IncidentCategory { CategoryId = Guid.Parse("10000000-0000-0000-0000-000000000003"), CategoryName = "Network", Description = "Network connectivity and routing", IsActive = true },
            new IncidentCategory { CategoryId = Guid.Parse("10000000-0000-0000-0000-000000000004"), CategoryName = "Infrastructure", Description = "Servers, cloud, and infrastructure", IsActive = true },
            new IncidentCategory { CategoryId = Guid.Parse("10000000-0000-0000-0000-000000000005"), CategoryName = "Security", Description = "Security events and controls", IsActive = true },
            new IncidentCategory { CategoryId = Guid.Parse("10000000-0000-0000-0000-000000000006"), CategoryName = "Hardware", Description = "End-user and datacenter hardware", IsActive = true },
            new IncidentCategory { CategoryId = Guid.Parse("10000000-0000-0000-0000-000000000007"), CategoryName = "Access Management", Description = "Account and access requests", IsActive = true });
        builder.Entity<JobCategory>().HasData(
            new JobCategory { JobCategoryId = Guid.Parse("30000000-0000-0000-0000-000000000001"), CategoryName = "Application Support", Description = "Application support and development", IsActive = true },
            new JobCategory { JobCategoryId = Guid.Parse("30000000-0000-0000-0000-000000000002"), CategoryName = "Database Administration", Description = "Database administration and operations", IsActive = true },
            new JobCategory { JobCategoryId = Guid.Parse("30000000-0000-0000-0000-000000000003"), CategoryName = "Network Support", Description = "Network engineering and support", IsActive = true },
            new JobCategory { JobCategoryId = Guid.Parse("30000000-0000-0000-0000-000000000004"), CategoryName = "Infrastructure Management", Description = "Infrastructure and platform management", IsActive = true },
            new JobCategory { JobCategoryId = Guid.Parse("30000000-0000-0000-0000-000000000005"), CategoryName = "Security Operations", Description = "Security operations and response", IsActive = true });
        builder.Entity<SlaPolicy>().HasData(
            new SlaPolicy { Id = Guid.Parse("00000000-0000-0000-0000-000000000001"), Priority = Domain.Enums.IncidentPriority.P1Critical, Name = "P1 Critical", ResponseMinutes = 15, ResolutionMinutes = 240, CreatedAtUtc = seedTimestamp.AddTicks(7333), UpdatedAtUtc = seedTimestamp.AddTicks(7333) },
            new SlaPolicy { Id = Guid.Parse("00000000-0000-0000-0000-000000000002"), Priority = Domain.Enums.IncidentPriority.P2High, Name = "P2 High", ResponseMinutes = 30, ResolutionMinutes = 480, CreatedAtUtc = seedTimestamp.AddTicks(7338), UpdatedAtUtc = seedTimestamp.AddTicks(7338) },
            new SlaPolicy { Id = Guid.Parse("00000000-0000-0000-0000-000000000003"), Priority = Domain.Enums.IncidentPriority.P3Medium, Name = "P3 Medium", ResponseMinutes = 240, ResolutionMinutes = 1440, CreatedAtUtc = seedTimestamp.AddTicks(7341), UpdatedAtUtc = seedTimestamp.AddTicks(7341) },
            new SlaPolicy { Id = Guid.Parse("00000000-0000-0000-0000-000000000004"), Priority = Domain.Enums.IncidentPriority.P4Low, Name = "P4 Low", ResponseMinutes = 480, ResolutionMinutes = 2880, CreatedAtUtc = seedTimestamp.AddTicks(7343), UpdatedAtUtc = seedTimestamp.AddTicks(7343) },
            new SlaPolicy { Id = Guid.Parse("00000000-0000-0000-0000-000000000005"), Priority = Domain.Enums.IncidentPriority.P5Planning, Name = "P5 Planning", ResponseMinutes = 1440, ResolutionMinutes = 4320, CreatedAtUtc = seedTimestamp.AddTicks(7345), UpdatedAtUtc = seedTimestamp.AddTicks(7345) });
    }
}
