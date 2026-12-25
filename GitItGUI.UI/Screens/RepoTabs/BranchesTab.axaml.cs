using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GitCommander;
using GitItGUI.Core;
using GitItGUI.UI.Overlays;
using System;

namespace GitItGUI.UI.Screens.RepoTabs
{
	public partial class BranchesTab : UserControl
	{
		private RepoScreen owner;
		public void Init(RepoScreen screen) => owner = screen;

		public BranchesTab()
		{
			InitializeComponent();
		}

		public void Refresh()
		{
			var repoManager = owner.repoManager;
			
			// update active branch
			branchNameTextBox.Text = repoManager.activeBranch.fullname;
			editNameButton.IsEnabled = renameMenuItem.IsEnabled = !repoManager.activeBranch.isHeadDetached;
			editTrackingButton.IsEnabled = copyTrackingMenuItem.IsEnabled = editNameButton.IsEnabled && !repoManager.activeBranch.isUnborn;
			var remote = repoManager.activeBranch.tracking?.remoteState;
			editRemoteURLButton.IsEnabled = remote?.url != null && remote.name != ".";
			fetchMenuItem.IsEnabled = repoManager.activeBranch.isTracking || repoManager.activeBranch.isRemote;
			if (repoManager.activeBranch.isTracking)
			{
				trackedRemoteBranchTextBox.Text = repoManager.activeBranch.tracking.fullname;
				remoteURLTextBox.Text = repoManager.activeBranch.tracking.remoteState.url;
			}
			else if (repoManager.activeBranch.isRemote)
			{
				trackedRemoteBranchTextBox.Text = string.Empty;
				remoteURLTextBox.Text = repoManager.activeBranch.remoteState.url;
			}
			else
			{
				trackedRemoteBranchTextBox.Text = string.Empty;
				remoteURLTextBox.Text = string.Empty;
			}

			// update non-active branch list
			nonActiveBranchesListBox.Items.Clear();
			foreach (var branch in repoManager.branchStates)
			{
				if (branch.isActive) continue;

				var item = new ListBoxItem();
				item.Tag = branch;
				if (branch.isTracking) ToolTip.SetTip(item, "Tracking: " + branch.tracking.fullname);
				item.Content = string.Format("{0} [{1}]", branch.fullname, branch.isRemote ? "REMOTE" : "LOCAL");
				nonActiveBranchesListBox.Items.Add(item);
				item.ContextMenu = new ContextMenu();

				// switch context menu
				var switchFileMenu = new MenuItem();
				switchFileMenu.Tag = branch;
				switchFileMenu.Header = string.Format("Switch to '{0}'", branch.fullname);
				switchFileMenu.Click += SwitchFileMenu_Click;
				item.ContextMenu.Items.Add(switchFileMenu);

				// merge context menu
				var mergeFileMenu = new MenuItem();
				mergeFileMenu.Tag = branch;
				mergeFileMenu.Header = string.Format("Merge '{0}' into '{1}'", branch.fullname, repoManager.activeBranch.name);
				mergeFileMenu.Click += MergeFileMenu_Click;
				item.ContextMenu.Items.Add(mergeFileMenu);
				item.ContextMenu.Items.Add(new Separator());

				// rename context menu
				if (!branch.isRemote)
				{
					var renameFileMenu = new MenuItem();
					renameFileMenu.Tag = branch;
					renameFileMenu.Header = string.Format("Rename '{0}'", branch.fullname);
					renameFileMenu.Click += RenameFileMenu_Click;
					item.ContextMenu.Items.Add(renameFileMenu);
				}

				// delete context menu
				var deleteFileMenu = new MenuItem();
				deleteFileMenu.Tag = branch;
				deleteFileMenu.Header = string.Format("Delete '{0}'", branch.fullname);
				deleteFileMenu.Click += DeleteFileMenu_Click;
				item.ContextMenu.Items.Add(deleteFileMenu);
			}
		}

		private void renameMenuItem_Click(object sender, RoutedEventArgs e)
		{
			EditField("Rename branch", branchNameTextBox.Text, null, owner.repoManager.RenameActiveBranch, "Failed to rename branch");
		}

		private void editTrackingButton_Click(object sender, RoutedEventArgs e)
		{
			EditField("Edit tracked remote branch", trackedRemoteBranchTextBox.Text,
				"Enter a fetched remote branch, for example origin/main.", owner.repoManager.SetTracking, "Failed to update tracking");
		}

