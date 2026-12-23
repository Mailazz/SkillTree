using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using SkillTree.Data;
using SkillTree.Hubs;
using SkillTree.Models;
using SkillTree.Services;

AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();

builder.Services.AddServerSideBlazor().AddCircuitOptions(options => options.DetailedErrors = builder.Environment.IsDevelopment());
builder.Services.AddSignalR();

string googleId = builder.Configuration["Authentication:Google:ClientId"] ?? "";
string googleSecret = builder.Configuration["Authentication:Google:ClientSecret"] ?? "";
string facebookId = builder.Configuration["Authentication:Facebook:AppId"] ?? "";
string facebookSecret = builder.Configuration["Authentication:Facebook:AppSecret"] ?? "";
bool googleReady = googleId != "" && googleSecret != "";
bool facebookReady = facebookId != "" && facebookSecret != "";



string jwtKey = builder.Configuration["Jwt:Key"] ?? "";
bool jwtReady = jwtKey.Length >= 32;

var auth = builder.Services.AddAuthentication("Cookies")
    .AddCookie("Cookies", options =>
    {
        options.LoginPath = "/";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Cookie.Name = "SkillTree.Auth";
        options.Cookie.HttpOnly = true;                              
        options.Cookie.SameSite = SameSiteMode.Lax;                  
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

        options.Events.OnValidatePrincipal = async ctx =>
        {
            Database db = ctx.HttpContext.RequestServices.GetRequiredService<Database>();
            int.TryParse(ctx.Principal?.FindFirstValue("uid"), out int id);
            string email = ctx.Principal?.FindFirstValue(ClaimTypes.Email) ?? "";
            string role = ctx.Principal?.FindFirstValue(ClaimTypes.Role) ?? "";
            string stamp = ctx.Principal?.FindFirstValue("ps") ?? "";
            var check = id == 0 ? null : await db.GetAuthCheckAsync(id);

            if (check == null || email == "" || check.Value.Role != role || check.Value.Stamp != stamp
                || !check.Value.Email.Equals(email, StringComparison.OrdinalIgnoreCase))
            {
                ctx.RejectPrincipal();
                await ctx.HttpContext.SignOutAsync("Cookies");
            }
        };
    })
    .AddCookie("External", options =>
    {
        options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    });

if (googleReady)
{
    auth.AddGoogle("Google", options =>
    {
        options.SignInScheme = "External";
        options.ClientId = googleId;
        options.ClientSecret = googleSecret;
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    });
}





if (facebookReady)
{
    auth.AddFacebook("Facebook", options =>
    {
        options.SignInScheme = "External";
        options.AppId = facebookId;
        options.AppSecret = facebookSecret;
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.Fields.Add("name");
        options.Fields.Add("email");
    });
}


if (jwtReady)
{
    auth.AddJwtBearer("Bearer", options =>
    {
        options.MapInboundClaims = false;                            
        options.TokenValidationParameters = JwtService.Parameters(jwtKey);
    });
}

builder.Services.AddAuthorization();

builder.Services.AddHttpClient();
builder.Services.AddSingleton(new JwtService(jwtKey));
builder.Services.AddScoped<JwtSession>();

builder.Services.AddSingleton<Database>();
builder.Services.AddSingleton<FileStore>();
builder.Services.AddSingleton<LoginGuard>();
builder.Services.AddSingleton<PasswordResetService>();  

builder.Services.AddScoped<SkillTreeService>();

builder.Services.AddScoped<McpServer>();

var app = builder.Build();

await app.Services.GetRequiredService<Database>().EnsureCreatedAsync();

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler(error => error.Run(async context =>
    {
        context.Response.StatusCode = 500;
        context.Response.ContentType = "text/plain; charset=utf-8";
        await context.Response.WriteAsync("Something went wrong. Please go back and try again.");
    }));
}



