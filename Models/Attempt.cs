namespace SkillTree.Models;

public class Attempt
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int TopicId { get; set; }
    public int Score { get; set; }
    public int Total { get; set; }
    public bool Passed { get; set; }
    public DateTime At { get; set; }
    public string Note { get; set; } = "";          // "Cancelled: left the quiz tab", "Time is up", ...

    public bool Cancelled => Note != "";
}
