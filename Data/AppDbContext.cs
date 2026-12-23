using Microsoft.EntityFrameworkCore;
using SkillTree.Models;

namespace SkillTree.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<LearningPath> Paths { get; set; } = null!;
    public DbSet<User> Users { get; set; } = null!;
    public DbSet<Topic> Topics { get; set; } = null!;
    public DbSet<Prerequisite> Prerequisites { get; set; } = null!;
    public DbSet<Material> Materials { get; set; } = null!;
    public DbSet<TopicFile> TopicFiles { get; set; } = null!;
    public DbSet<TopicNote> TopicNotes { get; set; } = null!;
    public DbSet<MaterialRead> MaterialReads { get; set; } = null!;
    public DbSet<PageRow> Pages { get; set; } = null!;
    public DbSet<Question> Questions { get; set; } = null!;
    public DbSet<QuizSession> QuizSessions { get; set; } = null!;
    public DbSet<Progress> Progresses { get; set; } = null!;
    public DbSet<Attempt> Attempts { get; set; } = null!;
    public DbSet<LiveSession> LiveSessions { get; set; } = null!;
    public DbSet<ClassBooking> ClassBookings { get; set; } = null!;
    public DbSet<ImpersonationLog> ImpersonationLogs { get; set; } = null!;
    public DbSet<Notification> Notifications { get; set; } = null!;
    public DbSet<Doubt> Doubts { get; set; } = null!;
    public DbSet<Assignment> Assignments { get; set; } = null!;
    public DbSet<Submission> Submissions { get; set; } = null!;
    public DbSet<ClassAttendance> Attendances { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LearningPath>(e =>
        {
            e.Property(p => p.Id).ValueGeneratedNever();
            e.Property(p => p.Name).HasMaxLength(100);
            e.Property(p => p.Description).HasMaxLength(200);
        });

        modelBuilder.Entity<User>(e =>
        {
            e.Property(u => u.Id).ValueGeneratedNever();
            e.Property(u => u.Name).HasMaxLength(100);
            e.Property(u => u.Email).HasMaxLength(100);
            e.Property(u => u.Password).HasMaxLength(200);
            e.Property(u => u.Role).HasMaxLength(20);
            e.Property(u => u.Bio).HasMaxLength(300);
            e.Property(u => u.Phone).HasMaxLength(30);
            e.Property(u => u.City).HasMaxLength(60);
            e.Property(u => u.Avatar).HasMaxLength(100);
            e.Property(u => u.McpKeyHash).HasMaxLength(64);
            e.HasIndex(u => u.Email).IsUnique();
            e.HasIndex(u => u.McpKeyHash);
            e.ToTable(t => t.HasCheckConstraint("CK_Users_Role", "\"Role\" IN ('Super Admin', 'Teacher', 'Student')"));
        });

        modelBuilder.Entity<Topic>(e =>
        {
            e.Property(t => t.Id).ValueGeneratedNever();
            e.Property(t => t.Title).HasMaxLength(100);
            e.Property(t => t.WeekLabel).HasMaxLength(20);
            e.Property(t => t.Subtitle).HasMaxLength(100);
            e.Property(t => t.Description).HasMaxLength(200);
            e.HasIndex(t => t.Title).IsUnique();
            e.HasOne<LearningPath>().WithMany().HasForeignKey(t => t.PathId);
        });

        modelBuilder.Entity<Prerequisite>(e =>
        {
            e.HasKey(p => new { p.TopicId, p.NeedsId });
            e.HasOne<Topic>().WithMany().HasForeignKey(p => p.TopicId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Topic>().WithMany().HasForeignKey(p => p.NeedsId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Material>(e =>
        {
            e.Property(m => m.Title).HasMaxLength(100);
            e.Property(m => m.Kind).HasMaxLength(10);
            e.Property(m => m.Detail).HasMaxLength(100);
            e.HasOne<Topic>().WithMany().HasForeignKey(m => m.TopicId).OnDelete(DeleteBehavior.Cascade);
        });

        // teacher content stays when a student is deleted; a teacher who still owns content cannot be deleted
        modelBuilder.Entity<TopicFile>(e =>
        {
            e.Property(f => f.Title).HasMaxLength(150);
            e.Property(f => f.FileName).HasMaxLength(200);
            e.Property(f => f.StoredName).HasMaxLength(100);
            e.HasOne<Topic>().WithMany().HasForeignKey(f => f.TopicId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(f => f.UploadedBy).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TopicNote>(e =>
        {
            e.Property(n => n.Title).HasMaxLength(150);
            e.Property(n => n.Body).HasMaxLength(8000);
            e.HasOne<Topic>().WithMany().HasForeignKey(n => n.TopicId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(n => n.UploadedBy).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MaterialRead>(e =>
        {
            e.Property(r => r.Kind).HasMaxLength(10);
            e.HasIndex(r => new { r.UserId, r.Kind, r.ItemId }).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Topic>().WithMany().HasForeignKey(r => r.TopicId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PageRow>(e =>
        {
            e.Property(p => p.Heading).HasMaxLength(100);
            e.HasOne<Topic>().WithMany().HasForeignKey(p => p.TopicId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Question>(e =>
        {
            e.Property(q => q.Text).HasMaxLength(500);
            e.Property(q => q.Option1).HasMaxLength(250);
            e.Property(q => q.Option2).HasMaxLength(250);
            e.Property(q => q.Option3).HasMaxLength(250);
            e.Property(q => q.Option4).HasMaxLength(250);
            e.Property(q => q.Source).HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("CK_Questions_Correct", "\"Correct\" BETWEEN 0 AND 3"));
            e.HasOne<Topic>().WithMany().HasForeignKey(q => q.TopicId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(q => q.CreatedBy).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<QuizSession>(e =>
        {
            e.Property(s => s.QuestionIds).HasMaxLength(200);
            e.Property(s => s.Status).HasMaxLength(12);
            e.Property(s => s.Reason).HasMaxLength(200);
            e.HasIndex(s => new { s.UserId, s.Status });
            e.HasOne<User>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Topic>().WithMany().HasForeignKey(s => s.TopicId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Progress>(e =>
        {
            e.HasKey(p => new { p.UserId, p.TopicId });
            e.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Topic>().WithMany().HasForeignKey(p => p.TopicId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Attempt>(e =>
        {
            e.Property(a => a.Note).HasMaxLength(200);
            e.HasOne<User>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Topic>().WithMany().HasForeignKey(a => a.TopicId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LiveSession>(e =>
        {
            e.Property(s => s.Title).HasMaxLength(100);
            e.ToTable(t => t.HasCheckConstraint("CK_LiveSessions_Capacity", "\"Capacity\" BETWEEN 1 AND 30"));
            e.HasOne<Topic>().WithMany().HasForeignKey(s => s.TopicId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(s => s.TeacherId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ClassBooking>(e =>
        {
            e.Property(b => b.Status).HasMaxLength(10);
            e.HasIndex(b => new { b.SessionId, b.UserId }).IsUnique();
            e.HasOne<LiveSession>().WithMany().HasForeignKey(b => b.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(b => b.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ImpersonationLog>(e =>
        {
            e.HasOne<User>().WithMany().HasForeignKey(l => l.AdminId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(l => l.TeacherId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Notification>(e =>
        {
            e.Property(n => n.Kind).HasMaxLength(20);
            e.Property(n => n.Title).HasMaxLength(150);
            e.Property(n => n.Body).HasMaxLength(400);
            e.Property(n => n.Link).HasMaxLength(200);
            e.HasIndex(n => new { n.UserId, n.IsRead });
            e.HasOne<User>().WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Doubt>(e =>
        {
            e.Property(d => d.Text).HasMaxLength(1000);
            e.Property(d => d.Answer).HasMaxLength(3000);
            e.HasOne<Topic>().WithMany().HasForeignKey(d => d.TopicId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(d => d.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(d => d.AnsweredBy).OnDelete(DeleteBehavior.SetNull);
        });

        // a teacher who still has assignments cannot be deleted; deleting a student removes their submissions
        modelBuilder.Entity<Assignment>(e =>
        {
            e.Property(a => a.Title).HasMaxLength(150);
            e.Property(a => a.Instructions).HasMaxLength(4000);
            e.Property(a => a.FileName).HasMaxLength(200);
            e.Property(a => a.StoredName).HasMaxLength(100);
            e.ToTable(t => t.HasCheckConstraint("CK_Assignments_MaxMarks", "\"MaxMarks\" BETWEEN 1 AND 100"));
            e.HasOne<Topic>().WithMany().HasForeignKey(a => a.TopicId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(a => a.TeacherId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Submission>(e =>
        {
            e.Property(s => s.Text).HasMaxLength(8000);
            e.Property(s => s.FileName).HasMaxLength(200);
            e.Property(s => s.StoredName).HasMaxLength(100);
            e.Property(s => s.Feedback).HasMaxLength(2000);
            e.HasIndex(s => new { s.AssignmentId, s.StudentId }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("CK_Submissions_Marks", "\"Marks\" IS NULL OR \"Marks\" >= 0"));
            e.HasOne<Assignment>().WithMany().HasForeignKey(s => s.AssignmentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(s => s.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(s => s.GradedBy).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ClassAttendance>(e =>
        {
            e.HasIndex(a => new { a.SessionId, a.UserId });
            e.HasOne<LiveSession>().WithMany().HasForeignKey(a => a.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
