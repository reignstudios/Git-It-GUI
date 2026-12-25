using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using GitItGUI.Core;
using GitItGUI.UI.Overlays;
using GitItGUI.UI.Screens;

namespace GitItGUI.UI;

public partial class MainWindow : Window
{
	public static MainWindow singleton { get; private set; }
	private bool closed;

	public MainWindow()
	{
		singleton = this;
		DebugLog.Log("Git-It-GUI v" + VersionInfo.version);
		if (!AppManager.Init())
		{
			Content = new TextBlock { Text = "Failed to load application settings. Check logs.txt for details." };
			return;
		}

		var settings = AppManager.settings;
		SetTheme(settings.theme);
		InitializeComponent();
		foreach (var overlay in overlays.Children)
			overlay.PropertyChanged += OverlayChanged;
		processingOverlay.Revealed += UpdateOverlays;
		// A brief operation leaves the workspace enabled (see UpdateOverlays), so keep
		// keystrokes from starting a second operation or editing text behind it.
		AddHandler(KeyDownEvent, BlockInput, RoutingStrategies.Tunnel);
		AddHandler(TextInputEvent, BlockInput, RoutingStrategies.Tunnel);
		startScreen.Init();
		// Before Avalonia's focus navigation, which would use up Ctrl+Tab to move the focus.
		AddHandler(KeyDownEvent, WorkspaceKeyDown, RoutingStrategies.Tunnel);
		Title += " v" + VersionInfo.version;
		// Restore the normal size, not desktop coordinates from a previous monitor layout.
		if (settings.winWidth > 0 && settings.winHeight > 0)
		{
			Width = Math.Max(MinWidth, settings.winWidth);
			Height = Math.Max(MinHeight, settings.winHeight);
		}
		if (Screens.Primary is { } screen)
		{
			Width = Math.Min(Width, screen.WorkingArea.Width / screen.Scaling);
			Height = Math.Min(Height, screen.WorkingArea.Height / screen.Scaling);
		}
		if (settings.winMaximized) WindowState = WindowState.Maximized;
		PropertyChanged += (_, e) =>
		{
			if (e.Property == WindowStateProperty && WindowState is WindowState.Normal or WindowState.Maximized)
				settings.winMaximized = WindowState == WindowState.Maximized;
		};

		Activated += (_, _) =>
		{
			if (!Busy) ActiveRepository?.RefreshIfDirty();
		};
		// Embedded/headless windows don't launch a network update check.
		if (Application.Current.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)
			Opened += async (_, _) => OnValidated(await Task.Run(AppManager.ValidateSystem));
	}

	public void SetTheme(string theme)
	{
		AppManager.settings.theme = theme is "Dark" or "Light" ? theme : "System";
		Application.Current.RequestedThemeVariant = theme switch
		{
			"Dark" => ThemeVariant.Dark,
			"Light" => ThemeVariant.Light,
			_ => ThemeVariant.Default
		};
	}

	private void OnValidated(UpdateCheckResult result) => OnUI(() =>
	{
		if (result == UpdateCheckResult.AppVersionOutOfDate) startScreen.EnabledOutOfDate();
		string error = result switch
		{
			UpdateCheckResult.GitNotInstalledError => "Git could not be started. Check that git is on PATH.",
			UpdateCheckResult.GitLFSNotInstalledError => "Git LFS could not be started. Check that git-lfs is on PATH.",
			UpdateCheckResult.GitVersionCheckError => "Could not read the installed Git version.",
			UpdateCheckResult.GitLFSVersionCheckError => "Could not read the installed Git LFS version.",
			UpdateCheckResult.BadVersionError => "Git 2.41 or later and Git LFS 1.5.5 or later are required.",
			_ => null
		};
		if (error != null)
			ShowMessageOverlay("Git setup", error, MessageOverlayTypes.Ok, _ => Close());
	});

	/// <summary>True while a dialog or a running operation owns the window's input.</summary>
	public bool Busy => overlays.Children.Any(control => control.IsVisible);

	private void OverlayChanged(object sender, AvaloniaPropertyChangedEventArgs e)
	{
		if (e.Property == IsVisibleProperty) UpdateOverlays();
	}

