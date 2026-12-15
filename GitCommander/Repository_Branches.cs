using System;
using System.Collections.Generic;
using System.Linq;

namespace GitCommander
{
	public class BranchInfo
	{
		public string name {get; internal set;}
		public string fullname {get; internal set;}
		public RemoteState remoteState {get; internal set;}
	}

	public class BranchState
	{
		public string name {get; internal set;}
		public string fullname {get; internal set;}
		public RemoteState remoteState {get; internal set;}

		public bool isActive {get; internal set;}
		public bool isRemote {get; internal set;}
		public bool isTracking {get; internal set;}
		public bool isHead {get; internal set;}
		public bool isHeadDetached {get; internal set;}
		public bool isUnborn {get; internal set;}
		public BranchInfo headPtr {get; internal set;}
		public BranchInfo tracking {get; internal set;}

		public override string ToString()
		{
			return fullname;
		}
	}

	public partial class Repository
	{
		private const string LocalRefPrefix = "refs/heads/";
		private const string RemoteRefPrefix = "refs/remotes/";

		public bool DeleteBranch(string branch, bool isRemote)
		{
			lock (this)
			{
				return Git("branch", isRemote ? "-dr" : "-d", "--", branch);
			}
		}

		public bool DeleteRemoteBranch(string branch, string remote)
		{
			lock (this)
			{
				return Git("push", "--progress", "--delete", "--", remote, branch);
			}
		}

		public bool RenameActiveBranch(string newBranchName)
		{
			lock (this)
			{
				return Git("branch", "-m", "--", newBranchName);
			}
		}

		public bool RenameNonActiveBranch(string currentBranchName, string newBranchName)
		{
			lock (this)
			{
				return Git("branch", "-m", "--", currentBranchName, newBranchName);
			}
		}

		public bool SetActiveBranchTracking(string fullBranchName)
		{
			lock (this)
			{
				return Git("branch", "--set-upstream-to=" + fullBranchName);
			}
		}

		public bool RemoveActiveBranchTracking()
		{
			lock (this)
			{
				return Git("branch", "--unset-upstream");
			}
		}

		public bool PruneRemoteBranches()
		{
			lock (this)
			{
				// run main prune command
				if (!Git("remote", "prune", "origin")) return false;

				// validate branch states
				if (!GetBrancheStates(out var branchStates)) return false;

				// check if HEAD needs to be reset
				if (!branchStates.Any(x => x.isHead && x.remoteState?.name == "origin"))
				{
					BranchState localBranchWithBrokenRemoteState = null;
					foreach (var b in branchStates)
					{
						if (!b.isRemote && b.tracking?.remoteState?.name == "origin")
						{
							foreach (var bOther in branchStates)
							{
								if (b == bOther) continue;
								if (bOther.isRemote && b.tracking.fullname == bOther.fullname)
								{
									localBranchWithBrokenRemoteState = b;
									break;
								}
							}
						}

						if (localBranchWithBrokenRemoteState != null) break;
					}

					if (localBranchWithBrokenRemoteState != null)
					{
						return Git("symbolic-ref", "refs/remotes/origin/HEAD", RemoteRefPrefix + localBranchWithBrokenRemoteState.tracking.fullname);
					}
				}

				return true;
			}
		}

