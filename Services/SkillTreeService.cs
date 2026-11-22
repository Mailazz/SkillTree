using Microsoft.AspNetCore.Components.Authorization;
using SkillTree.Models;

namespace SkillTree.Services;

/// <summary>
/// The rules of SkillTree in one place (unlock, reading, quiz, reports, manage topics).
/// The pages call this class, this class calls Database.
/// It is registered as a scoped service, so every browser tab has its own "Current" user.
/// </summary>
public class SkillTreeService
{
    private readonly Database _db;

    public const int PassPercent = 60;
    public const int StuckAfterFails = 3;
    public const int StuckAfterDays = 7;

    // =====================================================================
    // Who is using the app, roles, permissions and "View as"
    // The login page (cookie) tells who is logged in. "Real" is that person.
    // "Current" is whose screen is shown: the same person, or somebody else while "viewing as".
    // =====================================================================

    public User Real { get; private set; } = new User();
    public User Current { get; private set; } = new User();
    private bool _started;

    public bool IsTeacher => Current.Role == "Teacher";
    public bool IsStudent => Current.Role == "Student";
    public bool IsSuperAdmin => Current.Role == "Super Admin";
    public bool IsLoggedIn => Real.Id != 0;
    public event Action? Changed;

    // The permission table of the proposal (section 4.2): role -> permission codes
    private static readonly Dictionary<string, string[]> RolePermissions = new()
    {
        { "Super Admin", new[] { "Users.Manage", "Roles.Assign", "Impersonate.Teacher", "Reports.ViewAll", "Materials.Read" } },
        { "Teacher", new[] { "Topics.Manage", "Materials.Upload", "Quizzes.Manage", "Classes.Create", "Reports.ViewOwn", "Materials.Read" } },
        { "Student", new[] { "Materials.Read", "Quizzes.Take", "Classes.Book", "Progress.ViewOwn" } }
    };

    // Checked in the service too (not only by hiding buttons), so every page is protected on the server
    public bool Can(string permission) =>
        RolePermissions.ContainsKey(Current.Role) && RolePermissions[Current.Role].Contains(permission);

    // "View as":
    //   Super Admin -> a teacher  = impersonation (works like that teacher, saved in ImpersonationLogs, ends after 30 minutes)
    //   Super Admin or Teacher -> a student = preview (read only: nothing of the student can be changed)
    public bool IsViewing => Real.Id != 0 && Current.Id != Real.Id;
    public bool IsImpersonating => IsViewing && Current.Role == "Teacher";
    public bool IsPreview => IsViewing && Current.Role == "Student";

    private int _logId;
    private DateTime _viewStart;

    private const string PreviewText = "Preview only. You are looking at this student's screen, so nothing can be changed.";

    private readonly AuthenticationStateProvider _auth;

    public SkillTreeService(Database db, AuthenticationStateProvider auth)
    {
        _db = db;
        _auth = auth;
    }

