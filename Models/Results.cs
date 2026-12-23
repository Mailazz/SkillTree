namespace SkillTree.Models;


public class Missing
{
    public Topic Topic { get; set; } = new();
    public int Percent { get; set; }
}

public class QuizResult
{
    public string Error { get; set; } = "";           // empty = everything fine
    public int Score { get; set; }
    public int Total { get; set; }
    public bool Passed { get; set; }
    public List<ReviewRow> Review { get; set; } = new();
}

public record ReviewRow(string Question, bool Correct);

public class StudentReportRow
{
    public int StudentId { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public int Completed { get; set; }
    public int TotalTopics { get; set; }
    public int Overall { get; set; }
    public int Xp { get; set; }
    public int Level { get; set; }
    public int Streak { get; set; }
    public int Attempts { get; set; }
    public int Passed { get; set; }
    public int Cancelled { get; set; }
    public DateTime? LastActive { get; set; }
    public string Stuck { get; set; } = "";
    public int AssignmentsGiven { get; set; }
    public int AssignmentsDone { get; set; }
    public int? MarksPercent { get; set; }          // average of graded work, empty when nothing is graded yet
    public int ClassesBooked { get; set; }
    public int ClassesAttended { get; set; }
}

public class TopicStat
{
    public Topic Topic { get; set; } = new();
    public int Completed { get; set; }
    public int Read { get; set; }
    public int Students { get; set; }
}

public class StuckRow
{
    public int TopicId { get; set; }
    public string StudentName { get; set; } = "";
    public string TopicTitle { get; set; } = "";
    public string Reason { get; set; } = "";
}
