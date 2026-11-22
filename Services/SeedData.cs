using SkillTree.Models;

namespace SkillTree.Services;

// Data written into the database on the first run:
// the Super Admin account and the 12 topics (PDF pages and a 5 question quiz each).
public static class SeedData
{
    // login of the Super Admin
    public const string AdminEmail = "admin@gmail.com";
    public const string AdminPassword = "123456";

    public static async Task LoadAsync(Database db)
    {
        await db.AddPathAsync(1, "Visual Programming (CS-382L)", "Master C#, Blazor, ADO.NET and EF Core through sequential unlocks.");

        // the only account at the start: the Super Admin. Teachers are added by the admin, students register themselves.
        await db.AddUserAsync(1, "System Admin", AdminEmail, "Super Admin", AdminPassword);

        await SeedTopics(db);

        // optional material of Blazor Fundamentals (not required to finish the topic)
        await db.AddMaterialAsync(3, "Blazor crash course", "Video", "Video - 25 min - optional", false);
        await db.AddMaterialAsync(3, "Blazor: A Beginner's Guide", "Book", "Book - Chapters 1 to 3 - optional", false);
    }

    // ---------------------------------------------------------------- topics, material and quiz questions
    // AddTopic(db, id, title, week, description, "ids of the topics it needs, with commas")
    // AddPage(db, topicId, pageNumber, heading, text)
    // AddQuestion(db, topicId, question, option1, option2, option3, option4, number of the right option 0-3)
    private static async Task SeedTopics(Database db)
    {
        await AddTopic(db, 1, "C# OOP Basics", "Week 1", "Classes, objects, encapsulation, inheritance and polymorphism.", "");
        await AddPage(db, 1, 1, "Classes and objects", "A class is a blueprint and an object is a real thing made from it with the new keyword. Fields hold the state of an object and methods describe its behaviour. Two objects of the same class keep their own separate state.");
        await AddPage(db, 1, 2, "Encapsulation and properties", "Keep fields private and expose them through properties, so outside code cannot store an invalid value. A property can validate inside its setter, and a private set lets only the class itself change the value. A constructor makes sure an object starts with valid data.");
        await AddPage(db, 1, 3, "Inheritance and polymorphism", "A derived class such as Student : User reuses the members of its base class. Mark a base method virtual and replace it with override, so the correct version runs for the real object. An interface is a contract: every class that implements it must provide the listed members.");
        await AddQuestion(db, 1, "Which keyword creates an object from a class?", "new", "this", "static", "base", 0);
        await AddQuestion(db, 1, "What is the best way to stop other code from storing a negative Amount?", "Make the field public", "Private field with a property that validates", "Make the field static", "Make the field const", 1);
        await AddQuestion(db, 1, "In 'class Student : User', Student is the...", "Base class", "Derived class", "Interface", "Namespace", 1);
        await AddQuestion(db, 1, "Which keyword lets a derived class replace a virtual method of its base class?", "sealed", "readonly", "override", "const", 2);
        await AddQuestion(db, 1, "What does an interface define?", "Fields with values", "A database table", "A UI layout", "A contract of members a class must provide", 3);

        await AddTopic(db, 2, "HTML, CSS and Bootstrap", "Week 2", "Page structure, styling and responsive layouts.", "");
        await AddPage(db, 2, 1, "HTML structure", "HTML describes the content of a page with elements such as headings, paragraphs, links, forms and tables. The anchor tag a creates a link and the form tag collects user input.");
        await AddPage(db, 2, 2, "CSS selectors and the box model", "CSS styles elements. A class selector starts with a dot, for example .card, and an id selector starts with a hash. Every element is a box made of content, padding, border and margin.");
        await AddPage(db, 2, 3, "Bootstrap grid and components", "Bootstrap gives ready-made classes. Its grid has 12 columns per row and adapts to the screen size. Classes such as btn btn-primary, card, navbar and table style common components.");
        await AddQuestion(db, 2, "Which HTML tag creates a hyperlink?", "<link>", "<a>", "<href>", "<nav>", 1);
        await AddQuestion(db, 2, "Which CSS selector targets all elements with the class 'card'?", ".card", "#card", "card", "*card", 0);
        await AddQuestion(db, 2, "How many columns does the Bootstrap grid have per row?", "6", "10", "12", "16", 2);
        await AddQuestion(db, 2, "Which classes make a blue Bootstrap button?", "button blue", "btn-blue", "primary-button", "btn btn-primary", 3);
        await AddQuestion(db, 2, "What does a 'responsive' layout mean?", "It loads faster", "It adapts to different screen sizes", "It uses JavaScript only", "It has animations", 1);

        await AddTopic(db, 3, "Blazor Fundamentals", "Week 3", "Razor components, parameters and the project structure.", "1,2");
        await AddPage(db, 3, 1, "Razor components", "A Blazor component is a .razor file that mixes HTML and C#. The @code block holds the C# logic and @onclick connects a button to a method. Components are used like HTML tags, for example <Counter />.");
        await AddPage(db, 3, 2, "Parameters and routing", "The [Parameter] attribute lets a parent pass data into a child component. The @page directive makes a component a page with its own URL. Every instance of a component keeps its own state.");
        await AddPage(db, 3, 3, "Project structure", "Program.cs starts the app, App.razor is the root component and contains the router. MainLayout.razor wraps every page and @Body is the place where the current page is shown.");
        await AddQuestion(db, 3, "What is the file extension of a Blazor component?", ".cshtml", ".blazor", ".razor", ".html", 2);
        await AddQuestion(db, 3, "Which attribute receives data from a parent component?", "[Parameter]", "[Inject]", "[Route]", "[Bind]", 0);
        await AddQuestion(db, 3, "Which directive makes a component reachable by a URL?", "@route", "@page", "@url", "@layout", 1);
        await AddQuestion(db, 3, "What is @Body in MainLayout.razor?", "The page title", "A database call", "A CSS class", "The place where the current page is rendered", 3);
        await AddQuestion(db, 3, "Two Counter components are on the same page. What happens to their counts?", "They share one count", "Each keeps its own state", "Only the first works", "They reset each other", 1);

        await AddTopic(db, 4, "Blazor Forms", "Week 4", "Data binding, EventCallback and form validation.", "3");
        await AddPage(db, 4, 1, "One-way and two-way binding", "Showing a value with @Title is one-way binding. Using @bind on an input is two-way binding: typing updates the variable and changing the variable updates the input. @bind-value:event=\"oninput\" updates on every keystroke.");
        await AddPage(db, 4, 2, "EventCallback", "A child component cannot call its parent directly. It declares an EventCallback<T> parameter and invokes it, and the parent decides what to do, for example remove an item or navigate.");
        await AddPage(db, 4, 3, "Forms and validation", "EditForm with DataAnnotationsValidator checks rules such as [Required] and [StringLength] before the form is submitted. A CascadingValue passes a value to all child components below it.");
        await AddQuestion(db, 4, "Which attribute gives two-way binding on an input?", "@bind", "@onclick", "@ref", "@key", 0);
        await AddQuestion(db, 4, "How does a child component notify its parent?", "By changing the parent's variable", "By calling NavigateTo", "With an EventCallback parameter", "With a static field", 2);
        await AddQuestion(db, 4, "What does @bind-value:event=\"oninput\" change?", "The input type", "The variable updates on every keystroke", "The input becomes read-only", "The page reloads", 1);
        await AddQuestion(db, 4, "One-way binding means...", "The user cannot see the value", "The value is saved in a database", "The input updates two variables", "The component shows a value but the UI does not change it", 3);
        await AddQuestion(db, 4, "Which feature passes a value to all child components below?", "CascadingValue", "Parameter", "NavLink", "Layout", 0);

        await AddTopic(db, 5, "Blazor Navigation", "Week 5-6", "Routing, route parameters, NavLink and query parameters.", "3");
        await AddPage(db, 5, 1, "Routes and route parameters", "@page \"/courses/{Id:int}\" maps the last part of the URL to a parameter named Id and requires an integer. The route constraint does not check that the record exists, so the page must still look it up and show a clear message when it is missing.");
        await AddPage(db, 5, 2, "NavLink and NavigationManager", "NavLink works like a normal link but adds the active CSS class when it matches the current URL. To move to another page from code, inject NavigationManager and call NavigateTo.");
        await AddPage(db, 5, 3, "Query parameters", "A URL such as /courses?name=ai&semester=5 carries filters. A component reads them with [SupplyParameterFromQuery]. Use Uri.EscapeDataString for text values.");
        await AddQuestion(db, 5, "Which route template accepts only an integer Id?", "/courses/{Id}", "/courses/{int Id}", "/courses/{Id:int}", "/courses/Id:int", 2);
        await AddQuestion(db, 5, "How do you change the page from C# code?", "NavigationManager.NavigateTo()", "Response.Redirect()", "Window.Open()", "Router.Go()", 0);
        await AddQuestion(db, 5, "Which attribute reads a value from the query string?", "[Parameter]", "[Inject]", "[CascadingParameter]", "[SupplyParameterFromQuery]", 3);
        await AddQuestion(db, 5, "What extra thing does NavLink do compared to a normal link?", "It opens a new tab", "It adds an active CSS class on the matching URL", "It caches the page", "It checks permissions", 1);
        await AddQuestion(db, 5, "Does the :int constraint prove that course 999 exists?", "Yes, always", "Yes, if the page is public", "No, the page must still check the service", "Only in Development", 2);

        await AddTopic(db, 6, "ADO.NET", "Week 7-8", "Connection, command, parameterized queries and readers.", "1");
        await AddPage(db, 6, 1, "Connection and command", "ADO.NET is the data access technology of .NET. A connection class (SqlConnection, or NpgsqlConnection for PostgreSQL) opens the link to the database and a command class holds the SQL text. The connection string lives in appsettings.json.");
        await AddPage(db, 6, 2, "Parameterized queries", "Never build SQL by joining user input into the text. Use parameters such as @Name and add their values to the command. This stops SQL injection.");
        await AddPage(db, 6, 3, "Running commands", "ExecuteNonQuery runs INSERT, UPDATE and DELETE, ExecuteScalar returns one value such as a COUNT, and ExecuteReader reads rows one by one. Use async methods and await using so the connection is closed and the page stays responsive.");
        await AddQuestion(db, 6, "Why do we use parameters in SQL commands?", "They make queries shorter", "They prevent SQL injection", "They create tables", "They are required for SELECT only", 1);
        await AddQuestion(db, 6, "Which method runs INSERT, UPDATE and DELETE?", "ExecuteNonQuery", "ExecuteScalar", "ExecuteReader", "ExecuteRows", 0);
        await AddQuestion(db, 6, "Which method is best to get a single value such as a COUNT?", "ExecuteNonQuery", "ExecuteReader", "ExecuteScalar", "ExecuteTable", 2);
        await AddQuestion(db, 6, "Where should the connection string be stored?", "Inside every SQL command", "In the page markup", "In a CSS file", "In appsettings.json, read once through configuration", 3);
        await AddQuestion(db, 6, "What does 'await using' on a connection do?", "Makes the query faster", "Closes and disposes the connection when the method ends", "Opens two connections", "Creates the table", 1);

        await AddTopic(db, 7, "SOLID and Dependency Injection", "Week 9", "SRP, OCP, LSP, ISP, DIP and services in .NET.", "1");
        await AddPage(db, 7, 1, "The five principles", "S: a class has one reason to change. O: add new behaviour without editing old code. L: a derived class can replace its base class. I: many small interfaces are better than one big one. D: depend on abstractions, not on concrete classes.");
        await AddPage(db, 7, 2, "Services and interfaces", "Pages should not contain data code. Move it into a service class that implements an interface such as IConceptService. The page only knows the interface, so the implementation can be changed later without touching the page.");
        await AddPage(db, 7, 3, "Dependency Injection", "Register a service in Program.cs, for example builder.Services.AddScoped<IConceptService, ConceptService>(). A page asks for it with @inject and the framework creates it. In Blazor Server a scoped service lives as long as the user's connection.");
        await AddQuestion(db, 7, "What does the S in SOLID stand for?", "Single Responsibility", "Static Binding", "Service Layer", "Simple Syntax", 0);
        await AddQuestion(db, 7, "Which principle says to depend on abstractions, not concrete classes?", "Open/Closed", "Liskov Substitution", "Single Responsibility", "Dependency Inversion", 3);
        await AddQuestion(db, 7, "Where do you register a service for dependency injection?", "In the .razor page", "In appsettings.json", "In Program.cs", "In the CSS file", 2);
        await AddQuestion(db, 7, "What does @inject do in a Razor component?", "Creates a database table", "Asks the DI container for an instance of the service", "Imports a CSS file", "Starts a new thread", 1);
        await AddQuestion(db, 7, "Why use an IConceptService interface instead of the class directly?", "The implementation can be swapped without changing pages", "It makes the app faster", "Interfaces are required by Blazor", "It removes the need for Program.cs", 0);

        await AddTopic(db, 8, "LINQ", "Week 10", "Where, Select, OrderBy, GroupBy and Join.", "1");
        await AddPage(db, 8, 1, "Filtering and projection", "Where keeps only the items that match a condition. Select changes every item into a new shape, for example only the names. First returns the first item and throws if there is none, while FirstOrDefault returns null (or the default value) instead.");
        await AddPage(db, 8, 2, "Sorting", "OrderBy sorts ascending and OrderByDescending sorts descending. ThenBy and ThenByDescending add a second sort key when the first keys are equal.");
        await AddPage(db, 8, 3, "Grouping and joining", "GroupBy splits items into groups that have a Key, and each group can be counted or averaged with Select. Join combines two collections where a key matches, such as Student.DepartmentId and Department.Id.");
        await AddQuestion(db, 8, "What does Where() do?", "Sorts the items", "Filters the items by a condition", "Counts the items", "Joins two lists", 1);
        await AddQuestion(db, 8, "Which method sorts from highest to lowest?", "OrderBy", "ThenBy", "OrderByDescending", "GroupBy", 2);
        await AddQuestion(db, 8, "What does FirstOrDefault return when nothing matches?", "The default value (null for classes)", "An exception", "An empty list", "Zero", 0);
        await AddQuestion(db, 8, "GroupBy returns groups that each have a...", "Count", "Index", "Join", "Key", 3);
        await AddQuestion(db, 8, "Which method is used to show only the names of students?", "Where", "Select", "Take", "Skip", 1);

        await AddTopic(db, 9, "EF Core Basics", "Week 11 and 13", "Code First, DbContext, migrations and CRUD.", "6,7,8");
        await AddPage(db, 9, 1, "Code First", "With Code First you write C# entity classes first and EF Core creates the database from them. A DbContext represents the session with the database and each DbSet<T> property represents a table.");
        await AddPage(db, 9, 2, "Migrations", "A migration records a change of the model. dotnet ef migrations add creates it and dotnet ef database update applies it to the database. The connection string is read from appsettings.json.");
        await AddPage(db, 9, 3, "CRUD and tracking", "Add, Update and Remove change tracked entities and SaveChanges writes them all to the database. For read-only queries use AsNoTracking, which is faster. Use LINQ for filtering and sorting.");
        await AddQuestion(db, 9, "What does 'Code First' mean?", "The database is created by hand first", "Code is written after testing", "C# classes are written first and the database is generated from them", "Only SQL is used", 2);
        await AddQuestion(db, 9, "What does a DbSet<T> property represent?", "A table", "A column", "A connection string", "A migration", 0);
        await AddQuestion(db, 9, "Which command creates a new migration?", "dotnet ef database drop", "dotnet ef migrations add", "dotnet run", "dotnet build", 1);
        await AddQuestion(db, 9, "What does SaveChanges() do?", "Starts the app", "Creates a class", "Closes the browser", "Writes all tracked changes to the database", 3);
        await AddQuestion(db, 9, "When is AsNoTracking useful?", "When inserting data", "When deleting data", "For read-only queries", "For migrations", 2);

        await AddTopic(db, 10, "EF Core Relationships", "Week 12", "One-to-many, many-to-many, keys and navigation properties.", "9");
        await AddPage(db, 10, 1, "Keys and one-to-many", "A primary key identifies a row and a foreign key points to the primary key of another table. One Path has many Topics is a one-to-many relationship. The Topic entity holds PathId and a Path navigation property.");
        await AddPage(db, 10, 2, "Many-to-many", "A topic can need many topics and be needed by many topics. A many-to-many relationship uses a join table, in this project ConceptPrerequisites, with two foreign keys.");
        await AddPage(db, 10, 3, "Loading related data", "Include() loads related data together with the main query (eager loading). Without it, navigation properties stay empty unless you load them explicitly.");
        await AddQuestion(db, 10, "What is a foreign key?", "A password column", "A column that points to the primary key of another table", "A unique file name", "A SQL function", 1);
        await AddQuestion(db, 10, "One Path has many Topics. This is a...", "One-to-many relationship", "Many-to-many relationship", "One-to-one relationship", "Inheritance", 0);
        await AddQuestion(db, 10, "A many-to-many relationship needs...", "Two databases", "A static class", "A stored procedure only", "A join table", 3);
        await AddQuestion(db, 10, "What is a navigation property?", "A menu link", "A route template", "A property that references a related entity", "A CSS class", 2);
        await AddQuestion(db, 10, "What does Include() do?", "Imports a namespace", "Loads related data together with the query", "Deletes related rows", "Creates an index", 1);

        await AddTopic(db, 11, "Blazor and EF Core Integration", "Week 14", "Database-driven pages with services and DI.", "4,5,10");
        await AddPage(db, 11, 1, "Pages use services", "A page never creates a DbContext itself. It injects a service, and the service uses EF Core. This keeps UI, business rules and data access separate and easy to test.");
        await AddPage(db, 11, 2, "CRUD pages", "A typical set of pages lists records, adds a record with a validated form, edits it through a route like /items/{Id:int} and deletes it. After saving, the page reloads its list so the user sees the change.");
        await AddPage(db, 11, 3, "Async and search", "Database calls wait for another process, so use async methods and await them. Search boxes are written with LINQ Where, and EF Core translates it to SQL.");
        await AddQuestion(db, 11, "How should a Blazor page get data from the database?", "By creating a DbContext inside the page", "By reading the CSS file", "Through an injected service", "By calling JavaScript", 2);
        await AddQuestion(db, 11, "What should a page do after successfully saving a new record?", "Reload or update the list so the change is visible", "Restart the server", "Delete the old records", "Nothing", 0);
        await AddQuestion(db, 11, "How is a search filter usually written for EF Core?", "With string concatenated SQL", "With a foreach and break", "With a CSS selector", "With a LINQ Where that EF Core turns into SQL", 3);
        await AddQuestion(db, 11, "Why are database calls async?", "To make the SQL shorter", "So the app is not blocked while waiting for the database", "Because SQL needs it", "To avoid migrations", 1);
        await AddQuestion(db, 11, "CRUD stands for...", "Create, Read, Update, Delete", "Connect, Run, Update, Deploy", "Copy, Rename, Upload, Download", "Create, Render, Undo, Delete", 0);

        await AddTopic(db, 12, "Web API and Security", "Week 15", "REST endpoints, JSON, authentication and authorization.", "11");
        await AddPage(db, 12, 1, "REST and JSON", "A Web API exposes endpoints that use HTTP methods: GET reads data, POST creates, PUT updates and DELETE removes. Data travels as JSON, a simple text format of names and values. Swagger lets you try the endpoints in the browser.");
        await AddPage(db, 12, 2, "Authentication and authorization", "Authentication answers 'who are you?' and authorization answers 'what may you do?'. ASP.NET Core Identity handles login, and roles and permissions decide which pages and endpoints a user may use.");
        await AddPage(db, 12, 3, "Check on the server", "Hiding a button is not security, because anyone can call the API directly. Every page and every endpoint must check the permission on the server. Passwords are stored as hashes, never as plain text.");
        await AddQuestion(db, 12, "Which HTTP method is used to read data?", "POST", "GET", "PUT", "DELETE", 1);
        await AddQuestion(db, 12, "What is JSON?", "A database", "A programming language", "A text format for data", "A web server", 2);
        await AddQuestion(db, 12, "Authentication vs authorization: which is correct?", "Authentication = who you are, authorization = what you may do", "They mean the same", "Authentication = what you may do, authorization = who you are", "Both only apply to passwords", 0);
        await AddQuestion(db, 12, "Why must permissions be checked on the server too?", "To make pages load faster", "Because browsers ignore CSS", "Because JSON is slow", "Hidden buttons do not stop direct API calls", 3);
        await AddQuestion(db, 12, "How should passwords be stored?", "As plain text", "Encrypted with a key in the code", "As hashes", "In the URL", 2);
    }

