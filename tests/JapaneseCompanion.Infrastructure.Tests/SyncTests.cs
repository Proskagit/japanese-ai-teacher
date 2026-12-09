using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Web;
using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Learning;
using JapaneseCompanion.Infrastructure.Persistence;
using JapaneseCompanion.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore;

public class SyncTests : IDisposable
{
    static readonly DateTime Day = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
    readonly Db a = new(), b = new();
    public void Dispose() { a.Dispose(); b.Dispose(); }

    static Session Talk(DateTime at, params string[] answers) => new() { SceneId = "cafe", ProviderId = "fake", LineId = "x", Status = SessionStatus.Finished, StartedAt = at, EndedAt = at.AddMinutes(answers.Length), Turns = [.. answers.Select((x, i) => Answer(x, at.AddMinutes(i + 1)))] };
    static Turn Answer(string kana, DateTime at) => new() { Role = TurnRole.Learner, Kana = kana, Ja = kana, CreatedAt = at, Verdict = "minor_error" };
    static void Send(Db from, Db to) => new ProgressSync(to.Factory).Merge(new ProgressSync(from.Factory).Pack()!);
    static T Read<T>(Db d, Func<AppDb, T> read) { using var db = d.Factory.CreateDbContext(); return read(db); }
    static string[] Kana(Db d) => Read(d, db => db.Turns.OrderBy(t => t.Id).Select(t => t.Kana).ToArray());

    [Fact]
    public async Task Histories_are_joined_once_and_in_time_order()
    {
        Assert.Null(new ProgressSync(a.Factory).Pack());
        await a.Store.AddSessionAsync(Talk(Day, "1", "2", "3")); await b.Store.AddSessionAsync(Talk(Day.AddDays(1), "4")); new SettingStore(a.Factory).Save("voice", "5");
        for (int i = 0; i < 2; i++) { Send(a, b); Send(b, a); }
        foreach (var d in new[] { a, b })
        {
            Assert.Equal(["4", "1 2 3"], (await d.Store.RecentAsync(9)).Select(s => string.Join(' ', s.Turns.Select(t => t.Kana)))); Assert.Equal(["1", "2", "3", "4"], (await new MemoryStore(d.Factory).LearnerTurnsAsync()).Select(t => t.Turn.Kana));
        }
        Assert.Empty(new SettingStore(b.Factory).Load()); Assert.Equal(["companion.db"], Directory.GetFiles(b.Dir).Select(Path.GetFileName).Where(f => !f!.EndsWith("-wal") && !f.EndsWith("-shm")));
    }

    [Fact]
    public async Task Continued_session_replaces_shorter_and_active_is_untouched()
    {
        await a.Store.AddSessionAsync(Talk(Day, "1")); Send(a, b); var s = (await b.Store.RecentAsync(1))[0]; var more = Answer("2", Day.AddHours(1)); more.SessionId = s.Id; await b.Store.AddTurnAsync(more);
        Send(a, b); Assert.Equal(["1", "2"], Kana(b));
        var mine = (await a.Store.RecentAsync(1))[0]; mine.Status = SessionStatus.Active; await a.Store.UpdateSessionAsync(mine); Send(b, a); Assert.Equal(["1"], Kana(a)); Send(a, b); Assert.Equal(["1", "2"], Kana(b));
        mine.Status = SessionStatus.Finished; await a.Store.UpdateSessionAsync(mine); Send(b, a); Assert.Equal(["1", "2"], Kana(a));
    }

    [Fact]
    public async Task Disputes_words_and_cards_follow_the_latest_change()
    {
        MemoryStore ma = new(a.Factory), mb = new(b.Factory); ReviewStore ca = new(a.Factory), cb = new(b.Factory); await a.Store.AddSessionAsync(Talk(Day, "1")); await ma.SaveWordAsync("みず", "вода", true, Day); await mb.SaveWordAsync("みず", "вода (холодная)", false, Day.AddDays(-1));
        ReviewCard Card(int reps, DateTime? last) => new() { Key = "みず", Word = "みず", Ru = "вода", Reps = reps, LastAt = last, Due = Day };
        await ca.SaveAsync(Card(3, Day.AddDays(2))); await cb.SaveAsync(Card(1, Day)); Send(a, b);
        Assert.Equal(3, (await cb.FindAsync("みず"))!.Reps); Assert.Equal("вода (холодная)", Assert.Single(await mb.WordsAsync()).Ru);

        var turn = (await b.Store.RecentAsync(1))[0].Turns[0]; await mb.SetDisputedAsync(turn, true); Send(b, a); Assert.True(Read(a, d => d.Turns.Single().Disputed));
        await mb.SetDisputedAsync(turn, false); Send(a, b); Assert.False(Read(b, d => d.Turns.Single().Disputed)); Send(b, a); Assert.False(Read(a, d => d.Turns.Single().Disputed));

        await mb.DeleteWordAsync((await mb.WordsAsync())[0].Id); Send(a, b); Assert.Empty(await mb.WordsAsync()); Assert.Null(await cb.FindAsync("みず"));
        Send(b, a); Assert.Empty(await ma.WordsAsync()); Assert.Null(await ca.FindAsync("みず"));
        await ma.SaveWordAsync("みず", "вода", false, DateTime.UtcNow.AddMinutes(1)); await ca.SaveAsync(Card(0, null)); Send(b, a); Assert.Single(await ma.WordsAsync()); Send(a, b); Assert.Single(await mb.WordsAsync()); Assert.NotNull(await cb.FindAsync("みず"));
    }

