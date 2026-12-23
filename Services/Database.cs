using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SkillTree.Data;
using SkillTree.Models;

namespace SkillTree.Services;

public partial class Database
{
    private readonly DbContextOptions<AppDbContext> _options;

    public Database(IConfiguration configuration)
    {
        string connection =
            configuration.GetConnectionString("EfConnection")
            ?? throw new InvalidOperationException("EfConnection was not found.");

        _options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options;

        _seedDemo = !string.Equals(configuration["SeedDemoData"], "false", StringComparison.OrdinalIgnoreCase);
    }

    private readonly bool _seedDemo;

    private AppDbContext Open() => new AppDbContext(_options);

    public async Task EnsureCreatedAsync()
    {
        await using AppDbContext db = Open();
        await db.Database.MigrateAsync();

        if (!await db.Topics.AnyAsync())
        {
            await SeedData.LoadAsync(this);
        }

        if (!await db.Users.AnyAsync(u => u.Email == SeedData.AdminEmail))
        {
            User? oldAdmin = await db.Users.Where(u => u.Role == "Super Admin").OrderBy(u => u.Id).FirstOrDefaultAsync();
            if (oldAdmin != null)
            {
                oldAdmin.Name = "System Admin";
                oldAdmin.Email = SeedData.AdminEmail;
                oldAdmin.Password = Hash(SeedData.AdminPassword);
                await db.SaveChangesAsync();
            }
            else
            {
                await AddUserAsync(await NextUserIdAsync(), "System Admin", SeedData.AdminEmail, "Super Admin", SeedData.AdminPassword);
            }
        }

        await CloseOpenAttendanceAsync();
        if (_seedDemo) await SeedDemoAsync();
    }

    public async Task<List<User>> GetUsersAsync()
    {
        await using AppDbContext db = Open();
        return await db.Users
            .OrderBy(u => u.Id)
            .Select(u => new User { Id = u.Id, Name = u.Name, Email = u.Email, Role = u.Role, Bio = u.Bio, Phone = u.Phone, City = u.City, Avatar = u.Avatar, JoinedAt = u.JoinedAt, HideFromLeaderboard = u.HideFromLeaderboard })
            .ToListAsync();
    }

    public async Task<User?> GetUserAsync(int id)
    {
        await using AppDbContext db = Open();
        return await db.Users
            .Where(u => u.Id == id)
            .Select(u => new User { Id = u.Id, Name = u.Name, Email = u.Email, Role = u.Role, Bio = u.Bio, Phone = u.Phone, City = u.City, Avatar = u.Avatar, JoinedAt = u.JoinedAt, HideFromLeaderboard = u.HideFromLeaderboard })
            .FirstOrDefaultAsync();
    }

    // ---------------- passwords ----------------
    // New passwords use ASP.NET Core's PasswordHasher (salted PBKDF2).
    // Old accounts still have an unsalted SHA-256 hash; they are upgraded the next time they log in.
    private static readonly PasswordHasher<User> Hasher = new();

    public static string Hash(string password) => Hasher.HashPassword(new User(), password);

