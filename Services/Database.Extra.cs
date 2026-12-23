using Microsoft.EntityFrameworkCore;
using SkillTree.Data;
using SkillTree.Models;

namespace SkillTree.Services;

// Assignments, class attendance and privacy helpers.
public partial class Database
{
    // ---------------- assignments ----------------
    public async Task<List<Assignment>> GetAssignmentsAsync(int onlyId = 0)
    {
        await using AppDbContext db = Open();
        return await (
            from a in db.Assignments
            where onlyId == 0 || a.Id == onlyId
            join t in db.Topics on a.TopicId equals t.Id
            join u in db.Users on a.TeacherId equals u.Id
            orderby a.DueAt descending
            select new Assignment
            {
                Id = a.Id, TopicId = a.TopicId, TeacherId = a.TeacherId, Title = a.Title, Instructions = a.Instructions,
                DueAt = a.DueAt, MaxMarks = a.MaxMarks, BlockClaude = a.BlockClaude, AllowLate = a.AllowLate,
                FileName = a.FileName, StoredName = a.StoredName, CreatedAt = a.CreatedAt,
                TopicTitle = t.Title, TeacherName = u.Name,
                Submitted = db.Submissions.Count(s => s.AssignmentId == a.Id),
                Graded = db.Submissions.Count(s => s.AssignmentId == a.Id && s.Marks != null)
            }).ToListAsync();
    }

    public async Task<Assignment?> GetAssignmentAsync(int id) => (await GetAssignmentsAsync(id)).FirstOrDefault();

    public async Task<int> AddAssignmentAsync(Assignment a)
    {
        await using AppDbContext db = Open();
        Assignment row = new Assignment
        {
            TopicId = a.TopicId, TeacherId = a.TeacherId, Title = a.Title, Instructions = a.Instructions, DueAt = a.DueAt,
            MaxMarks = a.MaxMarks, BlockClaude = a.BlockClaude, AllowLate = a.AllowLate,
            FileName = a.FileName, StoredName = a.StoredName, CreatedAt = a.CreatedAt == default ? DateTime.UtcNow : a.CreatedAt
        };
        db.Assignments.Add(row);
        await db.SaveChangesAsync();
        return row.Id;
    }

    // returns the old attachment file name when the PDF was replaced, so the caller can delete it
    public async Task<string> UpdateAssignmentAsync(Assignment a, bool replaceFile)
    {
        await using AppDbContext db = Open();
        Assignment? row = await db.Assignments.FirstOrDefaultAsync(x => x.Id == a.Id);
        if (row == null) return "";
        string old = "";
        row.TopicId = a.TopicId;
        row.Title = a.Title;
        row.Instructions = a.Instructions;
        row.DueAt = a.DueAt;
        row.MaxMarks = a.MaxMarks;
        row.BlockClaude = a.BlockClaude;
        row.AllowLate = a.AllowLate;
        if (replaceFile)
        {
            old = row.StoredName;
            row.FileName = a.FileName;
            row.StoredName = a.StoredName;
        }
        await db.SaveChangesAsync();
        return old;
    }

    // returns every stored file of the assignment (its PDF and the students' files) so they can be removed from disk
    public async Task<List<string>> DeleteAssignmentAsync(int id)
    {
        await using AppDbContext db = Open();
        Assignment? row = await db.Assignments.FirstOrDefaultAsync(x => x.Id == id);
        if (row == null) return new List<string>();
        List<string> files = await db.Submissions.Where(s => s.AssignmentId == id && s.StoredName != "").Select(s => s.StoredName).ToListAsync();
        if (row.StoredName != "") files.Add(row.StoredName);
        db.Assignments.Remove(row);
        await db.SaveChangesAsync();
        return files;
    }

    // ---------------- submissions ----------------
    public async Task<List<Submission>> GetSubmissionsAsync(int assignmentId)
    {
        await using AppDbContext db = Open();
        return await (
            from s in db.Submissions
            where s.AssignmentId == assignmentId
            join u in db.Users on s.StudentId equals u.Id
            orderby s.SubmittedAt
            select new Submission
            {
                Id = s.Id, AssignmentId = s.AssignmentId, StudentId = s.StudentId, Text = s.Text, FileName = s.FileName,
                StoredName = s.StoredName, SubmittedAt = s.SubmittedAt, IsLate = s.IsLate, Marks = s.Marks, Feedback = s.Feedback,
                GradedAt = s.GradedAt, GradedBy = s.GradedBy, StudentName = u.Name
            }).ToListAsync();
    }

    public async Task<List<Submission>> GetAllSubmissionsAsync()
    {
        await using AppDbContext db = Open();
        return await db.Submissions.AsNoTracking().ToListAsync();
    }

    public async Task<List<Submission>> GetSubmissionsOfStudentAsync(int studentId)
    {
        await using AppDbContext db = Open();
        return await db.Submissions.AsNoTracking().Where(s => s.StudentId == studentId).ToListAsync();
    }

    public async Task<Submission?> GetSubmissionAsync(int id)
    {
        await using AppDbContext db = Open();
        return await db.Submissions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
    }

    public async Task<Submission?> GetSubmissionOfAsync(int assignmentId, int studentId)
    {
        await using AppDbContext db = Open();
        return await db.Submissions.AsNoTracking().FirstOrDefaultAsync(s => s.AssignmentId == assignmentId && s.StudentId == studentId);
    }

