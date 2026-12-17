using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitCommander.Tests;
using GitItGUI.UI;
using GitItGUI.UI.Overlays;
using GitItGUI.UI.Screens;
using GitItGUI.UI.Screens.RepoTabs;
using GitItGUI.UI.Windows;

// Isolate the process-wide Avalonia dispatcher, settings and logs from unit tests.
using var data = new TestRepo();
using var first = new TestRepo();
using var second = new TestRepo();
Environment.SetEnvironmentVariable("GITITGUI_DATA_HOME", data.Path);
foreach (var repo in new[] { first, second })
{
	File.WriteAllText(Path.Combine(repo.Path, "notes.txt"), "one\ntwo\nthree\n");
	repo.Git("add", "notes.txt");
	repo.Git("commit", "-m", "initial");
}
File.WriteAllText(Path.Combine(first.Path, "notes.txt"), "first\nsecond\nthree\n");
using var hub = new TestRepo();
hub.Git("symbolic-ref", "HEAD", "refs/heads/idle");
second.Git("remote", "add", "origin", hub.Path);
second.Git("push", "-u", "origin", "main");
AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
var window = new MainWindow();
window.Show();

void Wait(Func<bool> condition, [CallerArgumentExpression(nameof(condition))] string description = "")
{
	// Run the dispatcher loop so timers (including batched Git output) tick too.
	var frame = new DispatcherFrame();
	using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
	using var timeout = deadline.Token.Register(() => Dispatcher.UIThread.Post(() => frame.Continue = false));
	using var poll = DispatcherTimer.Run(() =>
	{
		window.UpdateLayout();
		if (!condition()) return true;
		frame.Continue = false;
		return false;
	}, TimeSpan.FromMilliseconds(10));
	Dispatcher.UIThread.PushFrame(frame);
	if (deadline.IsCancellationRequested) throw new TimeoutException(description);
}

void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
RepoScreen Open(TestRepo repo)
{
	var opening = window.OpenRepository(repo.Path);
	Wait(() => opening.IsCompleted);
	opening.GetAwaiter().GetResult();
	Wait(() => window.ActiveRepository?.IsEffectivelyEnabled == true);
	return window.ActiveRepository;
}

var original = Open(first);
var changes = original.FindControl<ChangesTab>("changesTab");
var draft = changes.FindControl<TextBox>("commitMessageTextBox");
draft.Text = "first draft";
var other = Open(second);
var bar = window.FindControl<StackPanel>("repositoryTabs");
if (other == original || bar.Children.Count != 2) throw new Exception("Expected two sessions");
other.FindControl<ChangesTab>("changesTab").FindControl<TextBox>("commitMessageTextBox").Text = "second draft";

// The server is asked in the background on every full refresh. A change made
// outside the app (here a pull) is noticed by the quick refresh as well.
var sync = other.FindControl<TextBlock>("syncStatus");
var dot = other.FindControl<Avalonia.Controls.Shapes.Ellipse>("statusDot");
Wait(() => sync.Text == "Up to date" && dot.Classes.Contains("synced"));
hub.Git("checkout", "main");
hub.Git("commit", "--allow-empty", "-m", "pushed by someone else");
other.Refresh();
Wait(() => sync.Text == "Remote has new commits" && !dot.Classes.Contains("synced"));
second.Git("pull");
other.QuickRefresh();
Wait(() => sync.Text == "Up to date" && other.IsEffectivelyEnabled);
if (other.repoManager.head.Commit != hub.Git("rev-parse", "HEAD")) throw new Exception("Expected the pulled commit");
if (original.FindControl<TextBlock>("syncStatus").Text != "Local changes · No upstream branch")
	throw new Exception("Unexpected status for a repository without a remote");
if (Open(first) != original || draft.Text != "first draft" || bar.Children.Count != 2)
	throw new Exception("Switching repositories lost the original session");
if (!bar.Children[0].Classes.Contains("active") || bar.Children[1].Classes.Contains("active"))
	throw new Exception("The active tab does not match the visible repository");

