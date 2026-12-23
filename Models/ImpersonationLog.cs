namespace SkillTree.Models;

public class ImpersonationLog
{
    public int Id { get; set; }
    public int AdminId { get; set; }
    public int TeacherId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
}
