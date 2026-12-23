using System.ComponentModel.DataAnnotations.Schema;

namespace SkillTree.Models;

public class LiveSession
{
    public int Id { get; set; }
    public int TopicId { get; set; }
    public int TeacherId { get; set; }
    public string Title { get; set; } = "";
    public DateTime StartTime { get; set; }
    public int Capacity { get; set; } = 30;
    public bool IsCancelled { get; set; }

    [NotMapped]
    public string TopicTitle { get; set; } = "";
    [NotMapped]
    public string TeacherName { get; set; } = "";
    [NotMapped]
    public int Taken { get; set; }
    [NotMapped]
    public string MyStatus { get; set; } = "";
    public bool IsFull => Taken >= Capacity;
}
