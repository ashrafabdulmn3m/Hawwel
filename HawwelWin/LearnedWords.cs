using System.IO;
using System.Text.Json;

namespace Hawwel;

/// <summary>
/// الكلمات اللي المستخدم تراجع عن تحويلها، علشان التحويل التلقائي ما يحوّلهاش تاني.
/// على الجهاز بس (%AppData%\Hawwel\learned-words.json).
/// </summary>
internal static class LearnedWords
{
    private static readonly object Lock = new();
    private static int _latest, _written;

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Hawwel", "learned-words.json");

    public static List<string> Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { /* ملف تالف: نبدأ من الأول */ }
        return new();
    }

    /// <summary>بيحفظ في الخلفية، فينفع يتنادى من thread الكيبورد</summary>
    public static void Save(IReadOnlyList<string> words)
    {
        int version = Interlocked.Increment(ref _latest);
        Task.Run(() =>
        {
            lock (Lock)
            {
                if (version < _written) return; // فيه نسخة أحدث اتحفظت خلاص
                _written = version;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                    File.WriteAllText(FilePath, JsonSerializer.Serialize(words));
                }
                catch { }
            }
        });
    }
}