app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";                
    headers["X-Frame-Options"] = "DENY";                        
    headers["Referrer-Policy"] = "same-origin";                 
    headers["Permissions-Policy"] = "camera=(self), microphone=(self), display-capture=(self), geolocation=(), payment=(), usb=()";
    headers["Cross-Origin-Opener-Policy"] = "same-origin";
    string p = context.Request.Path.Value ?? "";
    if (p.StartsWith("/files") || p.StartsWith("/submissions") || p.StartsWith("/assignments/") || p.StartsWith("/reports") || p.StartsWith("/avatar"))
        headers["Cache-Control"] = "no-store";                    
    if (p.StartsWith("/api/") || p.StartsWith("/forgot") || p == "/reset" || p == "/reset/submit")
        headers["Cache-Control"] = "no-store";                    
    await next();
});

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();


string PageFile(string name) => Path.Combine(app.Environment.WebRootPath, name);

app.Use(async (context, next) =>
{
    string path = context.Request.Path.Value ?? "";
    bool signedIn = context.User.Identity?.IsAuthenticated == true;

    if (path == "/" && !signedIn)
    {
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(PageFile("landing.html"));
        return;
    }

    bool open = path.StartsWith("/login") || path.StartsWith("/register") || path.StartsWith("/logout")
             || path.StartsWith("/auth") || path.StartsWith("/signin-")
             || path.StartsWith("/_blazor") || path.StartsWith("/_framework") || path.StartsWith("/favicon")
             || path.StartsWith("/css") || path.StartsWith("/js") || path.StartsWith("/lib")
             || path.StartsWith("/img") || path.StartsWith("/fonts")
             || path == "/mcp" || path.StartsWith("/mcp/")  
             || path.StartsWith("/.well-known")
           
             || path == "/jwt-login" || path == "/jwt-protected"
             || path == "/api/auth/login" || path == "/api/me" || path == "/api/teacher-area"
             // Forgot password: people who cannot log in must reach these
             || path == "/forgot" || path == "/forgot/submit" || path == "/reset" || path == "/reset/submit";

    if (!open && !signedIn)
    {
        context.Response.Redirect("/");         
        return;
    }
    await next();
});

IResult Page(HttpContext context, string name) =>
    context.User.Identity?.IsAuthenticated == true ? Results.Redirect("/") : Results.File(PageFile(name), "text/html");

app.MapGet("/login", (HttpContext context) => Page(context, "login.html"));
app.MapGet("/register", (HttpContext context) => Page(context, "register.html"));
app.MapGet("/forgot", (HttpContext context) => Page(context, "forgot.html"));
app.MapGet("/reset", (HttpContext context) => Page(context, "reset.html"));

app.MapMethods("/logout", new[] { "GET", "POST" }, async (HttpContext context) =>
{
    await context.SignOutAsync("Cookies");
    return Results.Redirect("/");
});

