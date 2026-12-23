using System.ComponentModel.DataAnnotations.Schema;

namespace SkillTree.Models;

// A task a teacher gives to every student, with a due date and marks.
public class Assignment
{
    public int Id { get; set; }
    public int TopicId { get; set; }
    public int TeacherId { get; set; }
    public string Title { get; set; } = "";
    public string Instructions { get; set; } = "";
    public DateTime DueAt { get; set; }
    public int MaxMarks { get; set; } = 10;
    public bool BlockClaude { get; set; } = true;      // Claude is switched off for a student until they submit
    public bool AllowLate { get; set; } = true;        // late work is accepted (and marked as late)
    public string FileName { get; set; } = "";         // optional PDF from the teacher
    public string StoredName { get; set; } = "";
    public DateTime CreatedAt { get; set; }

    [NotMapped] public string TopicTitle { get; set; } = "";
    [NotMapped] public string TeacherName { get; set; } = "";
    [NotMapped] public int Submitted { get; set; }
    [NotMapped] public int Graded { get; set; }

    public bool IsOpen => DateTime.UtcNow <= DueAt;
    public bool HasFile => StoredName != "";
}

// One student's answer to an assignment. A student has at most one submission per assignment.
public class Submission
{
    public int Id { get; set; }
    public int AssignmentId { get; set; }
    public int StudentId { get; set; }
    public string Text { get; set; } = "";
    public string FileName { get; set; } = "";
    public string StoredName { get; set; } = "";
    public DateTime SubmittedAt { get; set; }
    public bool IsLate { get; set; }
    public int? Marks { get; set; }
    public string Feedback { get; set; } = "";
    public DateTime? GradedAt { get; set; }
    public int? GradedBy { get; set; }

    [NotMapped] public string StudentName { get; set; } = "";
    public bool IsGraded => Marks != null;
    public bool HasFile => StoredName != "";
}

public class AssignmentForm
{
    public int TopicId { get; set; }
    public string Title { get; set; } = "";
    public string Instructions { get; set; } = "";
    public DateTime Due { get; set; } = DateTime.Today.AddDays(7).AddHours(23).AddMinutes(59);
    public int MaxMarks { get; set; } = 10;
    public bool BlockClaude { get; set; } = true;
    public bool AllowLate { get; set; } = true;
}

// an assignment as one student sees it
public class AssignmentRow
{
    public Assignment Assignment { get; set; } = new();
    public Submission? Mine { get; set; }

    // todo, submitted, graded, missed
    public string State =>
        Mine?.IsGraded == true ? "graded" :
        Mine != null ? "submitted" :
        Assignment.IsOpen || Assignment.AllowLate ? "todo" : "missed";
}

// a row of the teacher's marking table: every student, with or without a submission
public class SubmissionRow
{
    public int StudentId { get; set; }
    public string StudentName { get; set; } = "";
    public Submission? Submission { get; set; }
}
