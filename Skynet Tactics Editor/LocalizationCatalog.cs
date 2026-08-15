using System.IO;
using System.Text;

namespace Skynet_Tactics_Editor;

public sealed class LocalizationCatalog
{
    private readonly IReadOnlyDictionary<string, string> _values;

    public LocalizationCatalog(string coreDirectory)
    {
        CoreDirectory = Path.GetFullPath(coreDirectory);
        _values = LoadValues(Path.Combine(CoreDirectory, "locale"));
    }

    public string CoreDirectory { get; }

    public string ResolveName(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return "—";

        return _values.TryGetValue("name_" + key, out string? value) &&
            !string.IsNullOrWhiteSpace(value)
                ? value
                : key;
    }

    public string ResolveDescription(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return string.Empty;

        return _values.TryGetValue("desc_" + key, out string? value)
            ? value
            : string.Empty;
    }

    private static IReadOnlyDictionary<string, string> LoadValues(string localeDirectory)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!Directory.Exists(localeDirectory))
            return result;

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding encoding = Encoding.GetEncoding(1250);

        foreach (string path in Directory.EnumerateFiles(
                     localeDirectory,
                     "*.txt",
                     SearchOption.AllDirectories))
        {
            foreach (string line in File.ReadLines(path, encoding))
            {
                int equals = line.IndexOf('=');

                if (equals <= 0)
                    continue;

                string key = line[..equals].Trim();
                int open = line.IndexOf('{', equals + 1);
                int close = line.LastIndexOf('}');

                if (key.Length == 0 || open < 0 || close <= open)
                    continue;

                string value = line[(open + 1)..close]
                    .Replace("\\n", Environment.NewLine, StringComparison.Ordinal)
                    .Trim();
                result.TryAdd(key, value);
            }
        }

        return result;
    }
}
