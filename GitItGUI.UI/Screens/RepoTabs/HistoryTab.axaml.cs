using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace GitItGUI.UI.Screens.RepoTabs
{
	public partial class HistoryTab : UserControl
	{
		public static HistoryTab singleton;

		public HistoryTab()
		{
			singleton = this;
			InitializeComponent();
		}

		public void OpenHistory(string filename)
		{
			var repoManager = RepoScreen.singleton.repoManager;
			MainWindow.singleton.ShowWaitingOverlay();
			repoManager.dispatcher.InvokeAsync(() =>
			{
				try
				{
					repoManager.OpenGitk(filename);
				}
				finally
				{
					Dispatcher.UIThread.Post(() => MainWindow.singleton.HideWaitingOverlay());
				}
			});
		}

		private void historyButton_Click(object sender, RoutedEventArgs e)
		{
			OpenHistory(null);
		}
	}
}
