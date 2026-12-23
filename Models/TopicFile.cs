namespace SkillTree.Models;

public class TopicFile
{
    public int Id { get; set; }
    public int TopicId { get; set; }
    public string Title { get; set; } = "";
    public string FileName { get; set; } = "";
    public string StoredName { get; set; } = "";
    public int SizeBytes { get; set; }
    public int UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; }

    public string SizeText => SizeBytes >= 1024 * 1024 ? (SizeBytes / 1024.0 / 1024.0).ToString("0.0") + " MB" : (SizeBytes / 1024) + " KB";
}
