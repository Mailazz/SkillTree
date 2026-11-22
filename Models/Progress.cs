namespace SkillTree.Models;

/// <summary>What one student has done in one topic.</summary>
public class Progress
{
    public int UserId { get; set; }
    public int TopicId { get; set; }
    public DateTime? StartedAt { get; set; }
    public int FurthestPage { get; set; }
    public bool PdfRead { get; set; }
    public DateTime? PdfReadAt { get; set; }
    public bool QuizPassed { get; set; }

    public bool IsStarted => StartedAt != null;

    // A topic is completed only when the material is marked as read AND the quiz is passed.
    public bool IsCompleted => PdfRead && QuizPassed;
}

public class Attempt
{
    public int UserId { get; set; }
    public int TopicId { get; set; }
    public int Score { get; set; }
    public int Total { get; set; }
    public bool Passed { get; set; }
    public DateTime At { get; set; }
}

// ---------------------------------------------------------------------------
// Small result classes used by the pages
// ---------------------------------------------------------------------------
