using System.ComponentModel.DataAnnotations;

namespace SkillTree.Models;

/// <summary>One box on the map.</summary>
public class Topic
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string WeekLabel { get; set; } = "";
    public string Subtitle { get; set; } = "";           // short line under the title on the map
    public string Description { get; set; } = "";
    public int EstimatedHours { get; set; } = 2;

    /// <summary>Ids of the topics that must be completed before this one opens.</summary>
    public List<int> Needs { get; set; } = new();
}

/// <summary>One page of the learning material of a topic.</summary>
public class LessonPage
{
    public string Heading { get; set; } = "";
    public string Body { get; set; } = "";

    public LessonPage() { }

    public LessonPage(string heading, string body)
    {
        Heading = heading;
        Body = body;
    }
}

public class Question
{
    public int Id { get; set; }
    public int TopicId { get; set; }
    public string Text { get; set; } = "";
    public List<string> Options { get; set; } = new();
    public int Correct { get; set; }                  // number of the right option: 0, 1, 2 or 3
}

/// <summary>Data of the add / edit topic form (with validation rules).</summary>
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