using GitCommander;
using System;
using System.Collections.Generic;

namespace GitItGUI.Core
{
	public enum MergeResults
	{
		Succeeded,
		Conflicts,
		Error
	}

	public partial class RepoManager
	{
		public bool isEmpty {get; private set;}
		public BranchState activeBranch {get; private set;}
		public BranchState[] branchStates {get; private set;}
		public RemoteState[] remoteStates {get; private set;}

		private bool RefreshBranches(bool isRefreshMode)
		{
			try
			{
				if (!repository.GetBrancheStates(out var bStates, out var rStates)) throw new Exception(repository.lastError);
				var active = Array.Find(bStates, x => x.isActive);
				if (active == null || active.isRemote) throw new Exception("Could not identify the current local HEAD.");

				branchStates = bStates;
				remoteStates = rStates;
				activeBranch = active;
				// An orphan checkout may have no commits of its own in a non-empty repo.
				isEmpty = active.isUnborn && bStates.Length == 1;
			}
			catch (Exception e)
			{
				DebugLog.LogError("BranchManager.Refresh Failed: " + e.Message);
				return false;
			}

			return true;
		}

		public BranchState[] GetNonActiveBranches(bool getRemotes)
		{
			lock(this)
			{
				if (branchStates == null) return new BranchState[0];

				var nonActiveBranches = new List<BranchState>();
				foreach (var branch in branchStates)
				{
					if (!branch.isActive && (getRemotes || !branch.isRemote)) nonActiveBranches.Add(branch);
				}

				return nonActiveBranches.ToArray();
			}
		}

		private static string BranchReference(BranchState branch) =>
			(branch.isRemote ? "refs/remotes/" : "refs/heads/") + branch.fullname;

		public MergeResults MergeBranchIntoActive(BranchState srcBranch)
		{
			lock (this)
			{
				MergeResults mergeResult;
				try
				{
					bool merged = repository.MergeBranchIntoActive(BranchReference(srcBranch));
					string error = repository.lastError;
					if (!repository.ConflitedExist(out bool conflicts)) throw new Exception(repository.lastError);
					if (!merged && !conflicts) throw new Exception(error);
					mergeResult = conflicts ? MergeResults.Conflicts : MergeResults.Succeeded;
				}
				catch (Exception e)
				{
					DebugLog.LogError("BranchManager.Merge Failed: " + e.Message);
					mergeResult = MergeResults.Error;
				}
			
				Refresh();
				return mergeResult;
			}
		}

		public bool Checkout(BranchState branch, bool useFullname = false)
		{
			lock (this)
			{
				if (activeBranch == null) return false;

				bool success = true;
				try
				{
					string name = useFullname ? branch.fullname : branch.name;
					if (activeBranch.name != name)
					{
						if (!repository.CheckoutBranch(name)) throw new Exception(repository.lastError);
					}
					else
					{
						DebugLog.LogError("Already on branch: " + name);
						success = false;
					}
				}
				catch (Exception e)
				{
					DebugLog.LogError("BranchManager.Checkout Failed: " + e.Message);
					success = false;
				}
			
				Refresh();
				return success;
			}
		}

		public bool CheckoutNewBranch(string branchName, string remoteName = null)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					// create branch
					if (!repository.CheckoutNewBranch(branchName)) throw new Exception(repository.lastError);

					// push branch to remote
					if (!string.IsNullOrEmpty(remoteName) && !repository.PushLocalBranchToRemote(branchName, remoteName))
						throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Add new Branch Error: " + e.Message);
					success = false;
				}
			
				Refresh();
				return success;
			}
		}

		public bool DeleteNonActiveBranch(BranchState branch)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					if (!repository.DeleteBranch(branch.fullname, branch.isRemote)) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Delete new Branch Error: " + e.Message);
					success = false;
				}

				Refresh();
				return success;
			}
		}

		public bool RenameActiveBranch(string newBranchName)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					if (!repository.RenameActiveBranch(newBranchName)) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Rename active Branch Error: " + e.Message);
					success = false;
				}

				Refresh();
				return success;
			}
		}

		public bool RenameNonActiveBranch(BranchState currentBranch, string newBranchName)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					if (!repository.RenameNonActiveBranch(currentBranch.fullname, newBranchName)) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Rename non-active Branch Error: " + e.Message);
					success = false;
				}

				Refresh();
				return success;
			}
		}
		
		public bool CopyTracking(BranchState srcRemoteBranch)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					if (!repository.SetActiveBranchTracking(BranchReference(srcRemoteBranch))) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Add/Update tracking Branch Error: " + e.Message);
					success = false;
				}

				Refresh();
				return success;
			}
		}

		public bool RemoveTracking()
		{
			lock (this)
			{
				if (activeBranch == null) return false;
				if (!activeBranch.isTracking) return true;

				bool success = true;
				try
				{
					if (!repository.RemoveActiveBranchTracking()) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Remove Branch Error: " + e.Message);
					success = false;
				}

				Refresh();
				return success;
			}
		}

		public bool IsUpToDateWithRemote(out bool yes)
		{
			lock (this)
			{
				if (activeBranch == null || activeBranch.isHeadDetached || activeBranch.isUnborn)
				{
					yes = false;
					return false;
				}

				if (!activeBranch.isTracking)
				{
					yes = true;
					return true;
				}

				try
				{
					if (!repository.IsUpToDateWithRemote(activeBranch.tracking.remoteState.name, activeBranch.tracking.name, out yes)) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to check upstream status: " + e.Message);
					yes = false;
					return false;
				}
			
				return true;
			}
		}

		public bool PruneRemoteBranches()
		{
			lock (this)
			{
				bool success = true;
				try
				{
					if (!repository.PruneRemoteBranches()) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to prune branches: " + e.Message);
					success = false;
				}

				Refresh();
				return success;
			}
		}
	}
}
