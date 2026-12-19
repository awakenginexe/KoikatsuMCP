namespace KoikatuMakerMCP.Tests.Params;

/// <summary>Locates checked-in repo files from the test output folder.</summary>
internal static class RepoFiles
{
    public static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "data", "params.json"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("data/params.json not found above " + AppContext.BaseDirectory);
    }

    public static string ParamsJson() => File.ReadAllText(Path.Combine(Root(), "data", "params.json"));
}
