using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using GitCommander;
using GitItGUI.Core;

namespace GitItGUI.UI.Screens.RepoTabs;

internal readonly record struct HistoryPatchLine(string Text, bool Added, bool Removed, bool Hunk)
{
	public static List<HistoryPatchLine> Parse(string patch)
	{
		var rows = new List<HistoryPatchLine>();
		bool inHunk = false;
		foreach (var line in patch.AsSpan().EnumerateLines())
		{
			if (line.StartsWith("diff --git ")) inHunk = false;
			bool hunk = line.StartsWith("@@");
			inHunk |= hunk;
			bool added = inHunk && line.StartsWith("+"), removed = inHunk && line.StartsWith("-");
			// Bound the amount of text laid out by any single virtualized item.
			var remaining = line;
			do
			{
				int length = Math.Min(remaining.Length, 512);
				if (length < remaining.Length && char.IsHighSurrogate(remaining[length - 1])) --length;
				rows.Add(new HistoryPatchLine(remaining[..length].ToString(), added, removed, hunk));
				remaining = remaining[length..];
			} while (!remaining.IsEmpty);
		}
		return rows;
	}
}

public partial class HistoryTab : UserControl
{
	private const int PageSize = 250;
	private RepoManager manager;
	private string filename;
	private HistoryCommit[] commits = [];
	private int historyRequest, filesRequest, patchRequest;

	public HistoryTab() => InitializeComponent();

	public void Init(RepoScreen owner) => manager = owner.repoManager;

	public void OpenHistory(string filename)
	{
		this.filename = filename;
		scope.IsVisible = filename == null;
		clearFile.IsVisible = fileScope.IsVisible = filename != null;
		fileScope.Text = filename == null ? "" : $"HEAD  /  {filename}";
		ToolTip.SetTip(fileScope, filename);
		search.Text = "";
		ResetHistory();
	}

	public void Refresh() => LoadHistory(false);

	private void ResetHistory()
	{
		commits = [];
		commitsList.ItemsSource = null;
		Refresh();
	}

	private async void LoadHistory(bool append)
	{
		if (manager?.isOpen != true) return;
		int request = ++historyRequest;
		var previous = commits;
		string path = filename;
		bool current = scope.SelectedIndex == 1;
		more.IsEnabled = false;
		countLabel.Text = "Loading…";
		historyStatus.Text = "";
		try
		{
			var result = await manager.dispatcher.RunAsync(() =>
			{
				int count = Math.Max(PageSize, previous.Length);
				HistoryPage page;
				if (append && previous.Length > 0)
				{
					// Overlap one commit to detect moving refs between page requests.
					page = manager.repository.GetHistory(previous.Length - 1, PageSize + 1, path, current);
					if (page.Commits.FirstOrDefault()?.Id == previous[^1].Id)
						page = page with { Commits = [.. previous, .. page.Commits.AsSpan(1)] };
					else page = manager.repository.GetHistory(0, count + PageSize, path, current);
				}
				else page = manager.repository.GetHistory(0, count, path, current);

				bool same = page.Commits.Length == previous.Length && previous.Zip(page.Commits)
					.All(pair => pair.First.Id == pair.Second.Id && pair.First.Refs == pair.Second.Refs);
				return (Page: page, Rows: same ? null : HistoryRow.Layout(page.Commits, path != null));
			});
			if (request != historyRequest || manager.repository == null) return;
			more.IsEnabled = result.Page.HasMore;
			if (result.Rows != null) commits = result.Page.Commits;
			countLabel.Text = CountText();
			if (commits.Length == 0)
				historyStatus.Text = path != null ? "No committed changes to this path on HEAD." : "No commits yet.";
			if (result.Rows == null) return;
			string selected = (commitsList.SelectedItem as HistoryRow)?.Commit.Id;
			commitsList.ItemsSource = result.Rows;
			if (commits.Length == 0) return;
			int index = append && previous.Length < commits.Length ? previous.Length :
				Math.Max(0, Array.FindIndex(commits, c => c.Id == selected));
			commitsList.SelectedIndex = index;
			commitsList.ScrollIntoView(index);
		}
		catch (Exception ex)
		{
			if (request != historyRequest || manager.repository == null) return;
			commits = [];
			commitsList.ItemsSource = null;
			countLabel.Text = "History unavailable";
			historyStatus.Text = ex.Message;
		}
	}

	private string CountText() => $"{commits.Length:N0} {(commits.Length == 1 ? "commit" : "commits")}";

