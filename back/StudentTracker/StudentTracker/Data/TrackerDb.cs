using Microsoft.EntityFrameworkCore;
using StudentTracker.Models;

namespace StudentTracker.Data;

public sealed class TrackerDb(DbContextOptions<TrackerDb> options) : DbContext(options)
{
    public DbSet<UserAccount> Accounts => Set<UserAccount>();
    public DbSet<UserSession> Sessions => Set<UserSession>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectMembership> Memberships => Set<ProjectMembership>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<Submission> Submissions => Set<Submission>();
    public DbSet<ReviewDecision> Decisions => Set<ReviewDecision>();
    public DbSet<Comment> Comments => Set<Comment>();
    public DbSet<AuditEvent> History => Set<AuditEvent>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<EmailDelivery> EmailDeliveries => Set<EmailDelivery>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<AttachmentContent> AttachmentContents => Set<AttachmentContent>();
    public DbSet<CommandReceipt> CommandReceipts => Set<CommandReceipt>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var users = model.Entity<UserAccount>();
        users.HasIndex(x => x.Username).IsUnique();
        users.HasIndex(x => x.Email).IsUnique();

        var sessions = model.Entity<UserSession>();
        sessions.HasIndex(x => x.TokenHash).IsUnique();
        sessions.HasIndex(x => x.UserId);
        sessions.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        var projects = model.Entity<Project>();
        projects.HasIndex(x => x.NameKey).IsUnique();
        projects.Property(x => x.Version).IsConcurrencyToken();

