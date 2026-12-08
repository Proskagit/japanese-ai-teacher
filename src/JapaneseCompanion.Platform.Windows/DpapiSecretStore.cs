using System.Security.Cryptography;
using System.Text;
using JapaneseCompanion.Core.Ai;

namespace JapaneseCompanion.Platform.Windows;

/// <summary>Файлы, которые может расшифровать только этот пользователь Windows.</summary>
public class DpapiSecretStore(string dir) : ISecretStore
{
    string File(string name) => Path.Combine(dir, name + ".bin");

    public string? Load(string name)
    {
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(System.IO.File.ReadAllBytes(File(name)), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is IOException or CryptographicException) { return null; }
    }

    public void Save(string name, string value)
    {
        Directory.CreateDirectory(dir);
        var temp = File(name) + ".tmp";
        System.IO.File.WriteAllBytes(temp, ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
        System.IO.File.Move(temp, File(name), true);
    }

    public void Delete(string name) { if (System.IO.File.Exists(File(name))) System.IO.File.Delete(File(name)); }
}
