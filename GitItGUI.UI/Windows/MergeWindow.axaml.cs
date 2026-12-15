using Avalonia.Controls;
using Avalonia.Interactivity;
using GitItGUI.Core;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace GitItGUI.UI.Windows;

public partial class MergeWindow : Window
{
	private readonly MergeDocument document;
	private readonly Func<string, Task> saveResult;
	private bool saving;
	private List<ConflictBlock> blocks = [];
	private int current;

	public MergeWindow() => InitializeComponent();

	public MergeWindow(MergeDocument document, Func<string, Task> saveResult) : this()
	{
		this.document = document;
		this.saveResult = saveResult;
		Closing += (_, args) => args.Cancel = saving;
		Title = "Resolve conflict · " + document.Filename;
		editor.NewLine = document.Text.Contains("\r\n") ? "\r\n" : "\n";
		editor.Text = document.Text;
		editor.TextChanged += (_, _) => UpdateBlocks(false);
		Opened += (_, _) => UpdateBlocks(true);
	}

	private void UpdateBlocks(bool navigate)
	{
		blocks = ConflictBlock.Parse(editor.Text ?? "", out bool incomplete, document.MarkerSize);
		bool hasBlock = blocks.Count != 0;
		current = Math.Clamp(current, 0, Math.Max(0, blocks.Count - 1));
		var block = hasBlock ? blocks[current] : null;
		status.Text = hasBlock ? $"Conflict {current + 1} of {blocks.Count}" : "Review full files";
		previous.IsEnabled = current > 0;
		next.IsEnabled = current + 1 < blocks.Count;
		useYours.IsEnabled = useTheirs.IsEnabled = useBoth.IsEnabled = hasBlock;
		yours.Text = block?.Yours ?? document.Comparison.LeftText;
		theirs.Text = block?.Theirs ?? document.Comparison.RightText;
		save.IsEnabled = !hasBlock && !incomplete;
		hint.Text = incomplete ? "Incomplete conflict markers remain. Remove them in the result."
			: hasBlock ? "Choose a side for this conflict or edit the result directly."
			: "Review the result before saving. Only this file will be staged.";
		if (navigate && hasBlock)
		{
			editor.Focus();
			editor.SelectionStart = block.Start + block.Length;
			editor.SelectionEnd = block.Start;
		}
	}

	private void Previous(object sender, RoutedEventArgs e) { current--; UpdateBlocks(true); }
	private void Next(object sender, RoutedEventArgs e) { current++; UpdateBlocks(true); }

	private void Accept(object sender, RoutedEventArgs e)
	{
		UpdateBlocks(false);
		if (blocks.Count == 0) return;
		var block = blocks[current];
		string replacement = sender == useYours ? block.Yours : sender == useTheirs ? block.Theirs : block.Yours + block.Theirs;
		editor.SelectionStart = block.Start;
		editor.SelectionEnd = block.Start + block.Length;
		editor.SelectedText = replacement;
		UpdateBlocks(true);
	}

	private void Cancel(object sender, RoutedEventArgs e) => Close();
	private async void Save(object sender, RoutedEventArgs e)
	{
		UpdateBlocks(false);
		if (!save.IsEnabled || saving) return;
		saving = true;
		IsEnabled = false;
		try
		{
			await saveResult(editor.Text ?? "");
		}
		catch (Exception ex)
		{
			// Keep edits available for copying if the file changed or staging failed.
			hint.Text = ex.Message;
			return;
		}
		finally
		{
			saving = false;
			IsEnabled = true;
		}
		Close(true);
	}
}
