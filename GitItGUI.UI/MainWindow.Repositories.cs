using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using GitItGUI.Core;
using GitItGUI.UI.Screens;
using GitItGUI.UI.Utils;

namespace GitItGUI.UI;

public partial class MainWindow
{
	private sealed record RepositoryTab(string Path, RepoScreen Screen, Border Header);
	private readonly List<RepositoryTab> repositories = [];
	private RepoScreen opening;
	public RepoScreen ActiveRepository { get; private set; }

	internal async Task CancelOperation(GitCommander.Repository.GitOperation operation)
	{
		try { await operation.CancelAsync(); }
		catch (Exception ex) { ShowMessageOverlay("Could not stop Git", ex.Message); }
	}

	private RepositoryTab FindRepository(string path) => repositories.FirstOrDefault(tab =>
		string.Equals(tab.Path, path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

	public Task OpenRepository(string path) => OpenRepository(path, manager => manager.Open(path));

	public Task CloneRepository(string destination, string url) => OpenRepository(null,
		manager => manager.Clone(url, destination, out string path) && manager.Open(path));

	public Task CreateRepository(string path, bool lfs, bool defaults) => OpenRepository(path, manager =>
		manager.Create(path) && manager.Open(path) && (!lfs || manager.AddGitLFSSupport(defaults)));

	private async Task OpenRepository(string requestedPath, Func<RepoManager, bool> open)
	{
		if (opening != null || Busy) return;
		if (requestedPath != null && FindRepository(Path.TrimEndingDirectorySeparator(requestedPath)) is { } existing)
		{
			Navigate(existing.Screen);
			return;
		}

		var screen = new RepoScreen();
		opening = screen;
		screen.Init();
		var manager = screen.repoManager;
		manager.repository.OperationChanged += operation => OnUI(() =>
		{
			if (screen == (opening ?? ActiveRepository)) processingOverlay.SetOperation(operation);
		});
		ShowProcessingOverlay();
		bool added = false;
		try
		{
			// Don't publish partial state from a failed open or a duplicate worktree.
			manager.disableRepoRefreshedCallback = true;
			bool success = await manager.dispatcher.RunAsync(() => open(manager));
			manager.disableRepoRefreshedCallback = false;
			if (!success)
			{
				if (manager.CanceledCommand != null)
					ShowMessageOverlay("Operation canceled", $"Stopped git {manager.CanceledCommand}. Files already written may remain on disk.");
				else
					ShowMessageOverlay("Unable to open repository", string.IsNullOrEmpty(manager.LastError)
						? "Check the repository path and Git configuration." : manager.LastError);
				return;
			}
			string path = manager.repository.repoPath;
			if (FindRepository(path) is { } duplicate)
			{
				Navigate(duplicate.Screen);
				return;
			}
			AddRepository(path, screen);
			added = true;
			screen.Opened();
			Navigate(screen);
			if (!manager.isEmpty && !manager.ChangesExist() && manager.CanceledCommand == null)
				await screen.CheckMaintenanceAsync();
		}
		catch (Exception ex)
		{
			ShowMessageOverlay("Repository error", ex.Message);
		}
		finally
		{
			opening = null;
			if (!added) screen.Dispose();
			HideProcessingOverlay();
		}
	}

	private void AddRepository(string path, RepoScreen screen)
	{
		string name = Path.GetFileName(path);
		var select = new Button
		{
			Classes = { "flat", "select" },
			Content = name.Length == 0 ? path : name,
			ContentTemplate = (IDataTemplate)Resources["RepositoryName"]
		};
		var close = new Button { Classes = { "flat", "closeTab" }, Content = "×" };
		Avalonia.Automation.AutomationProperties.SetName(close, $"Close {select.Content}");
		var header = new Border
		{
			Classes = { "repository" },
			Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { select, close } }
		};
		ToolTip.SetTip(select, path);
		ToolTip.SetTip(close, $"Close {path} (Ctrl+W)");
		select.Click += (_, _) => Navigate(screen);
		close.Click += (_, _) => CloseRepository(screen);
		repositories.Add(new(path, screen, header));
		pages.Children.Add(screen);
		repositoryTabs.Children.Add(header);
		repositoryBar.IsVisible = true;
	}

	internal void CloseRepository(RepoScreen screen)
	{
		int index = repositories.FindIndex(tab => tab.Screen == screen);
		if (index < 0) return;
		var tab = repositories[index];
		repositories.RemoveAt(index);
		repositoryTabs.Children.Remove(tab.Header);
		pages.Children.Remove(screen);
		repositoryBar.IsVisible = repositories.Count != 0;
		if (ActiveRepository == screen)
			Navigate(repositories.Count == 0 ? startScreen : repositories[Math.Min(index, repositories.Count - 1)].Screen);
		screen.Dispose();
	}

	internal void UpdateWatchers()
	{
		foreach (var tab in repositories) tab.Screen.repoManager.UpdateWatching();
	}

	private void HomeClick(object sender, RoutedEventArgs e) => Navigate(startScreen);

	private async void OpenClick(object sender, RoutedEventArgs e)
	{
		string path = await PlatformUtils.SelectFolderAsync("Open repository");
		if (path != null) await OpenRepository(path);
	}

	private void WorkspaceKeyDown(object sender, KeyEventArgs e)
	{
		var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
		// Only the exact chord is a shortcut. AltGr arrives as Ctrl+Alt on Windows,
		// so typing "ó" or "@" on some layouts must not open a dialog or close a tab.
		bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
		if (Busy || (e.KeyModifiers & ~KeyModifiers.Shift) != primary) return;
		if (e.Key == Key.Tab && repositories.Count != 0)
		{
			int index = repositories.FindIndex(tab => tab.Screen == ActiveRepository);
			int step = shift ? -1 : 1;
			if (index < 0 && step < 0) index = 0;
			Navigate(repositories[(index + step + repositories.Count) % repositories.Count].Screen);
		}
		else if (shift) return;
		else if (e.Key == Key.O) OpenClick(sender, e);
		else if (e.Key == Key.W && ActiveRepository != null) CloseRepository(ActiveRepository);
		else return;
		e.Handled = true;
	}
}
