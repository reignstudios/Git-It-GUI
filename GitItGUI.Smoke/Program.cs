using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitCommander;
using GitCommander.Tests;
using GitItGUI.UI;
using GitItGUI.UI.Images;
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
	Wait(() => window.ActiveRepository != null && !window.Busy);
	return window.ActiveRepository;
}

MessageOverlay Message(string title)
{
	var message = window.FindControl<MessageOverlay>("messageOverlay");
	Wait(() => message.IsVisible && message.FindControl<TextBlock>("titleTextBox").Text == title);
	return message;
}
string MessageText(MessageOverlay message) => message.FindControl<SelectableTextBlock>("messageLabel").Text;
void Dismiss(MessageOverlay message)
{
	Click(message.FindControl<Button>("okButton"));
	Wait(() => !window.Busy);
}

// Opening a folder that is not a repository reports Git's reason, not a generic sentence.
var plain = Directory.CreateTempSubdirectory("GitItGUI plain ");
try
{
	var failed = window.OpenRepository(plain.FullName);
	var refused = Message("Unable to open repository");
	if (!MessageText(refused).Contains("not a git repository")) throw new Exception("Expected Git's own error: " + MessageText(refused));
	Dismiss(refused);
	Wait(() => failed.IsCompleted);
}
finally { plain.Delete(true); }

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
Wait(() => sync.Text == "Up to date" && !window.Busy);
if (other.repoManager.head.Commit != hub.Git("rev-parse", "HEAD")) throw new Exception("Expected the pulled commit");
if (original.FindControl<TextBlock>("syncStatus").Text != "Local changes · No upstream branch")
	throw new Exception("Unexpected status for a repository without a remote");

// A failed pull explains itself with Git's message and leaves the work alone.
File.WriteAllText(Path.Combine(hub.Path, "notes.txt"), "remote edit\n");
hub.Git("commit", "-am", "remote edit");
File.WriteAllText(Path.Combine(second.Path, "notes.txt"), "local edit\n");
Click(other.FindControl<ChangesTab>("changesTab").FindControl<Button>("pullButton"));
var rejected = Message("Error");
if (!MessageText(rejected).StartsWith("Failed to pull changes\n\n") || !MessageText(rejected).Contains("would be overwritten by merge") ||
	MessageText(rejected).Contains('%'))
	throw new Exception("Expected Git's reason without progress counters: " + MessageText(rejected));
Dismiss(rejected);
if (File.ReadAllText(Path.Combine(second.Path, "notes.txt")) != "local edit\n") throw new Exception("A failed pull changed the file");
second.Git("checkout", "--", "notes.txt");
other.Refresh();
Wait(() => sync.Text == "1 behind" && !window.Busy);
second.Git("pull");
other.QuickRefresh();
Wait(() => sync.Text == "Up to date" && !window.Busy);
File.WriteAllText(Path.Combine(second.Path, "notes.txt"), "one\ntwo\nthree\n");
second.Git("commit", "-am", "restore");
other.QuickRefresh();
Wait(() => sync.Text == "1 ahead" && !window.Busy);

// Shortcuts need the exact chord: AltGr is reported as Ctrl+Alt on Windows.
var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
bool Press(Key key, KeyModifiers modifiers)
{
	var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };
	window.RaiseEvent(args);
	return args.Handled;
}
if (Press(Key.W, primary | KeyModifiers.Alt) || Press(Key.O, primary | KeyModifiers.Alt) || Press(Key.W, primary | KeyModifiers.Shift) ||
	bar.Children.Count != 2 || window.ActiveRepository != other)
	throw new Exception("A key combination with extra modifiers acted as a shortcut");
// Focus navigation must not take Ctrl+Tab for itself when a control has the focus.
other.FindControl<ChangesTab>("changesTab").FindControl<TextBox>("commitMessageTextBox").Focus();
if (!Press(Key.Tab, primary | KeyModifiers.Shift) || window.ActiveRepository != original)
	throw new Exception("Expected the previous repository");
if (!Press(Key.Tab, primary) || window.ActiveRepository != other) throw new Exception("Expected the next repository");

// A file listed on both sides shows what happened on each side.
if (ImagePool.GetImage(FileStates.ModifiedInIndex | FileStates.DeletedFromWorkdir, true) != ImagePool.modifiedImage ||
	ImagePool.GetImage(FileStates.ModifiedInIndex | FileStates.DeletedFromWorkdir, false) != ImagePool.deletedImage ||
	ImagePool.GetImage(FileStates.DeletedFromIndex | FileStates.NewInWorkdir, true) != ImagePool.deletedImage ||
	ImagePool.GetImage(FileStates.Conflicted | FileStates.ModifiedInIndex, false) != ImagePool.conflictedImage)
	throw new Exception("File icons do not match their list");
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
	Wait(() => !window.Busy);
}

