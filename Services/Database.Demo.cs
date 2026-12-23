using Microsoft.EntityFrameworkCore;
using SkillTree.Data;
using SkillTree.Models;

namespace SkillTree.Services;

// Demo students with real-looking progress, a past and an upcoming live class (with attendance),
// two assignments (with submissions and marks) and student questions. It runs once, on the first start
// after this feature was added. Turn it off with "SeedDemoData": false in appsettings.json.
public partial class Database
{
    public const string DemoStudentPassword = "Student@123";
    public const string DemoTeacherPassword = "Teacher@123";
    private const string DemoMarker = "ayesha.khan@skilltree.demo";

    private sealed record DemoStudent(string Name, string Email, string City, string Bio, int Completed, int DaysAgo, bool Hide);

    private static readonly DemoStudent[] DemoStudents =
    {
        new("Ayesha Khan", "ayesha.khan@skilltree.demo", "Islamabad", "Future full-stack developer. Loves clean C#.", 7, 0, false),
        new("Bilal Ahmed", "bilal.ahmed@skilltree.demo", "Rawalpindi", "Into games and Blazor.", 5, 1, false),
        new("Fatima Noor", "fatima.noor@skilltree.demo", "Lahore", "", 4, 1, false),
        new("Hamza Ali", "hamza.ali@skilltree.demo", "Islamabad", "", 2, 2, false),
        new("Zainab Raza", "zainab.raza@skilltree.demo", "Karachi", "", 1, 3, false),
        new("Usman Tariq", "usman.tariq@skilltree.demo", "Peshawar", "Just started.", 0, 0, true)
    };