		private void editRemoteURLButton_Click(object sender, RoutedEventArgs e)
		{
			var remote = owner.repoManager.activeBranch.tracking.remoteState;
			EditField("Edit remote URL", remote.url, $"This changes the URL for all branches using '{remote.name}' in this repository.",
				url => owner.repoManager.SetRemoteURL(remote.name, url), "Failed to update remote URL");
		}

		private void EditField(string title, string current, string description, Func<string, bool> save, string error)
		{
			MainWindow.singleton.ShowNameEntryOverlay(current, false, (value, _, succeeded) =>
			{
				if (!succeeded) return;
				value = value?.Trim();
				if (value == current) return;
				if (string.IsNullOrEmpty(value))
				{
					MainWindow.singleton.ShowMessageOverlay(title, "Please enter a value.");
					return;
				}
				MainWindow.singleton.ShowProcessingOverlay();
				owner.repoManager.dispatcher.InvokeAsync(delegate()
				{
					if (!save(value)) owner.ShowError(error);
					MainWindow.singleton.HideProcessingOverlay();
				});
			}, title, description);
		}

		private void newBranchMenuItem_Click(object sender, RoutedEventArgs e)
		{
			MainWindow.singleton.ShowNameEntryOverlay(owner.repoManager.activeBranch.name, true, delegate(string name, string remoteName, bool succeeded)
			{
				if (!succeeded) return;
				MainWindow.singleton.ShowProcessingOverlay();
				owner.repoManager.dispatcher.InvokeAsync(delegate()
				{
					if (!owner.repoManager.CheckoutNewBranch(name, remoteName) && owner.repoManager.CanceledCommand == null)
						owner.ShowError("Failed to create new branch");
					MainWindow.singleton.HideProcessingOverlay();
				});
			});
		}

		private void copyTrackingMenuItem_Click(object sender, RoutedEventArgs e)
		{
			if (nonActiveBranchesListBox.SelectedIndex == -1)
			{
				MainWindow.singleton.ShowMessageOverlay("Alert", "You must select a non-active branch");
				return;
			}

			var branch = ((BranchState)((ListBoxItem)nonActiveBranchesListBox.SelectedItem).Tag);
			if (!branch.isRemote || branch.remoteState == null)
			{
				MainWindow.singleton.ShowMessageOverlay("Alert", "You must select a non-active 'REMOTE' branch");
				return;
			}

			string localName = owner.repoManager.activeBranch.name;
			MainWindow.singleton.ShowMessageOverlay("Copy Tracking",
				$"Copy tracking from '{branch.fullname}' to '{localName}'?\nClear the checkbox to track '{branch.fullname}' directly.",
				$"Use local branch name (track '{branch.remoteState.name}/{localName}')",
				MessageOverlayTypes.OkCancel, delegate(MessageOverlayResults result)
			{
				if (result != MessageOverlayResults.Ok) return;
				bool useLocalName = MessageOverlay.optionChecked;
				MainWindow.singleton.ShowProcessingOverlay();
				owner.repoManager.dispatcher.InvokeAsync(delegate()
				{
					if (!owner.repoManager.CopyTracking(branch, useLocalName)) owner.ShowError("Failed to copy tracking");
					MainWindow.singleton.HideProcessingOverlay();
				});
			});
		}

		private void removeTrackingMenuItem_Click(object sender, RoutedEventArgs e)
		{
			MainWindow.singleton.ShowMessageOverlay("Remove Tracking", string.Format("Are you sure you want to remove tracking from branch '{0}'?", owner.repoManager.activeBranch.fullname), MessageOverlayTypes.YesNo, delegate(MessageOverlayResults result)
			{
				if (result != MessageOverlayResults.Ok) return;
				MainWindow.singleton.ShowProcessingOverlay();
				owner.repoManager.dispatcher.InvokeAsync(delegate()
				{
					if (!owner.repoManager.RemoveTracking()) owner.ShowError("Failed to remove tracking");
					MainWindow.singleton.HideProcessingOverlay();
				});
			});
		}

		private void SwitchFileMenu_Click(object sender, RoutedEventArgs e)
		{
			var branch = (BranchState)((MenuItem)sender).Tag;
			MainWindow.singleton.ShowProcessingOverlay();
			owner.repoManager.dispatcher.InvokeAsync(delegate()
			{
				if (!owner.repoManager.Checkout(branch)) owner.ShowError("Failed to switch branch");
				MainWindow.singleton.HideProcessingOverlay();
			});
		}