var tabs = original.FindControl<TabControl>("tabControl");
tabs.SelectedIndex = 2;
var history = original.FindControl<HistoryTab>("historyTab");
Wait(() => history.FindControl<ListBox>("commitsList").ItemCount == 1);
Wait(() => history.FindControl<ListBox>("patchList").ItemCount > 0);
Click(history.FindControl<Button>("openFile"));
Wait(() => history.FindControl<TextBlock>("fileScope").Text.Contains("notes.txt"));
tabs.SelectedIndex = 0;

void Apply(string list, string button)
{
	var files = changes.FindControl<ListBox>(list);
	Wait(() => files.ItemCount == 1);
	files.SelectedIndex = 0;
	Click(changes.FindControl<Button>("compareButton"));
	Wait(() => window.OwnedWindows.OfType<DiffWindow>().Any());
	var diff = window.OwnedWindows.OfType<DiffWindow>().Single();
	var action = diff.FindControl<Button>(button);
	Wait(() => action.IsEnabled);
	Click(action);
	Wait(() => diff.IndexChanged && diff.FindControl<TextBlock>("stageStatus").Text.StartsWith("Index updated"));
	diff.Close();
	Wait(() => original.IsEffectivelyEnabled);
}

Apply("unstagedChangesListBox", "applyLine");
if (first.Git("show", ":notes.txt") != "first\ntwo\nthree" || second.Git("status", "--porcelain") != "")
	throw new Exception("Line staging affected the wrong content or repository");
Apply("stagedChangesListBox", "applyHunk");
if (first.Git("diff", "--cached") != "") throw new Exception("Hunk was not unstaged");

// The dialog and its controls must stay put when output or cancellation availability changes.
var processing = window.FindControl<ProcessingOverlay>("processingOverlay");
var status = processing.FindControl<TextBox>("statusTextBox");
var output = processing.FindControl<TextBox>("outputTextBox");
var cancel = processing.FindControl<Button>("cancelButton");
var dialog = (Border)processing.Content;
var controls = (Grid)status.Parent;
var layout = () => (dialog.Bounds, controls.Bounds, status.Bounds, cancel.Bounds, output.Bounds);
var manager = original.repoManager;
window.ShowProcessingOverlay();
var version = manager.dispatcher.RunAsync(() => manager.repository.RunGenericCmd("git version"));
Wait(() => version.IsCompletedSuccessfully && output.Text?.StartsWith("git version ") == true);
if (status.Text != "GitCommander: git version" || output.Text != manager.repository.lastResult)
	throw new Exception("Command and output were not kept separate");
output.Focus();
output.SelectAll();
if (!output.IsReadOnly || !output.CanCopy || output.SelectedText != output.Text)
	throw new Exception("Expected selectable, read-only Git output");
output.ClearSelection();
if (!cancel.IsEffectivelyVisible || cancel.IsEnabled || cancel.Bounds.Width == 0 || status.Bounds.Width == 0)
	throw new Exception("Expected a visible, disabled Cancel button next to the status field");
var shortBounds = layout();
string command = "git log -1 --format=" + string.Join("%n", Enumerable.Range(1, 80));
string longCommand = "GitCommander: " + command;
var running = manager.dispatcher.RunAsync(() => manager.repository.RunGenericCmd(command));
Wait(() => running.IsCompletedSuccessfully && status.Text == longCommand);
var logScroll = output.GetVisualDescendants().OfType<ScrollViewer>().First();
Wait(() => logScroll.Offset.Y > 0);
if (!output.Text.EndsWith("80") || output.Text.Contains("git version"))
	throw new Exception("Expected the latest command's output only");
if (layout() != shortBounds || status.TextWrapping != Avalonia.Media.TextWrapping.NoWrap)
	throw new Exception("Long Git output changed the processing dialog layout");
var scroll = status.GetVisualDescendants().OfType<ScrollViewer>().First();
if (scroll.Extent.Width <= scroll.Viewport.Width) throw new Exception("Expected horizontally scrollable Git output");
status.Focus();
status.SelectAll();
if (!status.IsReadOnly || !status.CanCopy || status.SelectedText != longCommand)
	throw new Exception("Expected selectable, read-only processing output");
