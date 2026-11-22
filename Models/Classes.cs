namespace SkillTree.Models;

// The course (a path is a group of topics)
public class LearningPath
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
}

// A learning material of a topic: the PDF (must be read) or an optional video / book
public class Material
{
    public int Id { get; set; }
    public int TopicId { get; set; }
    public string Title { get; set; } = "";
    public string Kind { get; set; } = "PDF";            // "PDF", "Video" or "Book"
    public string Detail { get; set; } = "";
    public bool Required { get; set; }
}

// An online class: one teacher, at most 30 students
public class LiveSession
{
    public int Id { get; set; }
    public int TopicId { get; set; }
    public int TeacherId { get; set; }
    public string Title { get; set; } = "";
    public DateTime StartTime { get; set; }
    public int Capacity { get; set; } = 30;

    // filled when the sessions are read
    public string TopicTitle { get; set; } = "";
    public string TeacherName { get; set; } = "";
    public int Taken { get; set; }                       // seats taken
    public string MyStatus { get; set; } = "";           // "", "Booked" or "Attended"

    public bool IsFull => Taken >= Capacity;
}

public class ClassBooking
{
    public int SessionId { get; set; }
    public int UserId { get; set; }
    public string Status { get; set; } = "Booked";       // "Booked", "Attended" or "Cancelled"
}

// The form of a new online class
public class ClassForm
{
    public int TopicId { get; set; }
    public string Title { get; set; } = "";
    public DateTime Start { get; set; } = DateTime.Today.AddDays(1).AddHours(10);
    public int Capacity { get; set; } = 30;
}

// Numbers shown in the top bar of the student pages
public class StudentStats
{
    public int Xp { get; set; }
    public int Level { get; set; }
    public int Streak { get; set; }
    public int Completed { get; set; }
}

public class LeaderRow
{
    public string Name { get; set; } = "";
    public int Xp { get; set; }
    public int Completed { get; set; }
}

// One row of the reading status page
public class ReadingRow
{
    public string StudentName { get; set; } = "";
    public int PagesRead { get; set; }
    public int PageCount { get; set; }
    public DateTime? ReadAt { get; set; }
    public string QuizText { get; set; } = "";           // "Passed 80%", "Failed 40%", "Locked", "Not taken yet"
    public string QuizClass { get; set; } = "";          // pass, fail, locked, wait
    public bool Completed { get; set; }
}