    // short line under the title on the map, and the estimated hours
    private static readonly Dictionary<int, (string Subtitle, int Hours)> Extra = new()
    {
        { 1, ("Classes, Objects, Inheritance", 3) },
        { 2, ("Layout & Styling", 2) },
        { 3, ("Components & Logic", 2) },
        { 4, ("Binding & Validation", 2) },
        { 5, ("Routing & Layouts", 2) },
        { 6, ("Database Access", 3) },
        { 7, ("Clean Design", 2) },
        { 8, ("Data Transformation", 2) },
        { 9, ("Code First & Migrations", 3) },
        { 10, ("Database Mastery", 2) },
        { 11, ("Full-Stack App", 3) },
        { 12, ("Auth & Roles", 3) }
    };

    private static async Task AddTopic(Database db, int id, string title, string week, string description, string needs)
    {
        Topic topic = new Topic();
        topic.Id = id;
        topic.Title = title;
        topic.WeekLabel = week;
        topic.Subtitle = Extra[id].Subtitle;
        topic.EstimatedHours = Extra[id].Hours;
        topic.Description = description;

        if (needs != "")
        {
            foreach (string needId in needs.Split(','))
            {
                topic.Needs.Add(int.Parse(needId));
            }
        }
        await db.AddTopicAsync(topic);

        // every topic has one PDF that must be read to the end
        await db.AddMaterialAsync(id, week + " lab handout", "PDF", "PDF - must read to the end", true);
    }

    private static async Task AddPage(Database db, int topicId, int pageNo, string heading, string body)
    {
        await db.AddPageAsync(topicId, pageNo, new LessonPage(heading, body));
    }

    private static async Task AddQuestion(Database db, int topicId, string text,
        string option1, string option2, string option3, string option4, int correct)
    {
        Question q = new Question();
        q.Text = text;
        q.Options = new List<string> { option1, option2, option3, option4 };
        q.Correct = correct;
        await db.AddQuestionAsync(topicId, q);
    }
}