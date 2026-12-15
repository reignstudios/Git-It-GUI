using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitItGUI.Core;

namespace GitItGUI.UI.Windows;

internal readonly record struct DiffCell(int Number, string Text, bool Added, bool Removed, bool MissingNewline)
{
	public bool Gap => Text == null;
	public string LineNumber => Gap ? null : Number == 0 ? "↳" : Number.ToString();
	public string Marker => Added ? "+" : Removed ? "−" : null;
}

internal readonly record struct DiffDisplayRow(DiffCell Left, DiffCell Right, int LogicalIndex);

public partial class DiffWindow : Window
{
	private readonly CancellationTokenSource lifetime = new();
	private readonly FileComparison initial;
	private List<int> changes = new();
	private RepoManager manager;
	private PartialStage stage;
	private bool applying;
	public bool IndexChanged { get; private set; }

	public DiffWindow()
	{
		InitializeComponent();
		Closed += (_, _) =>
		{
			lifetime.Cancel();
			lifetime.Dispose();
		};
	}

	public DiffWindow(string filename, string leftTitle, string leftText, string rightTitle, string rightText)
		: this()
	{
		Title = $"{filename} — Compare files";
		initial = new(leftTitle, leftText, rightTitle, rightText);
		fileLabel.Text = filename;
		leftLabel.Text = leftTitle;
		rightLabel.Text = rightTitle;
		ToolTip.SetTip(fileLabel, filename);
		ToolTip.SetTip(leftLabel, leftTitle);
		ToolTip.SetTip(rightLabel, rightTitle);
		Opened += Load;

		async void Load(object sender, EventArgs args)
		{
			Opened -= Load;
			await ShowComparison(initial.LeftText, initial.RightText);
		}
	}

	public void EnableStaging(RepoManager manager, GitCommander.FileState file, bool staged, FileComparison pair)
	{
		this.manager = manager;
		stageBar.IsVisible = true;
		string action = staged ? "Unstage" : "Stage";
		applyLine.Content = action + " line";
		applyHunk.Content = action + " hunk";
		if (file.filename != fileLabel.Text || pair != initial)
		{
			stageStatus.Text = "This file does not match the displayed comparison.";
			return;
		}
		stageStatus.Text = "Checking file…";
		// Selectable text handles pointer presses for copying. Select its row
		// too, so the buttons never act on a previously highlighted line.
		lines.AddHandler(PointerPressedEvent, (_, e) =>
		{
			if (e.Source is SelectableTextBlock text && e.GetCurrentPoint(lines).Properties.IsLeftButtonPressed &&
				text.FindAncestorOfType<ListBoxItem>() is { } item)
				lines.SelectedIndex = lines.IndexFromContainer(item);
		}, RoutingStrategies.Tunnel);
		Opened += Check;

		async void Check(object sender, EventArgs args)
		{
			Opened -= Check;
			var token = lifetime.Token;
			try
			{
				var session = await manager.dispatcher.RunAsync(() => new PartialStage(manager.repository, file, staged, pair));
				if (token.IsCancellationRequested) return;
				stage = session;
				stageStatus.Text = "Select a changed row. A replacement includes both sides.";
				UpdateActions();
			}
			catch (Exception ex)
			{
				if (!token.IsCancellationRequested) stageStatus.Text = ex.Message;
			}
		}
	}

	private async Task ShowComparison(string leftText, string rightText, int near = 0)
	{
		var token = lifetime.Token;
		try
		{
			var result = await Task.Run(() => Prepare(leftText, rightText, token), token);
			if (token.IsCancellationRequested) return;

			lines.SelectedIndex = -1;
			changes = result.Changes;
			lines.ItemsSource = result.Rows;
			message.IsVisible = result.Rows.Count == 0;
			if (message.IsVisible) message.Text = "Both files are empty";
			removedLabel.Text = $"−{result.Removed:N0}";
			addedLabel.Text = $"+{result.Added:N0}";
			previous.IsEnabled = next.IsEnabled = changes.Count > 0;
			if (changes.Count == 0)
			{
				positionLabel.Text = "No changes";
				UpdateActions();
			}
			else
			{
				int target = changes.BinarySearch(near);
				if (target < 0) target = Math.Min(~target, changes.Count - 1);
				SelectRow(changes[target]);
			}
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested) { }
		catch (Exception ex)
		{
			if (token.IsCancellationRequested) return;
			stage = null;
			lines.ItemsSource = null;
			message.IsVisible = true;
			message.Text = $"Could not compare these files: {ex.Message}";
		}
	}

	private void UpdateActions()
	{
		if (manager == null) return;
		applyLine.IsEnabled = applyHunk.IsEnabled = stage != null && !applying && CurrentChange() >= 0;
		if (stage != null && !IndexChanged && lines.ItemsSource != null && changes.Count == 0)
			stageStatus.Text = "No visible line changes. Use the whole-file action for mode or line-ending changes.";
	}

