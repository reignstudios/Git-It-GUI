using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using GitItGUI.Core;

namespace GitItGUI.UI.Overlays
{
	public partial class ProcessingOverlay : UserControl
	{
		public ProcessingOverlay()
		{
			InitializeComponent();
		}

		protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
		{
			base.OnAttachedToVisualTree(e);
			DebugLog.WriteCallback += SetStatusText;
		}

		protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
		{
			DebugLog.WriteCallback -= SetStatusText;
			base.OnDetachedFromVisualTree(e);
		}

		public void SetStatusText(string text)
		{
			if (Dispatcher.UIThread.CheckAccess()) statusTextBox.Text = text;
			else Dispatcher.UIThread.Post(() => statusTextBox.Text = text);
		}
	}
}
