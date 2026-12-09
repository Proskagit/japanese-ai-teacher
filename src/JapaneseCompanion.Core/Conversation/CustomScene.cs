using System.Collections.Concurrent;

namespace JapaneseCompanion.Core.Conversation;

/// <summary>Сцена, которую придумал ученик. Подготовленных реплик у неё нет: разговор ведёт AI по описанию.</summary>
public class CustomScene
{
    public const string Prefix = "custom-";
    public const int MaxTitle = 40, MaxPartner = 60, MaxGoal = 150;
    public required string Id { get; set; }
    public required string Title { get; set; }
    public required string Partner { get; set; }
    public required string Goal { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Scene ToScene() => new(Id, Title, Goal, Partner, [], []);
    public static string NewId() => Prefix + Guid.NewGuid().ToString("N");
}

public interface ICustomSceneStore
{
    Task<IReadOnlyList<CustomScene>> ListAsync();
    Task SaveAsync(CustomScene scene);
    Task DeleteAsync(string id);
}

/// <summary>Свои сцены, известные программе. Обновляется при запуске, правке и синхронизации.</summary>
public static class CustomScenes
{
    static readonly ConcurrentDictionary<string, Scene> Known = new();
    public static void Set(IEnumerable<CustomScene> all) { Known.Clear(); foreach (var s in all) Known[s.Id] = s.ToScene(); }
    public static Scene? Find(string id) => Known.GetValueOrDefault(id);
    /// <summary>Сцену удалили, а занятия по ней остались.</summary>
    public static Scene Missing(string id) => new(id, "Своя сцена", "", "собеседник", [], []);
}
