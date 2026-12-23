using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SkillTree.Models;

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
