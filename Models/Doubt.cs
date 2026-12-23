namespace SkillTree.Models;

// A question ("doubt") a student asks the teachers about a topic.
public class Doubt
{
    public int Id { get; set; }
    public int TopicId { get; set; }
    public int StudentId { get; set; }
    public string Text { get; set; } = "";
    public string Answer { get; set; } = "";
    public int? AnsweredBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? AnsweredAt { get; set; }

    public bool IsAnswered => AnsweredAt != null;
}

public class DoubtRow
{
    public Doubt Doubt { get; set; } = new();
    public string StudentName { get; set; } = "";
    public string TopicTitle { get; set; } = "";
    public string TeacherName { get; set; } = "";
}
