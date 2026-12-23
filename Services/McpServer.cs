using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SkillTree.Models;

namespace SkillTree.Services;

// SkillTree as an MCP server, so a teacher (or a student) can connect Claude to the app.
// Protocol: JSON-RPC 2.0 over HTTP POST at /mcp ("Streamable HTTP" transport, plain JSON responses).
// Every request needs "Authorization: Bearer <key>"; the key is created on the My profile page.
//
// Teachers and the admin get tools to read reports and to update the question bank, notes and answers.
// Students only get study tools. They never see quiz questions or answers, and every student tool
// is blocked while that student has a quiz running.
public class McpServer
{
    private static readonly string[] Versions = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };

    private readonly Database _db;
    private readonly SkillTreeService _app;
    private User _user = new();

    public McpServer(Database db, SkillTreeService app)
    {
        _db = db;
        _app = app;
    }

    private bool IsStaff => _user.Role == "Teacher" || _user.Role == "Super Admin";

    // ===================================================== transport =====================================================
    public async Task<IResult> HandleAsync(HttpContext context, string? linkKey = null)
    {
        string auth = context.Request.Headers.Authorization.ToString();
        string key = auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..].Trim() : (linkKey ?? "").Trim();
        User? user = key == "" ? null : await _db.GetUserByKeyAsync(key);
        if (user == null)
        {
            context.Response.Headers.WWWAuthenticate = "Bearer realm=\"SkillTree\"";
            return Results.Json(Error(null, -32001, "Missing or wrong SkillTree access key. Create one on the My profile page."), statusCode: 401);
        }
        _user = user;
        _app.UseUser(user);

        JsonNode? body;
        try
        {
            using StreamReader reader = new StreamReader(context.Request.Body, Encoding.UTF8);
            body = JsonNode.Parse(await reader.ReadToEndAsync());
        }
        catch (JsonException)
        {
            return Results.Json(Error(null, -32700, "Parse error"), statusCode: 400);
        }

        if (body is JsonArray batch)
        {
            JsonArray answers = new();
            foreach (JsonNode? item in batch)
            {
                JsonObject? answer = item is JsonObject one ? await DispatchAsync(one) : Error(null, -32600, "Invalid request");
                if (answer != null) answers.Add(answer);
            }
            return answers.Count == 0 ? Results.StatusCode(202) : Json(answers);
        }
        if (body is not JsonObject request) return Results.Json(Error(null, -32600, "Invalid request"), statusCode: 400);

        JsonObject? response = await DispatchAsync(request);
        return response == null ? Results.StatusCode(202) : Json(response);
    }

    private static IResult Json(JsonNode node) => Results.Text(node.ToJsonString(), "application/json", Encoding.UTF8);

    private async Task<JsonObject?> DispatchAsync(JsonObject request)
    {
        JsonNode? id = request["id"] == null ? null : JsonNode.Parse(request["id"]!.ToJsonString());
        string method = request["method"]?.GetValue<string>() ?? "";
        JsonObject args = request["params"] as JsonObject ?? new JsonObject();

        if (id == null) return null;      // a notification, for example notifications/initialized: nothing to answer

        try
        {
            return method switch
            {
                "initialize" => Result(id, Initialize(args)),
                "ping" => Result(id, new JsonObject()),
                "tools/list" => Result(id, new JsonObject { ["tools"] = ToolList() }),
                "tools/call" => Result(id, await CallToolAsync(args)),
                "resources/list" => Result(id, new JsonObject { ["resources"] = new JsonArray() }),
                "prompts/list" => Result(id, new JsonObject { ["prompts"] = new JsonArray() }),
                _ => Error(id, -32601, "Method not found: " + method)
            };
        }
        catch (Exception e)
        {
            return Error(id, -32603, "Internal error: " + e.Message);
        }
    }

    private JsonObject Initialize(JsonObject args)
    {
        string asked = args["protocolVersion"]?.GetValue<string>() ?? "";
        string version = Versions.Contains(asked) ? asked : Versions[0];
        string instructions = IsStaff
            ? "You are connected to SkillTree as " + _user.Role + " " + _user.Name + ". Use the tools to read student reports, answer student questions " +
              "and keep the quiz question bank full. Every quiz attempt asks 5 random questions from the bank, so add many good, varied questions " +
              "(4 options, exactly one correct). Change data only when the teacher asks for it. For privacy, student emails, phone numbers " +
              "and passwords are never shared with Claude; refer to students by name."
            : "You are connected to SkillTree as student " + _user.Name + ". Use the tools to study: read topics and lesson text, check progress " +
              "and ask the teacher. These tools never show quiz questions or answers, and they are switched off while a quiz is running " +
              "or while an assignment that the teacher protected is still open and not handed in.";

        return new JsonObject
        {
            ["protocolVersion"] = version,
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = "skilltree", ["title"] = "SkillTree", ["version"] = "1.0.0" },
            ["instructions"] = instructions
        };
    }

    private static JsonObject Result(JsonNode id, JsonNode result) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

    private static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    // ===================================================== tool list =====================================================
    private static JsonObject Tool(string name, string description, JsonObject properties, params string[] required)
    {
        JsonArray req = new();
        foreach (string r in required) req.Add(r);
        return new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = req }
        };
    }

    private static JsonObject Str(string description) => new() { ["type"] = "string", ["description"] = description };
    private static JsonObject Int(string description) => new() { ["type"] = "integer", ["description"] = description };
    private static JsonObject Bool(string description) => new() { ["type"] = "boolean", ["description"] = description };

    private JsonArray ToolList()
    {
        JsonObject topic() => Str("Topic id (for example \"3\") or part of the topic title (for example \"LINQ\")");
        JsonArray tools = new();

        if (IsStaff)
        {
            tools.Add(Tool("list_topics", "List all topics with their id, week, prerequisites, size of the question bank, materials and how many students completed them.", new JsonObject()));
            tools.Add(Tool("class_report", "Progress report of every student: topics completed, overall %, XP, level, quiz attempts (passed and cancelled) and who is stuck.", new JsonObject()));
            tools.Add(Tool("student_report", "Detailed report of one student, topic by topic: state, reading done, quiz attempts and best score.",
                new JsonObject { ["student"] = Str("Name or email of the student") }, "student"));
            tools.Add(Tool("topic_report", "For one topic: which students read the material, ticked the teacher files and passed or failed the quiz.",
                new JsonObject { ["topic"] = topic() }, "topic"));
            tools.Add(Tool("list_questions", "Show the quiz question bank of a topic with the correct answers.",
                new JsonObject { ["topic"] = topic() }, "topic"));

            JsonObject question = new()
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["question"] = Str("The question text"),
                    ["options"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["minItems"] = 4, ["maxItems"] = 4, ["description"] = "Exactly four answer options" },
                    ["correct_index"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 3, ["description"] = "0 = first option, 3 = last option" }
                },
                ["required"] = new JsonArray("question", "options", "correct_index")
            };
            tools.Add(Tool("add_questions", "Add multiple-choice questions to a topic's question bank. Each quiz attempt picks 5 random questions from the bank, so more questions mean less repetition. Duplicates are skipped.",
                new JsonObject { ["topic"] = topic(), ["questions"] = new JsonObject { ["type"] = "array", ["items"] = question, ["minItems"] = 1, ["maxItems"] = 50 } }, "topic", "questions"));
            tools.Add(Tool("update_question", "Change the text, options or correct answer of one question in the bank.",
                new JsonObject
                {
                    ["question_id"] = Int("Id from list_questions"),
                    ["question"] = Str("New question text (optional)"),
                    ["options"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "Four new options (optional)" },
                    ["correct_index"] = Int("New correct option 0-3 (optional)")
                }, "question_id"));
            tools.Add(Tool("delete_question", "Delete one question from the bank.", new JsonObject { ["question_id"] = Int("Id from list_questions") }, "question_id"));
            tools.Add(Tool("add_class_note", "Add class notes to a topic. Students must open and tick them before the quiz unlocks, and they get a notification.",
                new JsonObject { ["topic"] = topic(), ["title"] = Str("Title of the notes"), ["body"] = Str("The notes, up to 8000 characters") }, "topic", "title", "body"));
            tools.Add(Tool("list_student_questions", "Questions (doubts) that students asked about topics.",
                new JsonObject { ["only_unanswered"] = Bool("true = only questions without an answer (default true)"), ["topic"] = Str("Optional topic id or title") }));
            tools.Add(Tool("answer_student_question", "Answer a student's question. The student gets a notification with the answer.",
                new JsonObject { ["question_id"] = Int("Id from list_student_questions"), ["answer"] = Str("The answer for the student") }, "question_id", "answer"));
            tools.Add(Tool("send_announcement", "Send a notification to every student.",
                new JsonObject { ["title"] = Str("Short title"), ["message"] = Str("The message") }, "title", "message"));
            tools.Add(Tool("list_classes", "Live classes of the last 14 days and the upcoming ones, with their id, teacher, time and seats booked.", new JsonObject()));
            tools.Add(Tool("class_attendance", "Who attended a live class, for how long, and who booked but did not come.",
                new JsonObject { ["class_id"] = Int("Id from list_classes") }, "class_id"));
            tools.Add(Tool("list_assignments", "All assignments with id, topic, due date, marks and how many students handed in and were marked.", new JsonObject()));
            tools.Add(Tool("assignment_report", "For one assignment: every student, whether they handed in (on time or late), their answer text, and marks and feedback.",
                new JsonObject { ["assignment_id"] = Int("Id from list_assignments") }, "assignment_id"));
            tools.Add(Tool("create_assignment", "Give a new assignment to every student. Students get a notification.",
                new JsonObject
                {
                    ["topic"] = topic(),
                    ["title"] = Str("Short title"),
                    ["instructions"] = Str("What the students must do, up to 4000 characters"),
                    ["due"] = Str("Due date and time in the teacher's local time, format yyyy-MM-dd HH:mm, for example 2026-12-24 23:59"),
                    ["max_marks"] = Int("Total marks, 1 to 100 (default 10)"),
                    ["block_claude"] = Bool("true = students cannot use Claude until they hand in (default true)"),
                    ["allow_late"] = Bool("true = late work is accepted and marked as late (default true)")
                }, "topic", "title", "instructions", "due"));
            tools.Add(Tool("grade_submission", "Give marks and feedback for one student's work. The student gets a notification. Only do this when the teacher asks.",
                new JsonObject
                {
                    ["submission_id"] = Int("Id from assignment_report"),
                    ["marks"] = Int("Marks, from 0 to the assignment's maximum"),
                    ["feedback"] = Str("Short, kind and useful feedback for the student")
                }, "submission_id", "marks"));
        }
        else
        {
            tools.Add(Tool("my_progress", "Your XP, level, streak and the state of every topic.", new JsonObject()));
            tools.Add(Tool("study_topic", "Read the lesson text and class notes of an unlocked topic so you can study it. Quiz questions are never included.",
                new JsonObject { ["topic"] = topic() }, "topic"));
            tools.Add(Tool("ask_teacher", "Send a question about a topic to your teachers. You get a notification when they answer.",
                new JsonObject { ["topic"] = topic(), ["question"] = Str("Your question, at least 10 characters") }, "topic", "question"));
            tools.Add(Tool("my_questions", "Your questions to the teachers and their answers.", new JsonObject()));
        }
        return tools;
    }

    // ===================================================== tool calls =====================================================
    private async Task<JsonObject> CallToolAsync(JsonObject args)
    {
        string name = args["name"]?.GetValue<string>() ?? "";
        JsonObject a = args["arguments"] as JsonObject ?? new JsonObject();

        if (!IsStaff && await _app.HasActiveQuizAsync(_user.Id))
            return Text("SkillTree is locked while your quiz is running. Finish the quiz in the app first. Claude cannot help during a quiz.", true);

        if (!IsStaff)
        {
            Assignment? open = await _app.GetBlockingAssignmentAsync(_user.Id);
            if (open != null)
                return Text("Claude is switched off for you until you hand in the assignment \"" + open.Title + "\" (due " +
                            open.DueAt.ToLocalTime().ToString("ddd d MMM, HH:mm") + "). Your teacher turned this on so that the work is your own. " +
                            "Hand it in from Assignments in SkillTree, then Claude works again.", true);
        }

        try
        {
            string text = (IsStaff, name) switch
            {
                (true, "list_topics") => await ListTopicsAsync(),
                (true, "class_report") => await ClassReportAsync(),
                (true, "student_report") => await StudentReportAsync(S(a, "student")),
                (true, "topic_report") => await TopicReportAsync(await TopicAsync(a)),
                (true, "list_questions") => await ListQuestionsAsync(await TopicAsync(a)),
                (true, "add_questions") => await AddQuestionsAsync(await TopicAsync(a), a["questions"] as JsonArray),
                (true, "update_question") => await UpdateQuestionAsync(a),
                (true, "delete_question") => await DeleteQuestionAsync(I(a, "question_id")),
                (true, "add_class_note") => Done(await _app.AddNoteAsync((await TopicAsync(a)).Id, S(a, "title"), S(a, "body")), "Notes added. Students were notified."),
                (true, "list_student_questions") => await ListDoubtsAsync(a),
                (true, "answer_student_question") => Done(await _app.AnswerDoubtAsync(I(a, "question_id"), S(a, "answer")), "Answer saved. The student was notified."),
                (true, "send_announcement") => Done(await _app.AnnounceAsync(S(a, "title"), S(a, "message")), "Announcement sent to every student."),
                (true, "list_classes") => await ListClassesAsync(),
                (true, "class_attendance") => await ClassAttendanceAsync(I(a, "class_id")),
                (true, "list_assignments") => await ListAssignmentsAsync(),
                (true, "assignment_report") => await AssignmentReportAsync(I(a, "assignment_id")),
                (true, "create_assignment") => await CreateAssignmentAsync(a),
                (true, "grade_submission") => Done(await _app.GradeAsync(I(a, "submission_id"), I(a, "marks"), S(a, "feedback")), "Marks saved. The student was notified."),
                (false, "my_progress") => await MyProgressAsync(),
                (false, "study_topic") => await StudyTopicAsync(await TopicAsync(a)),
                (false, "ask_teacher") => Done(await _app.AskDoubtAsync((await TopicAsync(a)).Id, S(a, "question")), "Your question was sent to the teachers."),
                (false, "my_questions") => await MyDoubtsAsync(),
                _ => throw new ToolError("Unknown tool for your role: " + name)
            };
            return Text(text, false);
        }
        catch (ToolError e)
        {
            return Text(e.Message, true);
        }
    }

    private sealed class ToolError : Exception
    {
        public ToolError(string message) : base(message) { }
    }

    private static JsonObject Text(string text, bool isError) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = isError
    };

    private static string Done(string error, string ok) => error == "" ? ok : throw new ToolError(error);

    private static string S(JsonObject a, string key)
    {
        JsonNode? n = a[key];
        if (n == null) return "";
        return n is JsonValue v && v.TryGetValue(out string? text) ? text ?? "" : n.ToJsonString().Trim('"');
    }

    private static int I(JsonObject a, string key)
    {
        JsonNode? n = a[key];
        if (n is JsonValue v)
        {
            if (v.TryGetValue(out int i)) return i;
            if (v.TryGetValue(out string? s) && int.TryParse(s, out int j)) return j;
        }
        throw new ToolError("Please give a number for " + key + ".");
    }

    private async Task<Topic> TopicAsync(JsonObject a)
    {
        string wanted = S(a, "topic").Trim();
        List<Topic> topics = await _db.GetTopicsAsync();
        Topic? found = int.TryParse(wanted, out int id) ? topics.FirstOrDefault(t => t.Id == id) : null;
        found ??= topics.FirstOrDefault(t => t.Title.Equals(wanted, StringComparison.OrdinalIgnoreCase));
        List<Topic> partial = topics.Where(t => wanted != "" && t.Title.Contains(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        if (found == null && partial.Count == 1) found = partial[0];
        if (found != null) return found;
        if (partial.Count > 1) throw new ToolError("More than one topic matches \"" + wanted + "\": " + string.Join(", ", partial.Select(t => t.Id + " " + t.Title)));
        throw new ToolError("No topic matches \"" + wanted + "\". Topics: " + string.Join(", ", topics.Select(t => t.Id + " " + t.Title)));
    }

    // ----------------------------------------------- teacher tools -----------------------------------------------
    private async Task<string> ListTopicsAsync()
    {
        List<Topic> topics = await _db.GetTopicsAsync();
        Dictionary<int, int> bank = await _db.CountQuestionsAsync();
        List<TopicFile> files = await _db.GetFilesOfAllTopicsAsync();
        List<TopicNote> notes = await _db.GetNotesOfAllTopicsAsync();
        List<Progress> progress = await _db.GetAllProgressAsync();

        StringBuilder sb = new("| Id | Topic | Week | Needs | Questions in bank | PDFs | Notes | Students completed |\n|---|---|---|---|---|---|---|---|\n");
        foreach (Topic t in topics)
        {
            string needs = t.Needs.Count == 0 ? "-" : string.Join(", ", t.Needs);
            sb.Append($"| {t.Id} | {t.Title} | {t.WeekLabel} | {needs} | {bank.GetValueOrDefault(t.Id)} | {files.Count(f => f.TopicId == t.Id)} | {notes.Count(n => n.TopicId == t.Id)} | {progress.Count(p => p.TopicId == t.Id && p.IsCompleted)} |\n");
        }
        sb.Append("\nEach quiz asks " + SkillTreeService.QuizSize + " random questions from the bank; pass mark " + SkillTreeService.PassPercent + "%.");
        return sb.ToString();
    }

    private async Task<string> ClassReportAsync()
    {
        List<StudentReportRow> rows = await _app.GetClassReportAsync();
        if (rows.Count == 0) return "There are no students yet.";
        StringBuilder sb = new($"Class report, {rows.Count} students\n\n| Student | Completed | Overall | XP | Level | Quiz attempts (passed / cancelled) | Assignments handed in | Avg marks | Classes attended | Last active | Stuck |\n|---|---|---|---|---|---|---|---|---|---|---|\n");
        foreach (StudentReportRow r in rows)
        {
            sb.Append($"| {r.Name} | {r.Completed}/{r.TotalTopics} | {r.Overall}% | {r.Xp} | {r.Level} | {r.Attempts} ({r.Passed} / {r.Cancelled}) | {r.AssignmentsDone}/{r.AssignmentsGiven} | {(r.MarksPercent == null ? "-" : r.MarksPercent + "%")} | {r.ClassesAttended}/{r.ClassesBooked} | {r.LastActive?.ToLocalTime().ToString("d MMM HH:mm") ?? "-"} | {(r.Stuck == "" ? "-" : r.Stuck)} |\n");
        }
        return sb.ToString();
    }

    private async Task<string> StudentReportAsync(string wanted)
    {
        wanted = wanted.Trim();
        List<User> students = await _app.GetStudentsAsync();
        List<User> matches = students.Where(s => s.Email.Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) matches = students.Where(s => wanted != "" && (s.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase) || s.Email.Contains(wanted, StringComparison.OrdinalIgnoreCase))).ToList();
        if (matches.Count == 0) throw new ToolError("No student matches \"" + wanted + "\".");
        if (matches.Count > 1) throw new ToolError("Several students match: " + string.Join(", ", matches.Select(s => s.Name)) + ". Please be more exact.");

        User st = matches[0];
        StudentStats stats = await _app.GetStatsAsync(st.Id);
        Dictionary<int, string> states = await _app.GetStatesAsync(st.Id);
        List<Attempt> attempts = (await _db.GetAllAttemptsAsync()).Where(x => x.UserId == st.Id).ToList();

        StringBuilder sb = new($"{st.Name}\nXP {stats.Xp}, level {stats.Level}, streak {stats.Streak} days, {stats.Completed} topics completed, overall {await _app.GetOverallPercentAsync(st.Id)}%.\n\n");
        sb.Append("| Topic | State | Reading | Attempts | Best | Cancelled | Last attempt |\n|---|---|---|---|---|---|---|\n");
        foreach (Topic t in await _db.GetTopicsAsync())
        {
            ReadingSummary reading = await _app.GetReadingAsync(st.Id, t.Id);
            List<Attempt> mine = attempts.Where(x => x.TopicId == t.Id).ToList();
            string best = mine.Count == 0 ? "-" : mine.Max(x => x.Score) + "/" + mine.First().Total;
            sb.Append($"| {t.Title} | {states.GetValueOrDefault(t.Id, "locked")} | {reading.Done}/{reading.Required} | {mine.Count} | {best} | {mine.Count(x => x.Cancelled)} | {(mine.Count == 0 ? "-" : mine.Max(x => x.At).ToLocalTime().ToString("d MMM HH:mm"))} |\n");
        }
        foreach (Attempt c in attempts.Where(x => x.Cancelled).OrderByDescending(x => x.At).Take(5))
            sb.Append($"\nCancelled on {c.At.ToLocalTime():d MMM HH:mm}: {c.Note}");
        return sb.ToString();
    }

    private async Task<string> TopicReportAsync(Topic topic)
    {
        List<ReadingRow> rows = await _app.GetReadingRowsAsync(topic.Id);
        if (rows.Count == 0) return "There are no students yet.";
        StringBuilder sb = new($"{topic.Title}: reading and quiz status\n\n| Student | Lesson pages | Teacher files ticked | Quiz | Attempts | Cancelled |\n|---|---|---|---|---|---|\n");
        foreach (ReadingRow r in rows)
            sb.Append($"| {r.StudentName} | {r.PagesRead}/{r.PageCount}{(r.ReadAt != null ? " (marked read)" : "")} | {r.ItemsRead}/{r.ItemsTotal} | {r.QuizText} | {r.Attempts} | {r.Cancelled} |\n");
        return sb.ToString();
    }

    private async Task<string> ListQuestionsAsync(Topic topic)
    {
        List<Question> bank = await _db.GetQuestionsAsync(topic.Id);
        if (bank.Count == 0) return topic.Title + " has no questions yet. Use add_questions.";
        StringBuilder sb = new($"{topic.Title}: {bank.Count} questions in the bank (each quiz asks {SkillTreeService.QuizSize}).\n");
        foreach (Question q in bank)
        {
            sb.Append($"\n[{q.Id}] ({q.Source}) {q.Text}\n");
            for (int i = 0; i < 4; i++) sb.Append($"   {(char)('A' + i)}) {q.Options[i]}{(i == q.Correct ? "   <- correct" : "")}\n");
        }
        return sb.ToString();
    }

    private async Task<string> AddQuestionsAsync(Topic topic, JsonArray? items)
    {
        if (items == null || items.Count == 0) throw new ToolError("Give at least one question.");
        List<string> existing = (await _db.GetQuestionsAsync(topic.Id)).Select(q => Normal(q.Text)).ToList();
        int added = 0;
        List<string> skipped = new();

        foreach (JsonNode? node in items.Take(50))
        {
            if (node is not JsonObject q) { skipped.Add("an item that is not a question object"); continue; }
            string text = S(q, "question");
            List<string> options = (q["options"] as JsonArray)?.Select(o => o?.ToString() ?? "").ToList() ?? new List<string>();
            int correct;
            try { correct = I(q, "correct_index"); } catch (ToolError) { correct = -1; }

            string error = SkillTreeService.CheckQuestion(text, options, correct);
            if (error == "" && existing.Contains(Normal(text))) error = "already in the bank";
            if (error != "") { skipped.Add("\"" + Short(text) + "\": " + error); continue; }

            error = await _app.SaveQuestionAsync(topic.Id, 0, text, options, correct, "ai");
            if (error != "") { skipped.Add("\"" + Short(text) + "\": " + error); continue; }
            existing.Add(Normal(text));
            added++;
        }

        int total = (await _db.GetQuestionsAsync(topic.Id)).Count;
        string result = $"Added {added} question(s) to {topic.Title}. The bank now has {total} questions.";
        if (skipped.Count > 0) result += "\nSkipped " + skipped.Count + ":\n- " + string.Join("\n- ", skipped);
        return result;
    }

    private static string Normal(string text) => new string(text.ToLower().Where(char.IsLetterOrDigit).ToArray());
    private static string Short(string text) => text.Length > 60 ? text[..60] + "…" : text;

    private async Task<string> UpdateQuestionAsync(JsonObject a)
    {
        int id = I(a, "question_id");
        Question? q = await _db.GetQuestionAsync(id);
        if (q == null) throw new ToolError("Question " + id + " does not exist.");

        string text = S(a, "question");
        List<string> options = (a["options"] as JsonArray)?.Select(o => o?.ToString() ?? "").ToList() ?? q.Options;
        int correct = a["correct_index"] != null ? I(a, "correct_index") : q.Correct;
        return Done(await _app.SaveQuestionAsync(q.TopicId, id, text == "" ? q.Text : text, options, correct), "Question " + id + " updated.");
    }

    private async Task<string> DeleteQuestionAsync(int id)
    {
        Question? q = await _db.GetQuestionAsync(id);
        if (q == null) throw new ToolError("Question " + id + " does not exist.");
        return Done(await _app.DeleteQuestionAsync(id), "Question " + id + " deleted.");
    }

    private async Task<string> ListDoubtsAsync(JsonObject a)
    {
        bool onlyOpen = a["only_unanswered"] is not JsonValue v || !v.TryGetValue(out bool b) || b;
        int topicId = S(a, "topic") == "" ? 0 : (await TopicAsync(a)).Id;
        List<DoubtRow> rows = await _app.GetDoubtsAsync(topicId, onlyOpen);
        if (rows.Count == 0) return onlyOpen ? "No unanswered student questions." : "No student questions yet.";

        StringBuilder sb = new();
        foreach (DoubtRow r in rows)
        {
            sb.Append($"[{r.Doubt.Id}] {r.StudentName} about {r.TopicTitle}, {r.Doubt.CreatedAt.ToLocalTime():d MMM HH:mm}:\n{r.Doubt.Text}\n");
            sb.Append(r.Doubt.IsAnswered ? $"Answer by {r.TeacherName}: {r.Doubt.Answer}\n\n" : "Not answered yet.\n\n");
        }
        return sb.ToString();
    }

    private async Task<string> ListClassesAsync()
    {
        List<LiveSession> classes = (await _app.GetClassesAsync()).Where(c => c.StartTime > DateTime.UtcNow.AddDays(-14)).OrderBy(c => c.StartTime).ToList();
        if (classes.Count == 0) return "No live classes in the last 14 days and none planned.";
        StringBuilder sb = new("| Id | Class | Topic | Teacher | Starts | Seats | When |\n|---|---|---|---|---|---|---|\n");
        foreach (LiveSession c in classes)
            sb.Append($"| {c.Id} | {c.Title} | {c.TopicTitle} | {c.TeacherName} | {c.StartTime.ToLocalTime():ddd d MMM HH:mm} | {c.Taken}/{c.Capacity} | {(SkillTreeService.IsLive(c) ? "live now" : c.StartTime < DateTime.UtcNow ? "past" : "upcoming")} |\n");
        return sb.ToString();
    }

    private async Task<string> ClassAttendanceAsync(int classId)
    {
        AttendanceReport? report = await _app.GetAttendanceReportAsync(classId);
        if (report == null) throw new ToolError("Class " + classId + " does not exist, or it belongs to another teacher.");
        LiveSession c = report.Session;
        StringBuilder sb = new($"{c.Title} ({c.TopicTitle}), {c.StartTime.ToLocalTime():ddd d MMM HH:mm}\n{report.Present} present out of {report.Rows.Count} students; the teacher was in the room for {report.TeacherMinutes} min.\n\n");
        if (report.Rows.Count == 0) return sb + "Nobody booked or joined this class.";
        sb.Append("| Student | Booked | Present | Minutes | Times joined |\n|---|---|---|---|---|\n");
        foreach (AttendanceRow r in report.Rows)
            sb.Append($"| {r.Name} | {(r.Booked ? "yes" : "no")} | {(r.Present ? "yes" : "NO")} | {r.Minutes} | {r.Joins} |\n");
        return sb.ToString();
    }

    private async Task<string> ListAssignmentsAsync()
    {
        List<Assignment> list = await _app.GetAssignmentsAsync();
        if (list.Count == 0) return "No assignments yet. Use create_assignment.";
        int students = (await _app.GetStudentsAsync()).Count;
        StringBuilder sb = new("| Id | Assignment | Topic | Teacher | Due | Marks | Handed in | Marked | Claude off until handed in |\n|---|---|---|---|---|---|---|---|---|\n");
        foreach (Assignment x in list)
            sb.Append($"| {x.Id} | {x.Title} | {x.TopicTitle} | {x.TeacherName} | {x.DueAt.ToLocalTime():ddd d MMM HH:mm}{(x.IsOpen ? "" : " (closed)")} | {x.MaxMarks} | {x.Submitted}/{students} | {x.Graded} | {(x.BlockClaude ? "yes" : "no")} |\n");
        return sb.ToString();
    }

    private async Task<string> AssignmentReportAsync(int id)
    {
        Assignment? x = await _app.GetAssignmentAsync(id);
        if (x == null) throw new ToolError("Assignment " + id + " does not exist.");
        StringBuilder sb = new($"# {x.Title} ({x.TopicTitle}), due {x.DueAt.ToLocalTime():ddd d MMM HH:mm}, {x.MaxMarks} marks\n\nInstructions:\n{x.Instructions}\n");
        foreach (SubmissionRow r in await _app.GetSubmissionRowsAsync(id))
        {
            Submission? w = r.Submission;
            if (w == null) { sb.Append($"\n## {r.StudentName}: not handed in\n"); continue; }
            sb.Append($"\n## {r.StudentName}: submission {w.Id}, {w.SubmittedAt.ToLocalTime():d MMM HH:mm}{(w.IsLate ? " (LATE)" : "")}");
            sb.Append(w.IsGraded ? $", marked {w.Marks}/{x.MaxMarks}\n" : ", not marked yet\n");
            if (w.HasFile) sb.Append($"Attached file: {w.FileName} (open it in SkillTree)\n");
            if (w.Text != "") sb.Append("Answer:\n" + (w.Text.Length > 3000 ? w.Text[..3000] + "\n[cut]" : w.Text) + "\n");
            if (w.Feedback != "") sb.Append("Feedback: " + w.Feedback + "\n");
        }
        return sb.ToString();
    }

    private async Task<string> CreateAssignmentAsync(JsonObject a)
    {
        string dueText = S(a, "due").Trim();
        if (!DateTime.TryParseExact(dueText, new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-dd H:mm", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd" },
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out DateTime due))
            throw new ToolError("Please give the due date as yyyy-MM-dd HH:mm, for example 2026-12-24 23:59.");
        if (dueText.Length == 10) due = due.AddHours(23).AddMinutes(59);

        AssignmentForm form = new AssignmentForm
        {
            TopicId = (await TopicAsync(a)).Id,
            Title = S(a, "title"),
            Instructions = S(a, "instructions"),
            Due = due,
            MaxMarks = a["max_marks"] == null ? 10 : I(a, "max_marks"),
            BlockClaude = a["block_claude"] is not JsonValue b1 || !b1.TryGetValue(out bool block) || block,
            AllowLate = a["allow_late"] is not JsonValue b2 || !b2.TryGetValue(out bool late) || late
        };
        var result = await _app.CreateAssignmentAsync(form, "", "");
        if (result.Error != "") throw new ToolError(result.Error);
        return $"Assignment {result.Id} \"{form.Title.Trim()}\" was given to every student, due {due:ddd d MMM, HH:mm}. Students were notified.";
    }

    // ----------------------------------------------- student tools -----------------------------------------------
    private async Task<string> MyProgressAsync()
    {
        StudentStats stats = await _app.GetStatsAsync(_user.Id);
        Dictionary<int, string> states = await _app.GetStatesAsync(_user.Id);
        StringBuilder sb = new($"XP {stats.Xp}, level {stats.Level}, streak {stats.Streak} days, {stats.Completed} topics completed.\n\n| Id | Topic | State |\n|---|---|---|\n");
        foreach (Topic t in await _db.GetTopicsAsync())
            sb.Append($"| {t.Id} | {t.Title} | {states.GetValueOrDefault(t.Id, "locked")} |\n");
        return sb.ToString();
    }

    private async Task<string> StudyTopicAsync(Topic topic)
    {
        if (await _app.StateOfAsync(_user.Id, topic.Id) == "locked")
        {
            List<Missing> missing = await _app.GetMissingAsync(_user.Id, topic);
            throw new ToolError(topic.Title + " is still locked. Complete first: " + string.Join(", ", missing.Select(m => m.Topic.Title)) + ".");
        }

        StringBuilder sb = new($"# {topic.Title}\n{topic.Description}\n");
        List<LessonPage> pages = await _db.GetPagesAsync(topic.Id);
        if (pages.Count > 0)
        {
            sb.Append("\n## Lesson\n");
            foreach (LessonPage p in pages) sb.Append($"\n### {p.Heading}\n{p.Body}\n");
        }
        List<TopicNote> notes = await _db.GetNotesAsync(topic.Id);
        foreach (TopicNote n in notes) sb.Append($"\n## Class notes: {n.Title}\n{n.Body}\n");
        List<TopicFile> files = await _db.GetFilesAsync(topic.Id);
        if (files.Count > 0) sb.Append("\nPDFs from the teacher (open them in SkillTree): " + string.Join(", ", files.Select(f => f.Title)) + ".\n");

        ReadingSummary reading = await _app.GetReadingAsync(_user.Id, topic.Id);
        sb.Append($"\nReminder: to unlock the quiz, read and tick every material in the app ({reading.Done} of {reading.Required} done). Quiz questions are not available here.");
        return sb.ToString();
    }

    private async Task<string> MyDoubtsAsync()
    {
        List<DoubtRow> rows = await _app.GetDoubtsAsync(0, false);
        if (rows.Count == 0) return "You have not asked any questions yet.";
        StringBuilder sb = new();
        foreach (DoubtRow r in rows)
            sb.Append($"{r.TopicTitle}, {r.Doubt.CreatedAt.ToLocalTime():d MMM}: {r.Doubt.Text}\n{(r.Doubt.IsAnswered ? "Answer from " + r.TeacherName + ": " + r.Doubt.Answer : "Waiting for an answer.")}\n\n");
        return sb.ToString();
    }
}
