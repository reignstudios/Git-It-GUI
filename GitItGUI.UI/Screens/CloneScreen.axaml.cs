using Avalonia.Controls;
using Avalonia.Interactivity;
using GitItGUI.Core;
using GitItGUI.UI.Utils;

namespace GitItGUI.UI.Screens
{
	public partial class CloneScreen : UserControl
	{
		public static CloneScreen singleton;

		public CloneScreen()
		{
			singleton = this;
			InitializeComponent();
		}

		public void Setup()
		{
			repoUrlTextBox.Text = string.Empty;
			clonePathTextBox.Text = string.Empty;
		}

		private async void selectPathButton_Click(object sender, RoutedEventArgs e)
		{
			string path = await PlatformUtils.SelectFolderAsync("Select clone path");
			if (path != null) clonePathTextBox.Text = path;
		}

		private void cloneButton_Click(object sender, RoutedEventArgs e)
		{
			if (string.IsNullOrWhiteSpace(repoUrlTextBox.Text))
			{
				DebugLog.LogWarning("Repository URL cannot be empty");
				repoUrlTextBox.Focus();
				return;
			}

			if (string.IsNullOrWhiteSpace(clonePathTextBox.Text))
			{
				DebugLog.LogWarning("Clone path cannot be empty");
				clonePathTextBox.Focus();
				return;
			}

			_ = MainWindow.singleton.CloneRepository(clonePathTextBox.Text, repoUrlTextBox.Text);
		}

		private void cancelButton_Click(object sender, RoutedEventArgs e)
		{
			MainWindow.singleton.Navigate(StartScreen.singleton);
		}
	}
}
