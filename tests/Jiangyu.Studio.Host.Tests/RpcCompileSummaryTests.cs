namespace Jiangyu.Studio.Host.Tests;

/// <summary>
/// Tests for the <c>getCompileSummary</c> RPC handler, whose counts the compile dossier
/// and the agent show before a build.
/// </summary>
public class RpcCompileSummaryTests : IDisposable
{
    private readonly string _projectDir;
    private readonly string? _previousProjectRoot;

    public RpcCompileSummaryTests()
    {
        _projectDir = Path.Combine(Path.GetTempPath(), "jiangyu-summary-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_projectDir);
        _previousProjectRoot = RpcContext.ProjectRoot;
        RpcContext.ProjectRoot = Path.GetFullPath(_projectDir);
    }

    public void Dispose()
    {
        RpcContext.ProjectRoot = _previousProjectRoot;
        try { Directory.Delete(_projectDir, recursive: true); } catch { }
    }

    private void Touch(string relative)
    {
        var path = Path.Combine(_projectDir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0]);
    }

    [Fact]
    public void Counts_CoverBothAdditionLayoutsAndEveryPrefabTheCompileBuilds()
    {
        Touch("unity/Assets/Prefabs/doll/default/main.prefab");
        Touch("unity/Assets/Prefabs/dir/test_cube.prefab");
        Touch("unity/Assets/Prefabs/dir/test_cube.prefab.meta");
        Touch("assets/prefabs/shared/crate.bundle");
        Touch("assets/sprites/lrm5/icon.png");
        Touch("assets/additions/sprites/badge.png");
        Touch("assets/textures/skin.png");
        Touch("assets/audio/fire/01.wav");

        var summary = RpcHandlers.GetCompileSummary(null);

        Assert.Equal(3, summary.GetProperty("prefabs").GetInt32());
        Assert.Equal(2, summary.GetProperty("sprites").GetInt32());
        Assert.Equal(1, summary.GetProperty("textures").GetInt32());
        Assert.Equal(1, summary.GetProperty("audio").GetInt32());
    }
}