		private void MergeFileMenu_Click(object sender, RoutedEventArgs e)
		{
			var branch = (BranchState)((MenuItem)sender).Tag;
			MainWindow.singleton.ShowMessageOverlay("Merge Branches", string.Format("Are you sure you want to merge branch '{1}' into '{0}'", owner.repoManager.activeBranch.fullname, branch.fullname), MessageOverlayTypes.YesNo, delegate(MessageOverlayResults result)
			{
				if (result != MessageOverlayResults.Ok) return;
				MainWindow.singleton.ShowProcessingOverlay();
				owner.repoManager.dispatcher.InvokeAsync(delegate()
				{
					var mergeResult = owner.repoManager.MergeBranchIntoActive(branch);
					if (mergeResult == MergeResults.Conflicts) Dispatcher.UIThread.Post(() => owner.Changes.HandleConflics());
					else if (mergeResult == MergeResults.Error) owner.ShowError("Failed to merge branches");

					MainWindow.singleton.HideProcessingOverlay();
				});
			});
		}

		private void RenameFileMenu_Click(object sender, RoutedEventArgs e)
		{
			var branch = (BranchState)((MenuItem)sender).Tag;
			MainWindow.singleton.ShowNameEntryOverlay(branch.name, false, delegate(string name, string remoteName, bool succeeded)
			{
				if (!succeeded) return;
				MainWindow.singleton.ShowProcessingOverlay();
				owner.repoManager.dispatcher.InvokeAsync(delegate()
				{
					if (!owner.repoManager.RenameNonActiveBranch(branch, name)) owner.ShowError("Failed to rename branch");
					MainWindow.singleton.HideProcessingOverlay();
				});
			});
		}

		private void DeleteFileMenu_Click(object sender, RoutedEventArgs e)
		{
			var branch = (BranchState)((MenuItem)sender).Tag;
			if (branch.isRemote)
			{
				MainWindow.singleton.ShowMessageOverlay("Alert", "You must select a non-active 'LOCAL' branch\nOr run cleanup to remove invalid remotes.");
				return;
			}

			MainWindow.singleton.ShowMessageOverlay("Delete", string.Format("Are you sure you want to delete branch '{0}'", branch.fullname), MessageOverlayTypes.YesNo, delegate(MessageOverlayResults result)
			{
				if (result != MessageOverlayResults.Ok) return;
				MainWindow.singleton.ShowProcessingOverlay();
				owner.repoManager.dispatcher.InvokeAsync(delegate()
				{
					if (!owner.repoManager.DeleteNonActiveBranch(branch)) owner.ShowError("Failed to delete branch");
					MainWindow.singleton.HideProcessingOverlay();
				});
			});
		}

		private void cleanupMenuItem_Click(object sender, RoutedEventArgs e)
		{
			MainWindow.singleton.ShowMessageOverlay("Cleanup", "Would you like to remove remote branches untracked on your server?", MessageOverlayTypes.YesNo, delegate(MessageOverlayResults result)
			{
				if (result != MessageOverlayResults.Ok) return;
				MainWindow.singleton.ShowProcessingOverlay();
				owner.repoManager.dispatcher.InvokeAsync(delegate()
				{
					if (!owner.repoManager.PruneRemoteBranches() && owner.repoManager.CanceledCommand == null)
						owner.ShowError("Failed to prune remote branches");
					MainWindow.singleton.HideProcessingOverlay();
				});
			});
		}

		private void fetchMenuItem_Click(object sender, RoutedEventArgs e)
		{
			var manager = owner.repoManager;
			MainWindow.singleton.ShowProcessingOverlay();
			manager.dispatcher.InvokeAsync(() =>
			{
				if (manager.Fetch()) manager.Refresh();
				else owner.ShowError("Failed to fetch");
				MainWindow.singleton.HideProcessingOverlay();
			});
		}

		private void pullMenuItem_Click(object sender, RoutedEventArgs e)
		{
			owner.Changes.pullButton_Click(null, null);
		}

		private void pushMenuItem_Click(object sender, RoutedEventArgs e)
		{
			owner.Changes.pushButton_Click(null, null);
		}
	}
}