	private async void ApplyClick(object sender, RoutedEventArgs e)
	{
		if (applying || stage == null || lines.SelectedItem is not DiffDisplayRow row || CurrentChange() < 0) return;
		bool hunk = sender == applyHunk;
		int near = lines.SelectedIndex;
		applying = true;
		UpdateActions();
		stageStatus.Text = "Updating index…";
		try
		{
			await manager.dispatcher.RunAsync(() => stage.Apply(manager.repository, row.LogicalIndex, hunk));
			IndexChanged = true;
			await ShowComparison(stage.Comparison.LeftText, stage.Comparison.RightText, near);
			stageStatus.Text = changes.Count == 0 ? "Index updated. No changes left in this comparison." : "Index updated.";
		}
		catch (Exception ex)
		{
			// A final newline dependency can be resolved by selecting the whole hunk.
			if (ex is not InvalidOperationException) stage = null;
			stageStatus.Text = ex.Message;
		}
		finally
		{
			applying = false;
			UpdateActions();
		}
	}

	protected override void OnClosing(WindowClosingEventArgs e)
	{
		// The caller refreshes after ShowDialog returns. Don't close mid-write.
		if (applying) e.Cancel = true;
		base.OnClosing(e);
	}

	private static (List<DiffDisplayRow> Rows, List<int> Changes, int Removed, int Added)
		Prepare(string left, string right, CancellationToken token)
	{
		var diff = LineDiff.Compare(left, right, token);
		var rows = new List<DiffDisplayRow>(diff.Count);
		var starts = new List<int>();
		int removed = 0, added = 0;
		bool inChange = false;
		for (int i = 0; i < diff.Count; ++i)
		{
			var row = diff[i];
			token.ThrowIfCancellationRequested();
			bool changed = row.Kind != LineDiff.Change.Equal;
			if (changed && !inChange) starts.Add(rows.Count);
			inChange = changed;
			if (changed && row.Left != null) ++removed;
			if (changed && row.Right != null) ++added;

			// Limit the amount of text Avalonia has to shape in a single
			// virtualized item, even for a multi-megabyte line of minified code.
			int x = 0, y = 0;
			do
			{
				rows.Add(new DiffDisplayRow(
					TakeCell(row.Left, row.LeftNumber, ref x, false, changed),
					TakeCell(row.Right, row.RightNumber, ref y, changed, false), i));
			} while (x < row.Left?.Length || y < row.Right?.Length);
		}
		return (rows, starts, removed, added);
	}

	private static DiffCell TakeCell(string line, int number, ref int offset, bool added, bool removed)
	{
		if (line == null || offset >= line.Length) return default;
		int start = offset;
		bool terminated = line.EndsWith('\n');
		int length = line.Length - (terminated ? 1 : 0);
		int end = Math.Min(start + 512, length);
		if (end < length && char.IsHighSurrogate(line[end - 1]) && char.IsLowSurrogate(line[end])) --end;
		offset = end == length ? line.Length : end;
		return new DiffCell(start == 0 ? number : 0, line[start..end], added, removed, !terminated && end == length);
	}

	// Return a change index or, on a context line, the complemented
	// insertion point so either direction jumps to the nearest change.
	private int CurrentChange()
	{
		int index = changes.BinarySearch(lines.SelectedIndex);
		if (index < 0 && lines.SelectedItem is DiffDisplayRow row && (row.Left.Removed || row.Right.Added))
			return ~index - 1;
		return index;
	}

	private void SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		UpdateActions();
		if (changes.Count == 0) return;
		int current = CurrentChange();
		positionLabel.Text = current >= 0 ? $"Change {current + 1:N0} of {changes.Count:N0}" :
			changes.Count == 1 ? "1 change" : $"{changes.Count:N0} changes";
	}

	private void Navigate(int direction)
	{
		if (changes.Count == 0) return;
		int current = CurrentChange();
		int index = current >= 0 ? current + direction : ~current + Math.Min(direction, 0);
		SelectRow(changes[(index + changes.Count) % changes.Count]);
	}

	private void SelectRow(int target)
	{
		lines.SelectedIndex = target;
		lines.ScrollIntoView(target);

		// ScrollIntoView may place a distant target at the very bottom.
		// Leave room to read the rest of the change, including wrapped rows.
		Dispatcher.UIThread.Post(() =>
		{
			if (lines.SelectedIndex != target || lines.Scroll == null) return;
			var point = lines.ContainerFromIndex(target)?.TranslatePoint(default, lines);
			if (point.HasValue)
				lines.Scroll.Offset += new Vector(0, point.Value.Y - lines.Bounds.Height / 4);
		}, DispatcherPriority.Loaded);
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		if (e.Key == Key.F7)
		{
			Navigate(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
			e.Handled = true;
		}
		base.OnKeyDown(e);
	}

	private void PreviousClick(object sender, RoutedEventArgs e) => Navigate(-1);
	private void NextClick(object sender, RoutedEventArgs e) => Navigate(1);
	private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
