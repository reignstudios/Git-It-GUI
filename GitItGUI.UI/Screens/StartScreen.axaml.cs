using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GitItGUI.Core;
using GitItGUI.UI.Utils;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace GitItGUI.UI.Screens
{
	public partial class StartScreen : UserControl
	{
		public static StartScreen singleton;

		public StartScreen()
		{
			singleton = this;
			InitializeComponent();
		}

		public void Init() => Refresh();

		public void EnabledOutOfDate()
		{
			if (!Dispatcher.UIThread.CheckAccess())
			{
				Dispatcher.UIThread.Post(EnabledOutOfDate);
				return;
			}
			if (updateButton.IsVisible) return;

			updateButton.IsVisible = true;
			var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
			timer.Tick += (_, _) => updateFlashImage.IsVisible = !updateFlashImage.IsVisible;
			timer.IsEnabled = IsVisible;
			PropertyChanged += (_, e) =>
			{
				if (e.Property == IsVisibleProperty) timer.IsEnabled = IsVisible;
			};
			DetachedFromVisualTree += (_, _) => timer.Stop();
		}

		public void Refresh()
		{
			if (Dispatcher.UIThread.CheckAccess()) RefreshHistory();
			else Dispatcher.UIThread.Post(RefreshHistory);
		}

		internal void RefreshHistory()
		{
			historyListBox.Items.Clear();
			foreach (string repo in AppManager.repositories)
			{
				var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(repo));
				var item = new ListBoxItem
				{
					Tag = repo,
					HorizontalContentAlignment = HorizontalAlignment.Stretch,
					Content = new StackPanel
					{
						Spacing = 2,
						Children =
						{
							new TextBlock { Text = string.IsNullOrEmpty(name) ? repo : name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
							new TextBlock { Text = repo, FontSize = 12, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis }
						}
					}
				};
				ToolTip.SetTip(item, repo);
				item.DoubleTapped += async (_, _) => await MainWindow.singleton.OpenRepository(repo);

				var openFolder = new MenuItem { Header = "Open folder path" };
				openFolder.Click += (_, _) =>
				{
					if (Directory.Exists(repo)) OpenInShell(repo);
					else RemoveFromHistory(repo);
				};
				var remove = new MenuItem { Header = "Remove from history" };
				remove.Click += (_, _) => RemoveFromHistory(repo);
				item.ContextMenu = new ContextMenu { Items = { openFolder, remove } };
				historyListBox.Items.Add(item);
			}
			emptyHistoryText.IsVisible = historyListBox.Items.Count == 0;
		}

		private void RemoveFromHistory(string repo)
		{
			AppManager.RemoveRepoFromHistory(repo);
			RefreshHistory();
		}

		private void historyListBox_KeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Enter && historyListBox.SelectedItem is ListBoxItem { Tag: string repo })
			{
				e.Handled = true;
				_ = MainWindow.singleton.OpenRepository(repo);
			}
		}

		private async void openButton_Click(object sender, RoutedEventArgs e)
		{
			string folderPath = await PlatformUtils.SelectFolderAsync("Open repository");
			if (folderPath != null) _ = MainWindow.singleton.OpenRepository(folderPath);
		}

		private void cloneButton_Click(object sender, RoutedEventArgs e)
		{
			CloneScreen.singleton.Setup();
			MainWindow.singleton.Navigate(CloneScreen.singleton);
		}

		private void createButton_Click(object sender, RoutedEventArgs e)
		{
			CreateScreen.singleton.Setup();
			MainWindow.singleton.Navigate(CreateScreen.singleton);
		}

		private void settingsButton_Click(object sender, RoutedEventArgs e)
		{
			SettingsScreen.singleton.Setup();
			MainWindow.singleton.Navigate(SettingsScreen.singleton);
		}

		private void updateButton_Click(object sender, RoutedEventArgs e)
		{
			OpenInShell("https://github.com/reignstudios/Git-It-GUI/releases");
		}

		private static void OpenInShell(string target)
		{
			try
			{
				using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
			}
			catch (Win32Exception ex)
			{
				MainWindow.singleton.ShowMessageOverlay("Unable to open", ex.Message);
			}
		}
	}
}
