using SkillTree.Models;

namespace SkillTree.Services;

// Assignments, live-class attendance and privacy settings.
public partial class SkillTreeService
{
    public const int MaxAssignmentText = 8000;

    // "Ayesha Khan" -> "Ayesha K." (what other students see)
    public static string ShortName(string name)
    {
        string[] parts = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "Student";
        return parts.Length == 1 ? parts[0] : parts[0] + " " + char.ToUpper(parts[^1][0]) + ".";
    }

    private static int? MarksPercent(List<Assignment> given, List<Submission> graded)
    {
        var pairs = graded.Select(g => (Sub: g, A: given.FirstOrDefault(a => a.Id == g.AssignmentId))).Where(x => x.A != null).ToList();
        if (pairs.Count == 0) return null;
        return (int)Math.Round(pairs.Average(x => 100.0 * x.Sub.Marks!.Value / x.A!.MaxMarks));
    }

    // ================= assignments =================
    // "due in 3 days", "due in 5 hours", "2 days late"
    public static string DueIn(DateTime dueUtc)
    {
        TimeSpan left = dueUtc - DateTime.UtcNow;
        TimeSpan span = left.Duration();
        string amount = span.TotalDays >= 1 ? Plural((int)span.TotalDays, "day") : span.TotalHours >= 1 ? Plural((int)span.TotalHours, "hour") : Plural(Math.Max(1, (int)span.TotalMinutes), "minute");
        return left.TotalSeconds >= 0 ? "due in " + amount : amount + " past the due date";
    }

    private static string Plural(int n, string word) => n + " " + word + (n == 1 ? "" : "s");

    public bool CanManageAssignment(Assignment a) =>
        Can("Assignments.Manage") && (IsSuperAdmin || a.TeacherId == Current.Id);

    public async Task<List<Assignment>> GetAssignmentsAsync() => await _db.GetAssignmentsAsync();

    public async Task<Assignment?> GetAssignmentAsync(int id) => await _db.GetAssignmentAsync(id);

    // the assignments of the current student, each with their own submission
    public async Task<List<AssignmentRow>> GetMyAssignmentsAsync()
    {
        List<Assignment> all = await _db.GetAssignmentsAsync();
        List<Submission> mine = await _db.GetSubmissionsOfStudentAsync(Current.Id);
        return all.Select(a => new AssignmentRow { Assignment = a, Mine = mine.FirstOrDefault(s => s.AssignmentId == a.Id) })
                  .OrderBy(r => r.State == "todo" ? 0 : r.State == "submitted" ? 1 : 2)
                  .ThenBy(r => r.State == "todo" ? r.Assignment.DueAt.Ticks : -r.Assignment.DueAt.Ticks)   // soonest first, then newest
                  .ToList();
    }

    public async Task<Submission?> GetMySubmissionAsync(int assignmentId) =>
        await _db.GetSubmissionOfAsync(assignmentId, Current.Id);

    private string CheckForm(AssignmentForm form, List<Topic> topics, bool isNew)
    {
        if (!topics.Any(t => t.Id == form.TopicId)) return "Please choose a topic.";
        string title = form.Title.Trim();
        if (title.Length < 3) return "Please enter a title (at least 3 characters).";
        if (title.Length > 150) return "The title can have at most 150 characters.";
        if (form.Instructions.Trim().Length < 10) return "Please write the instructions for the students (at least 10 characters).";
        if (form.Instructions.Length > 4000) return "The instructions can have at most 4000 characters.";
        if (form.MaxMarks < 1 || form.MaxMarks > 100) return "Marks must be between 1 and 100.";
        if (isNew && form.Due.ToUniversalTime() <= DateTime.UtcNow.AddMinutes(10)) return "The due date must be in the future.";
        return "";
    }

    // pdfStored / pdfName: a PDF already saved by FileStore, or empty when none was chosen
    public async Task<(string Error, int Id)> CreateAssignmentAsync(AssignmentForm form, string pdfStored, string pdfName)
    {
        if (IsPreview) return (PreviewText, 0);
        if (!Can("Assignments.Create")) return ("Access denied. Only teachers can give assignments.", 0);
        List<Topic> topics = await _db.GetTopicsAsync();
        string error = CheckForm(form, topics, true);
        if (error != "") return (error, 0);

        Assignment a = new Assignment
        {
            TopicId = form.TopicId, TeacherId = Current.Id, Title = form.Title.Trim(), Instructions = form.Instructions.Trim(),
            DueAt = form.Due.ToUniversalTime(), MaxMarks = form.MaxMarks, BlockClaude = form.BlockClaude, AllowLate = form.AllowLate,
            FileName = pdfName, StoredName = pdfStored, CreatedAt = DateTime.UtcNow
        };
        int id = await _db.AddAssignmentAsync(a);
        await NotifyStudentsAsync("assignment", "New assignment: " + a.Title,
            "Due " + When(a.DueAt) + " · " + a.MaxMarks + " marks" + (a.BlockClaude ? " · Claude is off until you submit" : ""), "/assignments/" + id);
        return ("", id);
    }

