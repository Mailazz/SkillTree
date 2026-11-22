using Microsoft.AspNetCore.Authentication;
using SkillTree.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddServerSideBlazor().AddCircuitOptions(options => options.DetailedErrors = true);

// Login: after the email and password are right, a cookie remembers who is logged in
builder.Services.AddAuthentication("Cookies")
    .AddCookie("Cookies", options =>
    {
        options.LoginPath = "/login";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
    });

// Database: one object for the whole app (reads the connection string from appsettings.json)
builder.Services.AddSingleton<Database>();

// Service with the rules of the app: one per browser tab
builder.Services.AddScoped<SkillTreeService>();

var app = builder.Build();

// First run: create the tables and the demo data in PostgreSQL
await app.Services.GetRequiredService<Database>().EnsureCreatedAsync();

// Show the real error text in the browser (useful while the project is being made)
app.UseDeveloperExceptionPage();

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();

// Everything except the login and register pages needs a login
app.Use(async (context, next) =>
{
    string path = context.Request.Path.Value ?? "";
    bool open = path.StartsWith("/login") || path.StartsWith("/register") || path.StartsWith("/logout")
             || path.StartsWith("/css") || path.StartsWith("/_framework") || path.StartsWith("/favicon");

    if (!open && context.User.Identity?.IsAuthenticated != true)
    {
        context.Response.Redirect("/login");
        return;
    }
    await next();
});

// Log out: remove the cookie, go to the login page
app.MapMethods("/logout", new[] { "GET", "POST" }, async (HttpContext context) =>
{
    await context.SignOutAsync("Cookies");
    return Results.Redirect("/login");
});

app.MapBlazorHub();
app.MapFallbackToPage("/_Host");

app.Run();