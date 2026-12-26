using Toobit.Agent.Core.Configuration;

namespace Toobit.Agent.Web;

/// <summary>Resolves the web data directory (drawings + alerts JSON files).</summary>
public static class ChartDataPaths
{
    public static string Resolve(WebOptions web)
    {
        var dir = string.IsNullOrWhiteSpace(web.DataDir) ? null : web.DataDir!.Trim();
        if (string.IsNullOrWhiteSpace(dir))
            dir = Path.Combine(".toobit-agent", "web");
        if (dir.StartsWith("~/") || dir == "~")
            dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), dir[1..].TrimStart('/'));
        if (!Path.IsPathFullyQualified(dir))
            dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), dir);
        Directory.CreateDirectory(dir);
        return dir;
    }
}