        var members = model.Entity<ProjectMembership>();
        members.Ignore(x => x.Roles);
        members.HasMany(x => x.RoleAssignments).WithOne().HasForeignKey(x => x.MembershipId);
        members.Navigation(x => x.RoleAssignments).HasField("_roleAssignments")
            .UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        var memberRoles = model.Entity<MembershipRole>();
        memberRoles.ToTable("MembershipRoles", t => t.HasCheckConstraint("CK_MembershipRole_FunctionalRole",
            "\"Role\" IN (1, 2)"));
        memberRoles.HasKey(x => new { x.MembershipId, x.Role });
        members.HasAlternateKey(x => new { x.ProjectId, x.Id });
        members.HasIndex(x => new { x.ProjectId, x.UserId }).IsUnique().HasFilter("\"LeftAt\" IS NULL");
        members.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.NoAction);
        members.HasOne<Project>().WithMany(x => x.Members).HasForeignKey(x => x.ProjectId);

        var invites = model.Entity<Invitation>();
        invites.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId);
        invites.HasOne(x => x.Sender)
            .WithMany()
            .HasForeignKey(x => x.SenderId)
            .OnDelete(DeleteBehavior.NoAction);
        invites.HasOne(x => x.Recipient)
            .WithMany()
            .HasForeignKey(x => x.RecipientId)
            .OnDelete(DeleteBehavior.NoAction);
        invites.HasIndex(x => new { x.ProjectId, x.RecipientId }).IsUnique().HasFilter("\"Status\" = 0");
        invites.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Invitation_Expiry", "\"ExpiresAt\" = \"SentAt\" + interval '168 hours'");
        });

        invites.Ignore(x => x.Roles);
        invites.HasMany(x => x.RoleAssignments).WithOne().HasForeignKey(x => x.InvitationId);
        invites.Navigation(x => x.RoleAssignments).HasField("_roleAssignments")
            .UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        var invitationRoles = model.Entity<InvitationRole>();
        invitationRoles.ToTable("InvitationRoles", t => t.HasCheckConstraint("CK_InvitationRole_FunctionalRole",
            "\"Role\" IN (1, 2)"));
        invitationRoles.HasKey(x => new { x.InvitationId, x.Role });

        var tickets = model.Entity<Ticket>();
        tickets.HasAlternateKey(x => new { x.ProjectId, x.Id });
        tickets.HasIndex(x => new { x.ProjectId, x.Number }).IsUnique();
        tickets.Property(x => x.Version).IsConcurrencyToken();
        tickets.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId);
        tickets.HasOne(x => x.Reporter)
            .WithMany()
            .HasForeignKey(x => x.ReporterId)
            .OnDelete(DeleteBehavior.NoAction);
        tickets.HasOne(x => x.Assignee)
            .WithMany()
            .HasForeignKey(x => new { x.ProjectId, x.AssigneeMembershipId })
            .HasPrincipalKey(x => new { x.ProjectId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        tickets.HasOne<Ticket>()
            .WithMany()
            .HasForeignKey(x => new { x.ProjectId, x.CanonicalOriginalId })
            .HasPrincipalKey(x => new { x.ProjectId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        tickets.HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(x => x.DeadlineSetById)
            .OnDelete(DeleteBehavior.NoAction);
        tickets.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Ticket_Assignment", "\"Status\" NOT IN (1, 2) OR \"AssigneeMembershipId\" IS NOT NULL");
            t.HasCheckConstraint("CK_Ticket_DeadlineAuthor", """("DueDate" IS NULL) = ("DeadlineSetById" IS NULL)""");
            t.HasCheckConstraint("CK_Ticket_Canonical", "\"CanonicalOriginalId\" IS NULL OR (\"Status\" = 3 AND \"CanonicalOriginalId\" <> \"Id\")");
        });

        var submissions = model.Entity<Submission>();
        submissions.HasOne<Ticket>()
            .WithMany(x => x.Submissions)
            .HasForeignKey(x => new { x.ProjectId, x.TicketId })
            .HasPrincipalKey(x => new { x.ProjectId, x.Id });
        submissions.HasOne<Ticket>()
            .WithMany()
            .HasForeignKey(x => new { x.ProjectId, x.SelectedDuplicateId })
            .HasPrincipalKey(x => new { x.ProjectId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        submissions.HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(x => x.AuthorId)
            .OnDelete(DeleteBehavior.NoAction);
        submissions.HasIndex(x => new { x.TicketId, x.AttemptNo }).IsUnique();
        submissions.HasIndex(x => x.TicketId).IsUnique().HasFilter("\"State\" IN (0, 1)");
        submissions.ToTable(t => t.HasCheckConstraint("CK_Submission_Result",
            """
            ("Kind" = 0 AND "Release" IS NOT NULL AND "ChangeUrl" IS NOT NULL AND "SelectedDuplicateId" IS NULL)
            OR ("Kind" = 2 AND "Reason" IS NOT NULL AND "SelectedDuplicateId" IS NOT NULL AND "SelectedDuplicateId" <> "TicketId"
                AND "Release" IS NULL AND "ChangeUrl" IS NULL)
            OR ("Kind" IN (1, 3) AND "Reason" IS NOT NULL AND "SelectedDuplicateId" IS NULL
                AND "Release" IS NULL AND "ChangeUrl" IS NULL)
            """));

        var decisions = model.Entity<ReviewDecision>();
        decisions.HasOne<Submission>()
            .WithOne(x => x.Decision)
            .HasForeignKey<ReviewDecision>(x => x.SubmissionId);
        decisions.HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(x => x.ReviewerId)
            .OnDelete(DeleteBehavior.NoAction);
        decisions.ToTable(t => t.HasCheckConstraint("CK_Review_Remark", "\"Accepted\" OR nullif(btrim(\"Remark\"), '') IS NOT NULL"));

        var comments = model.Entity<Comment>();
        comments.HasOne<Ticket>().WithMany().HasForeignKey(x => x.TicketId);
        comments.HasOne(x => x.Author)
            .WithMany()
            .HasForeignKey(x => x.AuthorId)
            .OnDelete(DeleteBehavior.NoAction);
        comments.HasMany(x => x.Mentions).WithMany().UsingEntity("CommentMentions");

        var history = model.Entity<AuditEvent>();
        history.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId);
        history.HasOne<Ticket>()
            .WithMany()
            .HasForeignKey(x => x.TicketId)
            .OnDelete(DeleteBehavior.NoAction);
        history.HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(x => x.ActorId)
            .OnDelete(DeleteBehavior.NoAction);
        history.HasOne<Submission>()
            .WithMany()
            .HasForeignKey(x => x.RelatedAttemptId)
            .OnDelete(DeleteBehavior.NoAction);
        history.Property(x => x.ActorKind).HasConversion<string>();
        history.ToTable(t => t.HasCheckConstraint("CK_History_ActorKind",
            "(\"ActorKind\" = 'User' AND \"ActorId\" IS NOT NULL) OR (\"ActorKind\" = 'System' AND \"ActorId\" IS NULL)"));
        history.Property(x => x.OldValue).HasColumnType("jsonb");
        history.Property(x => x.NewValue).HasColumnType("jsonb");

        var notifications = model.Entity<Notification>();
        notifications.HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(x => x.RecipientId)
            .OnDelete(DeleteBehavior.NoAction);
        notifications.HasIndex(x => new { x.RecipientId, x.EventId }).IsUnique();
        notifications.HasIndex(x => new { x.RecipientId, x.CreatedAt });
        model.Entity<EmailDelivery>().HasOne<Notification>()
            .WithOne()
            .HasForeignKey<EmailDelivery>(x => x.NotificationId);
        model.Entity<EmailDelivery>().HasIndex(x => new { x.State, x.NextAttemptAt });

        var attachments = model.Entity<Attachment>();
        attachments.HasOne<Ticket>()
            .WithMany()
            .HasForeignKey(x => x.TicketId)
            .OnDelete(DeleteBehavior.Cascade);
        attachments.HasOne<Comment>()
            .WithMany()
            .HasForeignKey(x => x.CommentId)
            .OnDelete(DeleteBehavior.Cascade);
        attachments.HasOne<Submission>()
            .WithMany()
            .HasForeignKey(x => x.SubmissionId)
            .OnDelete(DeleteBehavior.Cascade);
        attachments.HasOne<ReviewDecision>()
            .WithMany()
            .HasForeignKey(x => x.ReviewDecisionId)
            .OnDelete(DeleteBehavior.Cascade);
        attachments.HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(x => x.UploadedById)
            .OnDelete(DeleteBehavior.NoAction);
        attachments.HasOne(x => x.Content)
            .WithOne()
            .HasForeignKey<AttachmentContent>(x => x.Id);
        attachments.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Attachment_OneOwner",
                """num_nonnulls("TicketId", "CommentId", "SubmissionId", "ReviewDecisionId") = 1""");
            t.HasCheckConstraint("CK_Attachment_Size", "\"ByteSize\" BETWEEN 1 AND 10485760");
        });

        var receipts = model.Entity<CommandReceipt>();
        receipts.HasKey(x => new { x.ActorId, x.Key });
        receipts.HasIndex(x => x.ProjectId);
        receipts.Property(x => x.Key).HasMaxLength(160);
        receipts.Property(x => x.Result).HasColumnType("jsonb");
    }
}
