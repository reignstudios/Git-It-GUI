using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GitItGUI.Core;
using GitItGUI.UI.Overlays;
using GitItGUI.UI.Screens.RepoTabs;
using System;
using System.IO;
using System.Threading.Tasks;

namespace GitItGUI.UI.Screens
{
	public partial class RepoScreen : UserControl, IDisposable
	{
		public RepoManager repoManager { get; private set; }
		internal ChangesTab Changes => changesTab;
		private bool opened, disposed, openingFileHistory;

		private TabItem lastTabItem;

		public RepoScreen()
		{
			InitializeComponent();
		}

		public void Init()
		{
			repoManager = new RepoManager();
			repoManager.dispatcher.Failed += ex =>
			{
				Dispatcher.UIThread.Post(() =>
				{
					var window = MainWindow.singleton;
					if (disposed || window.ActiveRepository != this) return;
					window.HideProcessingOverlay();
					window.HideWaitingOverlay();
					window.HideMergingOverlay();
					window.ShowMessageOverlay("Repository error", ex.Message);
				});
			};
			repoManager.repository.OperationChanged += operation => Dispatcher.UIThread.Post(() =>
			{
				stopButton.Tag = operation;
				stopButton.IsVisible = operation != null;
				stopButton.Content = "Cancel git " + operation?.Name;
			});
			repoManager.repository.OperationCanceled += name => Dispatcher.UIThread.Post(() =>
			{
				if (opened && !disposed && MainWindow.singleton.ActiveRepository == this)
					MainWindow.singleton.ShowMessageOverlay("Operation canceled",
						$"Stopped git {name}. Changes already made locally or on the remote are not rolled back.");
			});
			repoManager.RepoRefreshedCallback += repoManager_RefreshedCallback;
			// The server answers after the refresh that asked has already been shown.
			repoManager.RemoteStatusChanged += () => Dispatcher.UIThread.Post(() =>
			{
				if (opened && !disposed && repoManager.isOpen) CheckSync();
			});
			changesTab.Init(this);
			branchesTab.Init(this);
			settingsTab.Init(this);
			terminalTab.Init(this);
			historyTab.Init(this);
		}

		/// <summary>
		/// Shows why an operation failed, in Git's words when it gave a reason. Call on
		/// the repository worker right after the failure; a canceled command has its own message.
		/// </summary>
		internal void ShowError(string message, string title = "Error")
		{
			if (repoManager.CanceledCommand != null) return;
			string reason = repoManager.LastError;
			MainWindow.singleton.ShowMessageOverlay(title, string.IsNullOrWhiteSpace(reason) ? message : $"{message}\n\n{reason}");
		}

		public void Opened()
		{
			opened = true;
			changesTab.LoadCommitMessage();
			repoManager_RefreshedCallback(false);
		}

		internal async Task CheckMaintenanceAsync()
		{
			var prompt = await repoManager.dispatcher.RunAsync(() =>
			{
				int count = repoManager.UnpackedObjectCount(out var size);
				if (count < 1000) return (Message: (string)null, Option: (string)null);
				string message = $"Optimize this repository? It contains {count} loose objects ({size}).";
				string option = null;
				if (repoManager.lfsEnabled && repoManager.UnusedLFSFiles(out var lfsSize) is >= 1000 and var lfsCount)
				{
					message += $"\n\nThere are also {lfsCount} unused LFS files ({lfsSize}).";
					option = "Clean up unused LFS files";
				}
				return (Message: message, Option: option);
			});
			if (prompt.Message == null) return;
			MainWindow.singleton.ShowMessageOverlay("Optimize", prompt.Message, prompt.Option, MessageOverlayTypes.OkCancel, result =>
			{
				if (result != MessageOverlayResults.Ok) return;
				bool prune = prompt.Option != null && MessageOverlay.optionChecked;
				MainWindow.singleton.ShowProcessingOverlay();
				repoManager.dispatcher.InvokeAsync(() =>
				{
					repoManager.Optimize();
					if (prune) repoManager.PruneLFSFiles();
					MainWindow.singleton.HideProcessingOverlay();
				});
			});
		}