    // creates or replaces the student's submission; returns the old file name when a new file replaced it
    public async Task<string> SaveSubmissionAsync(Submission sub, bool replaceFile)
    {
        await using AppDbContext db = Open();
        Submission? row = await db.Submissions.FirstOrDefaultAsync(s => s.AssignmentId == sub.AssignmentId && s.StudentId == sub.StudentId);
        string old = "";
        if (row == null)
        {
            db.Submissions.Add(new Submission
            {
                AssignmentId = sub.AssignmentId, StudentId = sub.StudentId, Text = sub.Text, FileName = sub.FileName,
                StoredName = sub.StoredName, SubmittedAt = sub.SubmittedAt, IsLate = sub.IsLate,
                Marks = sub.Marks, Feedback = sub.Feedback, GradedAt = sub.GradedAt, GradedBy = sub.GradedBy
            });
        }
        else
        {
            row.Text = sub.Text;
            row.SubmittedAt = sub.SubmittedAt;
            row.IsLate = sub.IsLate;
            if (replaceFile)
            {
                old = row.StoredName;
                row.FileName = sub.FileName;
                row.StoredName = sub.StoredName;
            }
        }
        await db.SaveChangesAsync();
        return old;
    }

    public async Task GradeSubmissionAsync(int id, int marks, string feedback, int teacherId)
    {
        await using AppDbContext db = Open();
        Submission? row = await db.Submissions.FirstOrDefaultAsync(s => s.Id == id);
        if (row == null) return;
        row.Marks = marks;
        row.Feedback = feedback;
        row.GradedAt = DateTime.UtcNow;
        row.GradedBy = teacherId;
        await db.SaveChangesAsync();
    }

    // returns the stored file so the caller can delete it from disk
    public async Task<string> DeleteSubmissionAsync(int id)
    {
        await using AppDbContext db = Open();
        Submission? row = await db.Submissions.FirstOrDefaultAsync(s => s.Id == id);
        if (row == null) return "";
        string file = row.StoredName;
        db.Submissions.Remove(row);
        await db.SaveChangesAsync();
        return file;
    }

    // ---------------- class attendance ----------------
    public async Task<int> StartAttendanceAsync(int sessionId, int userId)
    {
        await using AppDbContext db = Open();
        ClassAttendance row = new ClassAttendance { SessionId = sessionId, UserId = userId, JoinedAt = DateTime.UtcNow };
        db.Attendances.Add(row);
        await db.SaveChangesAsync();
        return row.Id;
    }

    public async Task EndAttendanceAsync(int id)
    {
        await using AppDbContext db = Open();
        ClassAttendance? row = await db.Attendances.FirstOrDefaultAsync(a => a.Id == id);
        if (row == null || row.LeftAt != null) return;
        row.LeftAt = DateTime.UtcNow;
        row.Seconds = (int)Math.Max(0, (row.LeftAt.Value - row.JoinedAt).TotalSeconds);
        await db.SaveChangesAsync();
    }

    // visits that were never closed (the app stopped while the class was running) get closed at start-up
    public async Task CloseOpenAttendanceAsync()
    {
        await using AppDbContext db = Open();
        List<ClassAttendance> open = await db.Attendances.Where(a => a.LeftAt == null).ToListAsync();
        foreach (ClassAttendance a in open)
        {
            a.LeftAt = a.JoinedAt;
            a.Seconds = 0;
        }
        if (open.Count > 0) await db.SaveChangesAsync();
    }

    public async Task<List<ClassAttendance>> GetAttendanceAsync(int sessionId)
    {
        await using AppDbContext db = Open();
        return await db.Attendances.AsNoTracking().Where(a => a.SessionId == sessionId).OrderBy(a => a.JoinedAt).ToListAsync();
    }

    public async Task<List<ClassAttendance>> GetAttendanceOfUserAsync(int userId)
    {
        await using AppDbContext db = Open();
        return await db.Attendances.AsNoTracking().Where(a => a.UserId == userId).ToListAsync();
    }

    public async Task<List<ClassAttendance>> GetAllAttendanceAsync()
    {
        await using AppDbContext db = Open();
        return await db.Attendances.AsNoTracking().ToListAsync();
    }

    public async Task<List<ClassBooking>> GetBookingsOfSessionAsync(int sessionId)
    {
        await using AppDbContext db = Open();
        return await db.ClassBookings.AsNoTracking().Where(b => b.SessionId == sessionId && b.Status != "Cancelled").ToListAsync();
    }

    // ---------------- privacy and sign-in checks ----------------
    // A short fingerprint of the password hash. It goes into the login cookie, so changing the password
    // logs the account out on every other device.
    public static string StampOf(string passwordHash) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("st-stamp:" + passwordHash)))[..16];

    public async Task<(string Role, string Email, string Stamp)?> GetAuthCheckAsync(int id)
    {
        await using AppDbContext db = Open();
        var row = await db.Users.Where(u => u.Id == id).Select(u => new { u.Role, u.Email, u.Password }).FirstOrDefaultAsync();
        if (row == null) return null;
        return (row.Role, row.Email, StampOf(row.Password));
    }

    public async Task<bool> CheckPasswordAsync(int id, string password)
    {
        await using AppDbContext db = Open();
        User? user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
        return user != null && Verify(user.Password, password);
    }

    public async Task SetLeaderboardHiddenAsync(int id, bool hidden)
    {
        await using AppDbContext db = Open();
        User? user = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return;
        user.HideFromLeaderboard = hidden;
        await db.SaveChangesAsync();
    }

    // stored files a student owns (assignment uploads), removed from disk when the account is deleted
    public async Task<List<string>> GetSubmissionFilesOfAsync(int userId)
    {
        await using AppDbContext db = Open();
        return await db.Submissions.Where(s => s.StudentId == userId && s.StoredName != "").Select(s => s.StoredName).ToListAsync();
    }
}
