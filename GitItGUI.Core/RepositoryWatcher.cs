using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace GitItGUI.Core;

internal sealed class RepositoryWatcher : IDisposable
{
	private readonly List<FileSystemWatcher> watchers = [];
	private readonly string workTree;
	private readonly string[] roots;
	private int dirty;
	private volatile bool failed;

	internal bool HasChanges => failed || Volatile.Read(ref dirty) != 0;
	internal bool NeedsRestart => failed;
	internal void Reset() => Interlocked.Exchange(ref dirty, 0);

	internal RepositoryWatcher(string workTree, string gitDirectory)
	{
		this.workTree = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workTree));
		gitDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gitDirectory));
		roots = [this.workTree, gitDirectory];

		// Linked worktrees have a private HEAD/index but share refs and config.
		string commonFile = Path.Combine(gitDirectory, "commondir");
		if (File.Exists(commonFile))
		{
			string common = File.ReadAllText(commonFile).TrimEnd('\r', '\n');
			roots = [.. roots, Path.TrimEndingDirectorySeparator(Path.GetFullPath(common, gitDirectory))];
		}

		// Watch only outermost directories, but interpret events by the most specific root.
		Array.Sort(roots, (a, b) => a.Length.CompareTo(b.Length));
		try
		{
			foreach (string root in roots)
				if (!watchers.Exists(w => Contains(w.Path, root))) Watch(root);
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	private static bool Contains(string root, string path)
	{
		var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
			? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
		return path.StartsWith(root, comparison) && (path.Length == root.Length ||
			path[root.Length] == Path.DirectorySeparatorChar || Path.EndsInDirectorySeparator(root));
	}

	private void Watch(string root)
	{
		var watcher = new FileSystemWatcher(root) { IncludeSubdirectories = true };
		watchers.Add(watcher);
		watcher.NotifyFilter |= NotifyFilters.Attributes;
		watcher.Created += Changed;
		watcher.Changed += Changed;
		watcher.Deleted += Changed;
		watcher.Renamed += Changed;
		// An overflow can lose whole subdirectory watches. Rebuild on the next scan.
		watcher.Error += (_, _) => failed = true;
		watcher.EnableRaisingEvents = true;
	}

	private void Changed(object sender, FileSystemEventArgs e)
	{
		if (HasChanges) return;
		if (Relevant(e.FullPath, e.ChangeType) || e is RenamedEventArgs rename && Relevant(rename.OldFullPath, e.ChangeType))
			Interlocked.Exchange(ref dirty, 1);
	}

	internal bool Relevant(string path, WatcherChangeTypes change)
	{
		string root = Array.FindLast(roots, dir => Contains(dir, path));
		if (root == workTree || root == null) return true;
		// FSEvents can report Created alongside Changed when a recently created
		// directory's timestamp changes. The Git root already existed at startup.
		if (path.Length == root.Length) return change is WatcherChangeTypes.Deleted or WatcherChangeTypes.Renamed;
		if (path.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)) return false;

		// Ignore object writes, reflogs, GUI drafts and activity in other worktrees.
		var relative = path.AsSpan(root.Length + 1);
		int separator = relative.IndexOf(Path.DirectorySeparatorChar);
		var name = separator < 0 ? relative : relative[..separator];
		if (name is not ("index" or "HEAD" or "refs" or "packed-refs" or "reftable" or "config" or
			"config.worktree" or "info" or "shallow" or "MERGE_MSG" or "MERGE_MODE" or
			"rebase-apply" or "rebase-merge" or "sequencer")
			&& !name.EndsWith("_HEAD", StringComparison.Ordinal)) return false;

		// Lock files also touch their parent directories. Track the actual ref
		// files, including renames from .lock, not the creation of a namespace.
		if (change == WatcherChangeTypes.Changed || (change == WatcherChangeTypes.Created && name is "refs"))
			return !Directory.Exists(path);
		return true;
	}

	public void Dispose()
	{
		foreach (var watcher in watchers) watcher.Dispose();
	}
}
