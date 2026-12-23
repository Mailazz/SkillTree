using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SkillTree.Models;

public class Topic
{
    public int Id { get; set; }
    public int PathId { get; set; } = 1;
    public string Title { get; set; } = "";
    public string WeekLabel { get; set; } = "";
    public string Subtitle { get; set; } = "";           // short line under the title on the map
    public string Description { get; set; } = "";
    public int EstimatedHours { get; set; } = 2;

    [NotMapped]
    public List<int> Needs { get; set; } = new();
}

public class TopicForm
{
    [Required(ErrorMessage = "Please enter a title.")]
    [StringLength(60, ErrorMessage = "Title can have at most 60 characters.")]
    public string Title { get; set; } = "";

    [Required(ErrorMessage = "Please enter the lab week, for example Week 4.")]
    [StringLength(20, ErrorMessage = "Week label can have at most 20 characters.")]
    public string WeekLabel { get; set; } = "";

    [StringLength(60, ErrorMessage = "Subtitle can have at most 60 characters.")]
    public string Subtitle { get; set; } = "";

    [StringLength(200, ErrorMessage = "Description can have at most 200 characters.")]
    public string Description { get; set; } = "";

    [Range(1, 40, ErrorMessage = "Estimated time must be between 1 and 40 hours.")]
    public int EstimatedHours { get; set; } = 2;

    public List<int> Needs { get; set; } = new();
}
