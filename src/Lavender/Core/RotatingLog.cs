using System.Text;

namespace Lavender;

/// <summary>
/// Файл лога с ротацией по размеру: name.log + name.1.log … name.{keep}.log.
/// При 1 МБ и keep = 3 на диске не больше 4 МБ.
/// </summary>
public sealed class RotatingLog(string dir, string name = "lavender", long maxBytes = 1024 * 1024, int keep = 3)
{
    public string Current => Path.Combine(dir, name + ".log");
    string Old(int i) => Path.Combine(dir, $"{name}.{i}.log");

    public void Append(string text)
    {
        Directory.CreateDirectory(dir);
        var bytes = Encoding.UTF8.GetBytes(text);
        var info = new FileInfo(Current);
        if (info.Exists && info.Length + bytes.Length > maxBytes) Rotate();
        using var f = new FileStream(Current, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        f.Write(bytes);
    }

    void Rotate()
    {
        if (File.Exists(Old(keep))) File.Delete(Old(keep));
        for (int i = keep - 1; i >= 1; i--)
            if (File.Exists(Old(i))) File.Move(Old(i), Old(i + 1));
        File.Move(Current, Old(1));
    }
}
