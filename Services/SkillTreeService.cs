using Microsoft.AspNetCore.Components.Authorization;
using SkillTree.Models;

namespace SkillTree.Services;

public partial class SkillTreeService
{
    private readonly Database _db;

    public const int PassPercent = 60;
    public const int StuckAfterFails = 3;
    public const int StuckAfterDays = 7;
    public const int QuizSize = 5;          // every attempt asks 5 random questions from the question bank
    public const int QuizMinutes = 10;

    public User Real { get; private set; } = new User();
    public User Current { get; private set; } = new User();
    private bool _started;

    public bool IsTeacher => Current.Role == "Teacher";
    public bool IsStudent => Current.Role == "Student";
    public bool IsSuperAdmin => Current.Role == "Super Admin";
    public bool IsLoggedIn => Real.Id != 0;
    public event Action? Changed;
    public event Action? Notified;          // a notification was created or read, so the bell must refresh

    private static readonly Dictionary<string, string[]> RolePermissions = new()
    {
        // the Super Admin controls everything; only creating a class needs a real teacher (use "View as")
        { "Super Admin", new[] { "Users.Manage", "Roles.Assign", "Impersonate.Teacher", "Reports.ViewAll", "Reports.ViewOwn", "Topics.Manage",
                                 "Materials.Upload", "Quizzes.Manage", "Classes.Manage", "Doubts.Answer", "Materials.Read", "Assignments.Manage" } },
        { "Teacher", new[] { "Topics.Manage", "Materials.Upload", "Quizzes.Manage", "Classes.Create", "Classes.Manage", "Reports.ViewOwn",
                             "Doubts.Answer", "Materials.Read", "Assignments.Create", "Assignments.Manage" } },
        { "Student", new[] { "Materials.Read", "Quizzes.Take", "Classes.Book", "Progress.ViewOwn", "Doubts.Ask", "Assignments.Submit" } }
    };

    public bool Can(string permission) =>
        RolePermissions.ContainsKey(Current.Role) && RolePermissions[Current.Role].Contains(permission);

    public bool IsViewing => Real.Id != 0 && Current.Id != Real.Id;
    public bool IsImpersonating => IsViewing && Current.Role == "Teacher";
    public bool IsPreview => IsViewing && Current.Role == "Student";

    private int _logId;
    private DateTime _viewStart;

    private const string PreviewText = "Preview only. You are looking at this student's screen, so nothing can be changed.";

    private readonly AuthenticationStateProvider _auth;
    private readonly FileStore _store;

    public SkillTreeService(Database db, AuthenticationStateProvider auth, FileStore store)
    {
        _db = db;
        _auth = auth;
        _store = store;
    }

    // used by the MCP endpoint, which authenticates with an access key instead of the login cookie
    public void UseUser(User user)
    {
        Real = user;
        Current = user;
        _started = true;
    }

    public async Task StartAsync()
    {
        if (!_started)
        {
            AuthenticationState state = await _auth.GetAuthenticationStateAsync();
            string? id = state.User.FindFirst("uid")?.Value;

            if (int.TryParse(id, out int userId))
            {
                User? user = await _db.GetUserAsync(userId);
                if (user != null)
                {
                    Real = user;
                    Current = user;
                    _started = true;
                    await WelcomeAsync(user);
                }
            }
        }

        if (IsImpersonating && DateTime.UtcNow - _viewStart > TimeSpan.FromMinutes(30))
        {
            await StopViewingAsync();
        }
    }

    // ================= notifications =================
    private static string First(string name) => name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;
    private static string When(DateTime utc) => utc.ToLocalTime().ToString("ddd d MMM, HH:mm");

    private async Task NotifyAsync(int userId, string kind, string title, string body, string link)
    {
        await _db.AddNotificationAsync(userId, kind, title, body, link);
        if (userId == Real.Id || userId == Current.Id) Notified?.Invoke();
    }

    private async Task NotifyOnceAsync(int userId, string kind, string title, string body, string link)
    {
        if (await _db.HasNotificationAsync(userId, title)) return;
        await NotifyAsync(userId, kind, title, body, link);
    }

    private async Task NotifyStudentsAsync(string kind, string title, string body, string link)
    {
        List<int> ids = (await GetStudentsAsync()).Select(u => u.Id).ToList();
        if (ids.Count > 0) await _db.AddNotificationsAsync(ids, kind, title, body, link);
    }

    // every user gets a welcome message the first time they open the app
    private async Task WelcomeAsync(User user)
    {
        if (await _db.HasAnyNotificationAsync(user.Id)) return;
        string body = user.Role switch
        {
            "Teacher" => "Upload study material, plan live classes and follow your students from the dashboard.",
            "Super Admin" => "Add teachers, manage roles and keep an eye on the whole platform.",
            _ => "Your learning tree starts here. Open your first topic, read it, pass the quiz and watch your tree grow."
        };
        await _db.AddNotificationAsync(user.Id, "welcome", "Welcome to SkillTree, " + First(user.Name) + "!", body, user.Role == "Student" ? "/map" : "/");
    }

    public async Task<List<Notification>> GetNotificationsAsync(int take = 30) =>
        Real.Id == 0 ? new List<Notification>() : await _db.GetNotificationsAsync(Real.Id, take);

    public async Task<int> CountUnreadAsync() => Real.Id == 0 ? 0 : await _db.CountUnreadAsync(Real.Id);

    public async Task MarkNotificationReadAsync(int id)
    {
        await _db.MarkNotificationReadAsync(Real.Id, id);
        Notified?.Invoke();
    }

    public async Task MarkAllNotificationsReadAsync()
    {
        await _db.MarkAllNotificationsReadAsync(Real.Id);
        Notified?.Invoke();
    }

    // level ups and badges, checked after anything that gives XP
    private async Task CelebrateAsync(int userId, StudentStats before)
    {
        StudentStats after = await GetStatsAsync(userId);
        if (after.Level > before.Level)
        {
            await NotifyOnceAsync(userId, "level", "Level " + after.Level + " reached!",
                "You now have " + after.Xp.ToString("N0") + " XP. Amazing progress, keep growing!", "/achievements");
        }
        foreach (BadgeInfo badge in await GetBadgesAsync(userId))
        {
            if (badge.Earned)
                await NotifyOnceAsync(userId, "badge", "Badge earned: " + badge.Name, badge.Text + ". Well done!", "/achievements");
        }
    }

    public async Task<List<BadgeInfo>> GetBadgesAsync(int userId)
    {
        StudentStats stats = await GetStatsAsync(userId);
        int total = (await _db.GetTopicsAsync()).Count;
        return new List<BadgeInfo>
        {
            new("First Leaf", "Finish your first topic", stats.Completed >= 1, "<path d=\"M4 20C4 10 10 4 20 4c0 10-6 16-16 16z\"/><path d=\"M4 20L13 11\"/>"),
            new("Halfway There", "Finish half of the topics", total > 0 && stats.Completed * 2 >= total, "<path d=\"M12 3v18M5 9l7-6 7 6\"/>"),
            new("Steady Flame", "Learn 3 days in a row", stats.Streak >= 3, "<path d=\"M12 2c1 4-3 5-3 9a3 3 0 0 0 6 0c0-1-.4-1.8-1-2.6C16.6 9.6 19 11.5 19 15a7 7 0 0 1-14 0c0-6 5-7 7-13z\"/>"),
            new("Level Up", "Reach level 2", stats.Level >= 2, "<path d=\"M12 3l2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1L3.2 9.5l6.1-.9z\"/>"),
            new("Full Tree", "Complete every topic", total > 0 && stats.Completed >= total, "<path d=\"M12 21v-8M12 13c-4 0-6-3-6-6 4 0 6 2 6 6zM12 13c4 0 6-3 6-6-4 0-6 2-6 6z\"/>")
        };
    }

    // ================= profile =================
    public async Task RefreshUserAsync()
    {
        User? fresh = await _db.GetUserAsync(Real.Id);
        if (fresh == null) return;
        bool same = Current.Id == Real.Id;
        Real = fresh;
        if (same) Current = fresh;
        Changed?.Invoke();
    }

