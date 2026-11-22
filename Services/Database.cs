using Npgsql;
using SkillTree.Models;

namespace SkillTree.Services;

/// <summary>
/// All SQL is in this class (ADO.NET with PostgreSQL), written in the same style as the lab:
/// NpgsqlConnection, NpgsqlCommand, @parameters, ExecuteReaderAsync.
/// </summary>
public class Database
{
    private readonly string _connectionString;

    public Database(IConfiguration configuration)
    {
        _connectionString =
            configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("DefaultConnection was not found.");
    }

    // =====================================================================
    // Three small helpers, so that the methods below stay short
    // =====================================================================

    // INSERT, UPDATE, DELETE, CREATE TABLE
    private async Task RunAsync(string query, params (string, object?)[] args)
    {
        await using NpgsqlConnection connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();

        await using NpgsqlCommand command = new NpgsqlCommand(query, connection);
        foreach (var (name, value) in args)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await command.ExecuteNonQueryAsync();
    }

    // SELECT that returns one number (COUNT, MAX ...)
    private async Task<long> NumberAsync(string query, params (string, object?)[] args)
    {
        await using NpgsqlConnection connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();

        await using NpgsqlCommand command = new NpgsqlCommand(query, connection);
        foreach (var (name, value) in args)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        object? result = await command.ExecuteScalarAsync();
        return result == null || result is DBNull ? 0 : Convert.ToInt64(result);
    }

