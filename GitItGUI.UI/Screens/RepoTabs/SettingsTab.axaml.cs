using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GitCommander;
using System.Text.RegularExpressions;

namespace GitItGUI.UI.Screens.RepoTabs
{
	public partial class SettingsTab : UserControl
	{
		private RepoScreen owner;
		public void Init(RepoScreen screen) => owner = screen;

		public SettingsTab()
		{
			InitializeComponent();
		}

		public void Refresh()
		{
			var repoManager = owner.repoManager;
			sigName.Text = repoManager.signatureName;
			sigEmail.Text = repoManager.signatureEmail;
			isLocalToggleButton.IsChecked = repoManager.signatureIsLocal;
			signatureActions.IsVisible = false;
		}

		private void SignatureChanged(object sender, RoutedEventArgs e)
		{
			if (signatureActions != null) signatureActions.IsVisible = true;
		}

		private void applyButton_Click(object sender, RoutedEventArgs e)
		{
			string name = sigName.Text ?? string.Empty;
			string email = sigEmail.Text ?? string.Empty;
			if (name.Length < 3)
			{
				MainWindow.singleton.ShowMessageOverlay("Alert", "Signature name is too short");
				return;
			}

			if (!Regex.IsMatch(email, @"(.*)@(.*)\.(\w*)"))
			{
				MainWindow.singleton.ShowMessageOverlay("Alert", "Invalid signature email");
				return;
			}

			var repoManager = owner.repoManager;
			var location = isLocalToggleButton.IsChecked == true ? SignatureLocations.Local : SignatureLocations.Global;
			signatureActions.IsVisible = false;
			MainWindow.singleton.ShowProcessingOverlay();
			repoManager.dispatcher.InvokeAsync(() =>
			{
				bool succeeded = repoManager.UpdateSignature(name, email, location);
				Dispatcher.UIThread.Post(() =>
				{
					MainWindow.singleton.HideProcessingOverlay();
					if (!succeeded)
					{
						signatureActions.IsVisible = true;
						MainWindow.singleton.ShowMessageOverlay("Error", "Failed to update signature");
					}
				});
			});
		}

		private void cancelButton_Click(object sender, RoutedEventArgs e)
		{
			Refresh();
		}
	}
}
