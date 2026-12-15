using Avalonia.Controls;
using Avalonia.Interactivity;
using GitItGUI.Core;
using System;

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
			mergeDiffToolComboBox.ItemsSource = Enum.GetValues<MergeDiffTools>();
		}

		public void Setup()
		{
			themeComboBox.SelectedItem = AppManager.settings.theme;
			mergeDiffToolComboBox.SelectedItem = AppManager.settings.mergeDiffTool;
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
			AppManager.settings.autoRefreshChanges = autoRefreshCheckBox.IsChecked == true;
			AppManager.settings.showLFSTags = showLSFTagsCheckBox.IsChecked == true;
			AppManager.SetMergeDiffTool(mergeDiffToolComboBox.SelectedItem is MergeDiffTools tool ? tool : MergeDiffTools.kDiff3);
			ValidateDiffMergeTool();
		}

		public void ValidateDiffMergeTool()
		{
			if (AppManager.isMergeToolInstalled || AppManager.settings.mergeDiffTool == MergeDiffTools.None) return;
			MainWindow.singleton.ShowMessageOverlay("Warning", "The selected merge / diff tool is not installed.\nChoose another tool in Settings or install it to enable external comparisons and merges.");
		}

		private void doneButton_Click(object sender, RoutedEventArgs e)
		{
			Apply();
			MainWindow.singleton.Navigate(StartScreen.singleton);
		}
	}
}
