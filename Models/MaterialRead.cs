namespace SkillTree.Models;

// One row per student and teacher material (PDF file or class note): opened, then ticked as read.
public class MaterialRead
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int TopicId { get; set; }
    public string Kind { get; set; } = "file";       // "file" or "note"
    public int ItemId { get; set; }
    public DateTime? OpenedAt { get; set; }
    public DateTime? ConfirmedAt { get; set; }
}

public class ReadingItem
{
    public string Kind { get; set; } = "file";
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public bool Opened { get; set; }
    public bool Confirmed { get; set; }
}

public class ReadingSummary
{
    public int LessonPages { get; set; }
    public bool LessonRead { get; set; }
    public List<ReadingItem> Items { get; set; } = new();

    public int Required => (LessonPages > 0 ? 1 : 0) + Items.Count;
    public int Done => (LessonPages > 0 && LessonRead ? 1 : 0) + Items.Count(i => i.Confirmed);
    public bool AllDone => Done == Required;
}
