namespace SkillTree.Models;

// Small classes the pages use to show results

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