    // SELECT that returns rows. 'read' turns one row into one object.
    private async Task<List<T>> QueryAsync<T>(string query, Func<NpgsqlDataReader, T> read, params (string, object?)[] args)
    {
        List<T> list = new List<T>();

        await using NpgsqlConnection connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();

        await using NpgsqlCommand command = new NpgsqlCommand(query, connection);
        foreach (var (name, value) in args)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(read(reader));
        }
        return list;
    }

    private static DateTime? ReadDate(NpgsqlDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetDateTime(column);

    // =====================================================================
    // Create the tables (first run) and fill them with demo data
    // =====================================================================

    public async Task EnsureCreatedAsync()
    {
        string[] tables =
        {
            @"CREATE TABLE IF NOT EXISTS Paths (
                Id          INT PRIMARY KEY,
                Name        VARCHAR(100) NOT NULL,
                Description VARCHAR(200) NOT NULL)",

            @"CREATE TABLE IF NOT EXISTS Users (
                Id    INT PRIMARY KEY,
                Name  VARCHAR(100) NOT NULL,
                Email VARCHAR(100) NOT NULL UNIQUE,
                Password VARCHAR(100) NOT NULL,
                Role  VARCHAR(20)  NOT NULL)",

            @"CREATE TABLE IF NOT EXISTS Topics (
                Id             INT PRIMARY KEY,
                PathId         INT NOT NULL DEFAULT 1 REFERENCES Paths(Id),
                Title          VARCHAR(60)  NOT NULL UNIQUE,
                WeekLabel      VARCHAR(20)  NOT NULL,
                Subtitle       VARCHAR(60)  NOT NULL DEFAULT '',
                Description    VARCHAR(200) NOT NULL,
                EstimatedHours INT NOT NULL DEFAULT 2)",

            // which topic needs which topic (many-to-many)
            @"CREATE TABLE IF NOT EXISTS Prerequisites (
                TopicId INT NOT NULL REFERENCES Topics(Id),
                NeedsId INT NOT NULL REFERENCES Topics(Id),
                PRIMARY KEY (TopicId, NeedsId))",

            // PDF, video and book of a topic
            @"CREATE TABLE IF NOT EXISTS Materials (
                Id       SERIAL PRIMARY KEY,
                TopicId  INT NOT NULL REFERENCES Topics(Id),
                Title    VARCHAR(100) NOT NULL,
                Kind     VARCHAR(10)  NOT NULL,
                Detail   VARCHAR(100) NOT NULL,
                Required BOOLEAN NOT NULL DEFAULT FALSE)",

            // the pages of the PDF (the reader shows them one by one)
            @"CREATE TABLE IF NOT EXISTS Pages (
                Id      SERIAL PRIMARY KEY,
                TopicId INT NOT NULL REFERENCES Topics(Id),
                PageNo  INT NOT NULL,
                Heading VARCHAR(100) NOT NULL,
                Body    TEXT NOT NULL)",

            @"CREATE TABLE IF NOT EXISTS Questions (
                Id      SERIAL PRIMARY KEY,
                TopicId INT NOT NULL REFERENCES Topics(Id),
                Text    TEXT NOT NULL,
                Option1 TEXT NOT NULL,
                Option2 TEXT NOT NULL,
                Option3 TEXT NOT NULL,
                Option4 TEXT NOT NULL,
                Correct INT NOT NULL)",

            @"CREATE TABLE IF NOT EXISTS Progress (
                UserId       INT NOT NULL,
                TopicId      INT NOT NULL,
                StartedAt    TIMESTAMPTZ,
                FurthestPage INT NOT NULL DEFAULT 0,
                PdfRead      BOOLEAN NOT NULL DEFAULT FALSE,
                PdfReadAt    TIMESTAMPTZ,
                QuizPassed   BOOLEAN NOT NULL DEFAULT FALSE,
                PRIMARY KEY (UserId, TopicId))",

            @"CREATE TABLE IF NOT EXISTS Attempts (
                Id      SERIAL PRIMARY KEY,
                UserId  INT NOT NULL,
                TopicId INT NOT NULL,
                Score   INT NOT NULL,
                Total   INT NOT NULL,
                Passed  BOOLEAN NOT NULL,
                At      TIMESTAMPTZ NOT NULL)",

            // online classes: one teacher, capacity 1 to 30 (checked by the database too)
            @"CREATE TABLE IF NOT EXISTS LiveSessions (
                Id        SERIAL PRIMARY KEY,
                TopicId   INT NOT NULL REFERENCES Topics(Id),
                TeacherId INT NOT NULL REFERENCES Users(Id),
                Title     VARCHAR(100) NOT NULL,
                StartTime TIMESTAMPTZ NOT NULL,
                Capacity  INT NOT NULL CHECK (Capacity BETWEEN 1 AND 30))",

            // UNIQUE (SessionId, UserId) stops double booking
            @"CREATE TABLE IF NOT EXISTS ClassBookings (
                Id        SERIAL PRIMARY KEY,
                SessionId INT NOT NULL REFERENCES LiveSessions(Id),
                UserId    INT NOT NULL REFERENCES Users(Id),
                BookedAt  TIMESTAMPTZ NOT NULL,
                Status    VARCHAR(10) NOT NULL,
                UNIQUE (SessionId, UserId))",

            // every impersonation of a teacher by the Super Admin
            @"CREATE TABLE IF NOT EXISTS ImpersonationLogs (
                Id        SERIAL PRIMARY KEY,
                AdminId   INT NOT NULL REFERENCES Users(Id),
                TeacherId INT NOT NULL REFERENCES Users(Id),
                StartedAt TIMESTAMPTZ NOT NULL,
                EndedAt   TIMESTAMPTZ)"
        };

        foreach (string query in tables)
        {
            await RunAsync(query);
        }

        // An older database (made before the login page existed) has no Password column: add it.
        // The old users get the password 123456 so that they can log in.
        try
        {
            await RunAsync("ALTER TABLE Users ADD COLUMN IF NOT EXISTS Password VARCHAR(100) NOT NULL DEFAULT ''");
            await RunAsync("UPDATE Users SET Password = @Password WHERE Password = ''", ("@Password", Hash("123456")));
        }
        catch (Exception)
        {
            // the column is already there: nothing to do
        }

        // Demo data only when the database is empty
        if (await NumberAsync("SELECT COUNT(*) FROM Topics") == 0)
        {
            await SeedData.LoadAsync(this);
        }

        // The Super Admin login must always exist (an older database may have another admin email)
        if (!await EmailExistsAsync(SeedData.AdminEmail))
        {
            if (await NumberAsync("SELECT COUNT(*) FROM Users WHERE Role = 'Super Admin'") > 0)
            {
                await RunAsync("UPDATE Users SET Name = 'System Admin', Email = @Email, Password = @Password WHERE Id = (SELECT MIN(Id) FROM Users WHERE Role = 'Super Admin')",
                    ("@Email", SeedData.AdminEmail), ("@Password", Hash(SeedData.AdminPassword)));
            }
            else
            {
                await AddUserAsync(await NextUserIdAsync(), "System Admin", SeedData.AdminEmail, "Super Admin", SeedData.AdminPassword);
            }
        }
    }

    // =====================================================================
    // Users
    // =====================================================================

    public async Task<List<User>> GetUsersAsync() =>
        await QueryAsync("SELECT Id, Name, Email, Role FROM Users ORDER BY Id",
            r => new User { Id = r.GetInt32(0), Name = r.GetString(1), Email = r.GetString(2), Role = r.GetString(3) });

    public async Task<User?> GetUserAsync(int id) =>
        (await GetUsersAsync()).FirstOrDefault(u => u.Id == id);

    // The password is never saved as plain text: only its SHA-256 hash is saved
    public static string Hash(string password) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(password)));

    public async Task AddUserAsync(int id, string name, string email, string role, string password) =>
        await RunAsync("INSERT INTO Users (Id, Name, Email, Password, Role) VALUES (@Id, @Name, @Email, @Password, @Role)",
            ("@Id", id), ("@Name", name), ("@Email", email.ToLower()), ("@Password", Hash(password)), ("@Role", role));

    public async Task<bool> EmailExistsAsync(string email) =>
        (await GetUsersAsync()).Any(u => u.Email.ToLower() == email.Trim().ToLower());

    // Login: returns the user when the email and the password are right, otherwise null
    public async Task<User?> LoginAsync(string email, string password)
    {
        List<User> users = await QueryAsync(
            "SELECT Id, Name, Email, Role FROM Users WHERE Email = @Email AND Password = @Password",
            r => new User { Id = r.GetInt32(0), Name = r.GetString(1), Email = r.GetString(2), Role = r.GetString(3) },
            ("@Email", email.Trim().ToLower()), ("@Password", Hash(password)));
        return users.FirstOrDefault();
    }

    public async Task<int> NextUserIdAsync() =>
        (int)await NumberAsync("SELECT COALESCE(MAX(Id), 0) + 1 FROM Users");

    // =====================================================================
    // The learning path (the course)
    // =====================================================================

    public async Task AddPathAsync(int id, string name, string description) =>
        await RunAsync("INSERT INTO Paths (Id, Name, Description) VALUES (@Id, @Name, @Description)",
            ("@Id", id), ("@Name", name), ("@Description", description));

    public async Task<LearningPath> GetPathAsync()
    {
        List<LearningPath> paths = await QueryAsync("SELECT Id, Name, Description FROM Paths ORDER BY Id",
            r => new LearningPath { Id = r.GetInt32(0), Name = r.GetString(1), Description = r.GetString(2) });
        return paths.FirstOrDefault() ?? new LearningPath { Name = "Visual Programming" };
    }

    // =====================================================================
    // Topics and their prerequisites
    // =====================================================================

    public async Task<List<Topic>> GetTopicsAsync()
    {
        List<Topic> topics = await QueryAsync(
            "SELECT Id, Title, WeekLabel, Subtitle, Description, EstimatedHours FROM Topics ORDER BY Id",
            r => new Topic { Id = r.GetInt32(0), Title = r.GetString(1), WeekLabel = r.GetString(2), Subtitle = r.GetString(3), Description = r.GetString(4), EstimatedHours = r.GetInt32(5) });

        // pairs of (topic, topic it needs)
        List<KeyValuePair<int, int>> links = await QueryAsync(
            "SELECT TopicId, NeedsId FROM Prerequisites",
            r => new KeyValuePair<int, int>(r.GetInt32(0), r.GetInt32(1)));

        foreach (Topic topic in topics)
        {
            topic.Needs = links.Where(l => l.Key == topic.Id).Select(l => l.Value).ToList();
        }
        return topics;
    }

    public async Task<Topic?> GetTopicAsync(int id) =>
        (await GetTopicsAsync()).FirstOrDefault(t => t.Id == id);

    public async Task<int> NextTopicIdAsync() =>
        (int)await NumberAsync("SELECT COALESCE(MAX(Id), 0) + 1 FROM Topics");

    public async Task AddTopicAsync(Topic topic)
    {
        await RunAsync("INSERT INTO Topics (Id, Title, WeekLabel, Subtitle, Description, EstimatedHours) VALUES (@Id, @Title, @Week, @Subtitle, @Description, @Hours)",
            ("@Id", topic.Id), ("@Title", topic.Title), ("@Week", topic.WeekLabel), ("@Subtitle", topic.Subtitle),
            ("@Description", topic.Description), ("@Hours", topic.EstimatedHours));
        await SaveNeedsAsync(topic);
    }

    public async Task UpdateTopicAsync(Topic topic)
    {
        await RunAsync("UPDATE Topics SET Title = @Title, WeekLabel = @Week, Subtitle = @Subtitle, Description = @Description, EstimatedHours = @Hours WHERE Id = @Id",
            ("@Id", topic.Id), ("@Title", topic.Title), ("@Week", topic.WeekLabel), ("@Subtitle", topic.Subtitle),
            ("@Description", topic.Description), ("@Hours", topic.EstimatedHours));
        await SaveNeedsAsync(topic);
    }

    private async Task SaveNeedsAsync(Topic topic)
    {
        await RunAsync("DELETE FROM Prerequisites WHERE TopicId = @Id", ("@Id", topic.Id));
        foreach (int needId in topic.Needs.Distinct())
        {
            await RunAsync("INSERT INTO Prerequisites (TopicId, NeedsId) VALUES (@Id, @Need)",
                ("@Id", topic.Id), ("@Need", needId));
        }
    }

    public async Task DeleteTopicAsync(int id)
    {
        // children first, then the topic itself
        await RunAsync("DELETE FROM Prerequisites WHERE TopicId = @Id", ("@Id", id));
        await RunAsync("DELETE FROM ClassBookings WHERE SessionId IN (SELECT Id FROM LiveSessions WHERE TopicId = @Id)", ("@Id", id));
        await RunAsync("DELETE FROM LiveSessions WHERE TopicId = @Id", ("@Id", id));
        await RunAsync("DELETE FROM Materials WHERE TopicId = @Id", ("@Id", id));
        await RunAsync("DELETE FROM Pages WHERE TopicId = @Id", ("@Id", id));
        await RunAsync("DELETE FROM Questions WHERE TopicId = @Id", ("@Id", id));
        await RunAsync("DELETE FROM Progress WHERE TopicId = @Id", ("@Id", id));
        await RunAsync("DELETE FROM Attempts WHERE TopicId = @Id", ("@Id", id));
        await RunAsync("DELETE FROM Topics WHERE Id = @Id", ("@Id", id));
    }

    // =====================================================================
    // Learning material (pages) and quiz questions
    // =====================================================================

    public async Task<List<LessonPage>> GetPagesAsync(int topicId) =>
        await QueryAsync("SELECT Heading, Body FROM Pages WHERE TopicId = @TopicId ORDER BY PageNo",
            r => new LessonPage(r.GetString(0), r.GetString(1)),
            ("@TopicId", topicId));

    public async Task<int> CountPagesAsync(int topicId) =>
        (int)await NumberAsync("SELECT COUNT(*) FROM Pages WHERE TopicId = @TopicId", ("@TopicId", topicId));

    public async Task AddPageAsync(int topicId, int pageNo, LessonPage page) =>
        await RunAsync("INSERT INTO Pages (TopicId, PageNo, Heading, Body) VALUES (@TopicId, @PageNo, @Heading, @Body)",
            ("@TopicId", topicId), ("@PageNo", pageNo), ("@Heading", page.Heading), ("@Body", page.Body));

    public async Task<List<Question>> GetQuestionsAsync(int topicId) =>
        await QueryAsync(
            "SELECT Id, TopicId, Text, Option1, Option2, Option3, Option4, Correct FROM Questions WHERE TopicId = @TopicId ORDER BY Id",
            r => new Question
            {
                Id = r.GetInt32(0),
                TopicId = r.GetInt32(1),
                Text = r.GetString(2),
                Options = new List<string> { r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6) },
                Correct = r.GetInt32(7)
            },
            ("@TopicId", topicId));

    public async Task AddQuestionAsync(int topicId, Question q) =>
        await RunAsync(
            "INSERT INTO Questions (TopicId, Text, Option1, Option2, Option3, Option4, Correct) VALUES (@TopicId, @Text, @O1, @O2, @O3, @O4, @Correct)",
            ("@TopicId", topicId), ("@Text", q.Text),
            ("@O1", q.Options[0]), ("@O2", q.Options[1]), ("@O3", q.Options[2]), ("@O4", q.Options[3]),
            ("@Correct", q.Correct));

    // =====================================================================
    // Progress of the students and quiz attempts
    // =====================================================================

    private const string ProgressColumns = "UserId, TopicId, StartedAt, FurthestPage, PdfRead, PdfReadAt, QuizPassed";

    private static Progress ReadProgress(NpgsqlDataReader r) => new Progress
    {
        UserId = r.GetInt32(0),
        TopicId = r.GetInt32(1),
        StartedAt = ReadDate(r, 2),
        FurthestPage = r.GetInt32(3),
        PdfRead = r.GetBoolean(4),
        PdfReadAt = ReadDate(r, 5),
        QuizPassed = r.GetBoolean(6)
    };

    // Progress of one student in one topic (an empty one if the student never opened it)
    public async Task<Progress> GetProgressAsync(int userId, int topicId)
    {
        List<Progress> rows = await QueryAsync(
            $"SELECT {ProgressColumns} FROM Progress WHERE UserId = @UserId AND TopicId = @TopicId",
            ReadProgress, ("@UserId", userId), ("@TopicId", topicId));
        return rows.FirstOrDefault() ?? new Progress { UserId = userId, TopicId = topicId };
    }

    public async Task<List<Progress>> GetProgressOfAsync(int userId) =>
        await QueryAsync($"SELECT {ProgressColumns} FROM Progress WHERE UserId = @UserId", ReadProgress, ("@UserId", userId));

    public async Task<List<Progress>> GetAllProgressAsync() =>
        await QueryAsync($"SELECT {ProgressColumns} FROM Progress", ReadProgress);

    // Insert the row, or update it if the student already has a row for this topic
    public async Task SaveProgressAsync(Progress p) =>
        await RunAsync($@"
            INSERT INTO Progress ({ProgressColumns})
            VALUES (@UserId, @TopicId, @StartedAt, @FurthestPage, @PdfRead, @PdfReadAt, @QuizPassed)
            ON CONFLICT (UserId, TopicId) DO UPDATE SET
                StartedAt = EXCLUDED.StartedAt,
                FurthestPage = EXCLUDED.FurthestPage,
                PdfRead = EXCLUDED.PdfRead,
                PdfReadAt = EXCLUDED.PdfReadAt,
                QuizPassed = EXCLUDED.QuizPassed",
            ("@UserId", p.UserId), ("@TopicId", p.TopicId),
            ("@StartedAt", p.StartedAt), ("@FurthestPage", p.FurthestPage),
            ("@PdfRead", p.PdfRead), ("@PdfReadAt", p.PdfReadAt), ("@QuizPassed", p.QuizPassed));

    private static Attempt ReadAttempt(NpgsqlDataReader r) => new Attempt
    {
        UserId = r.GetInt32(0),
        TopicId = r.GetInt32(1),
        Score = r.GetInt32(2),
        Total = r.GetInt32(3),
        Passed = r.GetBoolean(4),
        At = r.GetDateTime(5)
    };

    public async Task AddAttemptAsync(Attempt a) =>
        await RunAsync("INSERT INTO Attempts (UserId, TopicId, Score, Total, Passed, At) VALUES (@UserId, @TopicId, @Score, @Total, @Passed, @At)",
            ("@UserId", a.UserId), ("@TopicId", a.TopicId), ("@Score", a.Score),
            ("@Total", a.Total), ("@Passed", a.Passed), ("@At", a.At));

    public async Task<List<Attempt>> GetAttemptsAsync(int userId, int topicId) =>
        await QueryAsync("SELECT UserId, TopicId, Score, Total, Passed, At FROM Attempts WHERE UserId = @UserId AND TopicId = @TopicId ORDER BY At",
            ReadAttempt, ("@UserId", userId), ("@TopicId", topicId));

    public async Task<List<Attempt>> GetAllAttemptsAsync() =>
        await QueryAsync("SELECT UserId, TopicId, Score, Total, Passed, At FROM Attempts ORDER BY At", ReadAttempt);

    // =====================================================================
    // Materials of a topic (PDF, video, book)
    // =====================================================================

    public async Task<List<Material>> GetMaterialsAsync(int topicId) =>
        await QueryAsync("SELECT Id, TopicId, Title, Kind, Detail, Required FROM Materials WHERE TopicId = @TopicId ORDER BY Required DESC, Id",
            r => new Material { Id = r.GetInt32(0), TopicId = r.GetInt32(1), Title = r.GetString(2), Kind = r.GetString(3), Detail = r.GetString(4), Required = r.GetBoolean(5) },
            ("@TopicId", topicId));

    public async Task AddMaterialAsync(int topicId, string title, string kind, string detail, bool required) =>
        await RunAsync("INSERT INTO Materials (TopicId, Title, Kind, Detail, Required) VALUES (@TopicId, @Title, @Kind, @Detail, @Required)",
            ("@TopicId", topicId), ("@Title", title), ("@Kind", kind), ("@Detail", detail), ("@Required", required));

    // =====================================================================
    // Online classes and seat booking
    // =====================================================================

    public async Task<List<LiveSession>> GetSessionsAsync() =>
        await QueryAsync(@"
            SELECT s.Id, s.TopicId, s.TeacherId, s.Title, s.StartTime, s.Capacity, t.Title, u.Name,
                   (SELECT COUNT(*) FROM ClassBookings b WHERE b.SessionId = s.Id AND b.Status <> 'Cancelled')
            FROM LiveSessions s
            JOIN Topics t ON t.Id = s.TopicId
            JOIN Users u ON u.Id = s.TeacherId
            ORDER BY s.StartTime",
            r => new LiveSession
            {
                Id = r.GetInt32(0), TopicId = r.GetInt32(1), TeacherId = r.GetInt32(2), Title = r.GetString(3),
                StartTime = r.GetDateTime(4), Capacity = r.GetInt32(5), TopicTitle = r.GetString(6),
                TeacherName = r.GetString(7), Taken = r.GetInt32(8)
            });

    public async Task<List<ClassBooking>> GetBookingsAsync() =>
        await QueryAsync("SELECT SessionId, UserId, Status FROM ClassBookings",
            r => new ClassBooking { SessionId = r.GetInt32(0), UserId = r.GetInt32(1), Status = r.GetString(2) });

    public async Task AddSessionAsync(LiveSession s) =>
        await RunAsync("INSERT INTO LiveSessions (TopicId, TeacherId, Title, StartTime, Capacity) VALUES (@TopicId, @TeacherId, @Title, @Start, @Capacity)",
            ("@TopicId", s.TopicId), ("@TeacherId", s.TeacherId), ("@Title", s.Title),
            ("@Start", s.StartTime), ("@Capacity", s.Capacity));

    // The booking is made inside ONE database transaction. The session row is locked with
    // FOR UPDATE, so if two students press Book for the last seat at the same moment,
    // the second one waits, sees the class is full and is rejected.
    public async Task<string> BookSeatAsync(int sessionId, int userId)
    {
        await using NpgsqlConnection connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();

        await using NpgsqlCommand lockCommand = new NpgsqlCommand(
            "SELECT Capacity FROM LiveSessions WHERE Id = @Id FOR UPDATE", connection, transaction);
        lockCommand.Parameters.AddWithValue("@Id", sessionId);
        object? capacityValue = await lockCommand.ExecuteScalarAsync();
        if (capacityValue == null || capacityValue is DBNull) return "This class does not exist.";
        int capacity = Convert.ToInt32(capacityValue);

        await using NpgsqlCommand countCommand = new NpgsqlCommand(
            "SELECT COUNT(*) FROM ClassBookings WHERE SessionId = @Id AND Status <> 'Cancelled'", connection, transaction);
        countCommand.Parameters.AddWithValue("@Id", sessionId);
        int taken = Convert.ToInt32(await countCommand.ExecuteScalarAsync());
        if (taken >= capacity) return "Class full. The last seat was just taken.";

        // a cancelled booking is booked again, otherwise a new row is added
        await using NpgsqlCommand updateCommand = new NpgsqlCommand(
            "UPDATE ClassBookings SET Status = 'Booked', BookedAt = @At WHERE SessionId = @Id AND UserId = @UserId", connection, transaction);
        updateCommand.Parameters.AddWithValue("@Id", sessionId);
        updateCommand.Parameters.AddWithValue("@UserId", userId);
        updateCommand.Parameters.AddWithValue("@At", DateTime.UtcNow);
        int updated = await updateCommand.ExecuteNonQueryAsync();

        if (updated == 0)
        {
            await using NpgsqlCommand insertCommand = new NpgsqlCommand(
                "INSERT INTO ClassBookings (SessionId, UserId, BookedAt, Status) VALUES (@Id, @UserId, @At, 'Booked')", connection, transaction);
            insertCommand.Parameters.AddWithValue("@Id", sessionId);
            insertCommand.Parameters.AddWithValue("@UserId", userId);
            insertCommand.Parameters.AddWithValue("@At", DateTime.UtcNow);
            await insertCommand.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
        return "";
    }

    public async Task SetBookingStatusAsync(int sessionId, int userId, string status) =>
        await RunAsync("UPDATE ClassBookings SET Status = @Status WHERE SessionId = @Id AND UserId = @UserId",
            ("@Status", status), ("@Id", sessionId), ("@UserId", userId));

    public async Task AddBookingAsync(int sessionId, int userId, string status) =>
        await RunAsync("INSERT INTO ClassBookings (SessionId, UserId, BookedAt, Status) VALUES (@Id, @UserId, @At, @Status)",
            ("@Id", sessionId), ("@UserId", userId), ("@At", DateTime.UtcNow), ("@Status", status));

    // =====================================================================
    // Impersonation log
    // =====================================================================

    public async Task<int> StartImpersonationAsync(int adminId, int teacherId) =>
        (int)await NumberAsync(
            "INSERT INTO ImpersonationLogs (AdminId, TeacherId, StartedAt) VALUES (@Admin, @Teacher, @At) RETURNING Id",
            ("@Admin", adminId), ("@Teacher", teacherId), ("@At", DateTime.UtcNow));

    public async Task EndImpersonationAsync(int logId) =>
        await RunAsync("UPDATE ImpersonationLogs SET EndedAt = @At WHERE Id = @Id", ("@At", DateTime.UtcNow), ("@Id", logId));
}