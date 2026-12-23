using System.ComponentModel.DataAnnotations.Schema;

namespace SkillTree.Models;

public class ClassBooking
{
    public int Id { get; set; }
    public DateTime BookedAt { get; set; } = DateTime.UtcNow;
    public int SessionId { get; set; }
    public int UserId { get; set; }
    public string Status { get; set; } = "Booked";       // "Booked", "Attended" or "Cancelled"
}
