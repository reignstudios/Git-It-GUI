using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GitItGUI.Core;
using GitItGUI.UI.Overlays;
using System.IO;

namespace GitItGUI.UI.Screens
{
	public partial class RepoScreen : UserControl
	{
		public static RepoScreen singleton;
		public RepoManager repoManager;

		private TabItem lastTabItem;

		public RepoScreen()
		{
			singleton = this;
			InitializeComponent();
		}

		public void Init()
		{
			repoManager = new RepoManager();
			repoManager.dispatcher.Failed += ex =>
			{
				MainWindow.singleton.HideProcessingOverlay();
				MainWindow.singleton.HideWaitingOverlay();
				MainWindow.singleton.HideMergingOverlay();
				MainWindow.singleton.ShowMessageOverlay("Repository error", ex.Message);
			};
			repoManager.RepoRefreshedCallback += repoManager_RefreshedCallback;
			changesTab.Init();
		}

		public void Dispose()
		{
			changesTab.ClosingRepo();
			repoManager.Dispose();
		}

		private void CheckSync()
		{
			string upToDateMsg = "ERROR";
			if (repoManager.ChangesExist()) upToDateMsg = "Out of sync";
			else upToDateMsg = repoManager.isInSync != null ? (repoManager.isInSync.Value ? "Up to date" : "Out of sync") : "Check sync error";
			string branchName = repoManager.activeBranch != null ? repoManager.activeBranch.fullname : "N/A";
			repoTitleTextBlock.Text = $"{Path.GetFileName(repoManager.repository.repoPath)}   /   {branchName}   ·   {upToDateMsg}";
		}

		private void PrepOpen()
		{
			changesTab.LoadCommitMessage();
			StartScreen.singleton.Refresh();
			CheckSync();
			tabControl.SelectedIndex = 0;
			MainWindow.singleton.Navigate(this);
		}

		public void OpenRepo(string folderPath)
		{
			MainWindow.singleton.ShowProcessingOverlay();
			repoManager.dispatcher.InvokeAsync(delegate()
			{
				if (repoManager.Open(folderPath))
				{
					Dispatcher.UIThread.Post(delegate()
					{
						// prep
						PrepOpen();

						// check repo fragmentation
						if (!repoManager.ChangesExist())
						{
							int count = repoManager.UnpackedObjectCount(out string size);
							if (count >= 1000)
							{
								string msg = string.Format("Your repo is fragmented, would you like to optimize?\nThere are '{0}' loose objects totalling '{1}' in size.", count, size);

								int lfsCount = -1;
								string lfsSize = null, option = null;
								if (repoManager.lfsEnabled)
								{
									lfsCount = repoManager.UnusedLFSFiles(out lfsSize);
									if (lfsCount >= 1000)
									{
										option = "CleanUp LFS file";
										msg += string.Format("\n\nYou also have '{0}' unused lfs files totalling '{1}' in size.", lfsCount, lfsSize);
									}
								}

								MainWindow.singleton.ShowMessageOverlay("Optimize", msg, option, MessageOverlayTypes.OkCancel, delegate(MessageOverlayResults result)
								{
									if (result == MessageOverlayResults.Ok)
									{
										bool pruneLFS = MessageOverlay.optionChecked;
										MainWindow.singleton.ShowProcessingOverlay();
										repoManager.dispatcher.InvokeAsync(delegate()
										{
											repoManager.Optimize();
											if (pruneLFS && repoManager.lfsEnabled) repoManager.PruneLFSFiles();
											MainWindow.singleton.HideProcessingOverlay();
										});
									}
								});
							}
						}
					});
				}
				else
				{
					Dispatcher.UIThread.Post(delegate()
					{
						AppManager.RemoveRepoFromHistory(folderPath);
						StartScreen.singleton.RefreshHistory();
					});

					MainWindow.singleton.ShowMessageOverlay("Error", "Failed to open repo");
				}
				
				MainWindow.singleton.HideProcessingOverlay();
			});
		}

		public void CloneRepo(string clonePath, string repoURL)
		{
			MainWindow.singleton.ShowProcessingOverlay();
			repoManager.dispatcher.InvokeAsync(delegate()
			{
				if (repoManager.Clone(repoURL, clonePath, out string repoPath))
				{
					if (repoManager.Open(repoPath))
					{
						Dispatcher.UIThread.Post(PrepOpen);
					}
					else
					{
						AppManager.RemoveRepoFromHistory(clonePath);
						MainWindow.singleton.ShowMessageOverlay("Error", "Failed to open cloned repo");
					}
				}
				else
				{
					AppManager.RemoveRepoFromHistory(clonePath);
					MainWindow.singleton.ShowMessageOverlay("Error", "Failed to clone repo");
				}
				
				MainWindow.singleton.HideProcessingOverlay();
			});
		}

		public void CreateRepo(string createPath, bool isLFSEnabled, bool addLFSDefaultExts)
		{
			MainWindow.singleton.ShowProcessingOverlay();
			repoManager.dispatcher.InvokeAsync(delegate()
			{
				if (repoManager.Create(createPath))
				{
					repoManager.disableRepoRefreshedCallback = true;
					bool lfsPassed = true;
					if (repoManager.Open(createPath))
					{
						if (isLFSEnabled)
						{
							if (!repoManager.AddGitLFSSupport(addLFSDefaultExts))
							{
								MainWindow.singleton.ShowMessageOverlay("Error", "Failed to add LFS support");
								MainWindow.singleton.Navigate(StartScreen.singleton);
								lfsPassed = false;
							}
						}

						if (lfsPassed)
						{
							Dispatcher.UIThread.Post(PrepOpen);
						}
					}
					else
					{
						AppManager.RemoveRepoFromHistory(createPath);
						MainWindow.singleton.ShowMessageOverlay("Error", "Failed to open created repo");
					}

					repoManager.disableRepoRefreshedCallback = false;
					if (lfsPassed && repoManager.isOpen) repoManager_RefreshedCallback(false);
				}
				else
				{
					AppManager.RemoveRepoFromHistory(createPath);
					MainWindow.singleton.ShowMessageOverlay("Error", "Failed to create repo");
				}
				
				MainWindow.singleton.HideProcessingOverlay();
			});
		}
		
		private void repoManager_RefreshedCallback(bool isQuickRefresh)
		{
			void RefreshInternal()
			{
				if (!repoManager.isOpen) return;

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
									MainWindow.singleton.ShowMessageOverlay("Error", "Failed to auto generate a 'first commit'");
									MainWindow.singleton.Navigate(StartScreen.singleton);
								}

								MainWindow.singleton.HideProcessingOverlay();
							});
						}
						else
						{
							MainWindow.singleton.Navigate(StartScreen.singleton);
						}
					});

					return;
				}

				changesTab.Refresh();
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

		private void Refresh(bool quick)
		{
			if (repoManager?.isOpen != true) return;
			MainWindow.singleton.ShowProcessingOverlay();
			repoManager.dispatcher.InvokeAsync(() =>
			{
				if (!(quick ? repoManager.QuickRefresh() : repoManager.Refresh()))
				{
					MainWindow.singleton.ShowMessageOverlay("Error", "Failed to refresh repository");
					MainWindow.singleton.Navigate(StartScreen.singleton);
				}
				MainWindow.singleton.HideProcessingOverlay();
			});
		}

		private void backButton_Click(object sender, RoutedEventArgs e)
		{
			changesTab.ClosingRepo();
			repoManager.Close();
			MainWindow.singleton.Navigate(StartScreen.singleton);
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
			lastTabItem = selected;
		}
	}
}
