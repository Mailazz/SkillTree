using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using SkillTree.Models;
using SkillTree.Services;

namespace SkillTree.Hubs;

public class PeerInfo
{
    public string Id { get; set; } = "";
    public int UserId { get; set; }
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public bool Mic { get; set; }                  // everyone joins muted
    public bool Cam { get; set; }                  // and with the camera off
    public bool MicAllowed { get; set; }           // students may unmute only when the teacher allows it
    public bool CamAllowed { get; set; }
    public bool Hand { get; set; }                 // raised hand
}

// Classes whose teacher is in the room right now. Booked students can join a live class at any time.
public static class LiveRooms
{
    private static readonly ConcurrentDictionary<int, DateTime> Live = new();

    public static bool IsLive(int sessionId) => Live.ContainsKey(sessionId);
    public static bool Start(int sessionId) => Live.TryAdd(sessionId, DateTime.UtcNow);
    public static void Stop(int sessionId) => Live.TryRemove(sessionId, out _);

    // user ids that are in the room at this moment (for the attendance page)
    public static HashSet<int> UsersIn(int sessionId) => ClassHub.UsersInRoom(sessionId);
}

[Authorize]
public class ClassHub : Hub
{
    private static readonly ConcurrentDictionary<int, ConcurrentDictionary<string, PeerInfo>> Rooms = new();
    private static readonly ConcurrentDictionary<string, int> RoomOf = new();
    private static readonly ConcurrentDictionary<string, int> VisitOf = new();     // connection -> attendance row

    internal static HashSet<int> UsersInRoom(int sessionId) =>
        Rooms.TryGetValue(sessionId, out var room) ? room.Values.Select(p => p.UserId).ToHashSet() : new HashSet<int>();

    private readonly Database _db;

    public ClassHub(Database db)
    {
        _db = db;
    }

    private static string GroupName(int sessionId) => "class-" + sessionId;

    public async Task<List<PeerInfo>> JoinRoom(int sessionId)
    {
        string? uidText = Context.User?.FindFirstValue("uid");
        if (!int.TryParse(uidText, out int userId))
            throw new HubException("Please log in again.");

        User? user = await _db.GetUserAsync(userId);
        if (user == null)
            throw new HubException("Please log in again.");

        LiveSession? session = await _db.GetSessionAsync(sessionId);
        if (session == null || session.IsCancelled)
            throw new HubException("This class does not exist.");

        bool isTeacher = user.Role == "Teacher" && session.TeacherId == user.Id;
        if (!isTeacher)
        {
            bool booked = await _db.HasBookingAsync(sessionId, user.Id);
            bool inTime = DateTime.UtcNow >= session.StartTime.AddMinutes(-10) && DateTime.UtcNow <= session.StartTime.AddHours(2);
            if (user.Role != "Student" || !booked || !(inTime || LiveRooms.IsLive(sessionId)))
                throw new HubException("You cannot join this class now. It opens when your teacher starts it.");
        }

        if (RoomOf.TryGetValue(Context.ConnectionId, out int oldRoom))
        {
            await LeaveInternal(oldRoom);
        }

        var room = Rooms.GetOrAdd(sessionId, _ => new ConcurrentDictionary<string, PeerInfo>());
        PeerInfo me = new PeerInfo
        {
            Id = Context.ConnectionId, UserId = user.Id, Name = user.Name, Role = isTeacher ? "Teacher" : "Student",
            MicAllowed = isTeacher, CamAllowed = isTeacher
        };
        List<PeerInfo> others = room.Values.ToList();

        room[Context.ConnectionId] = me;
        RoomOf[Context.ConnectionId] = sessionId;

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(sessionId));
        await Clients.OthersInGroup(GroupName(sessionId)).SendAsync("PeerJoined", me);

        // attendance: one row per visit, closed when the person leaves
        try { VisitOf[Context.ConnectionId] = await _db.StartAttendanceAsync(sessionId, user.Id); }
        catch (Exception) { /* attendance must never stop someone from joining */ }

