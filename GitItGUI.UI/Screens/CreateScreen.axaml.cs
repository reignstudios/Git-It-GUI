using Avalonia.Controls;
using Avalonia.Interactivity;
using GitItGUI.Core;
using GitItGUI.UI.Utils;

namespace GitItGUI.UI.Screens
{
	public partial class CreateScreen : UserControl
	{
		public static CreateScreen singleton;

		public CreateScreen()
		{
			singleton = this;
			InitializeComponent();
		}

		public void Setup()
		{
			repoPathTextBox.Text = string.Empty;
			enableLFSCheckBox.IsChecked = true;
			lfsDefaultsCheckBox.IsChecked = true;
		}

		private async void selectPathButton_Click(object sender, RoutedEventArgs e)
		{
			string path = await PlatformUtils.SelectFolderAsync("Select repository path");
			if (path != null) repoPathTextBox.Text = path;
		}

		private void createButton_Click(object sender, RoutedEventArgs e)
		{
			if (string.IsNullOrWhiteSpace(repoPathTextBox.Text))
			{
				DebugLog.LogWarning("Repository path cannot be empty");
				repoPathTextBox.Focus();
				return;
			}

			_ = MainWindow.singleton.CreateRepository(repoPathTextBox.Text, enableLFSCheckBox.IsChecked == true, lfsDefaultsCheckBox.IsChecked == true);
		}

		private void cancelButton_Click(object sender, RoutedEventArgs e)
		{
			MainWindow.singleton.Navigate(StartScreen.singleton);
		}
	}
}
