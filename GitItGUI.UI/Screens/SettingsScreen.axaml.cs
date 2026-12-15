using Avalonia.Controls;
using Avalonia.Interactivity;
using GitItGUI.Core;

namespace GitItGUI.UI.Screens
{
	public partial class SettingsScreen : UserControl
	{
		public static SettingsScreen singleton;

		public SettingsScreen()
		{
			singleton = this;
			InitializeComponent();
			themeComboBox.ItemsSource = new[] { "System", "Light", "Dark" };
		}

		public void Setup()
		{
			themeComboBox.SelectedItem = AppManager.settings.theme;
			autoRefreshCheckBox.IsChecked = AppManager.settings.autoRefreshChanges;
			showLSFTagsCheckBox.IsChecked = AppManager.settings.showLFSTags;
		}

		private void themeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			if (themeComboBox.SelectedItem is string theme && theme != AppManager.settings.theme)
			{
				MainWindow.singleton.SetTheme(theme);
			}
		}

		public void Apply()
		{
			bool watch = autoRefreshCheckBox.IsChecked == true;
			if (AppManager.settings.autoRefreshChanges != watch)
			{
				AppManager.settings.autoRefreshChanges = watch;
				MainWindow.singleton.UpdateWatchers();
			}
			AppManager.settings.showLFSTags = showLSFTagsCheckBox.IsChecked == true;
		}

		private void doneButton_Click(object sender, RoutedEventArgs e)
		{
			MainWindow.singleton.Navigate(StartScreen.singleton);
		}
	}
}