    // returns the old PDF to delete from disk when a new one replaced it
    public async Task<(string Error, string OldFile)> UpdateAssignmentAsync(int id, AssignmentForm form, string pdfStored, string pdfName)
    {
        if (IsPreview) return (PreviewText, "");
        Assignment? a = await _db.GetAssignmentAsync(id);
        if (a == null) return ("This assignment does not exist.", "");
        if (!CanManageAssignment(a)) return ("You can only change assignments that you gave yourself.", "");
        string error = CheckForm(form, await _db.GetTopicsAsync(), false);
        if (error != "") return (error, "");

        DateTime newDue = form.Due.ToUniversalTime();
        bool dueChanged = Math.Abs((newDue - a.DueAt).TotalMinutes) >= 1;
        a.TopicId = form.TopicId;
        a.Title = form.Title.Trim();
        a.Instructions = form.Instructions.Trim();
        a.DueAt = newDue;
        a.MaxMarks = form.MaxMarks;
        a.BlockClaude = form.BlockClaude;
        a.AllowLate = form.AllowLate;
        a.FileName = pdfName;
        a.StoredName = pdfStored;
        string old = await _db.UpdateAssignmentAsync(a, pdfStored != "");

        if (dueChanged)
            await NotifyStudentsAsync("assignment", "New due date: " + a.Title, "The assignment is now due " + When(a.DueAt) + ".", "/assignments/" + id);
        return ("", old);
    }

    public async Task<string> DeleteAssignmentAsync(int id)
    {
        if (IsPreview) return PreviewText;
        Assignment? a = await _db.GetAssignmentAsync(id);
        if (a == null) return "";
        if (!CanManageAssignment(a)) return "You can only delete assignments that you gave yourself.";
        foreach (string f in await _db.DeleteAssignmentAsync(id))
        {
            _store.Delete(f);
            _store.DeleteSubmission(f);
        }
        return "";
    }

    // a student hands in (or replaces) their work; fileStored is a file already saved by FileStore, or empty
    public async Task<(string Error, string OldFile)> SubmitAsync(int assignmentId, string text, string fileStored, string fileName)
    {
        if (IsPreview) return (PreviewText, "");
        if (!Can("Assignments.Submit")) return ("Only students hand in assignments.", "");
        Assignment? a = await _db.GetAssignmentAsync(assignmentId);
        if (a == null) return ("This assignment does not exist.", "");

        Submission? old = await _db.GetSubmissionOfAsync(assignmentId, Current.Id);
        if (old?.IsGraded == true) return ("This work is already marked, so it cannot be changed any more.", "");
        bool late = DateTime.UtcNow > a.DueAt;
        if (late && !a.AllowLate) return ("The due date has passed and your teacher does not accept late work.", "");

        text = (text ?? "").Trim();
        if (text.Length > MaxAssignmentText) return ("Your answer can have at most " + MaxAssignmentText + " characters.", "");
        bool hasFile = fileStored != "" || old?.HasFile == true;
        if (text == "" && !hasFile) return ("Write your answer or attach a file.", "");

        Submission sub = new Submission
        {
            AssignmentId = assignmentId, StudentId = Current.Id, Text = text,
            FileName = fileName, StoredName = fileStored, SubmittedAt = DateTime.UtcNow, IsLate = late
        };
        string replaced = await _db.SaveSubmissionAsync(sub, fileStored != "");

        await NotifyAsync(a.TeacherId, "assignment", (old == null ? "New work: " : "Updated work: ") + a.Title,
            Current.Name + (late ? " handed in late." : " handed in their work."), "/assignments/" + a.Id);
        if (old == null)
            await NotifyAsync(Current.Id, "done", "Handed in: " + a.Title,
                late ? "Your work arrived after the due date and is marked as late." : "Well done! Your teacher will mark it soon.", "/assignments/" + a.Id);
        return ("", replaced);
    }

    // removes the student's uploaded file but keeps the written answer
    public async Task<string> RemoveMyFileAsync(int assignmentId)
    {
        if (IsPreview) return PreviewText;
        Submission? sub = await _db.GetSubmissionOfAsync(assignmentId, Current.Id);
        if (sub == null || !sub.HasFile) return "";
        if (sub.IsGraded) return "This work is already marked.";
        if (sub.Text == "") return "Write an answer first, or attach another file. A submission cannot be empty.";
        sub.FileName = "";
        sub.StoredName = "";
        string old = await _db.SaveSubmissionAsync(sub, true);
        _store.DeleteSubmission(old);
        return "";
    }