    private async Task SeedDemoAsync()
    {
        await using AppDbContext db = Open();
        if (await db.Users.AnyAsync(u => u.Email == DemoMarker)) return;

        List<Topic> topics = await db.Topics.AsNoTracking().OrderBy(t => t.Id).ToListAsync();
        if (topics.Count < 4) return;
        List<Prerequisite> needs = await db.Prerequisites.AsNoTracking().ToListAsync();
        Dictionary<int, int> pages = await db.Pages.GroupBy(p => p.TopicId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);

        DateTime now = DateTime.UtcNow;
        DateTime today = now.Date;
        Random rnd = new Random(382);
        DateTime Past(DateTime d) => d > now.AddMinutes(-20) ? now.AddMinutes(-rnd.Next(30, 180)) : d;     // never in the future

        // ---------- teacher: the first real teacher, or a demo one ----------
        User? teacher = await db.Users.Where(u => u.Role == "Teacher").OrderBy(u => u.Id).FirstOrDefaultAsync();
        int nextId = (await db.Users.MaxAsync(u => (int?)u.Id) ?? 0) + 1;
        if (teacher == null)
        {
            teacher = new User
            {
                Id = nextId++, Name = "Sana Iqbal", Email = "sana.iqbal@skilltree.demo", Role = "Teacher",
                Password = Hash(DemoTeacherPassword), City = "Islamabad", JoinedAt = now.AddDays(-40)
            };
            db.Users.Add(teacher);
        }

        // ---------- students with progress and quiz attempts ----------
        Dictionary<string, int> ids = new();
        foreach (DemoStudent d in DemoStudents)
        {
            int id = nextId++;
            ids[d.Email] = id;
            db.Users.Add(new User
            {
                Id = id, Name = d.Name, Email = d.Email, Role = "Student", Password = Hash(DemoStudentPassword),
                City = d.City, Bio = d.Bio, JoinedAt = now.AddDays(-30 + rnd.Next(0, 5)), HideFromLeaderboard = d.Hide
            });

            // complete topics in order, only when their prerequisites are complete
            HashSet<int> done = new();
            List<Topic> order = new();
            while (order.Count < d.Completed)
            {
                Topic? ready = topics.FirstOrDefault(t => !done.Contains(t.Id) && needs.Where(n => n.TopicId == t.Id).All(n => done.Contains(n.NeedsId)));
                if (ready == null) break;
                order.Add(ready);
                done.Add(ready.Id);
            }

            for (int i = 0; i < order.Count; i++)
            {
                Topic t = order[i];
                int pageCount = pages.GetValueOrDefault(t.Id, 1);
                DateTime finished = Past(today.AddDays(-(d.DaysAgo + 2 * (order.Count - 1 - i))).AddHours(9 + rnd.Next(0, 9)).AddMinutes(rnd.Next(0, 60)));
                DateTime started = finished.AddDays(-1).AddHours(-rnd.Next(0, 5));
                db.Progresses.Add(new Progress
                {
                    UserId = id, TopicId = t.Id, StartedAt = started, FurthestPage = pageCount,
                    PdfRead = true, PdfReadAt = finished.AddMinutes(-40), QuizPassed = true, CompletedAt = finished
                });
                if (rnd.Next(0, 3) == 0)
                    db.Attempts.Add(new Attempt { UserId = id, TopicId = t.Id, Score = 2, Total = 5, Passed = false, At = finished.AddMinutes(-25) });
                db.Attempts.Add(new Attempt { UserId = id, TopicId = t.Id, Score = rnd.Next(4, 6), Total = 5, Passed = true, At = finished });
            }

            // the topic they are working on now
            Topic? current = topics.FirstOrDefault(t => !done.Contains(t.Id) && needs.Where(n => n.TopicId == t.Id).All(n => done.Contains(n.NeedsId)));
            if (current != null)
            {
                DateTime opened = Past(today.AddDays(-d.DaysAgo).AddHours(8 + rnd.Next(0, 4)));
                bool stuck = d.Email.StartsWith("hamza");
                db.Progresses.Add(new Progress
                {
                    UserId = id, TopicId = current.Id, StartedAt = stuck ? opened.AddDays(-6) : opened,
                    FurthestPage = stuck ? pages.GetValueOrDefault(current.Id, 1) : 1,
                    PdfRead = stuck, PdfReadAt = stuck ? opened.AddDays(-5) : null
                });
                if (stuck)
                {
                    // three failed quizzes: shows up as "stuck" on the teacher dashboard
                    for (int k = 0; k < 3; k++)
                        db.Attempts.Add(new Attempt { UserId = id, TopicId = current.Id, Score = k == 2 ? 2 : 1, Total = 5, Passed = false, At = opened.AddDays(-4 + 2 * k) });
                }
                if (d.Email.StartsWith("fatima"))
                    db.Attempts.Add(new Attempt { UserId = id, TopicId = current.Id, Score = 0, Total = 5, Passed = false, At = opened.AddHours(1), Note = "Cancelled: opened another tab during the quiz" });
            }
        }
        await db.SaveChangesAsync();

        int ayesha = ids["ayesha.khan@skilltree.demo"], bilal = ids["bilal.ahmed@skilltree.demo"], fatima = ids["fatima.noor@skilltree.demo"],
            hamza = ids["hamza.ali@skilltree.demo"], zainab = ids["zainab.raza@skilltree.demo"];

        // ---------- student questions ----------
        db.Doubts.Add(new Doubt { TopicId = topics[2].Id, StudentId = hamza, CreatedAt = now.AddDays(-1).AddHours(-3),
            Text = "When should I use [Parameter] and when EventCallback? My child component does not update the parent." });
        db.Doubts.Add(new Doubt { TopicId = topics[1].Id, StudentId = zainab, CreatedAt = now.AddHours(-20),
            Text = "Why does my Bootstrap grid break into one column on the laptop screen? I used col-sm-6." });
        db.Doubts.Add(new Doubt { TopicId = topics[0].Id, StudentId = bilal, CreatedAt = now.AddDays(-6),
            Text = "What is the difference between an abstract class and an interface?",
            Answer = "An abstract class can hold code and fields and a class can inherit only one. An interface is only a contract, and a class can implement many. Use an interface for a capability (like IComparable) and an abstract class for a shared base.",
            AnsweredBy = teacher.Id, AnsweredAt = now.AddDays(-5) });

        // ---------- a past class with attendance, and one tomorrow ----------
        LiveSession past = new LiveSession { TopicId = topics[0].Id, TeacherId = teacher.Id, Title = "Revision: classes and objects", StartTime = today.AddDays(-2).AddHours(10), Capacity = 30 };
        LiveSession next = new LiveSession { TopicId = topics[Math.Min(3, topics.Count - 1)].Id, TeacherId = teacher.Id, Title = "Live Q&A: forms and validation", StartTime = today.AddDays(1).AddHours(11), Capacity = 30 };
        db.LiveSessions.Add(past);
        db.LiveSessions.Add(next);
        await db.SaveChangesAsync();

        foreach (int s in new[] { ayesha, bilal, fatima, hamza })
            db.ClassBookings.Add(new ClassBooking { SessionId = past.Id, UserId = s, Status = "Attended", BookedAt = past.StartTime.AddDays(-2) });
        db.ClassBookings.Add(new ClassBooking { SessionId = past.Id, UserId = zainab, Status = "Booked", BookedAt = past.StartTime.AddDays(-1) });
        foreach (int s in new[] { ayesha, bilal, fatima })
            db.ClassBookings.Add(new ClassBooking { SessionId = next.Id, UserId = s, Status = "Booked", BookedAt = now.AddHours(-5) });

        void Visit(int user, int fromMin, int toMin) => db.Attendances.Add(new ClassAttendance
        {
            SessionId = past.Id, UserId = user, JoinedAt = past.StartTime.AddMinutes(fromMin),
            LeftAt = past.StartTime.AddMinutes(toMin), Seconds = (toMin - fromMin) * 60
        });
        Visit(teacher.Id, -3, 55);
        Visit(ayesha, -1, 55);
        Visit(bilal, 2, 22);
        Visit(bilal, 26, 54);
        Visit(fatima, 15, 50);
        Visit(hamza, 0, 55);

        // ---------- assignments ----------
        Assignment a1 = new Assignment
        {
            TopicId = topics[0].Id, TeacherId = teacher.Id, Title = "Design a BankAccount class",
            Instructions = "Write a BankAccount class in C#.\n\n1. A private balance field with a read-only Balance property.\n2. Deposit(amount) and Withdraw(amount) methods that refuse zero, negative amounts and overdrafts.\n3. A SavingsAccount class that inherits from BankAccount and adds monthly interest.\n\nPaste your code or attach a .cs or .zip file.",
            DueAt = today.AddDays(-3).AddHours(18).AddMinutes(59), MaxMarks = 10, BlockClaude = true, AllowLate = true, CreatedAt = today.AddDays(-10).AddHours(6)
        };
        Assignment a2 = new Assignment
        {
            TopicId = topics[2].Id, TeacherId = teacher.Id, Title = "Counter component with a Step parameter",
            Instructions = "Build a Blazor Counter component that receives a Step value from its parent with [Parameter] and tells the parent about every change with an EventCallback<int>. Show it twice on one page with different steps.",
            DueAt = today.AddDays(5).AddHours(18).AddMinutes(59), MaxMarks = 20, BlockClaude = false, AllowLate = false, CreatedAt = today.AddDays(-1).AddHours(5)
        };
        db.Assignments.Add(a1);
        db.Assignments.Add(a2);
        await db.SaveChangesAsync();

        const string code = "public class BankAccount\n{\n    private decimal balance;\n    public decimal Balance => balance;\n\n    public void Deposit(decimal amount)\n    {\n        if (amount <= 0) throw new ArgumentException(\"Amount must be positive\");\n        balance += amount;\n    }\n\n    public void Withdraw(decimal amount)\n    {\n        if (amount <= 0 || amount > balance) throw new InvalidOperationException(\"Not allowed\");\n        balance -= amount;\n    }\n}";
        db.Submissions.Add(new Submission { AssignmentId = a1.Id, StudentId = ayesha, Text = code + "\n\npublic class SavingsAccount : BankAccount { public void AddInterest(decimal rate) => Deposit(Balance * rate / 12); }",
            SubmittedAt = a1.DueAt.AddDays(-2), Marks = 9, Feedback = "Very clean. Use a named constant for the 12 months and it is perfect.", GradedAt = a1.DueAt.AddDays(1), GradedBy = teacher.Id });
        db.Submissions.Add(new Submission { AssignmentId = a1.Id, StudentId = bilal, Text = code,
            SubmittedAt = a1.DueAt.AddHours(-5), Marks = 7, Feedback = "Good encapsulation. The SavingsAccount class is missing.", GradedAt = a1.DueAt.AddDays(1), GradedBy = teacher.Id });
        db.Submissions.Add(new Submission { AssignmentId = a1.Id, StudentId = fatima, Text = "I made the class but Withdraw does not check the balance yet.\n\n" + code.Replace(" || amount > balance", ""),
            SubmittedAt = a1.DueAt.AddHours(20), IsLate = true, Marks = 6, Feedback = "Late, and overdrafts are still possible. Add the balance check.", GradedAt = a1.DueAt.AddDays(1).AddHours(2), GradedBy = teacher.Id });
        db.Submissions.Add(new Submission { AssignmentId = a1.Id, StudentId = hamza, Text = code, SubmittedAt = a1.DueAt.AddHours(-1) });
        db.Submissions.Add(new Submission { AssignmentId = a2.Id, StudentId = ayesha,
            Text = "<p>Count: @Count</p>\n<button @onclick=\"Add\">+@Step</button>\n\n@code {\n    [Parameter] public int Step { get; set; } = 1;\n    [Parameter] public EventCallback<int> Changed { get; set; }\n    int Count;\n    async Task Add() { Count += Step; await Changed.InvokeAsync(Count); }\n}",
            SubmittedAt = now.AddHours(-6) });

        await db.SaveChangesAsync();
    }
}
