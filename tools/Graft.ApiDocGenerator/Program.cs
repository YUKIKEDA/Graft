using System.Text;

namespace Graft.ApiDocGenerator;

internal static class Program
{
    public static int Main(string[] args)
    {
        bool checkOnly = args.Contains("--check", StringComparer.Ordinal);
        string repoRoot = FindRepositoryRoot();
        IReadOnlyDictionary<string, string> pages = ApiDocGenerator.GenerateAll();
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var stale = new List<string>();

        foreach ((string relativePath, string content) in pages.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            string fullPath = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (checkOnly)
            {
                if (!File.Exists(fullPath))
                {
                    stale.Add($"{relativePath} (missing)");
                    continue;
                }

                string existing = File.ReadAllText(fullPath, Encoding.UTF8).ReplaceLineEndings("\n");
                if (!string.Equals(existing, content, StringComparison.Ordinal))
                {
                    stale.Add(relativePath);
                }

                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, content, encoding);
            Console.WriteLine($"Generated {relativePath}");
        }

        if (checkOnly && stale.Count > 0)
        {
            Console.Error.WriteLine("Generated API reference pages are out of date:");
            foreach (string path in stale)
            {
                Console.Error.WriteLine($"  - {path}");
            }

            Console.Error.WriteLine("Run: dotnet run --project tools/Graft.ApiDocGenerator/Graft.ApiDocGenerator.csproj");
            return 1;
        }

        return 0;
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Graft.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException($"No folder above '{AppContext.BaseDirectory}' contains Graft.slnx.");
    }
}