	private async void CommitChanged(object sender, SelectionChangedEventArgs e)
	{
		int request = ++filesRequest;
		filesList.ItemsSource = null;
		filesTitle.Text = "Changed files";
		commitId.Text = commitAuthor.Text = commitMessage.Text = "";
		detailsScroll.Offset = default;
		SetPatchStatus("");
		if (commitsList.SelectedItem is not HistoryRow row) return;
		var commit = row.Commit;
		commitId.Text = commit.Id;
		commitAuthor.Text = $"{commit.Author} <{commit.Email}> · {commit.Authored:yyyy-MM-dd HH:mm zzz}";
		commitMessage.Text = commit.Message;
		if (commit.Parents.Length != 0)
			commitMessage.Text += "\n\nParents: " + string.Join(", ", commit.Parents.Select(id => id[..9]));
		SetPatchStatus("Loading changes…");
		try
		{
			// Let keyboard navigation settle before queuing more Git processes.
			await Task.Delay(75);
			if (request != filesRequest || manager.repository == null) return;
			var files = await manager.dispatcher.RunAsync(() => manager.repository.GetHistoryFiles(commit));
			if (request != filesRequest || manager.repository == null) return;
			filesTitle.Text = $"Changed files ({files.Length:N0})" + (commit.Parents.Length > 1 ? " · vs first parent" : "");
			filesList.ItemsSource = files;
			if (files.Length == 0)
			{
				SetPatchStatus("No files changed in this commit.");
				return;
			}
			int index = Array.FindIndex(files, f => f.Path == (commit.FilePath ?? filename));
			filesList.SelectedIndex = Math.Max(0, index);
			filesList.ScrollIntoView(filesList.SelectedIndex);
		}
		catch (Exception ex)
		{
			if (request == filesRequest) SetPatchStatus(ex.Message);
		}
	}

	private void SetPatchStatus(string text)
	{
		++patchRequest;
		patchStatus.Text = text;
		patchList.ItemsSource = null;
		patchTitle.Text = "Diff";
		openFile.IsEnabled = filesList.SelectedItem != null;
	}

	private async void FileChanged(object sender, SelectionChangedEventArgs e)
	{
		SetPatchStatus("");
		if (filesList.SelectedItem is not HistoryFile file || commitsList.SelectedItem is not HistoryRow row) return;
		int request = patchRequest;
		patchTitle.Text = file.DisplayPath;
		patchStatus.Text = "Loading diff…";
		try
		{
			await Task.Delay(60);
			if (request != patchRequest || manager.repository == null) return;
			var lines = await manager.dispatcher.RunAsync(() =>
				HistoryPatchLine.Parse(manager.repository.GetHistoryPatch(row.Commit, file)));
			if (request != patchRequest || manager.repository == null) return;
			patchStatus.Text = lines.Count == 0 ? "No diff available." : "";
			patchList.ItemsSource = lines;
			if (lines.Count != 0) patchList.ScrollIntoView(0);
		}
		catch (Exception ex)
		{
			if (request == patchRequest) patchStatus.Text = ex.Message;
		}
	}

	private void FindClick(object sender, RoutedEventArgs e)
	{
		string term = search.Text?.Trim();
		countLabel.Text = CountText();
		if (string.IsNullOrEmpty(term)) return;
		bool Matches(string text) => text.Contains(term, StringComparison.OrdinalIgnoreCase);
		for (int offset = 1; offset <= commits.Length; ++offset)
		{
			int i = (commitsList.SelectedIndex + offset) % commits.Length;
			var c = commits[i];
			if (!Matches(c.Id) && !Matches(c.Author) && !Matches(c.Email) && !Matches(c.Refs) && !Matches(c.Message)) continue;
			commitsList.SelectedIndex = i;
			commitsList.ScrollIntoView(i);
			return;
		}
		countLabel.Text = "No match";
	}

	private void SearchKeyDown(object sender, KeyEventArgs e)
	{
		if (e.Key != Key.Enter) return;
		FindClick(sender, e);
		e.Handled = true;
	}

	private void ScopeChanged(object sender, SelectionChangedEventArgs e)
	{
		if (manager != null) ResetHistory();
	}

	private void FileClick(object sender, RoutedEventArgs e)
	{
		if (filesList.SelectedItem is HistoryFile file) OpenHistory(file.Path);
	}

	private void ClearFileClick(object sender, RoutedEventArgs e) => OpenHistory(null);
	private void MoreClick(object sender, RoutedEventArgs e) => LoadHistory(true);
}
