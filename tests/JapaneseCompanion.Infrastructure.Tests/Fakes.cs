using System.Net;
using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Infrastructure.Japanese;
using JapaneseCompanion.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

/// <summary>Ошибка, если она задана; иначе заранее записанные ответы по очереди.</summary>
public class FakeAi(bool cloud, Exception? error = null) : IAiProvider
{
    readonly Queue<string> texts = new();
    public List<AiRequest> Requests { get; } = [];
    public string Id => "fake"; public string Title => "fake"; public bool IsCloud => cloud;
    public FakeAi Text(params string[] json) { foreach (var j in json) texts.Enqueue(j); return this; }
    public Task<AiResponse> CompleteAsync(AiRequest r, CancellationToken ct) { Requests.Add(r); return error is null ? Task.FromResult(new AiResponse(texts.Dequeue(), "m", 10, 5)) : Task.FromException<AiResponse>(error); }
}

public class Db : IDisposable
{
    static readonly KanaReader Kana = new();
    public string Dir { get; } = Directory.CreateTempSubdirectory("jc-test").FullName;
    public AppDbFactory Factory { get; }
    public DialogueStore Store { get; }
    public Db() { Factory = new(Path.Combine(Dir, "companion.db")); Factory.Initialize(); Store = new(Factory); }
    public DialogueService Service(IAiProvider ai) => new(Store, [ai], Kana, TimeProvider.System);
    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(Dir, true); }
}

public class StubHttp(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(answer(r));
    public static HttpResponseMessage Json(string body, int status = 200) => new((HttpStatusCode)status) { Content = new StringContent(body) };
}

public class MemorySecrets : Dictionary<string, string>, ISecretStore
{
    public string? Load(string name) => TryGetValue(name, out var v) ? v : null;
    public void Save(string name, string value) => this[name] = value;
    public void Delete(string name) => Remove(name);
}
