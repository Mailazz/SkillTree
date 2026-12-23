namespace SkillTree.Models;

public class Progress
{
    public int UserId { get; set; }
    public int TopicId { get; set; }
    public DateTime? StartedAt { get; set; }
    public int FurthestPage { get; set; }
    public bool PdfRead { get; set; }               // the built-in lesson pages were read to the end and marked as read
    public DateTime? PdfReadAt { get; set; }
    public bool QuizPassed { get; set; }
    public DateTime? CompletedAt { get; set; }

    public bool IsStarted => StartedAt != null;

    // the quiz only opens after all required reading, so a passed quiz means the topic is complete
    public bool IsCompleted => QuizPassed;
}
