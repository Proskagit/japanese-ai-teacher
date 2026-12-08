namespace JapaneseCompanion.Core.Ai;

public interface ISecretStore
{
    string? Load(string name);
    void Save(string name, string value);
    void Delete(string name);
}
