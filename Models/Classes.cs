using System.ComponentModel.DataAnnotations.Schema;

namespace SkillTree.Models;

public class ClassForm
{
    public int TopicId { get; set; }
    public string Title { get; set; } = "";
    public DateTime Start { get; set; } = DateTime.Today.AddDays(1).AddHours(10);
    public int Capacity { get; set; } = 30;
}

public class StudentStats
{
    public int Xp { get; set; }
    public int Level { get; set; }
    public int Streak { get; set; }
    public int Completed { get; set; }
}

public class LeaderRow
{
    public int UserId { get; set; }
    public string Avatar { get; set; } = "";
    public int Level { get; set; }
    public string Name { get; set; } = "";
    public int Xp { get; set; }
    public int Completed { get; set; }
}

public class ReadingRow
{
    public string StudentName { get; set; } = "";
    public int PagesRead { get; set; }
    public int PageCount { get; set; }
    public DateTime? ReadAt { get; set; }
    public string QuizText { get; set; } = "";           // "Passed 80%", "Failed 40%", "Locked", "Not taken yet"
    public string QuizClass { get; set; } = "";          // pass, fail, locked, wait
    public bool Completed { get; set; }
    public int ItemsRead { get; set; }
    public int ItemsTotal { get; set; }
    public int Attempts { get; set; }
    public int Cancelled { get; set; }
}

public record BadgeInfo(string Name, string Text, bool Earned, string Icon);