    // Every page calls this first. It finds the logged in user (from the login cookie) only once.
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
                }
            }
        }

        // viewing as a teacher ends by itself after 30 minutes
        if (IsImpersonating && DateTime.UtcNow - _viewStart > TimeSpan.FromMinutes(30))
        {
            await StopViewingAsync();
        }
    }

    public async Task<List<User>> GetUsersAsync() => await _db.GetUsersAsync();
    public async Task<LearningPath> GetPathAsync() => await _db.GetPathAsync();

    // The people the logged in user may view as
    public async Task<List<User>> GetViewableUsersAsync()
    {
        List<User> users = await _db.GetUsersAsync();
        if (Real.Role == "Super Admin") return users.Where(u => u.Role != "Super Admin").ToList();
        if (Real.Role == "Teacher") return users.Where(u => u.Role == "Student").ToList();
        return new List<User>();
    }

    public async Task<string> ViewAsAsync(int userId)
    {
        if (Real.Role == "Student") return "Students cannot use View as.";

        User? target = await _db.GetUserAsync(userId);
        if (target == null) return "User not found.";

        bool allowed = (Real.Role == "Super Admin" && target.Role != "Super Admin")
                    || (Real.Role == "Teacher" && target.Role == "Student");
        if (!allowed) return "Not allowed. " + (Real.Role == "Teacher" ? "A teacher can view as students only." : "Choose a teacher or a student.");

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

    // The Super Admin (and only the Super Admin) adds teachers. Students make their own account on the register page.
    public async Task<string> AddUserAsync(string name, string email, string role, string password)
    {
        if (!Can("Users.Manage")) return "Access denied.";
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(email)) return "Please enter a name and an email.";
        if (!email.Contains('@')) return "This email is not valid.";
        if (role != "Teacher") return "The Super Admin can add teachers only. Students create their own account.";
        if (password.Length < 6) return "The password needs at least 6 characters.";
        if (await _db.EmailExistsAsync(email)) return "This email is already used.";

        await _db.AddUserAsync(await _db.NextUserIdAsync(), name.Trim(), email.Trim(), role, password);
        return "";
    }

    // =====================================================================
    // Map: the state of every topic for a student
    // state is one of: "completed", "inprogress", "nextup", "locked"
    // =====================================================================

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

    // The topics that are still not completed, with how far the student is in each (shown in the lock panel)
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

    // Half of the bar is the reading, half is the quiz. Never 100% until the topic is completed.
    public async Task<int> GetPercentAsync(int userId, int topicId)
    {
        Progress p = await _db.GetProgressAsync(userId, topicId);
        if (p.IsCompleted) return 100;

        int pages = await _db.CountPagesAsync(topicId);
        int percent = 0;

        if (p.PdfRead)
            percent += 50;
        else if (pages > 0)
            percent += Math.Min(45, p.FurthestPage * 50 / pages);   // 45 at most until "Mark as read"

        if (p.QuizPassed) percent += 50;
        return percent;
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

    // =====================================================================
    // Opening a topic, reading page by page, marking as read
    // Every method returns "" when all is fine, or the message to show.
    // =====================================================================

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

    // The student reached a page. Only the next page is allowed: pages cannot be skipped.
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

        p.PdfRead = true;
        p.PdfReadAt = DateTime.UtcNow;
        await _db.SaveProgressAsync(p);
        return "";
    }

    // =====================================================================
    // Quiz
    // =====================================================================

    public async Task<string> CheckQuizAllowedAsync(int userId, int topicId)
    {
        if (await StateOfAsync(userId, topicId) == "locked") return "This topic is still locked.";
        if (!(await _db.GetProgressAsync(userId, topicId)).PdfRead) return "Mark the material as read before the quiz.";
        if ((await _db.GetQuestionsAsync(topicId)).Count == 0) return "This topic has no questions yet.";
        return "";
    }

    // The questions in a different (random) order every time
    public async Task<List<Question>> GetQuizAsync(int userId, int topicId)
    {
        if (await CheckQuizAllowedAsync(userId, topicId) != "") return new List<Question>();
        List<Question> questions = await _db.GetQuestionsAsync(topicId);
        return questions.OrderBy(q => Random.Shared.Next()).ToList();
    }

    // answers: question id -> number of the option the student chose
    public async Task<QuizResult> SubmitQuizAsync(int userId, int topicId, Dictionary<int, int> answers)
    {
        if (IsPreview) return new QuizResult { Error = PreviewText };
        string error = await CheckQuizAllowedAsync(userId, topicId);
        if (error != "") return new QuizResult { Error = error };

        List<Question> questions = await _db.GetQuestionsAsync(topicId);
        int score = questions.Count(q => answers.ContainsKey(q.Id) && answers[q.Id] == q.Correct);
        bool passed = score * 100 >= PassPercent * questions.Count;

        await _db.AddAttemptAsync(new Attempt
        {
            UserId = userId, TopicId = topicId, Score = score,
            Total = questions.Count, Passed = passed, At = DateTime.UtcNow
        });

        if (passed)
        {
            Progress p = await _db.GetProgressAsync(userId, topicId);
            p.QuizPassed = true;
            await _db.SaveProgressAsync(p);
        }
        return new QuizResult { Score = score, Total = questions.Count, Passed = passed };
    }

    public async Task<List<Attempt>> GetAttemptsAsync(int userId, int topicId) => await _db.GetAttemptsAsync(userId, topicId);
    public async Task<Progress> GetProgressAsync(int userId, int topicId) => await _db.GetProgressAsync(userId, topicId);
    public async Task<List<LessonPage>> GetPagesAsync(int topicId) => await _db.GetPagesAsync(topicId);

    // =====================================================================
    // Teacher dashboard (LINQ: Where, Select, Count ...)
    // =====================================================================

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

    // Reading status page of the teacher (proposal section 5.1)
    public async Task<List<ReadingRow>> GetReadingRowsAsync(int topicId)
    {
        int pages = await _db.CountPagesAsync(topicId);
        List<Progress> progress = (await _db.GetAllProgressAsync()).Where(p => p.TopicId == topicId).ToList();
        List<Attempt> attempts = (await _db.GetAllAttemptsAsync()).Where(a => a.TopicId == topicId).ToList();
        List<ReadingRow> rows = new List<ReadingRow>();

        foreach (User s in await GetStudentsAsync())
        {
            Progress p = progress.FirstOrDefault(x => x.UserId == s.Id) ?? new Progress();
            Attempt? last = attempts.Where(a => a.UserId == s.Id).OrderBy(a => a.At).LastOrDefault();

            ReadingRow row = new ReadingRow
            {
                StudentName = s.Name, PagesRead = p.FurthestPage, PageCount = pages,
                ReadAt = p.PdfReadAt, Completed = p.IsCompleted
            };

            if (!p.PdfRead)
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
                int percent = last.Score * 100 / last.Total;
                row.QuizText = (p.QuizPassed ? "Passed " : "Failed ") + percent + "%";
                row.QuizClass = p.QuizPassed ? "pass" : "fail";
            }
            rows.Add(row);
        }
        return rows;
    }

    // Percent of the passed attempts (shown on the teacher dashboard)
    public async Task<int> GetQuizzesPassedPercentAsync()
    {
        List<Attempt> attempts = await _db.GetAllAttemptsAsync();
        if (attempts.Count == 0) return 0;
        return attempts.Count(a => a.Passed) * 100 / attempts.Count;
    }

    // =====================================================================
    // Learning material of a topic
    // =====================================================================

    public async Task<List<Material>> GetMaterialsAsync(int topicId) => await _db.GetMaterialsAsync(topicId);

    // =====================================================================
    // XP, level, streak, leaderboard (the "only if we have time" part of the proposal)
    // XP: 200 for every completed topic + 20 for every correct quiz answer of a passed quiz + 10 for every page read
    // =====================================================================

    public async Task<StudentStats> GetStatsAsync(int userId)
    {
        List<Progress> progress = await _db.GetProgressOfAsync(userId);
        List<Attempt> attempts = (await _db.GetAllAttemptsAsync()).Where(a => a.UserId == userId).ToList();

        int completed = progress.Count(p => p.IsCompleted);
        int xp = completed * 200
               + attempts.Where(a => a.Passed).Sum(a => a.Score) * 20
               + progress.Sum(p => p.FurthestPage) * 10;

        // streak = days in a row (until today) with some activity
        HashSet<DateTime> days = new HashSet<DateTime>();
        foreach (Attempt a in attempts) days.Add(a.At.ToLocalTime().Date);
        foreach (Progress p in progress)
        {
            if (p.StartedAt != null) days.Add(p.StartedAt.Value.ToLocalTime().Date);
            if (p.PdfReadAt != null) days.Add(p.PdfReadAt.Value.ToLocalTime().Date);
        }

        int streak = 0;
        DateTime day = DateTime.Today;
        if (!days.Contains(day)) day = day.AddDays(-1);     // no activity yet today: count from yesterday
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
        foreach (User s in await GetStudentsAsync())
        {
            StudentStats stats = await GetStatsAsync(s.Id);
            rows.Add(new LeaderRow { Name = s.Name, Xp = stats.Xp, Completed = stats.Completed });
        }
        return rows.OrderByDescending(r => r.Xp).ToList();
    }

    // =====================================================================
    // Online classes and booking (proposal section 6)
    // =====================================================================

    public async Task<List<LiveSession>> GetClassesAsync()
    {
        List<LiveSession> sessions = await _db.GetSessionsAsync();
        List<ClassBooking> bookings = await _db.GetBookingsAsync();

        foreach (LiveSession s in sessions)
        {
            ClassBooking? mine = bookings.FirstOrDefault(b => b.SessionId == s.Id && b.UserId == Current.Id && b.Status != "Cancelled");
            s.MyStatus = mine == null ? "" : mine.Status;
        }
        return sessions;
    }

    // The two classes are at the same time when they start less than one hour apart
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

        // not two classes at the same time
        bool clash = sessions.Any(s => s.MyStatus != "" && SameTime(s.StartTime, session.StartTime));
        if (clash) return "You already have another class at this time.";

        return await _db.BookSeatAsync(sessionId, Current.Id);     // inside a database transaction
    }

    // A student can cancel until one hour before the class. The seat becomes free again.
    public async Task<string> CancelBookingAsync(int sessionId)
    {
        if (IsPreview) return PreviewText;
        LiveSession? session = (await GetClassesAsync()).FirstOrDefault(s => s.Id == sessionId);
        if (session == null || session.MyStatus == "") return "You have no booking for this class.";
        if (session.StartTime - DateTime.UtcNow < TimeSpan.FromHours(1)) return "You can cancel only until one hour before the class.";

        await _db.SetBookingStatusAsync(sessionId, Current.Id, "Cancelled");
        return "";
    }

    // The Join button opens 10 minutes before the class. Attendance is saved when the student presses Join.
    public bool CanJoin(LiveSession s) =>
        s.MyStatus != "" && DateTime.UtcNow >= s.StartTime.AddMinutes(-10) && DateTime.UtcNow <= s.StartTime.AddHours(2);

    // The video room of a class (Jitsi). Returns the web address, or "" when this person may not enter now.
    //  - a student: only with a booking, from 10 minutes before the start; attendance is saved here
    //  - the teacher of the class: any time (to start the class)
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
        return "https://meet.jit.si/SkillTree-VP-class-" + sessionId;       // the room name is made from the class id
    }

    // A teacher creates a class: one teacher, 1 to 30 seats, never two classes at the same time
    public async Task<string> CreateClassAsync(ClassForm form)
    {
        if (!Can("Classes.Create")) return "Access denied. Only teachers can create classes.";
        if (string.IsNullOrWhiteSpace(form.Title)) return "Please enter a title.";
        if (form.Capacity < 1 || form.Capacity > 30) return "A class has between 1 and 30 seats.";

        DateTime start = form.Start.ToUniversalTime();
        if (start < DateTime.UtcNow) return "The class must be in the future.";

        List<LiveSession> sessions = await _db.GetSessionsAsync();
        if (sessions.Any(s => s.TeacherId == Current.Id && SameTime(s.StartTime, start)))
            return "You already have a class at this time.";

        await _db.AddSessionAsync(new LiveSession
        {
            TopicId = form.TopicId, TeacherId = Current.Id, Title = form.Title.Trim(),
            StartTime = start, Capacity = form.Capacity
        });
        return "";
    }

    // =====================================================================
    // Manage topics (teacher): add, edit, delete + the circular check
    // =====================================================================

    public async Task<string> AddTopicAsync(TopicForm form)
    {
        if (!Can("Topics.Manage")) return "Access denied. Only teachers can manage topics.";
        string error = await CheckFormAsync(form, 0);
        if (error != "") return error;

        await _db.AddTopicAsync(new Topic
        {
            Id = await _db.NextTopicIdAsync(), Title = form.Title.Trim(), WeekLabel = form.WeekLabel.Trim(),
            Subtitle = form.Subtitle.Trim(), EstimatedHours = form.EstimatedHours,
            Description = form.Description.Trim(), Needs = form.Needs.ToList()
        });
        return "";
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

        await _db.DeleteTopicAsync(id);
        return "";
    }

    public async Task<TopicForm> GetFormAsync(int id)
    {
        Topic? t = await _db.GetTopicAsync(id);
        if (t == null) return new TopicForm();
        return new TopicForm { Title = t.Title, WeekLabel = t.WeekLabel, Subtitle = t.Subtitle, EstimatedHours = t.EstimatedHours, Description = t.Description, Needs = t.Needs.ToList() };
    }

    // id = 0 means a new topic
    private async Task<string> CheckFormAsync(TopicForm form, int id)
    {
        List<Topic> topics = await _db.GetTopicsAsync();

        if (topics.Any(t => t.Id != id && t.Title.ToLower() == form.Title.Trim().ToLower()))
            return "A topic with this title already exists.";

        if (id != 0)
        {
            // A topic cannot need itself, and no circle may appear (A needs B and B needs A).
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

    // Does topic 'start' (directly or through other topics) need topic 'target'? (depth first search)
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