namespace SkillTree.Models;

// One visit to a live class: written when someone enters the room and closed when they leave.
// A student who drops out and comes back has several rows; the report adds them up.
public class ClassAttendance
{
    public int Id { get; set; }
    public int SessionId { get; set; }
    public int UserId { get; set; }
    public DateTime JoinedAt { get; set; }
    public DateTime? LeftAt { get; set; }
    public int Seconds { get; set; }
}

public class AttendanceRow
{
    public int StudentId { get; set; }
    public string Name { get; set; } = "";
    public bool Booked { get; set; }
    public bool Present => Joins > 0;
    public int Joins { get; set; }
    public int Minutes { get; set; }
    public DateTime? FirstJoin { get; set; }
    public DateTime? LastLeft { get; set; }
    public bool InRoomNow { get; set; }
}

public class AttendanceReport
{
    public LiveSession Session { get; set; } = new();
    public List<AttendanceRow> Rows { get; set; } = new();
    public int TeacherMinutes { get; set; }
    public int Present => Rows.Count(r => r.Present);
    public int Booked => Rows.Count(r => r.Booked);
}

// a class as one student sees it after it happened
public class PastClassRow
{
    public LiveSession Session { get; set; } = new();
    public bool Attended { get; set; }
    public int Minutes { get; set; }
}
