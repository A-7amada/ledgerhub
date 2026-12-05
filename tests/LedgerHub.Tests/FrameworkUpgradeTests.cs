using Xunit;

namespace LedgerHub.Tests;

// LH-094: the solution targets .NET 10 and the suite itself runs on the .NET 10 runtime.
public class FrameworkUpgradeTests
{
    private static DirectoryInfo RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LedgerHub.sln"))) d = d.Parent;
        Assert.NotNull(d);
        return d!;
    }

    [Fact]
    public void T1_solution_targets_net10()
    {
        var root = RepoRoot();
        var projects = Directory.GetFiles(Path.Combine(root.FullName, "src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(root.FullName, "tests"), "*.csproj", SearchOption.AllDirectories))
            .ToList();
        Assert.True(projects.Count >= 5, $"found {projects.Count} projects");
        foreach (var p in projects)
        {
            var xml = File.ReadAllText(p);
            Assert.Contains("<TargetFramework>net10.0</TargetFramework>", xml);
            Assert.DoesNotContain("net8.0", xml);
        }

        // the SDK band is pinned, so a machine with an old SDK fails loudly instead of building with it
        var global = File.ReadAllText(Path.Combine(root.FullName, "global.json"));
        Assert.Contains("\"version\": \"10.0.", global);

        // the container build and CI both use the 10.0 toolchain
        var docker = File.ReadAllText(Path.Combine(root.FullName, "Dockerfile"));
        Assert.Contains("dotnet/sdk:10.0", docker);
        Assert.Contains("dotnet/aspnet:10.0", docker);
        var ci = File.ReadAllText(Path.Combine(root.FullName, ".github", "workflows", "ci.yml"));
        Assert.Contains("dotnet-version: 10.0.x", ci);
    }

    [Fact]
    public void T2_suite_runs_on_the_net10_runtime()
    {
        Assert.Equal(10, Environment.Version.Major);
    }
}
