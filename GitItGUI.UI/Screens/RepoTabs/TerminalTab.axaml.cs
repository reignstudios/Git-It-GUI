using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GitItGUI.Core;
using System.Text;

namespace GitItGUI.UI.Screens.RepoTabs
{
	public partial class TerminalTab : UserControl
	{
		private readonly StringBuilder pendingOutput = new();
		private bool refreshPending;

		public TerminalTab()
		{
			InitializeComponent();
			DebugLog.WriteCallback += DebugLog_WriteCallback;
		}

		public void ScrollToEnd()
		{
			Dispatcher.UIThread.Post(terminalScrollViewer.ScrollToEnd, DispatcherPriority.Loaded);
		}

		public void CheckRefreshPending()
		{
			if (!refreshPending) return;
			refreshPending = false;
			RepoScreen.singleton.Refresh();
		}

		public void Refresh()
		{
			const int maxLength = 60000;
			string text = terminalTextBox.Text ?? string.Empty;
			if (text.Length > maxLength) terminalTextBox.Text = text[^maxLength..];
			ScrollToEnd();
		}

		private void DebugLog_WriteCallback(string value)
		{
			// Batch lines so a burst of Git output only needs one UI update.
			lock (pendingOutput)
			{
				bool queueFlush = pendingOutput.Length == 0;
				pendingOutput.AppendLine(value);
				if (queueFlush) Dispatcher.UIThread.Post(FlushOutput);
			}
		}

		private void FlushOutput()
		{
			string output;
			lock (pendingOutput)
			{
				output = pendingOutput.ToString();
				pendingOutput.Clear();
			}
			terminalTextBox.Text += output;
		}

		private void CmdTextBox_KeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key != Key.Enter) return;
			e.Handled = true;
			runCmdButton_Click(sender, e);
		}

		private void runCmdButton_Click(object sender, RoutedEventArgs e)
		{
			string cmd = cmdTextBox.Text;
			if (string.IsNullOrWhiteSpace(cmd)) return;
			refreshPending = true;
			cmdTextBox.Text = string.Empty;
			var repoManager = RepoScreen.singleton.repoManager;
			repoManager.dispatcher.InvokeAsync(() =>
			{
				repoManager.repository.RunGenericCmd(cmd);
				ScrollToEnd();
			});
		}
	}
}
