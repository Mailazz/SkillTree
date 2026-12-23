# SkillTree

SkillTree is a learning-path web app built for the Visual Programming (CS-382L) course at Air University (Instructor: Mam Eeman Fatima).

Topics are shown as a **tree**. A topic unlocks only after its prerequisite topics are completed. Students read lessons, take quizzes, earn XP, levels and day streaks, and join live classes. Teachers manage topics, write class notes, upload PDFs and see their students' progress. A Super Admin manages users and roles.

---

## Features

### Student
- Learning Path map (`/map`) with 12 topics and **prerequisite unlocking**
- Topic page with lesson, class notes and teacher PDFs; reading is tracked
- Quizzes (5 questions per topic), attempts saved, XP on completion
- XP, level (every 500 XP), day streak, Achievements and Leaderboard
- Book live class slots and join a **WebRTC video class** (SignalR signalling)
- Live search across topics, notes and PDF titles
- Assignments: view and submit
- Doubts: ask questions to the teacher
- Notifications and a Profile page with avatar upload

### Teacher
- Dashboard with reports of own students and reading status
- Add / edit topics (with validation)
- Class notes per topic, PDF upload per topic, Materials page
- Create live classes
- Create and grade assignments
- Mark attendance and answer student doubts

### Super Admin
- Manage users and roles
- Impersonate a teacher (logged, ends after 30 minutes) or preview a student (read only)
- Reports for everyone

### Security
- Cookie authentication (HttpOnly, SameSite=Lax), role and permission checks on the **server**
- Passwords hashed with **PBKDF2** (old SHA-256 hashes are upgraded on next login)
- Login rate limiting (LoginGuard, HTTP 429 after repeated failures)
- Google sign-in for students (OAuth 2.0)
- **JWT Bearer authentication** (`/jwt-login`, `/api/auth/login`, `/api/me`, `/api/teacher-area`)
- **Forgot password** by email: 6-digit code, valid 15 minutes, single use
- Students can open a PDF only if its topic is unlocked (otherwise 403)
- No secrets in the code: all keys live in `dotnet user-secrets`

---

## Technologies used

| Part | Technology |
|---|---|
| Framework | ASP.NET Core **Blazor Server**, .NET 7 |
| Language | C#, Razor, HTML, CSS, JavaScript |
| Database | **PostgreSQL** |
| Data access | **Entity Framework Core 7** (Code First) with Npgsql |
| Real time | SignalR (`Hubs/ClassHub.cs`) + WebRTC for video |
| Authentication | Cookie auth, Google OAuth, JWT Bearer |
| Email | SMTP (Gmail App Password) for password reset |
| IDE | Visual Studio / VS Code |

---

## Architecture

```
Browser (Blazor UI + static login pages)
        |
        |  SignalR circuit / HTTP
        v
ASP.NET Core server (Program.cs)
   - Authentication: Cookies, Google, JWT Bearer
   - Minimal API endpoints: login, register, OAuth, files, JWT, password reset
   - Services layer: SkillTreeService, Database, FileStore, JwtService,
                     PasswordResetService, ClassDataService, SeedData
   - SignalR hub: ClassHub (WebRTC signalling)
        |
        |  EF Core (Npgsql)
        v
PostgreSQL database
```

The UI pages (`Pages/`, `Shared/`) never talk to the database directly. They call the **Services** layer, which uses EF Core (`Data/AppDbContext`) to read and write PostgreSQL.

---

## Project structure

```
SkillTree/
  Program.cs              startup, auth, endpoints
  appsettings.json        URL and connection string
  Data/                   AppDbContext, design-time factory
  Models/                 Topic, User, TopicFile, TopicNote, Progress, ...
  Services/               business logic and data access
  Hubs/ClassHub.cs        SignalR hub for the video call
  Pages/                  Blazor pages (Home, Map, Topic, Quiz, Teacher, Admin, JWT ...)
  Shared/                 layouts and reusable components
  wwwroot/                landing, login, register, forgot/reset pages, css, js
  UploadedFiles/          teacher PDFs and avatars (created at runtime, not in Git)
  Migrations/             EF Core migrations
```

---

## Database

Database name: as set in `ConnectionStrings:EfConnection` in `appsettings.json` (PostgreSQL)

Main entities (see `Models/`): Users, Learning Paths, Topics, Prerequisites, Lesson Pages, Questions, Quiz Sessions, Attempts, Progress, Materials, Material Reads, Topic Files, Topic Notes, Classes, Class Bookings, Live Sessions, Assignments, Attendance, Doubts, Notifications, Impersonation Logs.

Migrations: `InitialCreate` (full schema) and `AssignmentsAttendancePrivacy` (assignments, attendance and privacy changes).

---

## Setup instructions

### 1. Requirements
- .NET 7 SDK
- PostgreSQL 14 or newer (on macOS, Postgres.app works)
- EF Core CLI: `dotnet tool install --global dotnet-ef --version 7.*`

### 2. Clone
```
git clone <repository-url>
cd SkillTree
```

### 3. Database configuration
Create an empty database:
```
createdb skilltree
```
Open `appsettings.json` and change the username and password to your own PostgreSQL login:
```json
"ConnectionStrings": {
  "EfConnection": "Host=localhost;Port=5432;Database=skilltree;Username=postgres;Password=postgres"
}
```
Create all tables from the migrations:
```
dotnet ef database update
```
The Super Admin account is created on first run by `Services/SeedData.cs`.

### 4. Secrets (optional features)
Secrets are **not** in the repository. Set them with user-secrets (they load only in Development):
```
dotnet user-secrets set "Jwt:Key" "<at least 32 random characters>"
dotnet user-secrets set "Authentication:Google:ClientId" "<your client id>"
dotnet user-secrets set "Authentication:Google:ClientSecret" "<your client secret>"
dotnet user-secrets set "Smtp:User" "<gmail address>"
dotnet user-secrets set "Smtp:Password" "<gmail app password>"
```
Without them the app still runs; only JWT login, Google login or password-reset email are switched off.

### 5. Run
```
dotnet run
```
Open **http://localhost:5080**

| Page | URL |
|---|---|
| Landing / login | `http://localhost:5080` |
| JWT login | `http://localhost:5080/jwt-login` |
| Forgot password | `http://localhost:5080/forgot` |

---

## Group members

| Name | Registration No. |
|---|---|
| MEMBER 1 | ------ |
| MEMBER 2 | ------ |
| MEMBER 3 | ------ |
