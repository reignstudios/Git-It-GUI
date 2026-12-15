using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GitCommander;

namespace GitItGUI.UI.Overlays
{
	public partial class ProcessingOverlay : UserControl
	{
		public ProcessingOverlay()
		{
			InitializeComponent();
		}

		public void SetOperation(Repository.GitOperation operation)
		{
			cancelButton.Tag = operation;
			cancelButton.Content = "Cancel git " + operation?.Name;
			cancelButton.IsVisible = operation != null;
		}

		private async void CancelClick(object sender, RoutedEventArgs e)
		{
			if (cancelButton.Tag is Repository.GitOperation operation)
				await MainWindow.singleton.CancelOperation(operation);
		}

		public void SetStatusText(string text)
		{
			if (Dispatcher.UIThread.CheckAccess()) statusTextBox.Text = text;
			else Dispatcher.UIThread.Post(() => statusTextBox.Text = text);
		}
	}
}