    public async Task<string> UpdateProfileAsync(string name, string bio, string phone, string city)
    {
        if (IsViewing) return "You are viewing as another user. Go back to your own view to edit your profile.";
        name = name.Trim();
        if (name.Length < 2) return "Please enter your full name.";
        if (name.Length > 100) return "The name is too long.";
        if (bio.Length > 300) return "The bio can have at most 300 characters.";
        if (phone.Trim().Length > 30 || city.Trim().Length > 60) return "Phone or city is too long.";

        await _db.UpdateProfileAsync(Real.Id, name, bio.Trim(), phone.Trim(), city.Trim());
        await RefreshUserAsync();
        return "";
    }

    public async Task<string> SetAvatarAsync(Stream picture)
    {
        if (IsViewing) return "You are viewing as another user.";
        var saved = await _store.SaveAvatarAsync(picture);
        if (saved.Error != "") return saved.Error;

        string old = await _db.SetAvatarAsync(Real.Id, saved.Stored);
        _store.DeleteAvatar(old);
        await RefreshUserAsync();
        return "";
    }

    public async Task RemoveAvatarAsync()
    {
        if (IsViewing) return;
        string old = await _db.SetAvatarAsync(Real.Id, "");
        _store.DeleteAvatar(old);
        await RefreshUserAsync();
    }

    public async Task<string> ChangePasswordAsync(string current, string next, string repeat)
    {
        if (IsViewing) return "You are viewing as another user.";
        string weak = PasswordRules.Check(next, Real.Email);
        if (weak != "") return weak;
        if (next != repeat) return "The two new passwords are not the same.";
        if (next == current) return "The new password must be different from the current one.";
        bool ok = await _db.ChangePasswordAsync(Real.Id, current, next);
        if (!ok) return "Your current password is not correct.";
        await NotifyAsync(Real.Id, "info", "Password changed", "Your password was changed. If this was not you, contact the admin.", "/profile");
        return "";
    }