		public void Dispose()
		{
			if (disposed) return;
			disposed = true;
			if (opened) changesTab.ClosingRepo();
			repoManager.Dispose();
		}

		private void CheckSync()
		{
			repoTitleTextBlock.Text = Path.GetFileName(repoManager.repository.repoPath);
			branchName.Text = repoManager.activeBranch?.fullname ?? "No branch";
			syncStatus.Text = SyncStatus.Describe(repoManager.ChangesExist(), repoManager.activeBranch,
				repoManager.head, repoManager.remoteCheck, out bool synced);
			statusDot.Classes.Set("synced", synced);
		}

		private void repoManager_RefreshedCallback(bool isQuickRefresh)
		{
			void RefreshInternal()
			{
				if (disposed || !repoManager.isOpen) return;

				if (!isQuickRefresh && repoManager.isEmpty)
				{
					MainWindow.singleton.ShowMessageOverlay("Empty repository", "Create an initial commit containing .gitignore to open this repository?", MessageOverlayTypes.OkCancel, delegate(MessageOverlayResults result)
					{
						if (result == MessageOverlayResults.Ok)
						{
							MainWindow.singleton.ShowProcessingOverlay();
							repoManager.dispatcher.InvokeAsync(delegate()
							{
								if (!repoManager.AddFirstAutoCommit())
								{
									ShowError("Failed to auto generate a 'first commit'");
									Dispatcher.UIThread.Post(() => MainWindow.singleton.CloseRepository(this));
								}

								MainWindow.singleton.HideProcessingOverlay();
							});
						}
						else
						{
							MainWindow.singleton.CloseRepository(this);
						}
					});

					return;
				}

				changesTab.Refresh();
				if (tabControl.SelectedItem == historyTabItem) historyTab.Refresh();
				if (!isQuickRefresh)
				{
					branchesTab.Refresh();
					settingsTab.Refresh();
					terminalTab.Refresh();
				}

				CheckSync();
			}

			if (Dispatcher.UIThread.CheckAccess()) RefreshInternal();
			else Dispatcher.UIThread.Post(RefreshInternal);
		}

		public void Refresh() => Refresh(false);
		public void QuickRefresh() => Refresh(true);
		internal void RefreshIfDirty()
		{
			// Someone else may have pushed while the window was in the background.
			repoManager.CheckRemoteIfStale(TimeSpan.FromMinutes(3));
			if (!changesTab.Comparing && AppManager.settings.autoRefreshChanges && repoManager.HasPendingFileChanges)
				QuickRefresh();
		}

		private void Refresh(bool quick)
		{
			if (repoManager?.isOpen != true) return;
			MainWindow.singleton.ShowProcessingOverlay();
			repoManager.dispatcher.InvokeAsync(() =>
			{
				if (!(quick ? repoManager.QuickRefresh() : repoManager.Refresh()))
				{
					ShowError("Failed to refresh repository");
					Dispatcher.UIThread.Post(() => MainWindow.singleton.CloseRepository(this));
				}
				MainWindow.singleton.HideProcessingOverlay();
			});
		}

		private async void CancelClick(object sender, RoutedEventArgs e)
		{
			if (stopButton.Tag is GitCommander.Repository.GitOperation operation)
				await MainWindow.singleton.CancelOperation(operation);
		}

		internal void OpenHistory(string path)
		{
			openingFileHistory = true;
			tabControl.SelectedItem = historyTabItem;
			openingFileHistory = false;
			historyTab.OpenHistory(path);
		}

		private void refreshButton_Click(object sender, RoutedEventArgs e)
		{
			Refresh();
		}

		private void tabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			if (tabControl == null || e.Source != tabControl || terminalTab == null) return;
			var selected = (TabItem)tabControl.SelectedItem;
			if (selected == terminalTabItem) terminalTab.ScrollToEnd();
			else if (lastTabItem == terminalTabItem) terminalTab.CheckRefreshPending();
			if (selected == historyTabItem && opened && !openingFileHistory) historyTab.Refresh();
			lastTabItem = selected;
		}
	}
}
