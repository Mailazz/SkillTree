namespace SkillTree.Models;

// One quiz try. The server picks the questions and keeps them here, so answers for other questions are ignored.
public class QuizSession
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int TopicId { get; set; }
    public string QuestionIds { get; set; } = "";    // "12,40,7,33,21"
    public DateTime StartedAt { get; set; }
    public DateTime EndsAt { get; set; }
    public string Status { get; set; } = "Active";   // Active, Submitted, Cancelled, Expired
    public string Reason { get; set; } = "";

    public List<int> Ids => QuestionIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
}
