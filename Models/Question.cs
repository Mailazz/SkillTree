using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SkillTree.Models;

public class Question
{
    public int Id { get; set; }
    public int TopicId { get; set; }
    public string Text { get; set; } = "";
    public string Option1 { get; set; } = "";
    public string Option2 { get; set; } = "";
    public string Option3 { get; set; } = "";
    public string Option4 { get; set; } = "";

    [NotMapped]
    public List<string> Options
    {
        get => new List<string> { Option1, Option2, Option3, Option4 };
        set
        {
            Option1 = value.ElementAtOrDefault(0) ?? "";
            Option2 = value.ElementAtOrDefault(1) ?? "";
            Option3 = value.ElementAtOrDefault(2) ?? "";
            Option4 = value.ElementAtOrDefault(3) ?? "";
        }
    }

    public int Correct { get; set; }                  // number of the right option: 0, 1, 2 or 3

    public string Source { get; set; } = "seed";      // seed, teacher or ai
    public int? CreatedBy { get; set; }
}