    [Fact]
    public async Task Own_scenes_follow_the_latest_change()
    {
        CustomSceneStore sa = new(a.Factory, TimeProvider.System), sb = new(b.Factory, TimeProvider.System); await a.Store.AddSessionAsync(Talk(Day, "1"));
        var scene = new CustomScene { Id = CustomScene.NewId(), Title = "Баня", Partner = "банщик", Goal = "попариться" }; await sa.SaveAsync(scene); Send(a, b); Assert.Equal("Баня", Assert.Single(await sb.ListAsync()).Title);
        scene.Title = "Онсэн"; await Task.Delay(20); await sb.SaveAsync(scene); Send(b, a); Assert.Equal("Онсэн", Assert.Single(await sa.ListAsync()).Title); Send(a, b); Assert.Equal("Онсэн", Assert.Single(await sb.ListAsync()).Title);
        await Task.Delay(20); await sa.DeleteAsync(scene.Id); Send(b, a); Assert.Empty(await sa.ListAsync()); Send(a, b); Assert.Empty(await sb.ListAsync());
    }

    [Fact]
    public void Broken_file_changes_nothing() { foreach (var bad in new[] { "мусор"u8.ToArray(), [] }) Assert.Throws<BackupException>(() => new ProgressSync(a.Factory).Merge(bad)); Assert.Empty(Kana(a)); }

    /// <summary>Диск Яндекса в памяти, по его документации.</summary>
    class FakeDisk
    {
        public readonly Dictionary<string, byte[]> Files = []; public HttpStatusCode? Fail; public string? Challenge;
        public YandexDisk Open(Db d, MemorySecrets s) => new(new HttpClient(new StubHttp(Answer)), s, new(d.Factory), "app-id");
        HttpResponseMessage Answer(HttpRequestMessage r)
        {
            var u = r.RequestUri!; var q = HttpUtility.ParseQueryString(u.Query); string Name() => q["path"]!["app:/".Length..];
            if (u.Host == "oauth.yandex.ru")
            {
                var f = HttpUtility.ParseQueryString(r.Content!.ReadAsStringAsync().Result); Assert.Null(f["client_secret"]);
                return f["code"] == "777" && Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(f["code_verifier"]!))).TrimEnd('=').Replace('+', '-').Replace('/', '_') == Challenge ? StubHttp.Json("""{"access_token":"T","expires_in":31536000}""") : StubHttp.Json("""{"error":"bad_verification_code"}""", 400);
            }
            if (u.Host == "files.test") { Assert.Null(r.Headers.Authorization); var n = Uri.UnescapeDataString(u.AbsolutePath[1..]); if (r.Method == HttpMethod.Put) { Files[n] = r.Content!.ReadAsByteArrayAsync().Result; return StubHttp.Json("", 201); } return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Files[n]) }; }
            Assert.Equal("cloud-api.yandex.net", u.Host); Assert.Equal("OAuth T", r.Headers.Authorization!.ToString()); if (Fail is { } s) return StubHttp.Json("{}", (int)s);
            if (u.AbsolutePath.EndsWith("/upload") || u.AbsolutePath.EndsWith("/download")) return StubHttp.Json(new JsonObject { ["href"] = "https://files.test/" + Uri.EscapeDataString(Name()) }.ToJsonString());
            Assert.Equal("app:/", q["path"]); return StubHttp.Json(new JsonObject { ["_embedded"] = new JsonObject { ["items"] = new JsonArray([.. Files.Select(f => new JsonObject { ["name"] = f.Key, ["type"] = "file", ["md5"] = Convert.ToHexStringLower(MD5.HashData(f.Value)) })]) } }.ToJsonString());
        }
        public async Task SignIn(YandexDisk y) { Challenge = HttpUtility.ParseQueryString(new Uri(y.BeginSignIn()).Query)["code_challenge"]; await Assert.ThrowsAsync<BackupException>(() => y.SignInAsync("1", default)); await y.SignInAsync(" 777 ", default); Assert.True(y.IsConnected); }
    }

    [Fact]
    public async Task Two_devices_share_progress_through_disk()
    {
        var disk = new FakeDisk(); MemorySecrets sa = [], sb = []; var ya = disk.Open(a, sa); var yb = disk.Open(b, sb); await disk.SignIn(ya); await disk.SignIn(yb);
        Assert.Equal(new(0, null), await ya.SyncAsync(default)); Assert.Empty(disk.Files);
        await a.Store.AddSessionAsync(Talk(Day, "1")); await ya.SyncAsync(default); Assert.Single(disk.Files); Assert.Equal(1, (await yb.SyncAsync(default)).Sessions); Assert.Equal(2, disk.Files.Count); Assert.Equal(["1"], Kana(b));
        await b.Store.AddSessionAsync(Talk(Day.AddDays(1), "2")); await yb.SyncAsync(default); disk.Files["битый.jcsync"] = [1, 2]; var r = await ya.SyncAsync(default); Assert.Equal(1, r.Sessions); Assert.Contains("битый", r.Problem); Assert.Equal(["1", "2"], Kana(a));
        disk.Fail = HttpStatusCode.InsufficientStorage; Assert.Contains("места", (await Assert.ThrowsAsync<BackupException>(() => ya.SyncAsync(default))).Message); Assert.True(ya.IsConnected);
        disk.Fail = HttpStatusCode.Unauthorized; Assert.Contains("заново", (await Assert.ThrowsAsync<BackupException>(() => ya.SyncAsync(default))).Message); Assert.False(ya.IsConnected);
    }
}