    public async Task<List<SubmissionRow>> GetSubmissionRowsAsync(int assignmentId)
    {
        List<Submission> subs = await _db.GetSubmissionsAsync(assignmentId);
        List<User> students = await GetStudentsAsync();
        List<SubmissionRow> rows = students.Select(s => new SubmissionRow { StudentId = s.Id, StudentName = s.Name, Submission = subs.FirstOrDefault(x => x.StudentId == s.Id) }).ToList();
        return rows.OrderBy(r => r.Submission == null ? 2 : r.Submission.IsGraded ? 1 : 0).ThenBy(r => r.StudentName).ToList();
    }

    public async Task<string> GradeAsync(int submissionId, int marks, string feedback)
    {
        if (IsPreview) return PreviewText;
        Submission? sub = await _db.GetSubmissionAsync(submissionId);
        if (sub == null) return "This submission does not exist.";
        Assignment? a = await _db.GetAssignmentAsync(sub.AssignmentId);
        if (a == null) return "This assignment does not exist.";
        if (!CanManageAssignment(a)) return "Only the teacher who gave this assignment (or the admin) can mark it.";
        if (marks < 0 || marks > a.MaxMarks) return "Marks must be between 0 and " + a.MaxMarks + ".";
        feedback = (feedback ?? "").Trim();
        if (feedback.Length > 2000) return "The feedback can have at most 2000 characters.";

        bool first = !sub.IsGraded;
        await _db.GradeSubmissionAsync(submissionId, marks, feedback, Current.Id);
        int percent = marks * 100 / a.MaxMarks;
        string cheer = percent >= 80 ? " Excellent work!" : percent >= 50 ? " Good job." : " Read the feedback and keep going.";
        await NotifyAsync(sub.StudentId, percent >= 80 ? "badge" : "assignment",
            (first ? "Marked: " : "Marks updated: ") + a.Title + " · " + marks + "/" + a.MaxMarks,
            (feedback == "" ? "" : "\"" + (feedback.Length > 120 ? feedback[..120] + "…" : feedback) + "\"") + cheer, "/assignments/" + a.Id);
        return "";
    }

    // the open assignment that keeps Claude switched off for this student, if there is one
    public async Task<Assignment?> GetBlockingAssignmentAsync(int studentId)
    {
        List<Assignment> open = (await _db.GetAssignmentsAsync()).Where(a => a.BlockClaude && a.IsOpen && a.CreatedAt <= DateTime.UtcNow).ToList();
        if (open.Count == 0) return null;
        List<Submission> mine = await _db.GetSubmissionsOfStudentAsync(studentId);
        return open.Where(a => !mine.Any(s => s.AssignmentId == a.Id)).OrderBy(a => a.DueAt).FirstOrDefault();
    }

    private async Task RemindAssignmentsAsync()
    {
        if (!IsStudent) return;
        foreach (AssignmentRow r in await GetMyAssignmentsAsync())
        {
            Assignment a = r.Assignment;
            if (r.Mine != null || !a.IsOpen || a.DueAt > DateTime.UtcNow.AddHours(24)) continue;
            await NotifyOnceAsync(Current.Id, "assignment", "Due soon: " + a.Title,
                "Hand it in before " + When(a.DueAt) + ".", "/assignments/" + a.Id);
        }
    }

    public async Task<int> CountOpenAssignmentsAsync()
    {
        if (IsStudent) return (await GetMyAssignmentsAsync()).Count(r => r.State == "todo");
        if (Can("Assignments.Manage"))
            return (await _db.GetAssignmentsAsync()).Where(a => IsSuperAdmin || a.TeacherId == Current.Id).Sum(a => a.Submitted - a.Graded);
        return 0;
    }

    // ================= attendance of live classes =================
    public async Task<bool> CanSeeAttendanceAsync(int sessionId)
    {
        LiveSession? s = await _db.GetSessionAsync(sessionId);
        return s != null && (IsSuperAdmin || (IsTeacher && s.TeacherId == Current.Id));
    }

