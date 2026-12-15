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
			cancelButton.IsEnabled = operation is { Canceled: false };
		}

		private async void CancelClick(object sender, RoutedEventArgs e)
		{
			if (cancelButton.Tag is not Repository.GitOperation operation) return;
			cancelButton.IsEnabled = false;
			await MainWindow.singleton.CancelOperation(operation);
			if (cancelButton.Tag == operation && !operation.Canceled)
				cancelButton.IsEnabled = true;
		}

		public void SetStatusText(string text)
		{
			if (Dispatcher.UIThread.CheckAccess()) statusTextBox.Text = text;
			else Dispatcher.UIThread.Post(() => statusTextBox.Text = text);
		}
	}
}
