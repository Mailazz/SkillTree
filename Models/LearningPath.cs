using System.ComponentModel.DataAnnotations.Schema;

namespace SkillTree.Models;

public class LearningPath
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
}
