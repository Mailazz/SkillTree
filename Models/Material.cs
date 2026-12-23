using System.ComponentModel.DataAnnotations.Schema;

namespace SkillTree.Models;

public class Material
{
    public int Id { get; set; }
    public int TopicId { get; set; }
    public string Title { get; set; } = "";
    public string Kind { get; set; } = "PDF";            // "PDF", "Video" or "Book"
    public string Detail { get; set; } = "";
    public bool Required { get; set; }
}
