namespace SkillTree.Services;

public class FileStore
{
    public const int MaxBytes = 20 * 1024 * 1024;

    private readonly string _folder;

    public FileStore(IWebHostEnvironment environment)
    {
        _folder = Path.Combine(environment.ContentRootPath, "UploadedFiles");
        Directory.CreateDirectory(_folder);
    }

    public string PathOf(string storedName) => Path.Combine(_folder, Path.GetFileName(storedName));

    public async Task<(string Stored, int Size, string Error)> SavePdfAsync(Stream input)
    {
        string stored = Guid.NewGuid().ToString("N") + ".pdf";
        string path = PathOf(stored);

        await using (FileStream output = new FileStream(path, FileMode.Create))
        {
            await input.CopyToAsync(output);
        }

        FileInfo info = new FileInfo(path);
        byte[] head = new byte[5];
        await using (FileStream check = new FileStream(path, FileMode.Open, FileAccess.Read))
        {
            await check.ReadAsync(head, 0, 5);
        }

        if (info.Length == 0 || System.Text.Encoding.ASCII.GetString(head) != "%PDF-")
        {
            File.Delete(path);
            return ("", 0, "This file is not a real PDF.");
        }
        return (stored, (int)info.Length, "");
    }

    // ---------------- profile pictures ----------------
    public const int MaxAvatarBytes = 3 * 1024 * 1024;

    private string AvatarFolder => Path.Combine(_folder, "avatars");

    public string AvatarPathOf(string storedName) => Path.Combine(AvatarFolder, Path.GetFileName(storedName));

    public static string ContentTypeOf(string storedName) => Path.GetExtension(storedName).ToLower() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg"
    };

    // Saves a JPG, PNG or WEBP picture. The type is checked from the first bytes of the file, not from its name.
    public async Task<(string Stored, string Error)> SaveAvatarAsync(Stream input)
    {
        Directory.CreateDirectory(AvatarFolder);
        using MemoryStream memory = new MemoryStream();
        await input.CopyToAsync(memory);
        byte[] data = memory.ToArray();

        if (data.Length == 0) return ("", "The picture is empty.");
        if (data.Length > MaxAvatarBytes) return ("", "The picture is bigger than 3 MB.");

        string ext = "";
        if (data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) ext = ".jpg";
        else if (data.Length > 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) ext = ".png";
        else if (data.Length > 12 && System.Text.Encoding.ASCII.GetString(data, 0, 4) == "RIFF" && System.Text.Encoding.ASCII.GetString(data, 8, 4) == "WEBP") ext = ".webp";
        if (ext == "") return ("", "Please choose a JPG, PNG or WEBP picture.");

        string stored = Guid.NewGuid().ToString("N") + ext;
        await File.WriteAllBytesAsync(AvatarPathOf(stored), data);
        return (stored, "");
    }

    public void DeleteAvatar(string storedName)
    {
        if (storedName == "") return;
        string path = AvatarPathOf(storedName);
        if (File.Exists(path)) File.Delete(path);
    }

    // ---------------- assignment work from students ----------------
    public const int MaxSubmissionBytes = 10 * 1024 * 1024;
    public static readonly string[] SubmissionTypes = { ".pdf", ".docx", ".pptx", ".xlsx", ".zip", ".png", ".jpg", ".jpeg", ".txt", ".cs", ".md" };
    public const string SubmissionAccept = ".pdf,.docx,.pptx,.xlsx,.zip,.png,.jpg,.jpeg,.txt,.cs,.md";

    private string SubmissionFolder => Path.Combine(_folder, "submissions");

    public string SubmissionPathOf(string storedName) => Path.Combine(SubmissionFolder, Path.GetFileName(storedName));

    // The extension must be allowed AND the first bytes must match it, so a renamed program or web page is refused.
    public async Task<(string Stored, string Error)> SaveSubmissionAsync(Stream input, string originalName)
    {
        string ext = Path.GetExtension(originalName).ToLowerInvariant();
        if (!SubmissionTypes.Contains(ext)) return ("", "Allowed files: PDF, Word, PowerPoint, Excel, ZIP, PNG, JPG, TXT, CS or MD.");

        Directory.CreateDirectory(SubmissionFolder);
        using MemoryStream memory = new MemoryStream();
        await input.CopyToAsync(memory);
        byte[] data = memory.ToArray();
        if (data.Length == 0) return ("", "The file is empty.");
        if (data.Length > MaxSubmissionBytes) return ("", "The file is bigger than 10 MB.");

        bool ok = ext switch
        {
            ".pdf" => data.Length > 5 && System.Text.Encoding.ASCII.GetString(data, 0, 5) == "%PDF-",
            ".docx" or ".pptx" or ".xlsx" or ".zip" => data.Length > 4 && data[0] == 0x50 && data[1] == 0x4B && data[2] == 0x03 && data[3] == 0x04,
            ".png" => data.Length > 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47,
            ".jpg" or ".jpeg" => data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF,
            _ => !data.Take(8192).Contains((byte)0)          // plain text: no zero bytes
        };
        if (!ok) return ("", "This file does not look like a real " + ext.TrimStart('.').ToUpper() + " file.");

        string stored = Guid.NewGuid().ToString("N") + ext;
        await File.WriteAllBytesAsync(SubmissionPathOf(stored), data);
        return (stored, "");
    }

    public static string SubmissionContentType(string storedName) => Path.GetExtension(storedName).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".zip" => "application/zip",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        _ => "text/plain"
    };

    public void DeleteSubmission(string storedName)
    {
        if (storedName == "") return;
        string path = SubmissionPathOf(storedName);
        if (File.Exists(path)) File.Delete(path);
    }

    // a file name that is safe to send back in a download header
    public static string SafeName(string name)
    {
        string clean = new string(Path.GetFileName(name).Select(c => char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_' || c == ' ' ? c : '_').ToArray()).Trim();
        return clean == "" ? "file" : clean.Length > 120 ? clean[^120..] : clean;
    }

    public void Delete(string storedName)
    {
        string path = PathOf(storedName);
        if (File.Exists(path)) File.Delete(path);
    }
}