// A refresh keeps the selected file and the reading position of its preview.
var unstaged = changes.FindControl<ListBox>("unstagedChangesListBox");
var preview = changes.FindControl<SelectableTextBlock>("previewTextBox");
var previewScroll = changes.FindControl<ScrollViewer>("previewScroll");
string Shown() => string.Concat(preview.Inlines.OfType<Avalonia.Controls.Documents.Run>().Select(run => run.Text));
File.WriteAllLines(Path.Combine(first.Path, "long.txt"), Enumerable.Range(1, 400).Select(line => "line " + line));
original.QuickRefresh();
Wait(() => unstaged.ItemCount == 2 && !window.Busy);
unstaged.SelectedItem = unstaged.Items.Cast<FileState>().Single(file => file.filename == "long.txt");
Wait(() => Shown().Contains("line 400") && previewScroll.Extent.Height > previewScroll.Viewport.Height);
previewScroll.Offset = new Vector(0, 300);
int emptied = 0;
void CountEmpty(object sender, EventArgs e) { if (preview.Inlines.Count == 0) emptied++; }
preview.LayoutUpdated += CountEmpty;
File.AppendAllText(Path.Combine(first.Path, "long.txt"), "line 401\n");
original.QuickRefresh();
Wait(() => Shown().Contains("line 401") && !window.Busy);
preview.LayoutUpdated -= CountEmpty;
if ((unstaged.SelectedItem as FileState)?.filename != "long.txt" || unstaged.SelectedItems.Count != 1)
	throw new Exception("Refreshing lost the selected file");
if (previewScroll.Offset.Y != 300 || emptied != 0)
	throw new Exception($"Refreshing reset the preview (offset {previewScroll.Offset.Y}, shown empty {emptied} times)");
if (changes.FindControl<TextBlock>("previewName").Text != "long.txt" || !changes.FindControl<Button>("compareButton").IsEnabled)
	throw new Exception("Refreshing detached the preview from its file");
// A file that is gone is no longer previewed.
File.Delete(Path.Combine(first.Path, "long.txt"));
original.QuickRefresh();
Wait(() => unstaged.ItemCount == 1 && !window.Busy);
if (unstaged.SelectedItem != null || preview.Inlines.Count != 0 || changes.FindControl<Button>("compareButton").IsEnabled)
	throw new Exception("Expected an empty preview after its file disappeared");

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

// Short operations never show the dialog; they only hold input for a moment.
var workspace = window.FindControl<Grid>("screens");
draft.Focus();
window.ShowProcessingOverlay();
var centre = new Point(window.ClientSize.Width / 2, window.ClientSize.Height / 2);
bool Hits(Point point, Visual target) => window.InputHitTest(point) is Visual hit && (hit == target || target.IsVisualAncestorOf(hit));
// Hit testing uses the last rendered frame, which can lag behind layout. Pump
// the dispatcher until the overlay owns that frame or the quiet period expires.
Wait(() => Hits(centre, processing) || !processing.Pending);
if (!window.Busy || !processing.Pending || dialog.Opacity != 0 || processing.Background != Avalonia.Media.Brushes.Transparent ||
	!workspace.IsEnabled || !draft.IsFocused)
	throw new Exception("A starting operation should not change what is on screen");
if (Hits(centre, dialog) || !Hits(new Point(5, 5), processing))
	throw new Exception("A starting operation should own pointer input without offering Cancel");
if (!Press(Key.Tab, primary) || window.ActiveRepository != original || !Press(Key.A, KeyModifiers.None))
	throw new Exception("A starting operation should swallow key presses");
window.HideProcessingOverlay();
if (window.Busy || !draft.IsFocused || Press(Key.A, KeyModifiers.None)) throw new Exception("A short operation should leave focus alone");
window.ShowProcessingOverlay();
Wait(() => !processing.Pending && Hits(centre, dialog));
if (dialog.Opacity != 1 || processing.Background == Avalonia.Media.Brushes.Transparent || workspace.IsEnabled)
	throw new Exception("A longer operation should show the dialog and disable the workspace");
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
Wait(() => asking.IsCompleted && !window.Busy && pendingSync.Text.EndsWith("Checking remote…"));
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
Wait(() => window.ActiveRepository == other && bar.Children.Count == 1 && !window.Busy);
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
