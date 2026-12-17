using GitCommander;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace GitItGUI.Core
{
	/// <summary>What the server last said about the active branch's upstream.</summary>
	public enum RemoteCheck
	{
		/// <summary>Nothing to ask: no upstream, a local upstream, a detached or an unborn HEAD.</summary>
		None,
		Checking,
		/// <summary>The server's branch is the commit this repository already knows.</summary>
		Current,
		/// <summary>The server's branch moved since the last fetch.</summary>
		Changed,
		/// <summary>The server no longer has the branch.</summary>
		Missing,
		Unavailable
	}

	public static class SyncStatus
	{
		/// <summary>Short text for the repository header.</summary>
		/// <param name="synced">True when nothing is waiting to be committed, pushed or pulled.</param>
		public static string Describe(bool changes, BranchState branch, HeadStatus head, RemoteCheck remote, out bool synced)
		{
			var parts = new List<string>();
			synced = !changes;
			if (changes) parts.Add("Local changes");
			// Without an upstream there is nothing to push or pull.
			if (branch == null || branch.isHeadDetached) parts.Add("Detached HEAD");
			else if (branch.isUnborn) parts.Add("No commits yet");
			else if (!branch.isTracking) parts.Add("No upstream branch");
			else
			{
				var commits = new List<string>();
				if (head?.Ahead > 0) commits.Add($"{head.Ahead:N0} ahead");
				if (head?.Behind > 0) commits.Add($"{head.Behind:N0} behind");
				if (commits.Count != 0) parts.Add(string.Join(", ", commits));
				string server = remote switch
				{
					RemoteCheck.Checking => "Checking remote…",
					RemoteCheck.Changed => "Remote has new commits",
					RemoteCheck.Missing => "Remote branch not found",
					RemoteCheck.Unavailable => "Remote unavailable",
					_ => null
				};
				if (server != null) parts.Add(server);
				synced &= commits.Count == 0 && server == null;
			}

			return parts.Count == 0 ? "Up to date" : string.Join(" · ", parts);
		}
	}

	public partial class RepoManager
	{
		private sealed record RemoteTarget(string Path, string Remote, string Branch, string Tracking, string Head);

		private static readonly TimeSpan remoteTimeout = TimeSpan.FromMinutes(2);
		private readonly object remoteGate = new();
		private RemoteTarget remoteTarget;
		private CancellationTokenSource remoteRun;
		private long remoteChecked;
		private volatile HeadStatus headStatus;

		public HeadStatus head => headStatus;
		public RemoteCheck remoteCheck { get; private set; }

		/// <summary>Raised on a background thread when <see cref="remoteCheck"/> has a new answer.</summary>
		public event Action RemoteStatusChanged;

		// Every full refresh asks the server again, but never waits for the answer:
		// the question is read-only and independent of the repository's own state.
		private void CheckRemote()
		{
			var branch = activeBranch;
			var status = headStatus;
			RemoteTarget target = null;
			if (!disposing && branch is { isTracking: true, isHeadDetached: false, isUnborn: false } && branch.tracking.remoteState.name != ".")
				target = new(repository.repoPath, branch.tracking.remoteState.name, branch.tracking.name, branch.tracking.objectId, status?.Commit);

			lock (remoteGate)
			{
				// A running check for the same commits already answers this refresh.
				if (target != null && target == remoteTarget && remoteRun != null) return;
				remoteRun?.Cancel();
				remoteRun = null;
				// Keep showing the last answer while asking about the same upstream commit
				// again, e.g. after a local commit. A fetch, pull or push starts over.
				if (target == null) remoteCheck = RemoteCheck.None;
				else if (remoteTarget == null || target with { Head = null } != remoteTarget with { Head = null } ||
					remoteCheck == RemoteCheck.None) remoteCheck = RemoteCheck.Checking;
				remoteTarget = target;
				if (target != null) StartRemoteCheck(target);
			}
		}

		/// <summary>
		/// Asks the server again when the last answer is older than <paramref name="age"/>,
		/// e.g. after the window was left in the background.
		/// </summary>
		public void CheckRemoteIfStale(TimeSpan age)
		{
			lock (remoteGate)
			{
				if (disposing || remoteTarget == null || remoteRun != null ||
					Stopwatch.GetElapsedTime(remoteChecked) < age) return;
				StartRemoteCheck(remoteTarget);
			}
		}

		private void StartRemoteCheck(RemoteTarget target)
		{
			var run = remoteRun = new CancellationTokenSource(remoteTimeout);
			Task.Run(() =>
			{
				RemoteCheck result;
				try
				{
					string tip = RemoteProbe.ReadTip(target.Path, target.Remote, target.Branch, run.Token);
					// The tracking ref can be stale or pruned while HEAD is the server's commit.
					result = tip.Length == 0 ? RemoteCheck.Missing :
						tip == target.Tracking || tip == target.Head ? RemoteCheck.Current : RemoteCheck.Changed;
				}
				catch (Exception ex)
				{
					result = RemoteCheck.Unavailable;
					if (ex is not OperationCanceledException) DebugLog.LogWarning("Remote check failed: " + ex.Message);
				}

				bool current;
				lock (remoteGate)
				{
					// A newer refresh replaced this question, or the repository closed.
					current = remoteRun == run;
					if (current)
					{
						remoteRun = null;
						remoteCheck = result;
						remoteChecked = Stopwatch.GetTimestamp();
					}
				}
				run.Dispose();
				if (current) RemoteStatusChanged?.Invoke();
			});
		}

		private void StopRemoteCheck()
		{
			lock (remoteGate)
			{
				remoteRun?.Cancel();
				remoteRun = null;
				remoteTarget = null;
				remoteCheck = RemoteCheck.None;
			}
		}
	}
}
