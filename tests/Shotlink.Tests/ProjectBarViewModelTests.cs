using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shotlink.Core.Projects;
using Shotlink.Core.ViewModels;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Unit tests for the Core-only <see cref="ProjectBarViewModel"/>. These cover the window-title and
/// dirty/open-state bookkeeping driven by the <see cref="IProjectService"/> events, the dialog-hook
/// wiring for New/Open/Save-As, the Save/Save-As/Close/Exit command behaviour, and the transient
/// status bar that reports outcomes.
/// </summary>
public sealed class ProjectBarViewModelTests
{
    private static (ProjectBarViewModel ViewModel, IProjectService ProjectService) CreateViewModel(
        IProjectService? projectService = null)
    {
        projectService ??= Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns((IProjectSession?)null);
        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);
        return (vm, projectService);
    }

    [Fact]
    public void Constructor_SetsDefaults_WhenNoProjectOpen()
    {
        var (vm, _) = CreateViewModel();

        Assert.Equal("ShotLink", vm.Title);
        Assert.Equal(string.Empty, vm.ActiveProjectName);
        Assert.Null(vm.ProjectRoot);
        Assert.False(vm.IsProjectOpen);
        Assert.False(vm.IsDirty);
        Assert.False(vm.IsBusy);
        Assert.Equal(string.Empty, vm.StatusBarMessage);
    }

    [Fact]
    public void Constructor_RefreshesTitle_WhenProjectAlreadyOpen()
    {
        var session = Substitute.For<IProjectSession>();
        session.Name.Returns("Hero Cut");
        session.ProjectPath.Returns(@"C:\footage\Hero Cut.shotlink");
        session.ProjectRoot.Returns(@"C:\footage");
        session.IsDirty.Returns(false);
        var projectService = Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns(session);

        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);

        Assert.Equal("Hero Cut", vm.ActiveProjectName);
        Assert.Equal(@"ShotLink — Hero Cut — C:\footage\Hero Cut.shotlink", vm.Title);
        Assert.Equal(@"C:\footage", vm.ProjectRoot);
        Assert.True(vm.IsProjectOpen);
    }

    [Fact]
    public void DirtyChanged_Fires_WhenProjectMarksDirty()
    {
        var session = Substitute.For<IProjectSession>();
        session.IsDirty.Returns(true);
        var projectService = Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns(session);

        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);

        Assert.True(vm.IsDirty);
    }

    [Fact]
    public void SaveCommand_CannotExecute_WhenNoProjectOpen()
    {
        var (vm, _) = CreateViewModel();

        Assert.False(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task SaveCommand_SavesActiveProject_WhenOpen()
    {
        var session = Substitute.For<IProjectSession>();
        session.Name.Returns("Hero Cut");
        session.ProjectRoot.Returns(@"C:\footage");
        session.IsDirty.Returns(false);
        var projectService = Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns(session);
        projectService.SaveAsync().Returns(IProjectResult.Ok(session, "Saved project."));

        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);
        Assert.True(vm.SaveCommand.CanExecute(null));

        await vm.Save();

        await projectService.Received(1).SaveAsync();
        Assert.Equal("Saved project.", vm.StatusBarMessage);
    }

    [Fact]
    public async Task SaveAsCommand_InvokesHandler_AndSaves()
    {
        var session = Substitute.For<IProjectSession>();
        session.Name.Returns("Hero Cut");
        session.ProjectRoot.Returns(@"C:\footage");
        session.IsDirty.Returns(true);
        var projectService = Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns(session);
        projectService.SaveAsAsync(@"C:\new.shotlink").Returns(IProjectResult.Ok(session, "Saved as."));

        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);
        vm.SaveAsProjectHandler = () => Task.FromResult<string?>(@"C:\new.shotlink");

        await vm.SaveAs();

        await projectService.Received(1).SaveAsAsync(@"C:\new.shotlink");
        Assert.Equal("Saved as.", vm.StatusBarMessage);
    }

    [Fact]
    public async Task SaveAsCommand_ReportsError_WhenHandlerThrows()
    {
        var session = Substitute.For<IProjectSession>();
        session.Name.Returns("Hero Cut");
        session.ProjectRoot.Returns(@"C:\footage");
        session.IsDirty.Returns(true);
        var projectService = Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns(session);

        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);
        vm.SaveAsProjectHandler = () => throw new InvalidOperationException("boom");

        await vm.SaveAs();

        await projectService.DidNotReceive().SaveAsAsync(Arg.Any<string>());
        Assert.Contains("Error saving project", vm.StatusBarMessage);
    }

    [Fact]
    public async Task SaveAsCommand_ReportsFailure_WhenNoHandlerRegistered()
    {
        var session = Substitute.For<IProjectSession>();
        session.Name.Returns("Hero Cut");
        session.ProjectRoot.Returns(@"C:\footage");
        session.IsDirty.Returns(true);
        var projectService = Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns(session);

        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);

        await vm.SaveAs();

        await projectService.DidNotReceive().SaveAsAsync(Arg.Any<string>());
        Assert.Contains("not available", vm.StatusBarMessage);
    }

    [Fact]
    public void CloseProjectCommand_CannotExecute_WhenNoProjectOpen()
    {
        var (vm, _) = CreateViewModel();

        Assert.False(vm.CloseProjectCommand.CanExecute(null));
    }

    [Fact]
    public async Task CloseProjectCommand_ClosesActiveProject()
    {
        var session = Substitute.For<IProjectSession>();
        session.Name.Returns("Hero Cut");
        session.ProjectRoot.Returns(@"C:\footage");
        session.IsDirty.Returns(false);
        var projectService = Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns(session);

        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);
        Assert.True(vm.CloseProjectCommand.CanExecute(null));

        await vm.CloseProject();

        await projectService.Received(1).CloseAsync();
    }

    [Fact]
    public void ReloadCommand_CannotExecute_WhenNoProjectOpen()
    {
        var (vm, _) = CreateViewModel();

        Assert.False(vm.ReloadCommand.CanExecute(null));
    }

    [Fact]
    public async Task ReloadCommand_ReloadsActiveProject_WhenProjectPathPresent()
    {
        var session = Substitute.For<IProjectSession>();
        session.Name.Returns("Hero Cut");
        session.ProjectRoot.Returns(@"C:\footage");
        session.IsDirty.Returns(false);
        session.ProjectPath.Returns(@"C:\footage\Hero Cut.shotlink");
        var projectService = Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns(session);
        projectService.OpenAsync(@"C:\footage\Hero Cut.shotlink").Returns(IProjectResult.Ok(session, "Reloaded."));

        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);

        await vm.Reload();

        await projectService.Received(1).OpenAsync(@"C:\footage\Hero Cut.shotlink");
        Assert.Equal("Reloaded.", vm.StatusBarMessage);
    }

    [Fact]
    public void ExitCommand_RaisesExitRequested()
    {
        var (vm, _) = CreateViewModel();

        var raised = false;
        vm.ExitRequested += () => { raised = true; };

        vm.Exit();

        Assert.True(raised);
    }

    [Fact]
    public async Task NewProjectCommand_CallsHandler_AndOpensProject()
    {
        var session = Substitute.For<IProjectSession>();
        session.Name.Returns("Fresh");
        session.ProjectRoot.Returns(@"C:\footage");
        session.IsDirty.Returns(false);
        session.ProjectPath.Returns(@"C:\footage\Fresh.shotlink");
        var projectService = Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns((IProjectSession?)null);
        projectService.CreateAsync("Fresh", @"C:\footage").Returns(IProjectResult.Ok(session, "Created."));
        projectService.OpenAsync(@"C:\footage\Fresh.shotlink").Returns(IProjectResult.Ok(session, "Opened."));

        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);
        vm.NewProjectHandler = () => Task.FromResult<string?>(@"C:\footage\Fresh.shotlink");

        await vm.NewProject();

        await projectService.Received(1).CreateAsync("Fresh", @"C:\footage");
        await projectService.Received(1).OpenAsync(@"C:\footage\Fresh.shotlink");
        Assert.Equal("Opened.", vm.StatusBarMessage);
    }

    [Fact]
    public async Task NewProjectCommand_ReportsFailure_WhenNoHandlerRegistered()
    {
        var (vm, _) = CreateViewModel();

        await vm.NewProject();

        Assert.Contains("not available", vm.StatusBarMessage);
    }

    [Fact]
    public async Task NewProjectCommand_ReturnsQuietly_WhenHandlerReturnsNull()
    {
        var projectService = Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns((IProjectSession?)null);

        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);
        vm.NewProjectHandler = () => Task.FromResult<string?>(null);

        await vm.NewProject();

        await projectService.DidNotReceive().OpenAsync(Arg.Any<string>());
    }

    [Fact]
    public void ShowAbout_CallsHandler()
    {
        var (vm, _) = CreateViewModel();

        var called = false;
        vm.ShowAboutHandler = () => { called = true; };

        vm.ShowAbout();

        Assert.True(called);
    }

    [Fact]
    public async Task LoadRecentAsync_PopulatesSubmenu()
    {
        var projectService = Substitute.For<IProjectService>();
        projectService.LoadRecentAsync().Returns(new[]
        {
            new RecentProject(Guid.NewGuid(), "Recent One", @"C:\recent\One.shotlink", DateTime.UtcNow),
        });

        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);

        await vm.LoadRecentAsync();

        Assert.True(vm.HasRecentProjects);
        Assert.Single(vm.RecentProjects);
        Assert.Equal(@"C:\recent\One.shotlink", vm.RecentProjects[0].Path);
    }

    [Fact]
    public async Task OpenProject_CallsUpgrade_WhenLegacyWarningConfirmed()
    {
        var projectService = Substitute.For<IProjectService>();
        var session = Substitute.For<IProjectSession>();
        projectService.ActiveProject.Returns(session);

        projectService.OpenAsync(Arg.Any<string>()).Returns(
            IProjectResult.OkLegacy(session, "Opened."));
        projectService.UpgradeAsync().Returns(IProjectResult.Ok(session, "Upgraded."));

        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);
        vm.OpenProjectHandler = () => Task.FromResult<string?>(@"C:\legacy\Legacy.shotlink");
        vm.ShowLegacyProjectWarning = _ => Task.FromResult(true);

        await vm.OpenProject();

        await projectService.Received().UpgradeAsync();
        Assert.Contains("Upgraded", vm.StatusBarMessage);
    }

    [Fact]
    public async Task OpenProject_Reverts_WhenLegacyWarningCancelled()
    {
        var projectService = Substitute.For<IProjectService>();
        var session = Substitute.For<IProjectSession>();
        projectService.ActiveProject.Returns(session);

        projectService.OpenAsync(Arg.Any<string>()).Returns(
            IProjectResult.OkLegacy(session, "Opened."));

        var vm = new ProjectBarViewModel(projectService, NullLogger<ProjectBarViewModel>.Instance);
        vm.OpenProjectHandler = () => Task.FromResult<string?>(@"C:\legacy\Legacy.shotlink");
        vm.ShowLegacyProjectWarning = _ => Task.FromResult(false);

        await vm.OpenProject();

        projectService.Received().RevertToPrevious();
        await projectService.DidNotReceive().UpgradeAsync();
        Assert.Contains("cancelled", vm.StatusBarMessage);
    }
}