	private void UpdateOverlays()
	{
		// Block keyboard input as well as pointer input behind the topmost dialog.
		var top = overlays.Children.LastOrDefault(control => control.IsVisible);
		// Until the processing dialog appears it only swallows input. Disabling the
		// workspace for a moment would grey it out and drop the keyboard focus.
		screens.IsEnabled = top == null || (top == processingOverlay && processingOverlay.Pending);
		foreach (var overlay in overlays.Children)
			overlay.IsEnabled = !overlay.IsVisible || overlay == top;
	}

	private void BlockInput(object sender, RoutedEventArgs e)
	{
		if (processingOverlay.Pending && overlays.Children.LastOrDefault(control => control.IsVisible) == processingOverlay)
			e.Handled = true;
	}

	protected override void OnClosing(WindowClosingEventArgs e)
	{
		if (screens != null && Busy) e.Cancel = true;
		base.OnClosing(e);
	}

	protected override void OnClosed(EventArgs e)
	{
		closed = true;
		processingOverlay?.End();
		if (screens != null)
		{
			var settings = AppManager.settings;
			if (WindowState == WindowState.Normal)
			{
				settings.winWidth = (int)ClientSize.Width;
				settings.winHeight = (int)ClientSize.Height;
			}
			if (settingsScreen.IsVisible) settingsScreen.Apply();
			foreach (var tab in repositories) tab.Screen.Dispose();
			AppManager.SaveSettings();
		}
		AppManager.Dispose();
		base.OnClosed(e);
	}

	private void OnUI(Action action)
	{
		if (!Dispatcher.UIThread.CheckAccess()) Dispatcher.UIThread.Post(() => OnUI(action));
		else if (!closed) action();
	}

	public void Navigate(UserControl screen) => OnUI(() =>
	{
		if (settingsScreen.IsVisible && screen != settingsScreen) settingsScreen.Apply();
		ActiveRepository = screen as RepoScreen;
		foreach (var child in pages.Children) child.IsVisible = child == screen;
		home.IsEnabled = screen != startScreen;
		foreach (var tab in repositories)
		{
			bool selected = tab.Screen == screen;
			tab.Header.Classes.Set("active", selected);
			if (selected) Dispatcher.UIThread.Post(() => tab.Header.BringIntoView(), DispatcherPriority.Loaded);
		}
		if (screen == startScreen) startScreen.Refresh();
		if (!Busy) ActiveRepository?.RefreshIfDirty();
	});

	public void ShowProcessingOverlay() => OnUI(() => processingOverlay.Begin((opening ?? ActiveRepository)?.repoManager));
	public void HideProcessingOverlay() => OnUI(processingOverlay.End);
	public void ShowWaitingOverlay() => OnUI(() => waitingOverlay.IsVisible = true);
	public void HideWaitingOverlay() => OnUI(() => waitingOverlay.IsVisible = false);
	public void HideMergingOverlay() => OnUI(() => mergingOverlay.IsVisible = false);

	public void ShowMessageOverlay(string title, string message, MessageOverlayTypes type = MessageOverlayTypes.Ok,
		MessageOverlay.DoneCallbackMethod doneCallback = null) =>
		ShowMessageOverlay(title, message, null, type, doneCallback);

	public void ShowMessageOverlay(string title, string message, string option, MessageOverlayTypes type,
		MessageOverlay.DoneCallbackMethod doneCallback) => OnUI(() =>
	{
		messageOverlay.Setup(title, message, option, type, doneCallback);
		messageOverlay.IsVisible = true;
	});

	public void ShowMergingOverlay(MergeDocument document = null,
		MergeConflictOverlay.DoneCallbackMethod doneCallback = null) => OnUI(() =>
	{
		mergingOverlay.Setup(document, doneCallback);
		mergingOverlay.IsVisible = true;
	});

	public void ShowNameEntryOverlay(string currentName, bool showRemotesOption,
		NameEntryOverlay.DoneCallbackMethod doneCallback, string title = "Enter Name", string description = null) => OnUI(() =>
	{
		nameEntryOverlay.Setup(currentName, showRemotesOption, doneCallback, title, description);
		nameEntryOverlay.IsVisible = true;
	});
}
