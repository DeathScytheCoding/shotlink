using Shotlink.Core.ViewModels;
using Shotlink.Core.Projects;
using Xunit;

namespace Shotlink.Tests;

/// <summary>V1-32: media browser folder listing, project-membership badges and preview entry.</summary>
public class MediaBrowserViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mb-" + Guid.NewGuid());

    public MediaBrowserViewModelTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        File.WriteAllText(Path.Combine(_root, "b.mp4"), "12");
        File.WriteAllText(Path.Combine(_root, "a.MOV"), "1");
        File.WriteAllText(Path.Combine(_root, "notes.txt"), "x");
        File.WriteAllText(Path.Combine(_root, "sub", "c.mkv"), "1");
    }

    public void Dispose() => Directory.Delete(_root, true);

    private MediaBrowserViewModel CreateBrowser()
    {
        var policy = new MediaPathAccessPolicy();
        policy.ApproveRoot(_root);
        return new MediaBrowserViewModel(new PathResolver(policy));
    }

    [Fact]
    public void NavigateTo_ListsFoldersFirst_ThenOnlySupportedVideos()
    {
        var vm = CreateBrowser();
        Assert.True(vm.NavigateTo(_root));

        Assert.Equal(new[] { "sub", "a.MOV", "b.mp4" }, vm.Items.Select(i => i.Name));
        Assert.True(vm.Items[0].IsFolder);
        Assert.True(vm.CanGoUp);
    }

    [Fact]
    public void OpenSelectedFolder_AndGoUp_Navigate()
    {
        var vm = CreateBrowser();
        vm.NavigateTo(_root);
        vm.SelectedItem = vm.Items[0];
        vm.OpenSelectedFolder();
        Assert.Equal(Path.Combine(_root, "sub"), vm.CurrentFolder);
        Assert.Equal(new[] { "c.mkv" }, vm.Items.Select(i => i.Name));
        vm.GoUp();
        Assert.Equal(_root, vm.CurrentFolder);
    }

    [Fact]
    public void ProjectPaths_MarkFilesInProject_AndBlockAdd()
    {
        var vm = CreateBrowser();
        vm.NavigateTo(_root);
        vm.SetProjectPaths(new[] { Path.Combine(_root, "b.mp4") });

        var b = vm.Items.Single(i => i.Name == "b.mp4");
        var a = vm.Items.Single(i => i.Name == "a.MOV");
        Assert.True(b.InProject);
        Assert.False(a.InProject);

        vm.SelectedItem = b;
        Assert.False(vm.CanAddSelected);
        vm.SelectedItem = a;
        Assert.True(vm.CanAddSelected);
    }

    [Fact]
    public void SelectedFile_IsTransientEntryForVideos_AndNullForFolders()
    {
        var vm = CreateBrowser();
        vm.NavigateTo(_root);

        vm.SelectedItem = vm.Items[0];
        Assert.Null(vm.SelectedFile);

        vm.SelectedItem = vm.Items.Single(i => i.Name == "b.mp4");
        Assert.Equal(Path.Combine(_root, "b.mp4"), vm.SelectedFile!.FilePath);
        Assert.Equal(2, vm.SelectedFile.FileSize);
    }

    [Fact]
    public void NavigateTo_MissingFolder_ReturnsFalse()
    {
        var vm = CreateBrowser();
        Assert.False(vm.NavigateTo(Path.Combine(_root, "nope")));
    }
}
