namespace SkillTree.Models;

public class PageRow
{
    public int Id { get; set; }
    public int TopicId { get; set; }
    public int PageNo { get; set; }
    public string Heading { get; set; } = "";
    public string Body { get; set; } = "";
}
