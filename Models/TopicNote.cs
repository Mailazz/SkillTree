namespace SkillTree.Models;

public class TopicNote
{
    public int Id { get; set; }
    public int TopicId { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public int UploadedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}
