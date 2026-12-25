using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace GitItGUI.UI.Overlays
{
	public partial class NameEntryOverlay : UserControl
	{
		public delegate void DoneCallbackMethod(string name, string remoteName, bool succeeded);
		private DoneCallbackMethod doneCallback;

		public NameEntryOverlay()
		{
			InitializeComponent();
		}

		public void Setup(string currentName, bool showRemotesOption, DoneCallbackMethod doneCallback, string title, string description)
		{
			this.doneCallback = doneCallback;
			titleLabel.Text = title;
			Avalonia.Automation.AutomationProperties.SetName(nameTextBox, title);
			descriptionLabel.Text = description;
			descriptionLabel.IsVisible = !string.IsNullOrEmpty(description);
			nameTextBox.Text = currentName;
			remotePanel.IsVisible = showRemotesOption;
			remoteComboBox.Items.Clear();
			if (showRemotesOption)
			{
				var local = new ComboBoxItem { Content = "[Local Branch]" };
				ToolTip.SetTip(local, "This branch will only be tracked by your computer");
				remoteComboBox.Items.Add(local);
				foreach (var remote in MainWindow.singleton.ActiveRepository.repoManager.remoteStates ?? [])
				{
					var item = new ComboBoxItem { Content = remote.name, Tag = remote.name };
					ToolTip.SetTip(item, "URL: " + remote.url);
					remoteComboBox.Items.Add(item);
				}
				remoteComboBox.SelectedIndex = 0;
			}
			Dispatcher.UIThread.Post(FocusName, DispatcherPriority.Input);
		}

		private void FocusName()
		{
			if (!IsEffectivelyVisible) return;
			nameTextBox.Focus();
			nameTextBox.SelectAll();
		}

		private void Complete(bool succeeded)
		{
			var callback = doneCallback;
			doneCallback = null;
			string remoteName = (remoteComboBox.SelectedItem as ComboBoxItem)?.Tag as string;
			IsVisible = false;
			if (succeeded) callback?.Invoke(nameTextBox.Text, remoteName, true);
			else callback?.Invoke(null, null, false);
		}

		protected override void OnKeyDown(KeyEventArgs e)
		{
			base.OnKeyDown(e);
			if (e.Handled || remoteComboBox.IsDropDownOpen) return;
			if (e.Key == Key.Escape || (e.Key == Key.Enter && nameTextBox.IsFocused))
			{
				e.Handled = true;
				Complete(e.Key == Key.Enter);
			}
		}

		private void cancelButton_Click(object sender, RoutedEventArgs e) => Complete(false);
		private void okButton_Click(object sender, RoutedEventArgs e) => Complete(true);
	}
}