    private static string OldSha(string password) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(password)));

    private static bool IsOldHash(string stored) => stored.Length == 64 && stored.All(Uri.IsHexDigit);

    private static bool Verify(string stored, string password)
    {
        if (IsOldHash(stored)) return string.Equals(stored, OldSha(password), StringComparison.OrdinalIgnoreCase);
        try { return Hasher.VerifyHashedPassword(new User(), stored, password) != PasswordVerificationResult.Failed; }
        catch (FormatException) { return false; }
    }

    public async Task AddUserAsync(int id, string name, string email, string role, string password)
    {
        await using AppDbContext db = Open();
        db.Users.Add(new User { Id = id, Name = name, Email = email.Trim().ToLower(), Password = Hash(password), Role = role, JoinedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }

    // Picks the next free id and inserts the user. If two people register at the same moment and get
    // the same id, the database rejects the second insert, so we simply try again with the next id.
    public async Task<User> CreateUserAsync(string name, string email, string role, string password)
    {
        for (int attempt = 0; ; attempt++)
        {
            int id = await NextUserIdAsync();
            try
            {
                await AddUserAsync(id, name, email, role, password);
                return new User { Id = id, Name = name, Email = email.Trim().ToLower(), Role = role, JoinedAt = DateTime.UtcNow };
            }
            catch (DbUpdateException) when (attempt < 4)
            {
                // the email itself is taken: that is a real error, not an id collision
                if (await EmailExistsAsync(email)) throw;
                await Task.Delay(20 * (attempt + 1));
            }
        }
    }

    public async Task<bool> EmailExistsAsync(string email)
    {
        string clean = email.Trim().ToLower();
        await using AppDbContext db = Open();
        return await db.Users.AnyAsync(u => u.Email.ToLower() == clean);
    }

    public async Task<User?> LoginAsync(string email, string password)
    {
        string clean = email.Trim().ToLower();
        await using AppDbContext db = Open();
        User? user = await db.Users.FirstOrDefaultAsync(u => u.Email == clean);
        if (user == null || !Verify(user.Password, password)) return null;

        if (IsOldHash(user.Password))
        {
            user.Password = Hash(password);          // upgrade the old SHA-256 hash
            await db.SaveChangesAsync();
        }
        return new User { Id = user.Id, Name = user.Name, Email = user.Email, Role = user.Role, Bio = user.Bio, Phone = user.Phone, City = user.City, Avatar = user.Avatar, JoinedAt = user.JoinedAt, HideFromLeaderboard = user.HideFromLeaderboard };
    }

    // ---------------- profile ----------------
    public async Task UpdateProfileAsync(int id, string name, string bio, string phone, string city)
    {
        await using AppDbContext db = Open();
        User? user = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return;
        user.Name = name;
        user.Bio = bio;
        user.Phone = phone;
        user.City = city;
        await db.SaveChangesAsync();
    }

    public async Task<string> SetAvatarAsync(int id, string storedName)
    {
        await using AppDbContext db = Open();
        User? user = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return "";
        string old = user.Avatar;
        user.Avatar = storedName;
        await db.SaveChangesAsync();
        return old;
    }

    public async Task<bool> ChangePasswordAsync(int id, string current, string next)
    {
        await using AppDbContext db = Open();
        User? user = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null || !Verify(user.Password, current)) return false;
        user.Password = Hash(next);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<User?> GetUserByEmailAsync(string email)
    {
        string clean = email.Trim().ToLower();
        await using AppDbContext db = Open();
        return await db.Users
            .Where(u => u.Email.ToLower() == clean)
            .Select(u => new User { Id = u.Id, Name = u.Name, Email = u.Email, Role = u.Role, Bio = u.Bio, Phone = u.Phone, City = u.City, Avatar = u.Avatar, JoinedAt = u.JoinedAt, HideFromLeaderboard = u.HideFromLeaderboard })
            .FirstOrDefaultAsync();
    }

    public async Task<User> AddSocialUserAsync(string name, string email) =>
        await CreateUserAsync(name, email, "Student", Guid.NewGuid().ToString("N"));

    public async Task<int> NextUserIdAsync()
    {
        await using AppDbContext db = Open();
        return (await db.Users.MaxAsync(u => (int?)u.Id) ?? 0) + 1;
    }

    public async Task AddPathAsync(int id, string name, string description)
    {
        await using AppDbContext db = Open();
        db.Paths.Add(new LearningPath { Id = id, Name = name, Description = description });
        await db.SaveChangesAsync();
    }

    public async Task<LearningPath> GetPathAsync()
    {
        await using AppDbContext db = Open();
        LearningPath? path = await db.Paths.OrderBy(p => p.Id).FirstOrDefaultAsync();
        return path ?? new LearningPath { Name = "Visual Programming" };
    }

    public async Task<List<Topic>> GetTopicsAsync()
    {
        await using AppDbContext db = Open();
        List<Topic> topics = await db.Topics.OrderBy(t => t.Id).ToListAsync();
        List<Prerequisite> links = await db.Prerequisites.ToListAsync();

        foreach (Topic topic in topics)
        {
            topic.Needs = links.Where(l => l.TopicId == topic.Id).Select(l => l.NeedsId).ToList();
        }
        return topics;
    }

    public async Task<Topic?> GetTopicAsync(int id)
    {
        await using AppDbContext db = Open();
        Topic? topic = await db.Topics.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
        if (topic != null)
            topic.Needs = await db.Prerequisites.Where(p => p.TopicId == id).Select(p => p.NeedsId).ToListAsync();
        return topic;
    }

    public async Task<int> NextTopicIdAsync()
    {
        await using AppDbContext db = Open();
        return (await db.Topics.MaxAsync(t => (int?)t.Id) ?? 0) + 1;
    }

    public async Task AddTopicAsync(Topic topic)
    {
        await using AppDbContext db = Open();
        db.Topics.Add(new Topic
        {
            Id = topic.Id,
            Title = topic.Title,
            WeekLabel = topic.WeekLabel,
            Subtitle = topic.Subtitle,
            Description = topic.Description,
            EstimatedHours = topic.EstimatedHours
        });
        foreach (int needId in topic.Needs.Distinct())
        {
            db.Prerequisites.Add(new Prerequisite { TopicId = topic.Id, NeedsId = needId });
        }
        await db.SaveChangesAsync();
    }

    public async Task UpdateTopicAsync(Topic topic)
    {
        await using AppDbContext db = Open();
        Topic? saved = await db.Topics.FirstOrDefaultAsync(t => t.Id == topic.Id);
        if (saved == null) return;

        saved.Title = topic.Title;
        saved.WeekLabel = topic.WeekLabel;
        saved.Subtitle = topic.Subtitle;
        saved.Description = topic.Description;
        saved.EstimatedHours = topic.EstimatedHours;

        db.Prerequisites.RemoveRange(db.Prerequisites.Where(p => p.TopicId == topic.Id));
        foreach (int needId in topic.Needs.Distinct())
        {
            db.Prerequisites.Add(new Prerequisite { TopicId = topic.Id, NeedsId = needId });
        }
        await db.SaveChangesAsync();
    }

    // returns the stored names of the PDF files of the topic, so the caller can delete them from disk
    public async Task<List<string>> DeleteTopicAsync(int id)
    {
        await using AppDbContext db = Open();
        Topic? topic = await db.Topics.FirstOrDefaultAsync(t => t.Id == id);
        if (topic == null) return new List<string>();

        List<string> files = await db.TopicFiles.Where(f => f.TopicId == id).Select(f => f.StoredName).ToListAsync();
        db.Topics.Remove(topic);
        await db.SaveChangesAsync();
        return files;
    }

    public async Task<List<LessonPage>> GetPagesAsync(int topicId)
    {
        await using AppDbContext db = Open();
        List<PageRow> rows = await db.Pages.Where(p => p.TopicId == topicId).OrderBy(p => p.PageNo).ToListAsync();
        return rows.Select(r => new LessonPage(r.Heading, r.Body)).ToList();
    }

    public async Task<int> CountPagesAsync(int topicId)
    {
        await using AppDbContext db = Open();
        return await db.Pages.CountAsync(p => p.TopicId == topicId);
    }

    public async Task AddPageAsync(int topicId, int pageNo, LessonPage page)
    {
        await using AppDbContext db = Open();
        db.Pages.Add(new PageRow { TopicId = topicId, PageNo = pageNo, Heading = page.Heading, Body = page.Body });
        await db.SaveChangesAsync();
    }

    public async Task<List<Question>> GetQuestionsAsync(int topicId)
    {
        await using AppDbContext db = Open();
        return await db.Questions.Where(q => q.TopicId == topicId).OrderBy(q => q.Id).ToListAsync();
    }

    public async Task<int> AddQuestionAsync(int topicId, Question q)
    {
        await using AppDbContext db = Open();
        Question row = new Question
        {
            TopicId = topicId,
            Text = q.Text,
            Options = q.Options,
            Correct = q.Correct,
            Source = q.Source,
            CreatedBy = q.CreatedBy
        };
        db.Questions.Add(row);
        await db.SaveChangesAsync();
        return row.Id;
    }

    public async Task<Question?> GetQuestionAsync(int id)
    {
        await using AppDbContext db = Open();
        return await db.Questions.AsNoTracking().FirstOrDefaultAsync(q => q.Id == id);
    }

    public async Task<List<Question>> GetQuestionsByIdsAsync(List<int> ids)
    {
        await using AppDbContext db = Open();
        List<Question> rows = await db.Questions.AsNoTracking().Where(q => ids.Contains(q.Id)).ToListAsync();
        return ids.Select(id => rows.FirstOrDefault(q => q.Id == id)).Where(q => q != null).Select(q => q!).ToList();
    }

    public async Task UpdateQuestionAsync(Question q)
    {
        await using AppDbContext db = Open();
        Question? row = await db.Questions.FirstOrDefaultAsync(x => x.Id == q.Id);
        if (row == null) return;
        row.Text = q.Text;
        row.Options = q.Options;
        row.Correct = q.Correct;
        await db.SaveChangesAsync();
    }

    public async Task DeleteQuestionAsync(int id)
    {
        await using AppDbContext db = Open();
        Question? row = await db.Questions.FirstOrDefaultAsync(x => x.Id == id);
        if (row == null) return;
        db.Questions.Remove(row);
        await db.SaveChangesAsync();
    }

    public async Task<Dictionary<int, int>> CountQuestionsAsync()
    {
        await using AppDbContext db = Open();
        var rows = await db.Questions.GroupBy(q => q.TopicId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        return rows.ToDictionary(r => r.Key, r => r.N);
    }

    public async Task<Progress> GetProgressAsync(int userId, int topicId)
    {
        await using AppDbContext db = Open();
        Progress? row = await db.Progresses.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId && p.TopicId == topicId);
        return row ?? new Progress { UserId = userId, TopicId = topicId };
    }

    public async Task<List<Progress>> GetProgressOfAsync(int userId)
    {
        await using AppDbContext db = Open();
        return await db.Progresses.AsNoTracking().Where(p => p.UserId == userId).ToListAsync();
    }

    public async Task<List<Progress>> GetAllProgressAsync()
    {
        await using AppDbContext db = Open();
        return await db.Progresses.AsNoTracking().ToListAsync();
    }

    public async Task SaveProgressAsync(Progress p)
    {
        await using AppDbContext db = Open();
        Progress? saved = await db.Progresses.FirstOrDefaultAsync(x => x.UserId == p.UserId && x.TopicId == p.TopicId);
        if (saved == null)
        {
            db.Progresses.Add(new Progress
            {
                UserId = p.UserId,
                TopicId = p.TopicId,
                StartedAt = p.StartedAt,
                FurthestPage = p.FurthestPage,
                PdfRead = p.PdfRead,
                PdfReadAt = p.PdfReadAt,
                QuizPassed = p.QuizPassed,
                CompletedAt = p.CompletedAt
            });
        }
        else
        {
            saved.StartedAt = p.StartedAt;
            saved.FurthestPage = p.FurthestPage;
            saved.PdfRead = p.PdfRead;
            saved.PdfReadAt = p.PdfReadAt;
            saved.QuizPassed = p.QuizPassed;
            saved.CompletedAt = p.CompletedAt;
        }
        await db.SaveChangesAsync();
    }

    public async Task AddAttemptAsync(Attempt a)
    {
        await using AppDbContext db = Open();
        db.Attempts.Add(new Attempt
        {
            UserId = a.UserId,
            TopicId = a.TopicId,
            Score = a.Score,
            Total = a.Total,
            Passed = a.Passed,
            At = a.At,
            Note = a.Note
        });
        await db.SaveChangesAsync();
    }

    public async Task<List<Attempt>> GetAttemptsAsync(int userId, int topicId)
    {
        await using AppDbContext db = Open();
        return await db.Attempts.AsNoTracking().Where(a => a.UserId == userId && a.TopicId == topicId).OrderBy(a => a.At).ToListAsync();
    }

    public async Task<List<Attempt>> GetAllAttemptsAsync()
    {
        await using AppDbContext db = Open();
        return await db.Attempts.AsNoTracking().OrderBy(a => a.At).ToListAsync();
    }

    public async Task<List<Material>> GetMaterialsAsync(int topicId)
    {
        await using AppDbContext db = Open();
        return await db.Materials.AsNoTracking()
            .Where(m => m.TopicId == topicId)
            .OrderByDescending(m => m.Required).ThenBy(m => m.Id)
            .ToListAsync();
    }

    public async Task AddMaterialAsync(int topicId, string title, string kind, string detail, bool required)
    {
        await using AppDbContext db = Open();
        db.Materials.Add(new Material { TopicId = topicId, Title = title, Kind = kind, Detail = detail, Required = required });
        await db.SaveChangesAsync();
    }

    public async Task<List<TopicFile>> GetFilesAsync(int topicId)
    {
        await using AppDbContext db = Open();
        return await db.TopicFiles.AsNoTracking().Where(f => f.TopicId == topicId).OrderByDescending(f => f.Id).ToListAsync();
    }

    public async Task<TopicFile?> GetFileAsync(int id)
    {
        await using AppDbContext db = Open();
        return await db.TopicFiles.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id);
    }

    public async Task AddFileAsync(TopicFile f)
    {
        await using AppDbContext db = Open();
        db.TopicFiles.Add(new TopicFile
        {
            TopicId = f.TopicId,
            Title = f.Title,
            FileName = f.FileName,
            StoredName = f.StoredName,
            SizeBytes = f.SizeBytes,
            UploadedBy = f.UploadedBy,
            UploadedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    public async Task DeleteFileAsync(int id)
    {
        await using AppDbContext db = Open();
        TopicFile? file = await db.TopicFiles.FirstOrDefaultAsync(f => f.Id == id);
        if (file == null) return;
        db.TopicFiles.Remove(file);
        await db.SaveChangesAsync();
    }

    public async Task<List<TopicNote>> GetNotesAsync(int topicId)
    {
        await using AppDbContext db = Open();
        return await db.TopicNotes.AsNoTracking().Where(n => n.TopicId == topicId).OrderByDescending(n => n.Id).ToListAsync();
    }

    public async Task AddNoteAsync(TopicNote n)
    {
        await using AppDbContext db = Open();
        db.TopicNotes.Add(new TopicNote
        {
            TopicId = n.TopicId,
            Title = n.Title,
            Body = n.Body,
            UploadedBy = n.UploadedBy,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    public async Task<TopicNote?> GetNoteAsync(int id)
    {
        await using AppDbContext db = Open();
        return await db.TopicNotes.AsNoTracking().FirstOrDefaultAsync(n => n.Id == id);
    }

    public async Task DeleteNoteAsync(int id)
    {
        await using AppDbContext db = Open();
        TopicNote? note = await db.TopicNotes.FirstOrDefaultAsync(n => n.Id == id);
        if (note == null) return;
        db.TopicNotes.Remove(note);
        await db.SaveChangesAsync();
    }

    public async Task<Dictionary<int, int>> CountMaterialsAsync()
    {
        await using AppDbContext db = Open();
        var files = await db.TopicFiles.GroupBy(f => f.TopicId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        var notes = await db.TopicNotes.GroupBy(n => n.TopicId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        Dictionary<int, int> counts = new();
        foreach (var f in files) counts[f.Key] = f.N;
        foreach (var n in notes) counts[n.Key] = counts.GetValueOrDefault(n.Key) + n.N;
        return counts;
    }

    public async Task<List<int>> SearchMaterialTopicIdsAsync(string text)
    {
        string like = "%" + text.Replace("%", "").Replace("_", "") + "%";
        await using AppDbContext db = Open();
        List<int> fromFiles = await db.TopicFiles.Where(f => EF.Functions.ILike(f.Title, like)).Select(f => f.TopicId).ToListAsync();
        List<int> fromNotes = await db.TopicNotes.Where(n => EF.Functions.ILike(n.Title, like) || EF.Functions.ILike(n.Body, like)).Select(n => n.TopicId).ToListAsync();
        return fromFiles.Concat(fromNotes).Distinct().ToList();
    }

    public async Task<List<LiveSession>> GetSessionsAsync(int onlyId = 0)
    {
        await using AppDbContext db = Open();
        return await (
            from s in db.LiveSessions
            where onlyId == 0 || s.Id == onlyId
            join t in db.Topics on s.TopicId equals t.Id
            join u in db.Users on s.TeacherId equals u.Id
            orderby s.StartTime
            select new LiveSession
            {
                Id = s.Id,
                TopicId = s.TopicId,
                TeacherId = s.TeacherId,
                Title = s.Title,
                StartTime = s.StartTime,
                Capacity = s.Capacity,
                IsCancelled = s.IsCancelled,
                TopicTitle = t.Title,
                TeacherName = u.Name,
                Taken = db.ClassBookings.Count(b => b.SessionId == s.Id && b.Status != "Cancelled")
            }).ToListAsync();
    }

    public async Task<LiveSession?> GetSessionAsync(int id) =>
        (await GetSessionsAsync(id)).FirstOrDefault();

    public async Task<bool> HasBookingAsync(int sessionId, int userId)
    {
        await using AppDbContext db = Open();
        return await db.ClassBookings.AnyAsync(b => b.SessionId == sessionId && b.UserId == userId && b.Status != "Cancelled");
    }

    public async Task<List<ClassBooking>> GetBookingsAsync()
    {
        await using AppDbContext db = Open();
        return await db.ClassBookings.AsNoTracking().ToListAsync();
    }

    public async Task AddSessionAsync(LiveSession s)
    {
        await using AppDbContext db = Open();
        db.LiveSessions.Add(new LiveSession
        {
            TopicId = s.TopicId,
            TeacherId = s.TeacherId,
            Title = s.Title,
            StartTime = s.StartTime,
            Capacity = s.Capacity
        });
        await db.SaveChangesAsync();
    }

    public async Task<string> BookSeatAsync(int sessionId, int userId)
    {
        await using AppDbContext db = Open();
        await using var transaction = await db.Database.BeginTransactionAsync();

        List<LiveSession> locked = await db.LiveSessions
            .FromSqlInterpolated($"SELECT * FROM \"LiveSessions\" WHERE \"Id\" = {sessionId} FOR UPDATE")
            .ToListAsync();
        LiveSession? session = locked.FirstOrDefault();
        if (session == null) return "This class does not exist.";

        int taken = await db.ClassBookings.CountAsync(b => b.SessionId == sessionId && b.Status != "Cancelled");
        if (taken >= session.Capacity) return "Class full. The last seat was just taken.";

        ClassBooking? old = await db.ClassBookings.FirstOrDefaultAsync(b => b.SessionId == sessionId && b.UserId == userId);
        if (old != null)
        {
            old.Status = "Booked";
            old.BookedAt = DateTime.UtcNow;
        }
        else
        {
            db.ClassBookings.Add(new ClassBooking { SessionId = sessionId, UserId = userId, Status = "Booked", BookedAt = DateTime.UtcNow });
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return "";
    }

    public async Task SetBookingStatusAsync(int sessionId, int userId, string status)
    {
        await using AppDbContext db = Open();
        ClassBooking? booking = await db.ClassBookings.FirstOrDefaultAsync(b => b.SessionId == sessionId && b.UserId == userId);
        if (booking == null) return;
        booking.Status = status;
        await db.SaveChangesAsync();
    }

    public async Task AddBookingAsync(int sessionId, int userId, string status)
    {
        await using AppDbContext db = Open();
        db.ClassBookings.Add(new ClassBooking { SessionId = sessionId, UserId = userId, Status = status, BookedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }

    public async Task<int> StartImpersonationAsync(int adminId, int teacherId)
    {
        await using AppDbContext db = Open();
        ImpersonationLog log = new ImpersonationLog { AdminId = adminId, TeacherId = teacherId, StartedAt = DateTime.UtcNow };
        db.ImpersonationLogs.Add(log);
        await db.SaveChangesAsync();
        return log.Id;
    }

    public async Task EndImpersonationAsync(int logId)
    {
        await using AppDbContext db = Open();
        ImpersonationLog? log = await db.ImpersonationLogs.FirstOrDefaultAsync(l => l.Id == logId);
        if (log == null) return;
        log.EndedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    // ---------------- notifications ----------------
    public async Task AddNotificationAsync(int userId, string kind, string title, string body, string link)
    {
        await using AppDbContext db = Open();
        db.Notifications.Add(new Notification { UserId = userId, Kind = kind, Title = Cut(title, 150), Body = Cut(body, 400), Link = Cut(link, 200), CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }

    public async Task AddNotificationsAsync(IEnumerable<int> userIds, string kind, string title, string body, string link)
    {
        await using AppDbContext db = Open();
        foreach (int userId in userIds.Distinct())
        {
            db.Notifications.Add(new Notification { UserId = userId, Kind = kind, Title = Cut(title, 150), Body = Cut(body, 400), Link = Cut(link, 200), CreatedAt = DateTime.UtcNow });
        }
        await db.SaveChangesAsync();
    }

    public async Task<bool> HasNotificationAsync(int userId, string title)
    {
        await using AppDbContext db = Open();
        return await db.Notifications.AnyAsync(n => n.UserId == userId && n.Title == title);
    }

    public async Task<bool> HasAnyNotificationAsync(int userId)
    {
        await using AppDbContext db = Open();
        return await db.Notifications.AnyAsync(n => n.UserId == userId);
    }

    public async Task<List<Notification>> GetNotificationsAsync(int userId, int take)
    {
        await using AppDbContext db = Open();
        return await db.Notifications.AsNoTracking().Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Take(take).ToListAsync();
    }

    public async Task<int> CountUnreadAsync(int userId)
    {
        await using AppDbContext db = Open();
        return await db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead);
    }

    public async Task MarkNotificationReadAsync(int userId, int id)
    {
        await using AppDbContext db = Open();
        Notification? n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId);
        if (n == null || n.IsRead) return;
        n.IsRead = true;
        await db.SaveChangesAsync();
    }

    public async Task MarkAllNotificationsReadAsync(int userId)
    {
        await using AppDbContext db = Open();
        List<Notification> unread = await db.Notifications.Where(n => n.UserId == userId && !n.IsRead).ToListAsync();
        foreach (Notification n in unread) n.IsRead = true;
        await db.SaveChangesAsync();
    }

    // ---------------- admin: users ----------------
    public async Task UpdateUserAsync(int id, string name, string email, string role)
    {
        await using AppDbContext db = Open();
        User? user = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return;
        user.Name = name;
        user.Email = email.Trim().ToLower();
        user.Role = role;
        await db.SaveChangesAsync();
    }

    public async Task ResetPasswordAsync(int id, string password)
    {
        await using AppDbContext db = Open();
        User? user = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return;
        user.Password = Hash(password);
        await db.SaveChangesAsync();
    }

    public async Task<bool> OwnsContentAsync(int userId)
    {
        await using AppDbContext db = Open();
        return await db.LiveSessions.AnyAsync(s => s.TeacherId == userId)
            || await db.TopicFiles.AnyAsync(f => f.UploadedBy == userId)
            || await db.TopicNotes.AnyAsync(n => n.UploadedBy == userId)
            || await db.Assignments.AnyAsync(a => a.TeacherId == userId);
    }

    // returns the avatar file name so the caller can delete it from disk
    public async Task<string> DeleteUserAsync(int id)
    {
        await using AppDbContext db = Open();
        User? user = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return "";
        string avatar = user.Avatar;
        db.Users.Remove(user);
        await db.SaveChangesAsync();
        return avatar;
    }

    // ---------------- Claude (MCP) keys ----------------
    public static string KeyHash(string key) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)));

    public async Task SetMcpKeyAsync(int userId, string hash)
    {
        await using AppDbContext db = Open();
        User? user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null) return;
        user.McpKeyHash = hash;
        user.McpKeyCreatedAt = hash == "" ? null : DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task<User?> GetUserByKeyAsync(string key)
    {
        if (key.Length < 20) return null;
        string hash = KeyHash(key);
        await using AppDbContext db = Open();
        return await db.Users.Where(u => u.McpKeyHash == hash)
            .Select(u => new User { Id = u.Id, Name = u.Name, Email = u.Email, Role = u.Role, Avatar = u.Avatar, McpKeyCreatedAt = u.McpKeyCreatedAt })
            .FirstOrDefaultAsync();
    }

    public async Task<DateTime?> GetMcpKeyDateAsync(int userId)
    {
        await using AppDbContext db = Open();
        return await db.Users.Where(u => u.Id == userId).Select(u => u.McpKeyCreatedAt).FirstOrDefaultAsync();
    }

    // ---------------- required reading ----------------
    public async Task<List<MaterialRead>> GetReadsAsync(int userId, int topicId)
    {
        await using AppDbContext db = Open();
        return await db.MaterialReads.AsNoTracking().Where(r => r.UserId == userId && r.TopicId == topicId).ToListAsync();
    }

    public async Task<List<MaterialRead>> GetReadsOfTopicAsync(int topicId)
    {
        await using AppDbContext db = Open();
        return await db.MaterialReads.AsNoTracking().Where(r => r.TopicId == topicId).ToListAsync();
    }

    public async Task MarkOpenedAsync(int userId, int topicId, string kind, int itemId)
    {
        await using AppDbContext db = Open();
        MaterialRead? row = await db.MaterialReads.FirstOrDefaultAsync(r => r.UserId == userId && r.Kind == kind && r.ItemId == itemId);
        if (row == null)
        {
            db.MaterialReads.Add(new MaterialRead { UserId = userId, TopicId = topicId, Kind = kind, ItemId = itemId, OpenedAt = DateTime.UtcNow });
        }
        else if (row.OpenedAt == null)
        {
            row.OpenedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
    }

    public async Task<bool> ConfirmReadAsync(int userId, string kind, int itemId, bool confirmed)
    {
        await using AppDbContext db = Open();
        MaterialRead? row = await db.MaterialReads.FirstOrDefaultAsync(r => r.UserId == userId && r.Kind == kind && r.ItemId == itemId);
        if (row == null || row.OpenedAt == null) return false;
        row.ConfirmedAt = confirmed ? DateTime.UtcNow : null;
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<List<TopicNote>> GetNotesOfAllTopicsAsync()
    {
        await using AppDbContext db = Open();
        return await db.TopicNotes.AsNoTracking().ToListAsync();
    }

    public async Task<List<TopicFile>> GetFilesOfAllTopicsAsync()
    {
        await using AppDbContext db = Open();
        return await db.TopicFiles.AsNoTracking().ToListAsync();
    }

    public async Task<List<MaterialRead>> GetAllReadsAsync()
    {
        await using AppDbContext db = Open();
        return await db.MaterialReads.AsNoTracking().ToListAsync();
    }

    // ---------------- quiz sessions ----------------
    public async Task<QuizSession> AddQuizSessionAsync(QuizSession session)
    {
        await using AppDbContext db = Open();
        db.QuizSessions.Add(session);
        await db.SaveChangesAsync();
        return session;
    }

    public async Task<QuizSession?> GetQuizSessionAsync(int id)
    {
        await using AppDbContext db = Open();
        return await db.QuizSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
    }

    public async Task<List<QuizSession>> GetActiveQuizSessionsAsync(int userId)
    {
        await using AppDbContext db = Open();
        return await db.QuizSessions.AsNoTracking().Where(s => s.UserId == userId && s.Status == "Active").ToListAsync();
    }

    public async Task<QuizSession?> GetLastQuizSessionAsync(int userId, int topicId)
    {
        await using AppDbContext db = Open();
        return await db.QuizSessions.AsNoTracking().Where(s => s.UserId == userId && s.TopicId == topicId && s.Status != "Active")
            .OrderByDescending(s => s.Id).FirstOrDefaultAsync();
    }

    // changes the status only if the session is still active; returns false if somebody else already closed it
    public async Task<bool> CloseQuizSessionAsync(int id, string status, string reason)
    {
        await using AppDbContext db = Open();
        QuizSession? row = await db.QuizSessions.FirstOrDefaultAsync(s => s.Id == id && s.Status == "Active");
        if (row == null) return false;
        row.Status = status;
        row.Reason = Cut(reason, 200);
        await db.SaveChangesAsync();
        return true;
    }

    // ---------------- doubts ----------------
    public async Task<int> AddDoubtAsync(int topicId, int studentId, string text)
    {
        await using AppDbContext db = Open();
        Doubt d = new Doubt { TopicId = topicId, StudentId = studentId, Text = Cut(text, 1000), CreatedAt = DateTime.UtcNow };
        db.Doubts.Add(d);
        await db.SaveChangesAsync();
        return d.Id;
    }

    public async Task<Doubt?> GetDoubtAsync(int id)
    {
        await using AppDbContext db = Open();
        return await db.Doubts.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
    }

    public async Task AnswerDoubtAsync(int id, int teacherId, string answer)
    {
        await using AppDbContext db = Open();
        Doubt? d = await db.Doubts.FirstOrDefaultAsync(x => x.Id == id);
        if (d == null) return;
        d.Answer = Cut(answer, 3000);
        d.AnsweredBy = teacherId;
        d.AnsweredAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task UpdateDoubtTextAsync(int id, string text)
    {
        await using AppDbContext db = Open();
        Doubt? d = await db.Doubts.FirstOrDefaultAsync(x => x.Id == id);
        if (d == null) return;
        d.Text = Cut(text, 1000);
        await db.SaveChangesAsync();
    }

    public async Task DeleteDoubtAsync(int id)
    {
        await using AppDbContext db = Open();
        Doubt? d = await db.Doubts.FirstOrDefaultAsync(x => x.Id == id);
        if (d == null) return;
        db.Doubts.Remove(d);
        await db.SaveChangesAsync();
    }

    public async Task<List<DoubtRow>> GetDoubtsAsync(int topicId, int studentId, bool onlyOpen)
    {
        await using AppDbContext db = Open();
        var rows = await (
            from d in db.Doubts
            join t in db.Topics on d.TopicId equals t.Id
            join u in db.Users on d.StudentId equals u.Id
            where (topicId == 0 || d.TopicId == topicId) && (studentId == 0 || d.StudentId == studentId) && (!onlyOpen || d.AnsweredAt == null)
            orderby d.CreatedAt descending
            select new { d, TopicTitle = t.Title, StudentName = u.Name }).ToListAsync();

        List<int> teacherIds = rows.Where(r => r.d.AnsweredBy != null).Select(r => r.d.AnsweredBy!.Value).Distinct().ToList();
        Dictionary<int, string> teachers = await db.Users.Where(u => teacherIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name);

        return rows.Select(r => new DoubtRow
        {
            Doubt = r.d,
            TopicTitle = r.TopicTitle,
            StudentName = r.StudentName,
            TeacherName = r.d.AnsweredBy != null && teachers.ContainsKey(r.d.AnsweredBy.Value) ? teachers[r.d.AnsweredBy.Value] : ""
        }).ToList();
    }

    // ---------------- classes: edit and cancel ----------------
    public async Task UpdateSessionAsync(int id, string title, DateTime start, int capacity)
    {
        await using AppDbContext db = Open();
        LiveSession? s = await db.LiveSessions.FirstOrDefaultAsync(x => x.Id == id);
        if (s == null) return;
        s.Title = title;
        s.StartTime = start;
        s.Capacity = capacity;
        await db.SaveChangesAsync();
    }

    public async Task CancelSessionAsync(int id)
    {
        await using AppDbContext db = Open();
        LiveSession? s = await db.LiveSessions.FirstOrDefaultAsync(x => x.Id == id);
        if (s == null) return;
        s.IsCancelled = true;
        await db.SaveChangesAsync();
    }

    public async Task<List<int>> GetBookedUserIdsAsync(int sessionId)
    {
        await using AppDbContext db = Open();
        return await db.ClassBookings.Where(b => b.SessionId == sessionId && b.Status != "Cancelled").Select(b => b.UserId).ToListAsync();
    }

    public async Task<List<int>> GetUserIdsInRoleAsync(string role)
    {
        await using AppDbContext db = Open();
        return await db.Users.Where(u => u.Role == role).Select(u => u.Id).ToListAsync();
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
}