		public bool GetRemotePrunableBrancheNames(out string[] branchName)
		{
			lock (this)
			{
				branchName = null;
				if (!Git("fetch", "--dry-run", "--porcelain", "--prune", "--no-recurse-submodules", "origin")) return false;
				var branchNameList = new List<string>();
				foreach (string line in lastResult.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
				{
					// Porcelain: <flag> <old-oid> <new-oid> <local-ref>
					if (!line.StartsWith("- ", StringComparison.Ordinal)) continue;
					string reference = line[(line.LastIndexOf(' ') + 1)..];
					if (reference.StartsWith(RemoteRefPrefix, StringComparison.Ordinal))
						branchNameList.Add(reference[RemoteRefPrefix.Length..]);
				}

				branchName = branchNameList.ToArray();
				return true;
			}
		}
		
		public bool GetBrancheStates(out BranchState[] branchStates)
		{
			return GetBrancheStates(out branchStates, out _);
		}

		public bool GetBrancheStates(out BranchState[] branchStates, out RemoteState[] remoteStates)
		{
			lock (this)
			{
				branchStates = null;
				if (!GetRemoteStates(out remoteStates)) return false;
				// Ref names cannot contain NUL or newlines. Never parse commit subjects or
				// localized tracking annotations, and do not let Git abbreviate ambiguous refs.
				const string format = "%(refname)%00%(HEAD)%00%(symref)%00%(upstream)%00%(upstream:remotename)%00%(upstream:remoteref)";
				if (!Git("for-each-ref", "--format=" + format, "refs/heads", "refs/remotes")) return false;

				var states = new List<BranchState>();
				foreach (string line in lastResult.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
				{
					var fields = line.Split('\0');
					if (fields.Length != 6)
					{
						lastError = "Unexpected Git branch metadata.";
						return false;
					}

					var info = ParseBranchRef(fields[0], remoteStates);
					var tracking = GetUpstream(fields[3], fields[4], fields[5], remoteStates);
					states.Add(new BranchState
					{
						name = info.name,
						fullname = info.fullname,
						remoteState = info.remoteState,
						isActive = fields[1] == "*",
						isRemote = fields[0].StartsWith(RemoteRefPrefix, StringComparison.Ordinal),
						isHead = info.remoteState != null && info.name == "HEAD",
						headPtr = fields[2].Length == 0 ? null : ParseBranchRef(fields[2], remoteStates),
						isTracking = tracking != null,
						tracking = tracking
					});
				}

				// Neither a detached HEAD nor an unborn branch has a matching local ref.
				if (!states.Any(x => x.isActive))
				{
					if (!Git("branch", "--show-current")) return false;
					bool detached = string.IsNullOrEmpty(lastResult);
					string name = detached ? "HEAD" : lastResult;
					states.Insert(0, new BranchState
					{
						name = name, fullname = name, isActive = true,
						isHead = detached, isHeadDetached = detached, isUnborn = !detached
					});
				}

				branchStates = states.ToArray();
				return true;
			}
		}

		private static BranchInfo ParseBranchRef(string reference, RemoteState[] remotes)
		{
			if (!reference.StartsWith(RemoteRefPrefix, StringComparison.Ordinal))
			{
				string local = reference.StartsWith(LocalRefPrefix, StringComparison.Ordinal) ? reference[LocalRefPrefix.Length..] : reference;
				return new BranchInfo {name = local, fullname = local};
			}

			// Both the remote and the branch can contain slashes. Prefer the longest
			// configured prefix; stale refs can outlive their remote's configuration.
			string fullname = reference[RemoteRefPrefix.Length..];
			RemoteState remote = null;
			foreach (var candidate in remotes)
			{
				if ((remote == null || candidate.name.Length > remote.name.Length) &&
					fullname.StartsWith(candidate.name + "/", StringComparison.Ordinal)) remote = candidate;
			}
			int slash = remote?.name.Length ?? fullname.IndexOf('/');
			if (slash >= 0) remote ??= new RemoteState(fullname[..slash], null);
			return new BranchInfo {name = fullname[(slash + 1)..], fullname = fullname, remoteState = remote};
		}

		private static BranchInfo GetUpstream(string upstream, string remoteName, string remoteRef, RemoteState[] remotes)
		{
			if (remoteName.Length == 0 || !remoteRef.StartsWith(LocalRefPrefix, StringComparison.Ordinal)) return null;
			// Display the mapped tracking ref, but ask the server for the source
			// branch. A custom fetch refspec can give them different names.
			var info = ParseBranchRef(upstream, remotes);
			info.name = remoteRef[LocalRefPrefix.Length..];
			// Git uses "." as the repository for a local upstream.
			info.remoteState = remoteName == "." ? new RemoteState(".", ".") :
				Array.Find(remotes, r => r.name == remoteName) ?? new RemoteState(remoteName, null);
			return info;
		}

		public bool CheckoutBranch(string branch)
		{
			lock (this)
			{
				return Git("checkout", branch, "--");
			}
		}

		public bool CheckoutNewBranch(string branch)
		{
			lock (this)
			{
				return Git("checkout", "-b", branch);
			}
		}

		public bool PushLocalBranchToRemote(string branch, string remote)
		{
			lock (this)
			{
				return Git("push", "--progress", "-u", "--", remote, branch);
			}
		}

		public bool MergeBranchIntoActive(string branch)
		{
			lock (this)
			{
				return Git("merge", "--", branch);
			}
		}

		public bool IsUpToDateWithRemote(string remote, string branch, out bool yes)
		{
			lock (this)
			{
				yes = false;
				// HEAD may have a different name from its upstream. Compare the actual
				// tips, not a possibly stale remote-tracking ref or fetch diagnostics.
				if (!Git("rev-parse", "--verify", "HEAD")) return false;
				string head = lastResult;
				string reference = LocalRefPrefix + branch;
				if (!Git("ls-remote", "--heads", "--", remote, reference)) return false;

				// ls-remote patterns can match suffixes. A missing exact ref is a
				// successful lookup of a gone branch, not a connection failure.
				yes = lastResult.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
					.Contains(head + "\t" + reference);
				return true;
			}
		}
	}
}