    // ================= Claude (MCP) access key =================
    public async Task<string> CreateMcpKeyAsync()
    {
        if (IsViewing) return "";
        string key = "st_" + Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(30))
                                    .Replace('+', 'A').Replace('/', 'B').TrimEnd('=');
        await _db.SetMcpKeyAsync(Real.Id, Database.KeyHash(key));
        return key;
    }

    public async Task RevokeMcpKeyAsync()
    {
        if (IsViewing) return;
        await _db.SetMcpKeyAsync(Real.Id, "");
    }

    public async Task<DateTime?> GetMcpKeyDateAsync() => await _db.GetMcpKeyDateAsync(Real.Id);

    // ================= admin: users =================
    public async Task<string> AdminUpdateUserAsync(int id, string name, string email, string role)
    {
        if (!Can("Users.Manage")) return "Access denied.";
        User? user = await _db.GetUserAsync(id);
        if (user == null) return "User not found.";
        if (user.Role == "Super Admin") return "The Super Admin account cannot be changed here. Use My profile.";
        name = name.Trim();
        email = email.Trim().ToLower();
        if (name.Length < 2 || !email.Contains('@')) return "Please enter a name and a valid email.";
        if (role != "Teacher" && role != "Student") return "A user can be a Teacher or a Student. There is only one Super Admin.";
        User? other = await _db.GetUserByEmailAsync(email);
        if (other != null && other.Id != id) return "This email is already used by another account.";

        await _db.UpdateUserAsync(id, name, email, role);
        if (role != user.Role)
            await NotifyAsync(id, "info", "Your role was changed", "You are now a " + role + ". Log out and in again to see your new menu.", "/");
        return "";
    }

    public async Task<string> AdminResetPasswordAsync(int id, string password)
    {
        if (!Can("Users.Manage")) return "Access denied.";
        User? user = await _db.GetUserAsync(id);
        if (user == null) return "User not found.";
        if (user.Role == "Super Admin") return "Change the admin password from My profile.";
        string weak = PasswordRules.Check(password, user.Email);
        if (weak != "") return weak;
        await _db.ResetPasswordAsync(id, password);
        await NotifyAsync(id, "info", "Your password was reset", "The admin set a new password for your account. Change it from My profile.", "/profile");
        return "";
    }

    public async Task<string> AdminDeleteUserAsync(int id)
    {
        if (!Can("Users.Manage")) return "Access denied.";
        if (id == Real.Id) return "You cannot delete your own account.";
        User? user = await _db.GetUserAsync(id);
        if (user == null) return "User not found.";
        if (user.Role == "Super Admin") return "The Super Admin cannot be deleted.";
        if (await _db.OwnsContentAsync(id))
            return user.Name + " still has classes, PDFs, notes or assignments. Delete those first, or change the role instead.";
        List<string> work = await _db.GetSubmissionFilesOfAsync(id);
        string avatar = await _db.DeleteUserAsync(id);
        _store.DeleteAvatar(avatar);
        foreach (string f in work) _store.DeleteSubmission(f);
        return "";
    }

    public async Task<List<User>> GetUsersAsync() => await _db.GetUsersAsync();
    public async Task<LearningPath> GetPathAsync() => await _db.GetPathAsync();

    public async Task<List<User>> GetViewableUsersAsync()
    {
        List<User> users = await _db.GetUsersAsync();
        if (Real.Role == "Super Admin") return users.Where(u => u.Role != "Super Admin").ToList();
        return new List<User>();
    }

    public async Task<string> ViewAsAsync(int userId)
    {
        if (Real.Role != "Super Admin") return "Access denied. Only the Super Admin can use View as.";

        User? target = await _db.GetUserAsync(userId);
        if (target == null) return "User not found.";

        if (target.Role == "Super Admin") return "Not allowed. Choose a teacher or a student.";

        await EndViewAsync();

        Current = target;
        _viewStart = DateTime.UtcNow;
        if (target.Role == "Teacher")
        {
            _logId = await _db.StartImpersonationAsync(Real.Id, target.Id);
        }
        Changed?.Invoke();
        return "";
    }

    public async Task StopViewingAsync()
    {
        await EndViewAsync();
        Changed?.Invoke();
    }

    private async Task EndViewAsync()
    {
        if (!IsViewing) return;
        if (Current.Role == "Teacher") await _db.EndImpersonationAsync(_logId);
        Current = Real;
    }

    public async Task<string> AddUserAsync(string name, string email, string role, string password)
    {
        if (!Can("Users.Manage")) return "Access denied.";
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(email)) return "Please enter a name and an email.";
        if (!email.Contains('@')) return "This email is not valid.";
        if (role != "Teacher") return "The Super Admin adds teachers only. Students create their own account on the register page.";
        string weak = PasswordRules.Check(password, email);
        if (weak != "") return weak;
        if (await _db.EmailExistsAsync(email)) return "This email is already used.";

        await _db.CreateUserAsync(name.Trim(), email.Trim(), role, password);
        return "";
    }

    public async Task<List<Topic>> GetTopicsAsync() => await _db.GetTopicsAsync();

    public async Task<Dictionary<int, string>> GetStatesAsync(int userId)
    {
        List<Topic> topics = await _db.GetTopicsAsync();
        List<Progress> progress = await _db.GetProgressOfAsync(userId);
        Dictionary<int, string> states = new Dictionary<int, string>();

        foreach (Topic topic in topics)
        {
            Progress? p = progress.FirstOrDefault(x => x.TopicId == topic.Id);

            if (p != null && p.IsCompleted)
                states[topic.Id] = "completed";
            else if (topic.Needs.All(needId => progress.Any(x => x.TopicId == needId && x.IsCompleted)))
                states[topic.Id] = (p != null && p.IsStarted) ? "inprogress" : "nextup";
            else
                states[topic.Id] = "locked";
        }
        return states;
    }

    public async Task<string> StateOfAsync(int userId, int topicId)
    {
        Dictionary<int, string> states = await GetStatesAsync(userId);
        return states.ContainsKey(topicId) ? states[topicId] : "locked";
    }

    public async Task<List<Missing>> GetMissingAsync(int userId, Topic topic)
    {
        List<Progress> progress = await _db.GetProgressOfAsync(userId);
        List<Missing> list = new List<Missing>();

        foreach (Topic t in await _db.GetTopicsAsync())
        {
            bool needed = topic.Needs.Contains(t.Id);
            bool done = progress.Any(p => p.TopicId == t.Id && p.IsCompleted);
            if (needed && !done)
            {
                list.Add(new Missing { Topic = t, Percent = await GetPercentAsync(userId, t.Id) });
            }
        }
        return list;
    }

    public async Task<int> GetPercentAsync(int userId, int topicId)
    {
        Progress p = await _db.GetProgressAsync(userId, topicId);
        if (p.IsCompleted) return 100;

        ReadingSummary reading = await GetReadingAsync(userId, topicId);
        if (reading.Required == 0) return 50;

        int percent = reading.Done * 90 / reading.Required;
        if (reading.LessonPages > 0 && !reading.LessonRead)
            percent += Math.Min(90 / reading.Required, p.FurthestPage * 90 / reading.Required / reading.LessonPages);
        return Math.Min(90, percent);
    }

    // ================= required reading =================
    // Every teacher PDF and class note must be opened and ticked "I have read this", and the
    // built-in lesson pages (if the topic has them) must be read to the end. Then the quiz opens.
    public async Task<ReadingSummary> GetReadingAsync(int userId, int topicId)
    {
        ReadingSummary status = new ReadingSummary { LessonPages = await _db.CountPagesAsync(topicId) };
        status.LessonRead = (await _db.GetProgressAsync(userId, topicId)).PdfRead;

        List<MaterialRead> reads = await _db.GetReadsAsync(userId, topicId);
        foreach (TopicFile f in (await _db.GetFilesAsync(topicId)).OrderBy(f => f.Id))
        {
            MaterialRead? r = reads.FirstOrDefault(x => x.Kind == "file" && x.ItemId == f.Id);
            status.Items.Add(new ReadingItem { Kind = "file", Id = f.Id, Title = f.Title, Opened = r?.OpenedAt != null, Confirmed = r?.ConfirmedAt != null });
        }
        foreach (TopicNote n in (await _db.GetNotesAsync(topicId)).OrderBy(n => n.Id))
        {
            MaterialRead? r = reads.FirstOrDefault(x => x.Kind == "note" && x.ItemId == n.Id);
            status.Items.Add(new ReadingItem { Kind = "note", Id = n.Id, Title = n.Title, Opened = r?.OpenedAt != null, Confirmed = r?.ConfirmedAt != null });
        }
        return status;
    }

    public async Task OpenMaterialAsync(int topicId, string kind, int itemId)
    {
        if (!IsStudent || IsPreview) return;
        if (kind != "file" && kind != "note") return;
        if (await StateOfAsync(Current.Id, topicId) == "locked") return;
        await _db.MarkOpenedAsync(Current.Id, topicId, kind, itemId);
        await OpenTopicAsync(Current.Id, topicId);
    }

    public async Task<string> ConfirmMaterialAsync(int topicId, string kind, int itemId, bool confirmed)
    {
        if (IsPreview) return PreviewText;
        if (!IsStudent) return "Only students tick materials as read.";
        bool wasDone = (await GetReadingAsync(Current.Id, topicId)).AllDone;
        bool ok = await _db.ConfirmReadAsync(Current.Id, kind, itemId, confirmed);
        if (!ok) return "Open the material first, then tick it.";

        ReadingSummary now = await GetReadingAsync(Current.Id, topicId);
        if (now.AllDone && !wasDone) await ReadingDoneAsync(Current.Id, topicId);
        return "";
    }

    private async Task ReadingDoneAsync(int userId, int topicId)
    {
        Topic? topic = await _db.GetTopicAsync(topicId);
        await NotifyAsync(userId, "read", "All reading done for " + (topic?.Title ?? "this topic"),
            "Nice work! The quiz is unlocked now. You get " + QuizSize + " random questions and need " + PassPercent + "% to pass.", "/quiz/" + topicId);
    }

    public async Task<int> GetOverallPercentAsync(int userId)
    {
        List<Topic> topics = await _db.GetTopicsAsync();
        if (topics.Count == 0) return 0;

        int total = 0;
        foreach (Topic t in topics)
        {
            total += await GetPercentAsync(userId, t.Id);
        }
        return total / topics.Count;
    }

    public async Task<string> OpenTopicAsync(int userId, int topicId)
    {
        if (await _db.GetTopicAsync(topicId) == null) return "Topic not found.";
        if (await StateOfAsync(userId, topicId) == "locked") return "This topic is still locked.";

        Progress p = await _db.GetProgressAsync(userId, topicId);
        if (!p.IsStarted && !IsPreview)
        {
            p.StartedAt = DateTime.UtcNow;
            await _db.SaveProgressAsync(p);
        }
        return "";
    }

    public async Task<string> ReachPageAsync(int userId, int topicId, int page)
    {
        if (IsPreview) return PreviewText;
        Progress p = await _db.GetProgressAsync(userId, topicId);
        int pages = await _db.CountPagesAsync(topicId);

        if (page < 1 || page > pages) return "This page does not exist.";
        if (page > p.FurthestPage + 1) return "Please read the pages in order. You cannot skip ahead.";

        if (page > p.FurthestPage)
        {
            p.FurthestPage = page;
            if (!p.IsStarted) p.StartedAt = DateTime.UtcNow;
            await _db.SaveProgressAsync(p);
        }
        return "";
    }

    public async Task<string> MarkReadAsync(int userId, int topicId)
    {
        if (IsPreview) return PreviewText;
        Progress p = await _db.GetProgressAsync(userId, topicId);
        if (p.PdfRead) return "";
        if (p.FurthestPage < await _db.CountPagesAsync(topicId)) return "Reach the last page first.";

        StudentStats before = await GetStatsAsync(userId);
        p.PdfRead = true;
        p.PdfReadAt = DateTime.UtcNow;
        await _db.SaveProgressAsync(p);

        ReadingSummary reading = await GetReadingAsync(userId, topicId);
        if (reading.AllDone)
        {
            await ReadingDoneAsync(userId, topicId);
        }
        else
        {
            Topic? topic = await _db.GetTopicAsync(topicId);
            await NotifyAsync(userId, "read", "Lesson finished: " + (topic?.Title ?? "the material"),
                "Good job! Now open and tick the teacher's PDFs and notes (" + reading.Done + " of " + reading.Required + " done) to unlock the quiz.", "/topic/" + topicId);
        }
        await CelebrateAsync(userId, before);
        return "";
    }

    public async Task<string> CheckQuizAllowedAsync(int userId, int topicId)
    {
        if (await StateOfAsync(userId, topicId) == "locked") return "This topic is still locked.";
        ReadingSummary reading = await GetReadingAsync(userId, topicId);
        if (!reading.AllDone)
            return "Read all required material and tick each one before the quiz (" + reading.Done + " of " + reading.Required + " done).";
        if ((await _db.GetQuestionsAsync(topicId)).Count == 0) return "This topic has no questions yet. Your teacher will add them soon.";
        return "";
    }

    // ================= quiz sessions =================
    // A session is created on the server with 5 random questions from the bank. Questions of the last
    // try are avoided, so a student who failed gets a new set. Answers are only accepted for these questions.
    public async Task<(QuizSession? Session, List<Question> Questions, string Error)> StartQuizAsync(int topicId)
    {
        if (IsPreview) return (null, new List<Question>(), PreviewText);
        if (!IsStudent) return (null, new List<Question>(), "Only students take quizzes.");
        int userId = Current.Id;

        string error = await CheckQuizAllowedAsync(userId, topicId);
        if (error != "") return (null, new List<Question>(), error);

        foreach (QuizSession old in await _db.GetActiveQuizSessionsAsync(userId))
            await CloseAsFailedAsync(old, "Cancelled", "The quiz was closed or started again before submitting");

        List<Question> bank = await _db.GetQuestionsAsync(topicId);
        QuizSession? last = await _db.GetLastQuizSessionAsync(userId, topicId);
        List<int> lastIds = last?.Ids ?? new List<int>();

        List<Question> fresh = bank.Where(q => !lastIds.Contains(q.Id)).OrderBy(_ => Random.Shared.Next()).ToList();
        List<Question> seen = bank.Where(q => lastIds.Contains(q.Id)).OrderBy(_ => Random.Shared.Next()).ToList();
        List<Question> pick = fresh.Concat(seen).Take(QuizSize).OrderBy(_ => Random.Shared.Next()).ToList();

        QuizSession session = await _db.AddQuizSessionAsync(new QuizSession
        {
            UserId = userId,
            TopicId = topicId,
            QuestionIds = string.Join(",", pick.Select(q => q.Id)),
            StartedAt = DateTime.UtcNow,
            EndsAt = DateTime.UtcNow.AddMinutes(QuizMinutes),
            Status = "Active"
        });
        await OpenTopicAsync(userId, topicId);
        return (session, pick, "");
    }

    // a cancelled or expired quiz counts as a failed attempt with 0 points
    private async Task<bool> CloseAsFailedAsync(QuizSession session, string status, string reason)
    {
        if (!await _db.CloseQuizSessionAsync(session.Id, status, reason)) return false;
        await _db.AddAttemptAsync(new Attempt
        {
            UserId = session.UserId, TopicId = session.TopicId, Score = 0, Total = session.Ids.Count,
            Passed = false, At = DateTime.UtcNow, Note = (status == "Expired" ? "Time ran out" : "Cancelled: " + reason)
        });
        return true;
    }

    public async Task<string> CancelQuizAsync(int sessionId, string reason)
    {
        QuizSession? session = await _db.GetQuizSessionAsync(sessionId);
        if (session == null || session.UserId != Current.Id) return "";
        if (!await CloseAsFailedAsync(session, "Cancelled", reason)) return "";

        Topic? topic = await _db.GetTopicAsync(session.TopicId);
        await NotifyAsync(session.UserId, "nudge", "Quiz cancelled: " + (topic?.Title ?? "quiz"),
            reason + ". It counts as an attempt. Close other tabs and extensions, then try again: you will get new questions.", "/quiz/" + session.TopicId);
        return "";
    }

    // closes sessions whose time is over (the student closed the tab or lost the connection)
    private async Task ExpireSessionsAsync(int userId)
    {
        foreach (QuizSession s in await _db.GetActiveQuizSessionsAsync(userId))
        {
            if (DateTime.UtcNow > s.EndsAt.AddSeconds(30))
                await CloseAsFailedAsync(s, "Expired", "Time ran out");
        }
    }

    public async Task<bool> HasActiveQuizAsync(int userId)
    {
        await ExpireSessionsAsync(userId);
        return (await _db.GetActiveQuizSessionsAsync(userId)).Count > 0;
    }

    public async Task<QuizResult> SubmitQuizAsync(int sessionId, Dictionary<int, int> answers)
    {
        if (IsPreview) return new QuizResult { Error = PreviewText };
        QuizSession? session = await _db.GetQuizSessionAsync(sessionId);
        if (session == null || session.UserId != Current.Id) return new QuizResult { Error = "This quiz does not exist." };
        if (session.Status != "Active") return new QuizResult { Error = session.Status == "Cancelled" ? "This quiz was cancelled: " + session.Reason + "." : "This quiz is already closed." };

        int userId = session.UserId;
        int topicId = session.TopicId;
        if (DateTime.UtcNow > session.EndsAt.AddSeconds(30))
        {
            await CloseAsFailedAsync(session, "Expired", "Time ran out");
            return new QuizResult { Error = "Time is up. The quiz was closed and counts as an attempt." };
        }
        if (!await _db.CloseQuizSessionAsync(session.Id, "Submitted", "")) return new QuizResult { Error = "This quiz is already closed." };

        List<Question> questions = await _db.GetQuestionsByIdsAsync(session.Ids);
        int score = questions.Count(q => answers.ContainsKey(q.Id) && answers[q.Id] == q.Correct);
        bool passed = questions.Count > 0 && score * 100 >= PassPercent * questions.Count;

        StudentStats before = await GetStatsAsync(userId);
        Dictionary<int, string> statesBefore = await GetStatesAsync(userId);
        bool wasPassed = (await _db.GetProgressAsync(userId, topicId)).QuizPassed;

        await _db.AddAttemptAsync(new Attempt
        {
            UserId = userId, TopicId = topicId, Score = score,
            Total = questions.Count, Passed = passed, At = DateTime.UtcNow
        });

        if (passed && !wasPassed)
        {
            Progress p = await _db.GetProgressAsync(userId, topicId);
            p.QuizPassed = true;
            p.CompletedAt = DateTime.UtcNow;
            await _db.SaveProgressAsync(p);
        }

        await QuizNotificationsAsync(userId, topicId, score, questions.Count, passed, wasPassed, before, statesBefore);
        return new QuizResult
        {
            Score = score, Total = questions.Count, Passed = passed,
            Review = questions.Select(q => new ReviewRow(q.Text, answers.ContainsKey(q.Id) && answers[q.Id] == q.Correct)).ToList()
        };
    }

    // ================= question bank (teachers) =================
    public async Task<List<Question>> GetQuestionBankAsync(int topicId) =>
        Can("Quizzes.Manage") ? await _db.GetQuestionsAsync(topicId) : new List<Question>();

    public async Task<Dictionary<int, int>> CountQuestionsAsync() => await _db.CountQuestionsAsync();

    public static string CheckQuestion(string text, List<string> options, int correct)
    {
        if (string.IsNullOrWhiteSpace(text)) return "Write the question.";
        if (text.Trim().Length > 500) return "The question can have at most 500 characters.";
        if (options.Count != 4 || options.Any(string.IsNullOrWhiteSpace)) return "Fill in all four options.";
        if (options.Any(o => o.Trim().Length > 250)) return "An option can have at most 250 characters.";
        if (options.Select(o => o.Trim().ToLower()).Distinct().Count() != 4) return "The four options must be different.";
        if (correct < 0 || correct > 3) return "Choose the correct option.";
        return "";
    }

    public async Task<string> SaveQuestionAsync(int topicId, int questionId, string text, List<string> options, int correct, string source = "teacher")
    {
        if (!Can("Quizzes.Manage")) return "Access denied. Only teachers manage the question bank.";
        if (await _db.GetTopicAsync(topicId) == null) return "Topic not found.";
        string error = CheckQuestion(text, options, correct);
        if (error != "") return error;

        Question q = new Question
        {
            Id = questionId, TopicId = topicId, Text = text.Trim(), Options = options.Select(o => o.Trim()).ToList(), Correct = correct,
            Source = source, CreatedBy = Current.Id
        };
        if (questionId == 0)
        {
            await _db.AddQuestionAsync(topicId, q);
        }
        else
        {
            Question? old = await _db.GetQuestionAsync(questionId);
            if (old == null || old.TopicId != topicId) return "Question not found.";
            await _db.UpdateQuestionAsync(q);
        }
        return "";
    }

    public async Task<string> DeleteQuestionAsync(int questionId)
    {
        if (!Can("Quizzes.Manage")) return "Access denied.";
        await _db.DeleteQuestionAsync(questionId);
        return "";
    }

    private async Task QuizNotificationsAsync(int userId, int topicId, int score, int total, bool passed, bool wasPassed,
                                              StudentStats before, Dictionary<int, string> statesBefore)
    {
        List<Topic> topics = await _db.GetTopicsAsync();
        string title = topics.FirstOrDefault(t => t.Id == topicId)?.Title ?? "this topic";
        int percent = total == 0 ? 0 : score * 100 / total;

        if (!passed)
        {
            await NotifyAsync(userId, "nudge", "Almost there!",
                $"You scored {score}/{total} ({percent}%) in {title}. You need {PassPercent}%. Read the material once more and try again, you've got this!", "/topic/" + topicId);
            return;
        }
        if (wasPassed)
        {
            await NotifyAsync(userId, "quiz", "Great retake!", $"You scored {score}/{total} ({percent}%) in {title} again.", "/topic/" + topicId);
            return;
        }

        await NotifyAsync(userId, "quiz", "Quiz passed, well done!", $"You scored {score}/{total} ({percent}%) in the {title} quiz.", "/topic/" + topicId);
        await NotifyAsync(userId, "done", "You completed " + title + "!", "Well done! +200 XP and a new leaf on your tree.", "/map");

        Dictionary<int, string> statesAfter = await GetStatesAsync(userId);
        foreach (Topic t in topics)
        {
            if (statesBefore.GetValueOrDefault(t.Id) == "locked" && statesAfter.GetValueOrDefault(t.Id) != "locked")
                await NotifyAsync(userId, "unlock", "New topic unlocked: " + t.Title, "It is open now. Start it whenever you are ready.", "/topic/" + t.Id);
        }
        await CelebrateAsync(userId, before);
    }

    public async Task<List<Attempt>> GetAttemptsAsync(int userId, int topicId) => await _db.GetAttemptsAsync(userId, topicId);
    public async Task<Progress> GetProgressAsync(int userId, int topicId) => await _db.GetProgressAsync(userId, topicId);
    public async Task<List<LessonPage>> GetPagesAsync(int topicId) => await _db.GetPagesAsync(topicId);

    public async Task<List<User>> GetStudentsAsync() =>
        (await _db.GetUsersAsync()).Where(u => u.Role == "Student").ToList();

    public async Task<List<TopicStat>> GetTopicStatsAsync()
    {
        int students = (await GetStudentsAsync()).Count;
        List<Progress> progress = await _db.GetAllProgressAsync();

        return (await _db.GetTopicsAsync()).Select(t => new TopicStat
        {
            Topic = t,
            Students = students,
            Completed = progress.Count(p => p.TopicId == t.Id && p.IsCompleted),
            Read = progress.Count(p => p.TopicId == t.Id && p.PdfRead)
        }).ToList();
    }

    public async Task<int> GetAverageProgressAsync()
    {
        List<User> students = await GetStudentsAsync();
        if (students.Count == 0) return 0;

        int total = 0;
        foreach (User s in students)
        {
            total += await GetOverallPercentAsync(s.Id);
        }
        return total / students.Count;
    }

    public async Task<List<StuckRow>> GetStuckAsync()
    {
        List<StuckRow> rows = new List<StuckRow>();
        List<User> students = await GetStudentsAsync();
        List<Topic> topics = await _db.GetTopicsAsync();
        List<Progress> progress = await _db.GetAllProgressAsync();
        List<Attempt> attempts = await _db.GetAllAttemptsAsync();

        foreach (Progress p in progress.Where(x => !x.IsCompleted && x.IsStarted))
        {
            User? student = students.FirstOrDefault(s => s.Id == p.UserId);
            Topic? topic = topics.FirstOrDefault(t => t.Id == p.TopicId);
            if (student == null || topic == null) continue;

            int fails = attempts.Count(a => a.UserId == p.UserId && a.TopicId == p.TopicId && !a.Passed);
            int days = (int)(DateTime.UtcNow - p.StartedAt!.Value).TotalDays;

            if (fails >= StuckAfterFails)
                rows.Add(new StuckRow { TopicId = topic.Id, StudentName = student.Name, TopicTitle = topic.Title, Reason = $"Failed the quiz {fails} times" });
            else if (days > StuckAfterDays)
                rows.Add(new StuckRow { TopicId = topic.Id, StudentName = student.Name, TopicTitle = topic.Title, Reason = $"Started {days} days ago, not finished" });
        }
        return rows;
    }

    public async Task<List<ReadingRow>> GetReadingRowsAsync(int topicId)
    {
        int pages = await _db.CountPagesAsync(topicId);
        List<Progress> progress = (await _db.GetAllProgressAsync()).Where(p => p.TopicId == topicId).ToList();
        List<Attempt> attempts = (await _db.GetAllAttemptsAsync()).Where(a => a.TopicId == topicId).ToList();
        List<ReadingRow> rows = new List<ReadingRow>();

        int items = (await _db.GetFilesAsync(topicId)).Count + (await _db.GetNotesAsync(topicId)).Count;
        List<MaterialRead> reads = await _db.GetReadsOfTopicAsync(topicId);

        foreach (User s in await GetStudentsAsync())
        {
            Progress p = progress.FirstOrDefault(x => x.UserId == s.Id) ?? new Progress();
            Attempt? last = attempts.Where(a => a.UserId == s.Id).OrderBy(a => a.At).LastOrDefault();

            ReadingRow row = new ReadingRow
            {
                StudentName = s.Name, PagesRead = p.FurthestPage, PageCount = pages,
                ReadAt = p.PdfReadAt, Completed = p.IsCompleted,
                ItemsTotal = items, ItemsRead = reads.Count(r => r.UserId == s.Id && r.ConfirmedAt != null),
                Attempts = attempts.Count(a => a.UserId == s.Id), Cancelled = attempts.Count(a => a.UserId == s.Id && a.Cancelled)
            };
            bool readingDone = (pages == 0 || p.PdfRead) && row.ItemsRead >= items;

            if (!readingDone && !p.QuizPassed)
            {
                row.QuizText = "Locked";
                row.QuizClass = "locked";
            }
            else if (last == null)
            {
                row.QuizText = "Not taken yet";
                row.QuizClass = "wait";
            }
            else
            {
                int percent = last.Total == 0 ? 0 : last.Score * 100 / last.Total;
                row.QuizText = (p.QuizPassed ? "Passed " : "Failed ") + percent + "%";
                row.QuizClass = p.QuizPassed ? "pass" : "fail";
            }
            rows.Add(row);
        }
        return rows;
    }

    public async Task<int> GetQuizzesPassedPercentAsync()
    {
        List<Attempt> attempts = await _db.GetAllAttemptsAsync();
        if (attempts.Count == 0) return 0;
        return attempts.Count(a => a.Passed) * 100 / attempts.Count;
    }

    public async Task<List<Material>> GetMaterialsAsync(int topicId) => await _db.GetMaterialsAsync(topicId);

    public async Task<List<TopicFile>> GetFilesAsync(int topicId) => await _db.GetFilesAsync(topicId);

    public async Task<string> AddFileAsync(int topicId, string title, string fileName, string storedName, int size)
    {
        if (IsPreview) return PreviewText;
        if (!Can("Materials.Upload")) return "Access denied. Only teachers can upload files.";
        if (title.Trim() == "") return "Please enter a title for the file.";

        await _db.AddFileAsync(new TopicFile
        {
            TopicId = topicId,
            Title = title.Trim(),
            FileName = fileName,
            StoredName = storedName,
            SizeBytes = size,
            UploadedBy = Current.Id
        });
        Topic? topic = await _db.GetTopicAsync(topicId);
        await NotifyStudentsAsync("material", "New PDF in " + (topic?.Title ?? "a topic"), "\"" + title.Trim() + "\" was uploaded by " + Current.Name + ".", "/topic/" + topicId);
        return "";
    }

    public async Task<(string Error, string Stored)> DeleteFileAsync(int fileId)
    {
        if (IsPreview) return (PreviewText, "");
        if (!Can("Materials.Upload")) return ("Access denied. Only teachers can delete files.", "");

        TopicFile? file = await _db.GetFileAsync(fileId);
        if (file == null) return ("", "");
        if (file.UploadedBy != Current.Id && !IsSuperAdmin) return ("You can only delete files that you uploaded yourself.", "");
        await _db.DeleteFileAsync(fileId);
        return ("", file.StoredName);
    }

    public async Task<List<TopicNote>> GetNotesAsync(int topicId) => await _db.GetNotesAsync(topicId);

    public async Task<string> AddNoteAsync(int topicId, string title, string body)
    {
        if (IsPreview) return PreviewText;
        if (!Can("Materials.Upload")) return "Access denied. Only teachers can add class notes.";
        if (title.Trim() == "") return "Please enter a title for the notes.";
        if (body.Trim().Length < 10) return "Please write the notes (at least 10 characters).";
        if (body.Length > 8000) return "The notes are too long. Please keep them under 8000 characters or upload a PDF.";

        await _db.AddNoteAsync(new TopicNote { TopicId = topicId, Title = title.Trim(), Body = body.Trim(), UploadedBy = Current.Id });
        Topic? topic = await _db.GetTopicAsync(topicId);
        await NotifyStudentsAsync("material", "New class notes in " + (topic?.Title ?? "a topic"), "\"" + title.Trim() + "\" by " + Current.Name + ".", "/topic/" + topicId);
        return "";
    }

    public async Task<string> DeleteNoteAsync(int noteId)
    {
        if (IsPreview) return PreviewText;
        if (!Can("Materials.Upload")) return "Access denied. Only teachers can delete class notes.";
        TopicNote? note = await _db.GetNoteAsync(noteId);
        if (note == null) return "";
        if (note.UploadedBy != Current.Id && !IsSuperAdmin) return "You can only delete notes that you wrote yourself.";
        await _db.DeleteNoteAsync(noteId);
        return "";
    }

    public async Task<Dictionary<int, int>> GetMaterialCountsAsync() => await _db.CountMaterialsAsync();

    public async Task<List<Topic>> SearchTopicsAsync(string text)
    {
        text = text.Trim();
        if (text == "") return new List<Topic>();

        List<int> materialIds = await _db.SearchMaterialTopicIdsAsync(text);
        List<Topic> topics = await _db.GetTopicsAsync();
        return topics.Where(t => Matches(t.Title, text) || Matches(t.Subtitle, text) || Matches(t.Description, text)
            || Matches(t.WeekLabel, text) || materialIds.Contains(t.Id)).ToList();
    }

    private static bool Matches(string value, string text) => value.Contains(text, StringComparison.OrdinalIgnoreCase);

    public async Task<StudentStats> GetStatsAsync(int userId)
    {
        List<Progress> progress = await _db.GetProgressOfAsync(userId);
        List<Attempt> attempts = (await _db.GetAllAttemptsAsync()).Where(a => a.UserId == userId).ToList();
        return ComputeStats(progress, attempts);
    }

    private static StudentStats ComputeStats(List<Progress> progress, List<Attempt> attempts)
    {

        int completed = progress.Count(p => p.IsCompleted);
        int xp = completed * 200
               + attempts.Where(a => a.Passed).Sum(a => a.Score) * 20
               + progress.Sum(p => p.FurthestPage) * 10;

        HashSet<DateTime> days = new HashSet<DateTime>();
        foreach (Attempt a in attempts) days.Add(a.At.ToLocalTime().Date);
        foreach (Progress p in progress)
        {
            if (p.StartedAt != null) days.Add(p.StartedAt.Value.ToLocalTime().Date);
            if (p.PdfReadAt != null) days.Add(p.PdfReadAt.Value.ToLocalTime().Date);
        }

        int streak = 0;
        DateTime day = DateTime.Today;
        if (!days.Contains(day)) day = day.AddDays(-1);
        while (days.Contains(day))
        {
            streak++;
            day = day.AddDays(-1);
        }

        return new StudentStats { Xp = xp, Level = xp / 500 + 1, Streak = streak, Completed = completed };
    }

    public async Task<List<LeaderRow>> GetLeaderboardAsync()
    {
        List<LeaderRow> rows = new List<LeaderRow>();
        List<Progress> allProgress = await _db.GetAllProgressAsync();
        List<Attempt> allAttempts = await _db.GetAllAttemptsAsync();
        bool staff = !IsStudent;
        foreach (User s in await GetStudentsAsync())
        {
            bool me = s.Id == Current.Id;
            // privacy: students see other students as "First L." and never see those who chose to hide
            if (!staff && !me && s.HideFromLeaderboard) continue;
            StudentStats stats = ComputeStats(allProgress.Where(p => p.UserId == s.Id).ToList(), allAttempts.Where(a => a.UserId == s.Id).ToList());
            rows.Add(new LeaderRow
            {
                UserId = s.Id, Name = staff || me ? s.Name : ShortName(s.Name), Avatar = s.Avatar,
                Xp = stats.Xp, Completed = stats.Completed, Level = stats.Level
            });
        }
        return rows.OrderByDescending(r => r.Xp).ToList();
    }

    public async Task<List<LiveSession>> GetClassesAsync()
    {
        List<LiveSession> sessions = (await _db.GetSessionsAsync()).Where(x => !x.IsCancelled).ToList();
        List<ClassBooking> bookings = await _db.GetBookingsAsync();

        foreach (LiveSession s in sessions)
        {
            ClassBooking? mine = bookings.FirstOrDefault(b => b.SessionId == s.Id && b.UserId == Current.Id && b.Status != "Cancelled");
            s.MyStatus = mine == null ? "" : mine.Status;
        }
        return sessions;
    }

    private static bool SameTime(DateTime a, DateTime b) => Math.Abs((a - b).TotalMinutes) < 60;

    public async Task<string> BookSeatAsync(int sessionId)
    {
        if (IsPreview) return PreviewText;
        if (!Can("Classes.Book")) return "Access denied. Only students can book a seat.";

        List<LiveSession> sessions = await GetClassesAsync();
        LiveSession? session = sessions.FirstOrDefault(s => s.Id == sessionId);
        if (session == null) return "This class does not exist.";
        if (session.StartTime < DateTime.UtcNow) return "This class has already started.";
        if (session.MyStatus != "") return "You have already booked this class.";
        if (session.IsFull) return "Class full.";

        bool clash = sessions.Any(s => s.MyStatus != "" && SameTime(s.StartTime, session.StartTime));
        if (clash) return "You already have another class at this time.";

        string error = await _db.BookSeatAsync(sessionId, Current.Id);
        if (error == "")
            await NotifyAsync(Current.Id, "class", "Seat booked: " + session.Title,
                When(session.StartTime) + " with " + session.TeacherName + ". You can join 10 minutes before it starts.", "/classes");
        return error;
    }

    public async Task<string> CancelBookingAsync(int sessionId)
    {
        if (IsPreview) return PreviewText;
        LiveSession? session = (await GetClassesAsync()).FirstOrDefault(s => s.Id == sessionId);
        if (session == null || session.MyStatus == "") return "You have no booking for this class.";
        if (session.StartTime - DateTime.UtcNow < TimeSpan.FromHours(1)) return "You can cancel only until one hour before the class.";

        await _db.SetBookingStatusAsync(sessionId, Current.Id, "Cancelled");
        await NotifyAsync(Current.Id, "info", "Booking cancelled", "Your seat for " + session.Title + " (" + When(session.StartTime) + ") was cancelled.", "/classes");
        return "";
    }

    // a booked student can join from 10 minutes before the start, or any time the teacher is already live in the room
    public bool CanJoin(LiveSession s) =>
        s.MyStatus != "" && (SkillTree.Hubs.LiveRooms.IsLive(s.Id)
                             || (DateTime.UtcNow >= s.StartTime.AddMinutes(-10) && DateTime.UtcNow <= s.StartTime.AddHours(2)));

    public static bool IsLive(LiveSession s) => SkillTree.Hubs.LiveRooms.IsLive(s.Id);

    public async Task<string> JoinClassAsync(int sessionId)
    {
        if (IsPreview) return "";

        LiveSession? session = (await GetClassesAsync()).FirstOrDefault(s => s.Id == sessionId);
        if (session == null) return "";

        bool isOwnerTeacher = IsTeacher && session.TeacherId == Current.Id;
        if (!isOwnerTeacher)
        {
            if (!IsStudent || !CanJoin(session)) return "";
            await _db.SetBookingStatusAsync(sessionId, Current.Id, "Attended");
        }
        return "class-" + sessionId;
    }

    public async Task<string> CreateClassAsync(ClassForm form)
    {
        if (!Can("Classes.Create")) return "Access denied. Only teachers can create classes.";
        if (string.IsNullOrWhiteSpace(form.Title)) return "Please enter a title.";
        if (form.Capacity < 1 || form.Capacity > 30) return "A class has between 1 and 30 seats.";

        DateTime start = form.Start.ToUniversalTime();
        if (start < DateTime.UtcNow) return "The class must be in the future.";

        List<LiveSession> sessions = (await _db.GetSessionsAsync()).Where(x => !x.IsCancelled).ToList();
        if (sessions.Any(s => s.TeacherId == Current.Id && SameTime(s.StartTime, start)))
            return "You already have a class at this time.";

        await _db.AddSessionAsync(new LiveSession
        {
            TopicId = form.TopicId, TeacherId = Current.Id, Title = form.Title.Trim(),
            StartTime = start, Capacity = form.Capacity
        });
        await NotifyStudentsAsync("class", "New live class: " + form.Title.Trim(),
            Current.Name + " planned it for " + When(start) + ". Book your seat before it fills up.", "/classes");
        await NotifyAsync(Current.Id, "class", "Class created", form.Title.Trim() + " on " + When(start) + " is ready for bookings.", "/classes");
        return "";
    }

    private bool CanManageClass(LiveSession s) => Can("Classes.Manage") && (IsSuperAdmin || s.TeacherId == Current.Id);

    public async Task<string> UpdateClassAsync(int id, ClassForm form)
    {
        LiveSession? session = await _db.GetSessionAsync(id);
        if (session == null || session.IsCancelled) return "This class does not exist.";
        if (!CanManageClass(session)) return "Access denied. Only the teacher of this class can change it.";
        if (string.IsNullOrWhiteSpace(form.Title)) return "Please enter a title.";
        if (form.Capacity < 1 || form.Capacity > 30) return "A class has between 1 and 30 seats.";
        if (form.Capacity < session.Taken) return "There are already " + session.Taken + " bookings, so the class needs at least that many seats.";

        DateTime start = form.Start.ToUniversalTime();
        if (start < DateTime.UtcNow) return "The class must be in the future.";
        List<LiveSession> sessions = (await _db.GetSessionsAsync()).Where(x => !x.IsCancelled && x.Id != id).ToList();
        if (sessions.Any(s => s.TeacherId == session.TeacherId && SameTime(s.StartTime, start)))
            return "The teacher already has another class at this time.";

        await _db.UpdateSessionAsync(id, form.Title.Trim(), start, form.Capacity);
        List<int> booked = await _db.GetBookedUserIdsAsync(id);
        if (booked.Count > 0)
            await _db.AddNotificationsAsync(booked, "class", "Class changed: " + form.Title.Trim(), "It now starts " + When(start) + ". Your seat is still booked.", "/classes");
        return "";
    }

    public async Task<string> CancelClassAsync(int id)
    {
        LiveSession? session = await _db.GetSessionAsync(id);
        if (session == null || session.IsCancelled) return "This class does not exist.";
        if (!CanManageClass(session)) return "Access denied. Only the teacher of this class can cancel it.";

        await _db.CancelSessionAsync(id);
        List<int> booked = await _db.GetBookedUserIdsAsync(id);
        if (booked.Count > 0)
            await _db.AddNotificationsAsync(booked, "class", "Class cancelled: " + session.Title, "The class on " + When(session.StartTime) + " will not take place. Check Online classes for another one.", "/classes");
        return "";
    }

    // one reminder per booked class, sent when the student or teacher opens the app in the hour before it starts
    public async Task RemindAsync()
    {
        if (Real.Id == 0 || IsViewing || IsSuperAdmin) return;
        foreach (LiveSession c in await GetClassesAsync())
        {
            bool mine = (IsStudent && c.MyStatus == "Booked") || (IsTeacher && c.TeacherId == Current.Id);
            if (!mine || c.StartTime < DateTime.UtcNow.AddMinutes(-5) || c.StartTime > DateTime.UtcNow.AddMinutes(60)) continue;
            await NotifyOnceAsync(Current.Id, "class", "Starting soon: " + c.Title + " at " + c.StartTime.ToLocalTime().ToString("HH:mm"),
                "Your live class starts within the hour. The Join button opens 10 minutes before.", "/classes");
        }
        await RemindAssignmentsAsync();
    }

    // ================= doubts: students ask, teachers answer =================
    public async Task<string> AskDoubtAsync(int topicId, string text)
    {
        if (IsPreview) return PreviewText;
        if (!Can("Doubts.Ask")) return "Only students can ask questions here.";
        text = text.Trim();
        if (text.Length < 10) return "Please write your question in at least 10 characters.";
        if (text.Length > 1000) return "The question can have at most 1000 characters.";
        Topic? topic = await _db.GetTopicAsync(topicId);
        if (topic == null) return "Topic not found.";

        await _db.AddDoubtAsync(topicId, Current.Id, text);
        List<int> staff = (await _db.GetUserIdsInRoleAsync("Teacher")).Concat(await _db.GetUserIdsInRoleAsync("Super Admin")).ToList();
        await _db.AddNotificationsAsync(staff, "doubt", "New question from " + Current.Name, topic.Title + ": " + (text.Length > 140 ? text[..140] + "…" : text), "/doubts");
        await NotifyAsync(Current.Id, "info", "Question sent", "Your teacher will answer your question about " + topic.Title + " soon.", "/topic/" + topicId);
        return "";
    }

    public async Task<string> AnswerDoubtAsync(int doubtId, string answer)
    {
        if (!Can("Doubts.Answer")) return "Access denied. Only teachers answer questions.";
        answer = answer.Trim();
        if (answer.Length < 2) return "Please write an answer.";
        Doubt? doubt = await _db.GetDoubtAsync(doubtId);
        if (doubt == null) return "Question not found.";

        await _db.AnswerDoubtAsync(doubtId, Current.Id, answer);
        Topic? topic = await _db.GetTopicAsync(doubt.TopicId);
        await NotifyAsync(doubt.StudentId, "doubt", Current.Name + " answered your question",
            (topic?.Title ?? "Topic") + ": " + (answer.Length > 140 ? answer[..140] + "…" : answer), "/topic/" + doubt.TopicId);
        return "";
    }

    public async Task<string> EditDoubtAsync(int doubtId, string text)
    {
        if (IsPreview) return PreviewText;
        Doubt? doubt = await _db.GetDoubtAsync(doubtId);
        if (doubt == null || doubt.StudentId != Current.Id) return "You can only edit your own questions.";
        if (doubt.IsAnswered) return "This question is already answered, so it cannot be changed. Ask a new one.";
        text = text.Trim();
        if (text.Length < 10) return "Please write your question in at least 10 characters.";
        await _db.UpdateDoubtTextAsync(doubtId, text);
        return "";
    }

    public async Task<string> DeleteDoubtAsync(int doubtId)
    {
        if (IsPreview) return PreviewText;
        Doubt? doubt = await _db.GetDoubtAsync(doubtId);
        if (doubt == null) return "";
        if (doubt.StudentId != Current.Id && !Can("Doubts.Answer")) return "You can only delete your own questions.";
        await _db.DeleteDoubtAsync(doubtId);
        return "";
    }

    public async Task<List<DoubtRow>> GetDoubtsAsync(int topicId, bool onlyOpen)
    {
        if (Can("Doubts.Answer")) return await _db.GetDoubtsAsync(topicId, 0, onlyOpen);
        if (IsStudent) return await _db.GetDoubtsAsync(topicId, Current.Id, onlyOpen);
        return new List<DoubtRow>();
    }

    public async Task<string> AnnounceAsync(string title, string message)
    {
        if (!Can("Doubts.Answer")) return "Access denied. Only teachers send announcements.";
        title = title.Trim();
        message = message.Trim();
        if (title.Length < 2 || message.Length < 2) return "Please write a title and a message.";
        await NotifyStudentsAsync("info", title.Length > 150 ? title[..150] : title, message, "/");
        return "";
    }

    // ================= class report (dashboard, CSV and Claude) =================
    public async Task<List<StudentReportRow>> GetClassReportAsync()
    {
        List<User> students = await GetStudentsAsync();
        List<Topic> topics = await _db.GetTopicsAsync();
        List<Progress> allProgress = await _db.GetAllProgressAsync();
        List<Attempt> allAttempts = await _db.GetAllAttemptsAsync();
        List<StuckRow> stuck = await GetStuckAsync();
        List<Assignment> given = (await _db.GetAssignmentsAsync()).Where(a => a.CreatedAt <= DateTime.UtcNow).ToList();
        List<Submission> allWork = await _db.GetAllSubmissionsAsync();
        List<LiveSession> pastClasses = (await _db.GetSessionsAsync()).Where(c => !c.IsCancelled && c.StartTime < DateTime.UtcNow).ToList();
        List<ClassBooking> bookings = await _db.GetBookingsAsync();
        List<ClassAttendance> visits = await _db.GetAllAttendanceAsync();
        List<StudentReportRow> rows = new();

        foreach (User s in students)
        {
            List<Progress> progress = allProgress.Where(p => p.UserId == s.Id).ToList();
            List<Attempt> attempts = allAttempts.Where(a => a.UserId == s.Id).ToList();
            StudentStats stats = ComputeStats(progress, attempts);
            DateTime? last = progress.Select(p => p.StartedAt).Concat(progress.Select(p => p.PdfReadAt)).Concat(attempts.Select(a => (DateTime?)a.At))
                                     .Where(d => d != null).OrderByDescending(d => d).FirstOrDefault();
            rows.Add(new StudentReportRow
            {
                StudentId = s.Id, Name = s.Name, Email = s.Email,
                Completed = stats.Completed, TotalTopics = topics.Count,
                Overall = await GetOverallPercentAsync(s.Id),
                Xp = stats.Xp, Level = stats.Level, Streak = stats.Streak,
                Attempts = attempts.Count, Passed = attempts.Count(a => a.Passed), Cancelled = attempts.Count(a => a.Cancelled),
                LastActive = last,
                Stuck = string.Join("; ", stuck.Where(x => x.StudentName == s.Name).Select(x => x.TopicTitle + " (" + x.Reason + ")")),
                AssignmentsGiven = given.Count,
                AssignmentsDone = allWork.Count(w => w.StudentId == s.Id && given.Any(a => a.Id == w.AssignmentId)),
                MarksPercent = MarksPercent(given, allWork.Where(w => w.StudentId == s.Id && w.Marks != null).ToList()),
                ClassesBooked = pastClasses.Count(c => bookings.Any(b => b.SessionId == c.Id && b.UserId == s.Id && b.Status != "Cancelled")),
                ClassesAttended = pastClasses.Count(c => visits.Any(v => v.SessionId == c.Id && v.UserId == s.Id))
            });
        }
        return rows.OrderByDescending(r => r.Overall).ThenBy(r => r.Name).ToList();
    }

    public async Task<string> BuildProgressCsvAsync()
    {
        if (!Can("Reports.ViewOwn") && !Can("Reports.ViewAll")) return "";
        System.Text.StringBuilder csv = new();
        csv.AppendLine("Student,Email,Topics completed,Total topics,Overall %,XP,Level,Day streak,Quiz attempts,Passed,Cancelled,Assignments submitted,Assignments given,Average marks %,Classes attended,Classes booked,Last active,Stuck");
        foreach (StudentReportRow r in await GetClassReportAsync())
        {
            csv.AppendLine(string.Join(",", new[]
            {
                Csv(r.Name), Csv(r.Email), r.Completed.ToString(), r.TotalTopics.ToString(), r.Overall.ToString(), r.Xp.ToString(),
                r.Level.ToString(), r.Streak.ToString(), r.Attempts.ToString(), r.Passed.ToString(), r.Cancelled.ToString(),
                r.AssignmentsDone.ToString(), r.AssignmentsGiven.ToString(), r.MarksPercent?.ToString() ?? "",
                r.ClassesAttended.ToString(), r.ClassesBooked.ToString(),
                r.LastActive?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "", Csv(r.Stuck)
            }));
        }
        return csv.ToString();
    }

    private static string Csv(string value)
    {
        if (value.Length > 0 && "=+-@".Contains(value[0])) value = "'" + value;     // stop spreadsheet formulas
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    public async Task<string> AddTopicAsync(TopicForm form)
    {
        if (!Can("Topics.Manage")) return "Access denied. Only teachers can manage topics.";
        string error = await CheckFormAsync(form, 0);
        if (error != "") return error;

        for (int attempt = 0; ; attempt++)
        {
            try
            {
                await _db.AddTopicAsync(new Topic
                {
                    Id = await _db.NextTopicIdAsync(), Title = form.Title.Trim(), WeekLabel = form.WeekLabel.Trim(),
                    Subtitle = form.Subtitle.Trim(), EstimatedHours = form.EstimatedHours,
                    Description = form.Description.Trim(), Needs = form.Needs.ToList()
                });
                return "";
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateException) when (attempt < 3)
            {
                // another teacher added a topic at the same moment and took the same id: try the next one
            }
        }
    }

    public async Task<string> UpdateTopicAsync(int id, TopicForm form)
    {
        if (!Can("Topics.Manage")) return "Access denied. Only teachers can manage topics.";
        if (await _db.GetTopicAsync(id) == null) return "Topic not found.";
        string error = await CheckFormAsync(form, id);
        if (error != "") return error;

        await _db.UpdateTopicAsync(new Topic
        {
            Id = id, Title = form.Title.Trim(), WeekLabel = form.WeekLabel.Trim(),
            Subtitle = form.Subtitle.Trim(), EstimatedHours = form.EstimatedHours,
            Description = form.Description.Trim(), Needs = form.Needs.ToList()
        });
        return "";
    }

    public async Task<string> DeleteTopicAsync(int id)
    {
        if (!Can("Topics.Manage")) return "Access denied. Only teachers can manage topics.";
        List<Topic> topics = await _db.GetTopicsAsync();
        List<string> needers = topics.Where(t => t.Needs.Contains(id)).Select(t => t.Title).ToList();
        if (needers.Count > 0)
            return "Cannot delete: " + string.Join(", ", needers) + " still need(s) this topic. Remove that requirement first.";

        foreach (string stored in await _db.DeleteTopicAsync(id)) _store.Delete(stored);
        return "";
    }

    public async Task<TopicForm> GetFormAsync(int id)
    {
        Topic? t = await _db.GetTopicAsync(id);
        if (t == null) return new TopicForm();
        return new TopicForm { Title = t.Title, WeekLabel = t.WeekLabel, Subtitle = t.Subtitle, EstimatedHours = t.EstimatedHours, Description = t.Description, Needs = t.Needs.ToList() };
    }

    private async Task<string> CheckFormAsync(TopicForm form, int id)
    {
        List<Topic> topics = await _db.GetTopicsAsync();

        if (topics.Any(t => t.Id != id && t.Title.ToLower() == form.Title.Trim().ToLower()))
            return "A topic with this title already exists.";

        if (id != 0)
        {
            if (form.Needs.Contains(id)) return "A topic cannot need itself.";

            foreach (int needId in form.Needs)
            {
                if (DependsOn(topics, needId, id))
                {
                    string name = topics.First(t => t.Id == needId).Title;
                    return $"Circular requirement: \"{name}\" already depends on this topic, so it cannot be required by it.";
                }
            }
        }
        return "";
    }

    private static bool DependsOn(List<Topic> topics, int start, int target)
    {
        HashSet<int> seen = new HashSet<int>();
        Stack<int> stack = new Stack<int>();
        stack.Push(start);

        while (stack.Count > 0)
        {
            int current = stack.Pop();
            if (current == target) return true;
            if (!seen.Add(current)) continue;

            Topic? topic = topics.FirstOrDefault(t => t.Id == current);
            if (topic == null) continue;
            foreach (int next in topic.Needs) stack.Push(next);
        }
        return false;
    }
}
