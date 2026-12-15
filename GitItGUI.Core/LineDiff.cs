using System;
using System.Collections.Generic;
using System.Threading;

namespace GitItGUI.Core;

public static class LineDiff
{
	public enum Change { Equal, Insert, Delete, Replace }

	// Zero/null denotes a gap. Keep the LF on each terminated line so that
	// an empty file, a blank line and a missing final newline are distinct.
	public readonly record struct Row(int LeftNumber, string Left, int RightNumber, string Right)
	{
		public Change Kind => Left == null ? Change.Insert : Right == null ? Change.Delete :
			Left == Right ? Change.Equal : Change.Replace;
	}

	public static IReadOnlyList<Row> Compare(string leftText, string rightText, CancellationToken cancellation = default)
	{
		cancellation.ThrowIfCancellationRequested();
		var left = Lines(leftText, cancellation);
		var right = Lines(rightText, cancellation);
		var rows = new List<Row>(Math.Max(left.Length, right.Length));
		int x = 0, y = 0, endX = left.Length, endY = right.Length;

		// Keep shared context even when the middle is a very large rewrite.
		while (x < endX && y < endY && left[x] == right[y]) AddPair();
		while (endX > x && endY > y && left[endX - 1] == right[endY - 1])
		{
			cancellation.ThrowIfCancellationRequested();
			--endX;
			--endY;
		}

		if (x < endX && y < endY)
		{
			foreach (var run in MatchingRuns(left, right, x, endX, endY, cancellation))
			{
				AddChanges(run.X, run.Y);
				for (int i = 0; i < run.Length; i++) AddPair();
			}
		}
		AddChanges(endX, endY);
		while (x < left.Length) AddPair();
		return rows;

		void AddPair()
		{
			cancellation.ThrowIfCancellationRequested();
			rows.Add(new Row(x + 1, left[x++], y + 1, right[y++]));
		}

		// Pair adjacent removals and additions as replacements, then pad
		// only the shorter side. This also handles an unmatched large span.
		void AddChanges(int untilX, int untilY)
		{
			while (x < untilX && y < untilY) AddPair();
			while (x < untilX)
			{
				cancellation.ThrowIfCancellationRequested();
				rows.Add(new Row(x + 1, left[x++], 0, null));
			}
			while (y < untilY)
			{
				cancellation.ThrowIfCancellationRequested();
				rows.Add(new Row(0, null, y + 1, right[y++]));
			}
		}
	}

	private static string[] Lines(string text, CancellationToken cancellation)
	{
		text = text.Replace("\r\n", "\n");
		int count = text.AsSpan().Count('\n') + (text.Length > 0 && !text.EndsWith('\n') ? 1 : 0);
		if (count > 1_000_000)
			throw new ArgumentException("The built-in diff supports up to 1,000,000 lines per side.");

		var lines = new string[count];
		int start = 0;
		for (int i = 0; i < count; i++)
		{
			cancellation.ThrowIfCancellationRequested();
			int lf = text.IndexOf('\n', start);
			int end = lf < 0 ? text.Length : lf + 1;
			lines[i] = end == start + 1 && lf >= 0 ? "\n" : text[start..end];
			start = end;
		}
		return lines;
	}

	// Bounded Myers search. At depth d, frontier[i] is the furthest x
	// reachable with i deletions and d-i insertions (diagonal x-y = 2i-d).
	// Save just these frontiers, never a matrix or a copy of the row list.
	private static Stack<(int X, int Y, int Length)> MatchingRuns(string[] left, string[] right,
		int start, int endX, int endY, CancellationToken cancellation)
	{
		const int maxEdits = 1024; // ~2 MiB of frontiers at most
		long remaining = 32_000_000; // also bound work on repeated or exceptionally long lines
		var runs = new Stack<(int, int, int)>();
		if (Math.Abs(endX - endY) > maxEdits) return runs;

		// The common prefix is already consumed. If a budget is exhausted,
		// return no anchors and let the caller compare the middle by position.
		var trace = new List<int[]> { new[] { start } };
		for (int d = 1; d <= maxEdits; d++)
		{
			cancellation.ThrowIfCancellationRequested();
			var previous = trace[d - 1];
			var frontier = new int[d + 1];
			trace.Add(frontier);
			for (int i = 0; i <= d; i++)
			{
				bool delete = IsDeletion(previous, i);
				int x = delete ? previous[i - 1] + 1 : previous[i];
				int y = x + d - 2 * i;
				while (x < endX && y < endY)
				{
					remaining -= 1 + Math.Min(left[x].Length, right[y].Length);
					if (remaining < 0) return runs;
					if (left[x] != right[y]) break;
					++x;
					++y;
				}
				frontier[i] = x;
				if (x != endX || y != endY) continue;

				// Walk back over each edit and save the matching run after it.
				for (int depth = d; depth > 0; depth--)
				{
					previous = trace[depth - 1];
					delete = IsDeletion(previous, i);
					if (delete) --i;
					int previousX = previous[i];
					int length = x - previousX - (delete ? 1 : 0);
					if (length > 0) runs.Push((x - length, y - length, length));
					x = previousX;
					y = x + depth - 1 - 2 * i;
				}
				return runs;
			}
		}
		return runs;

		static bool IsDeletion(int[] previous, int i) =>
			i > 0 && (i == previous.Length || previous[i - 1] >= previous[i]);
	}
}