    public async Task<AttendanceReport?> GetAttendanceReportAsync(int sessionId)
    {
        LiveSession? s = await _db.GetSessionAsync(sessionId);
        if (s == null || !(IsSuperAdmin || (IsTeacher && s.TeacherId == Current.Id))) return null;

        List<ClassAttendance> visits = await _db.GetAttendanceAsync(sessionId);
        List<ClassBooking> booked = await _db.GetBookingsOfSessionAsync(sessionId);
        Dictionary<int, User> students = (await GetStudentsAsync()).ToDictionary(u => u.Id);
        HashSet<int> inRoom = SkillTree.Hubs.LiveRooms.UsersIn(sessionId);

        AttendanceReport report = new AttendanceReport { Session = s };
        IEnumerable<int> ids = booked.Select(b => b.UserId).Concat(visits.Select(v => v.UserId)).Distinct().Where(students.ContainsKey);
        foreach (int id in ids)
        {
            List<ClassAttendance> mine = visits.Where(v => v.UserId == id).ToList();
            report.Rows.Add(new AttendanceRow
            {
                StudentId = id, Name = students[id].Name,
                Booked = booked.Any(b => b.UserId == id),
                Joins = mine.Count,
                Minutes = Minutes(mine),
                FirstJoin = mine.Count == 0 ? null : mine.Min(v => v.JoinedAt),
                LastLeft = mine.Where(v => v.LeftAt != null).Select(v => v.LeftAt).OrderByDescending(d => d).FirstOrDefault(),
                InRoomNow = inRoom.Contains(id)
            });
        }
        report.TeacherMinutes = Minutes(visits.Where(v => v.UserId == s.TeacherId).ToList());
        report.Rows = report.Rows.OrderByDescending(r => r.Present).ThenByDescending(r => r.Minutes).ThenBy(r => r.Name).ToList();
        return report;
    }

    // time spent in the room; a visit that is still running counts until now
    private static int Minutes(List<ClassAttendance> visits) =>
        (int)Math.Round(visits.Sum(v => v.LeftAt != null ? v.Seconds : Math.Max(0, (DateTime.UtcNow - v.JoinedAt).TotalSeconds)) / 60.0);

    public async Task<string> BuildAttendanceCsvAsync(int sessionId)
    {
        AttendanceReport? report = await GetAttendanceReportAsync(sessionId);
        if (report == null) return "";
        System.Text.StringBuilder csv = new();
        csv.AppendLine("Class,Starts,Student,Booked,Present,Minutes,Times joined,First joined,Last left");
        foreach (AttendanceRow r in report.Rows)
        {
            csv.AppendLine(string.Join(",", new[]
            {
                Csv(report.Session.Title), report.Session.StartTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), Csv(r.Name),
                r.Booked ? "Yes" : "No", r.Present ? "Yes" : "No", r.Minutes.ToString(), r.Joins.ToString(),
                r.FirstJoin?.ToLocalTime().ToString("HH:mm") ?? "", r.LastLeft?.ToLocalTime().ToString("HH:mm") ?? ""
            }));
        }
        return csv.ToString();
    }

    // classes that already happened: students see the ones they booked; teachers their own; the admin all
    public async Task<List<PastClassRow>> GetPastClassesAsync(int days = 30)
    {
        List<LiveSession> past = (await _db.GetSessionsAsync())
            .Where(c => !c.IsCancelled && c.StartTime < DateTime.UtcNow.AddHours(-2) && c.StartTime > DateTime.UtcNow.AddDays(-days))
            .OrderByDescending(c => c.StartTime).ToList();
        if (IsStudent)
        {
            List<ClassBooking> bookings = await _db.GetBookingsAsync();
            List<ClassAttendance> mine = await _db.GetAttendanceOfUserAsync(Current.Id);
            return past.Where(c => bookings.Any(b => b.SessionId == c.Id && b.UserId == Current.Id && b.Status != "Cancelled"))
                       .Select(c => new PastClassRow
                       {
                           Session = c,
                           Attended = mine.Any(v => v.SessionId == c.Id),
                           Minutes = Minutes(mine.Where(v => v.SessionId == c.Id).ToList())
                       }).ToList();
        }
        if (IsSuperAdmin) return past.Select(c => new PastClassRow { Session = c }).ToList();
        if (IsTeacher) return past.Where(c => c.TeacherId == Current.Id).Select(c => new PastClassRow { Session = c }).ToList();
        return new List<PastClassRow>();
    }

    // ================= privacy =================
    public async Task<string> SetLeaderboardHiddenAsync(bool hidden)
    {
        if (IsViewing) return "You are viewing as another user.";
        await _db.SetLeaderboardHiddenAsync(Real.Id, hidden);
        await RefreshUserAsync();
        return "";
    }

    // a student can delete their own account and everything in it
    public async Task<string> DeleteMyAccountAsync(string password, bool confirmed)
    {
        if (IsViewing) return "You are viewing as another user.";
        if (Real.Role != "Student") return "Teacher and admin accounts are removed by the Super Admin.";
        if (!confirmed) return "Tick the box to confirm that you want to delete your account.";
        if (!await _db.CheckPasswordAsync(Real.Id, password)) return "Your password is not correct.";

        List<string> work = await _db.GetSubmissionFilesOfAsync(Real.Id);
        string avatar = await _db.DeleteUserAsync(Real.Id);
        _store.DeleteAvatar(avatar);
        foreach (string f in work) _store.DeleteSubmission(f);
        return "";
    }
}