status.Copy();
var copied = window.Clipboard.TryGetTextAsync();
Wait(() => copied.IsCompleted);
if (copied.GetAwaiter().GetResult() != longCommand) throw new Exception("Clipboard did not receive the full command");
window.HideProcessingOverlay();

// Exercise Cancel with a local server that accepts connections but never replies.
using var server = new TcpListener(IPAddress.Loopback, 0);
server.Start();
var cloning = window.CloneRepository(data.Path, $"git://{server.LocalEndpoint}/pending.git");
var cloneConnection = server.AcceptTcpClientAsync();
Wait(() => cloneConnection.IsCompleted && cancel.IsEffectivelyVisible && cancel.IsEffectivelyEnabled);
if (layout() != shortBounds) throw new Exception("Enabling Cancel moved the processing controls");
using (var client = cloneConnection.GetAwaiter().GetResult())
{
	Wait(() => !string.IsNullOrEmpty(output.Text));
	if (status.Text != "GitCommander: git clone" || output.Text.Contains("git version") || layout() != shortBounds)
		throw new Exception("Expected live clone output in a fresh, fixed-size dialog");
	Click(cancel);
	if (cancel.IsEnabled || !cancel.IsVisible) throw new Exception("Cancel should remain visible but disabled after clicking");
	Wait(() => cloning.IsCompleted);
	var message = window.FindControl<MessageOverlay>("messageOverlay");
	if (!message.IsVisible || message.FindControl<TextBlock>("titleTextBox").Text != "Operation canceled")
		throw new Exception("Expected a canceled clone");
	Click(message.FindControl<Button>("okButton"));
	if (window.ActiveRepository != original || bar.Children.Count != 2) throw new Exception("Clone left an unwanted tab");
}

// A tab can also be closed during a background transfer. Disposal must
// stop Git before joining the worker.
first.Git("remote", "add", "origin", $"git://{server.LocalEndpoint}/test");

// A server that never answers must not hold up the refresh that asked it.
first.Git("config", "branch.main.remote", "origin");
first.Git("config", "branch.main.merge", "refs/heads/main");
var asking = server.AcceptTcpClientAsync();
original.Refresh();
var pendingSync = original.FindControl<TextBlock>("syncStatus");
Wait(() => asking.IsCompleted && original.IsEffectivelyEnabled && pendingSync.Text.EndsWith("Checking remote…"));
using var question = asking.GetAwaiter().GetResult();

string canceled = null;
manager.repository.OperationCanceled += command => canceled = command;
var pending = manager.dispatcher.RunAsync(() => manager.repository.Fetch());
var connected = server.AcceptTcpClientAsync();
Wait(() => connected.IsCompleted && manager.repository.CurrentOperation != null);
using var connection = connected.GetAwaiter().GetResult();
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
using var unblock = deadline.Token.Register(connection.Dispose);
Click(bar.Children[0].GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("closeTab")));
if (deadline.IsCancellationRequested || !pending.IsCompletedSuccessfully || pending.Result || canceled != "fetch")
	throw new Exception("Closing the tab did not stop the transfer");
Wait(() => window.ActiveRepository == other && bar.Children.Count == 1 && other.IsEffectivelyEnabled);
if (!bar.Children[0].Classes.Contains("active")) throw new Exception("Adjacent tab did not become active");
if (original.repoManager.repository != null) throw new Exception("Closed repository was not disposed");
// Closing also stops the unanswered background question instead of leaving Git running.
question.ReceiveTimeout = 15000;
try
{
	var received = new byte[256];
	while (question.GetStream().Read(received) > 0) { }
}
catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: not SocketError.TimedOut }) { }
window.Close();
if (other.repoManager.repository != null) throw new Exception("The final repository did not close");
Console.WriteLine("Desktop smoke passed: workspace, history, partial staging, session cleanup.");
