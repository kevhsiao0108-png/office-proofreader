using System.IO.Compression;
using System.Text;

namespace Proofreader.Core;

internal static class Resources
{
    public static Stream Open(string name) =>
        typeof(Resources).Assembly.GetManifestResourceStream(name)
        ?? throw new InvalidOperationException($"缺少內嵌資料：{name}");

    public static IEnumerable<string[]> ReadTsvGz(string name)
    {
        using var reader = new StreamReader(new GZipStream(Open(name), CompressionMode.Decompress), Encoding.UTF8);
        while (reader.ReadLine() is { } line) yield return line.Split('\t');
    }
}