async Task SignInUser(HttpContext context, SkillTree.Models.User user)
{
    Database db = context.RequestServices.GetRequiredService<Database>();
    var check = await db.GetAuthCheckAsync(user.Id);
    var claims = new List<Claim>
    {
        new Claim("uid", user.Id.ToString()),
        new Claim(ClaimTypes.Name, user.Name),
        new Claim(ClaimTypes.Email, user.Email),
        new Claim(ClaimTypes.Role, user.Role),
        new Claim("ps", check?.Stamp ?? "")
    };
    await context.SignInAsync("Cookies", new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies")));
}

app.MapPost("/login/submit", async (HttpContext context, Database db, LoginGuard guard) =>
{
    var form = await context.Request.ReadFormAsync();
    string email = form["Email"].ToString().Trim();
    string password = form["Password"].ToString();
    string role = form["Role"].ToString();
    string address = context.Connection.RemoteIpAddress?.ToString() ?? "";
    string back = "/login?role=" + Uri.EscapeDataString(role) + "&email=" + Uri.EscapeDataString(email) + "&error=";

    int locked = guard.MinutesLocked(email, address);
    if (locked > 0)
        return Results.Redirect(back + Uri.EscapeDataString("Too many wrong passwords. For your safety, try again in " + locked + " minute" + (locked == 1 ? "" : "s") + "."));

    SkillTree.Models.User? user = await db.LoginAsync(email, password);
    if (user == null)
    {
        guard.Failed(email, address);
        return Results.Redirect(back + Uri.EscapeDataString("Wrong email or password."));
    }
    guard.Succeeded(email);

    if (user.Role != role)
        return Results.Redirect(back + Uri.EscapeDataString("This is a " + user.Role + " account. Choose \"" + user.Role + "\" above and log in again."));

    await SignInUser(context, user);
    return Results.Redirect("/");
});

app.MapPost("/register/submit", async (HttpContext context, Database db) =>
{
    var form = await context.Request.ReadFormAsync();
    string name = form["Name"].ToString().Trim();
    string email = form["Email"].ToString().Trim();
    string password = form["Password"].ToString();
    string back = "/register?name=" + Uri.EscapeDataString(name) + "&email=" + Uri.EscapeDataString(email) + "&error=";

    if (name == "" || !email.Contains('@'))
        return Results.Redirect(back + Uri.EscapeDataString("Please enter your name and a valid email."));
    if (name.Length > 100 || email.Length > 100)
        return Results.Redirect(back + Uri.EscapeDataString("The name or email is too long."));
    string weak = PasswordRules.Check(password, email);
    if (weak != "")
        return Results.Redirect(back + Uri.EscapeDataString(weak));
    if (await db.EmailExistsAsync(email))
        return Results.Redirect(back + Uri.EscapeDataString("This email is already used. Please log in."));

    SkillTree.Models.User created = await db.CreateUserAsync(name, email, "Student", password);

    await SignInUser(context, created);
    return Results.Redirect("/");
});

app.MapGet("/auth/{provider}", async (string provider, HttpContext context) =>
{
    string scheme = provider.ToLower() == "google" ? "Google" : provider.ToLower() == "facebook" ? "Facebook" : "";
    bool ready = (scheme == "Google" && googleReady) || (scheme == "Facebook" && facebookReady);

    if (scheme == "")
        return Results.Redirect("/login");
    if (!ready)
        return Results.Redirect("/login?error=" + Uri.EscapeDataString(scheme + " login is not set up on this server yet. Please use your email and password."));

    var properties = new AuthenticationProperties { RedirectUri = "/auth-callback" };
    return Results.Challenge(properties, new[] { scheme });
});

app.MapGet("/auth-callback", async (HttpContext context, Database db) =>
{
    AuthenticateResult result = await context.AuthenticateAsync("External");
    await context.SignOutAsync("External");

    if (!result.Succeeded || result.Principal == null)
        return Results.Redirect("/login?error=" + Uri.EscapeDataString("The login was cancelled or did not work. Please try again."));

    string email = result.Principal.FindFirstValue(ClaimTypes.Email) ?? "";
    string name = result.Principal.FindFirstValue(ClaimTypes.Name) ?? "";
    if (email == "")
        return Results.Redirect("/login?error=" + Uri.EscapeDataString("Your account did not share an email address, so we cannot log you in. Please register with your email."));
    if (name == "") name = email.Split('@')[0];

    SkillTree.Models.User? user = await db.GetUserByEmailAsync(email);
    if (user != null && user.Role != "Student")
        return Results.Redirect("/login?role=" + Uri.EscapeDataString(user.Role) + "&email=" + Uri.EscapeDataString(email) + "&error=" + Uri.EscapeDataString("This is a " + user.Role + " account. Please log in with your email and password."));

    if (user == null)
        user = await db.AddSocialUserAsync(name, email);

    await SignInUser(context, user);
    return Results.Redirect("/");
});





app.MapPost("/forgot/submit", async (HttpContext context, Database db, PasswordResetService reset) =>
{
    var form = await context.Request.ReadFormAsync();
    string email = form["Email"].ToString().Trim().ToLowerInvariant();
    string address = context.Connection.RemoteIpAddress?.ToString() ?? "";
    string back = "/forgot?email=" + Uri.EscapeDataString(email) + "&error=";

    if (!reset.IsReady)
        return Results.Redirect(back + Uri.EscapeDataString("Password reset by email is not set up on this server yet."));
    if (email == "" || !email.Contains('@') || email.Length > 100)
        return Results.Redirect(back + Uri.EscapeDataString("Please enter a valid email."));

    string wait = reset.TryStartSend(email, address);
    if (wait != "")
        return Results.Redirect(back + Uri.EscapeDataString(wait));

    SkillTree.Models.User? user = await db.GetUserByEmailAsync(email);
    if (user != null)
    {
        string to = user.Email, name = user.Name;
        _ = Task.Run(() => reset.SendCodeAsync(to, name));
    }
    return Results.Redirect("/reset?sent=1&email=" + Uri.EscapeDataString(email));
});



app.MapPost("/reset/submit", async (HttpContext context, Database db, PasswordResetService reset) =>
{
    var form = await context.Request.ReadFormAsync();
    string email = form["Email"].ToString().Trim().ToLowerInvariant();
    string code = form["Code"].ToString().Trim();
    string password = form["Password"].ToString();
    string confirm = form["Confirm"].ToString();
    string back = "/reset?email=" + Uri.EscapeDataString(email) + "&error=";

    if (password != confirm)
        return Results.Redirect(back + Uri.EscapeDataString("The two new passwords are not the same."));
    string weak = PasswordRules.Check(password, email);
    if (weak != "")
        return Results.Redirect(back + Uri.EscapeDataString(weak));

    string problem = reset.CheckCode(email, code);
    if (problem != "")
        return Results.Redirect(back + Uri.EscapeDataString(problem));

    SkillTree.Models.User? user = await db.GetUserByEmailAsync(email);
    if (user == null)
        return Results.Redirect(back + Uri.EscapeDataString("This code is not valid. Ask for a new code."));

    await db.ResetPasswordAsync(user.Id, password);
    return Results.Redirect("/reset?done=1");
});





app.MapPost("/api/auth/login", async (LoginRequest request, HttpContext context, Database db, JwtService jwt, LoginGuard guard) =>
{
    if (!jwt.IsReady)
        return Results.Json(new { error = "JWT is not set up on this server (the Jwt:Key secret is missing)." }, statusCode: 503);

    string email = (request.Email ?? "").Trim();
    string password = request.Password ?? "";
    string address = context.Connection.RemoteIpAddress?.ToString() ?? "";

    int locked = guard.MinutesLocked(email, address);
    if (locked > 0)
        return Results.Json(new { error = "Too many wrong passwords. Try again in " + locked + " minute" + (locked == 1 ? "" : "s") + "." }, statusCode: 429);

    SkillTree.Models.User? user = await db.LoginAsync(email, password);
    if (user == null)
    {
        guard.Failed(email, address);
        return Results.Json(new { error = "Wrong email or password." }, statusCode: 401);
    }
    guard.Succeeded(email);

    var (token, expires) = jwt.CreateToken(user);
    return Results.Ok(new { token, expires, name = user.Name, role = user.Role });
});

if (jwtReady)
{
   
    app.MapGet("/api/me", (ClaimsPrincipal user) => Results.Ok(new
    {
        id = user.FindFirstValue("sub"),
        name = user.FindFirstValue("name"),
        email = user.FindFirstValue("email"),
        role = user.FindFirstValue("role"),
        claims = user.Claims.Select(c => new { type = c.Type, value = c.Value })
    })).RequireAuthorization(policy => policy.AddAuthenticationSchemes("Bearer").RequireAuthenticatedUser());


    app.MapGet("/api/teacher-area", (ClaimsPrincipal user) => Results.Ok(new
    {
        message = "Hello " + user.FindFirstValue("name") + ". Only teachers and the admin can read this."
    })).RequireAuthorization(policy => policy.AddAuthenticationSchemes("Bearer").RequireRole("Teacher", "Super Admin"));
}

app.MapGet("/files/{id:int}", async (int id, HttpContext context, Database db, FileStore store) =>
{
    TopicFile? file = await db.GetFileAsync(id);
    if (file == null) return Results.NotFound();

    string role = context.User.FindFirstValue(ClaimTypes.Role) ?? "";
    if (role == "Student")
    {
        int.TryParse(context.User.FindFirstValue("uid"), out int userId);
        Topic? topic = await db.GetTopicAsync(file.TopicId);
        List<Progress> progress = await db.GetProgressOfAsync(userId);
        bool open = topic != null && topic.Needs.All(needId => progress.Any(p => p.TopicId == needId && p.IsCompleted));
        if (!open) return Results.StatusCode(403);
    }

    string path = store.PathOf(file.StoredName);
    if (!File.Exists(path)) return Results.NotFound();

    if (context.Request.Query.ContainsKey("download"))
        return Results.File(path, "application/pdf", file.Title + ".pdf");
    return Results.File(path, "application/pdf", enableRangeProcessing: true);
});

app.MapGet("/avatar/{id:int}", async (int id, HttpContext context, Database db, FileStore store) =>
{
    SkillTree.Models.User? user = await db.GetUserAsync(id);
    if (user == null || user.Avatar == "") return Results.NotFound();

 
    int.TryParse(context.User.FindFirstValue("uid"), out int me);
    string role = context.User.FindFirstValue(ClaimTypes.Role) ?? "";
    if (role == "Student" && me != id && user.Role == "Student" && user.HideFromLeaderboard) return Results.NotFound();

    string path = store.AvatarPathOf(user.Avatar);
    if (!File.Exists(path)) return Results.NotFound();
    return Results.File(path, FileStore.ContentTypeOf(user.Avatar));
});


app.MapGet("/assignments/{id:int}/file", async (int id, Database db, FileStore store) =>
{
    Assignment? a = await db.GetAssignmentAsync(id);
    if (a == null || !a.HasFile) return Results.NotFound();
    string path = store.PathOf(a.StoredName);
    if (!File.Exists(path)) return Results.NotFound();
    return Results.File(path, "application/pdf", FileStore.SafeName(a.FileName == "" ? "assignment.pdf" : a.FileName), enableRangeProcessing: true);
});


app.MapGet("/submissions/{id:int}/file", async (int id, HttpContext context, Database db, FileStore store) =>
{
    Submission? sub = await db.GetSubmissionAsync(id);
    if (sub == null || !sub.HasFile) return Results.NotFound();

    string role = context.User.FindFirstValue(ClaimTypes.Role) ?? "";
    int.TryParse(context.User.FindFirstValue("uid"), out int userId);
    bool staff = role == "Teacher" || role == "Super Admin";
    if (!staff && sub.StudentId != userId) return Results.StatusCode(403);

    string path = store.SubmissionPathOf(sub.StoredName);
    if (!File.Exists(path)) return Results.NotFound();
    return Results.File(path, FileStore.SubmissionContentType(sub.StoredName), FileStore.SafeName(sub.FileName));
});


app.MapGet("/reports/attendance/{id:int}.csv", async (int id, SkillTreeService service) =>
{
    await service.StartAsync();
    string csv = await service.BuildAttendanceCsvAsync(id);
    if (csv == "") return Results.StatusCode(403);
    byte[] bytes = System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray();
    return Results.File(bytes, "text/csv", "SkillTree-attendance-class-" + id + ".csv");
});

// ---------------- Claude (MCP) ----------------
app.MapPost("/mcp", (HttpContext context, McpServer mcp) => mcp.HandleAsync(context));
app.MapGet("/mcp", () => Results.StatusCode(405));          // no server-to-client stream: answers come back on the POST
app.MapDelete("/mcp", () => Results.StatusCode(405));
// the claude.ai website cannot send a header, so it gets the key inside the link: /mcp/<key>
app.MapPost("/mcp/{key}", (string key, HttpContext context, McpServer mcp) => mcp.HandleAsync(context, key));
app.MapGet("/mcp/{key}", () => Results.StatusCode(405));
app.MapDelete("/mcp/{key}", () => Results.StatusCode(405));
// no OAuth here: tell connectors that look for it that there is none (instead of the Blazor page)
app.MapGet("/.well-known/{**rest}", () => Results.NotFound());

// ---------------- progress report as CSV (teachers and the admin) ----------------
app.MapGet("/reports/progress.csv", async (SkillTreeService service) =>
{
    await service.StartAsync();
    string csv = await service.BuildProgressCsvAsync();
    if (csv == "") return Results.StatusCode(403);
    byte[] bytes = System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray();
    return Results.File(bytes, "text/csv", "SkillTree-progress-" + DateTime.Now.ToString("yyyy-MM-dd") + ".csv");
});

app.MapBlazorHub();
app.MapHub<ClassHub>("/hubs/class");
app.MapFallbackToPage("/_Host");

app.Run();