        // the teacher opened the room: booked students can join now, and they get a notification
        if (isTeacher && LiveRooms.Start(sessionId))
        {
            List<int> booked = await _db.GetBookedUserIdsAsync(sessionId);
            if (booked.Count > 0)
                await _db.AddNotificationsAsync(booked, "class", "Class started: " + session.Title,
                    user.Name + " is live now. Press Join to enter the class.", "/classes/room/" + sessionId);
        }
        return others;
    }

    private bool TryGetMe(out int sessionId, out ConcurrentDictionary<string, PeerInfo> room, out PeerInfo me)
    {
        room = null!;
        me = null!;
        if (!RoomOf.TryGetValue(Context.ConnectionId, out sessionId)) return false;
        if (!Rooms.TryGetValue(sessionId, out var r) || !r.TryGetValue(Context.ConnectionId, out PeerInfo? p)) return false;
        room = r;
        me = p;
        return true;
    }

    public async Task Signal(string to, string type, string data)
    {
        if (data.Length > 65536) return;
        if (!TryGetMe(out _, out var room, out _) || !room.ContainsKey(to)) return;
        await Clients.Client(to).SendAsync("Signal", Context.ConnectionId, type, data);
    }

    public async Task SetState(bool mic, bool cam)
    {
        if (!TryGetMe(out int sessionId, out _, out PeerInfo me)) return;
        me.Mic = mic && me.MicAllowed;
        me.Cam = cam && me.CamAllowed;
        await Clients.OthersInGroup(GroupName(sessionId)).SendAsync("PeerState", Context.ConnectionId, me.Mic, me.Cam);
    }

    public async Task RaiseHand(bool up)
    {
        if (!TryGetMe(out int sessionId, out _, out PeerInfo me) || me.Role != "Student") return;
        me.Hand = up;
        await Clients.Group(GroupName(sessionId)).SendAsync("PeerPerm", me.Id, me.MicAllowed, me.CamAllowed, me.Hand);
    }

    // ---------- teacher controls ----------
    public async Task SetPermission(string peerId, bool mic, bool cam)
    {
        if (!TryGetMe(out int sessionId, out var room, out PeerInfo me) || me.Role != "Teacher") return;
        if (!room.TryGetValue(peerId, out PeerInfo? student) || student.Role != "Student") return;

        student.MicAllowed = mic;
        student.CamAllowed = cam;
        if (mic) student.Hand = false;
        if (!mic) student.Mic = false;
        if (!cam) student.Cam = false;

        await Clients.Client(peerId).SendAsync("Permission", mic, cam);
        await Clients.Group(GroupName(sessionId)).SendAsync("PeerPerm", peerId, mic, cam, student.Hand);
        await Clients.Group(GroupName(sessionId)).SendAsync("PeerState", peerId, student.Mic, student.Cam);
    }

    public async Task MuteAll()
    {
        if (!TryGetMe(out int sessionId, out var room, out PeerInfo me) || me.Role != "Teacher") return;
        foreach (PeerInfo student in room.Values.Where(p => p.Role == "Student"))
        {
            student.MicAllowed = false;
            student.Mic = false;
            await Clients.Client(student.Id).SendAsync("Permission", false, student.CamAllowed);
            await Clients.Group(GroupName(sessionId)).SendAsync("PeerPerm", student.Id, false, student.CamAllowed, student.Hand);
            await Clients.Group(GroupName(sessionId)).SendAsync("PeerState", student.Id, false, student.Cam);
        }
    }

    public async Task Chat(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return;
        if (text.Length > 500) text = text[..500];
        if (!TryGetMe(out int sessionId, out _, out PeerInfo me)) return;
        await Clients.Group(GroupName(sessionId)).SendAsync("Chat", me.Name, me.Role, text, DateTime.UtcNow);
    }

    public async Task LeaveRoom()
    {
        if (RoomOf.TryGetValue(Context.ConnectionId, out int sessionId))
        {
            await LeaveInternal(sessionId);
        }
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (RoomOf.TryGetValue(Context.ConnectionId, out int sessionId))
        {
            await LeaveInternal(sessionId);
        }
        await base.OnDisconnectedAsync(exception);
    }

    private async Task LeaveInternal(int sessionId)
    {
        RoomOf.TryRemove(Context.ConnectionId, out _);
        if (VisitOf.TryRemove(Context.ConnectionId, out int visit))
        {
            try { await _db.EndAttendanceAsync(visit); } catch (Exception) { }
        }
        if (Rooms.TryGetValue(sessionId, out var room))
        {
            room.TryRemove(Context.ConnectionId, out _);
            if (!room.Values.Any(p => p.Role == "Teacher")) LiveRooms.Stop(sessionId);
            if (room.IsEmpty) Rooms.TryRemove(sessionId, out _);
        }
        else
        {
            LiveRooms.Stop(sessionId);
        }
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(sessionId));
        await Clients.Group(GroupName(sessionId)).SendAsync("PeerLeft", Context.ConnectionId);
    }
}
