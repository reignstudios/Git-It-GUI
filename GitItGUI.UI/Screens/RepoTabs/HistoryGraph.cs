using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GitCommander;

namespace GitItGUI.UI.Screens.RepoTabs;

internal readonly record struct GraphLine(int Column, int Color, bool FromNode);

internal sealed record HistoryRow(HistoryCommit Commit, int Column, int Color, bool Incoming, GraphLine[] Lines)
{
	public string ShortId => Commit.Id[..9];
	public string LocalDate => Commit.Authored.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
	public bool HasRefs => Commit.Refs.Length > 0;
	public bool IsHead => Commit.Refs == "HEAD" || Commit.Refs.StartsWith("HEAD -> ", StringComparison.Ordinal)
		|| Commit.Refs.StartsWith("HEAD, ", StringComparison.Ordinal);
	public double GraphWidth { get; private set; }
	public double LaneWidth { get; private set; }

	private sealed record Lane(string Target, int Color);

	// Each occupied column is waiting for a particular parent. Keep that column
	// until the parent is visited, even when another branch ends to its left.
	// Snapshot the edges so virtualized rows can be drawn in any order.
	public static HistoryRow[] Layout(HistoryCommit[] commits, bool fileHistory)
	{
		var rows = new HistoryRow[commits.Length];
		var lanes = new List<Lane>();
		int nextColor = 0;
		int FreeColumn()
		{
			int free = lanes.IndexOf(null);
			if (free >= 0) return free;
			lanes.Add(null);
			return lanes.Count - 1;
		}

		for (int i = 0; i < commits.Length; ++i)
		{
			var commit = commits[i];
			int column = lanes.FindIndex(l => l?.Target == commit.Id);
			bool incoming = column >= 0;
			if (!incoming) column = FreeColumn();
			int color = fileHistory ? 0 : incoming ? lanes[column].Color : nextColor++;
			lanes[column] = null;
			var lines = new List<GraphLine>();
			for (int j = 0; j < lanes.Count; ++j)
				if (lanes[j] is Lane lane) lines.Add(new GraphLine(j, lane.Color, false));

			// --follow omits intermediate commits: dots, not invented ancestry.
			if (!fileHistory)
			{
				for (int j = 0; j < commit.Parents.Length; ++j)
				{
					string id = commit.Parents[j];
					int target = lanes.FindIndex(l => l?.Target == id);
					if (target < 0)
					{
						target = j == 0 ? column : FreeColumn();
						lanes[target] = new Lane(id, j == 0 ? color : nextColor++);
					}
					lines.Add(new GraphLine(target, lanes[target].Color, true));
				}
			}
			rows[i] = new HistoryRow(commit, column, color, incoming, [.. lines]);
		}

		double width = fileHistory ? 34 : Math.Clamp(lanes.Count * 16 + 12, 68, 206);
		foreach (var row in rows)
		{
			row.GraphWidth = width;
			row.LaneWidth = Math.Min(16, (width - 24) / Math.Max(1, lanes.Count - 1));
		}
		return rows;
	}
}

public sealed class HistoryGraph : Control
{
	private static readonly Pen[] Pens = Array.ConvertAll(
		new[] { "#3888D9", "#DD7838", "#19A486", "#AA6ACF", "#D85279", "#9E962D", "#468EA5" },
		color => new Pen(Brush.Parse(color), 2));

	protected override void OnDataContextChanged(EventArgs e)
	{
		base.OnDataContextChanged(e);
		InvalidateVisual();
	}

	public override void Render(DrawingContext context)
	{
		if (DataContext is not HistoryRow row) return;
		double X(int column) => 12 + column * row.LaneWidth;
		var center = new Point(X(row.Column), Bounds.Height / 2);
		var pen = Pens[row.Color % Pens.Length];
		if (row.Incoming) context.DrawLine(pen, new Point(center.X, 0), center);
		foreach (var line in row.Lines)
		{
			double x = X(line.Column);
			context.DrawLine(Pens[line.Color % Pens.Length], line.FromNode ? center : new Point(x, 0),
				new Point(x, Bounds.Height));
		}
		if (row.Commit.Parents.Length > 1 || row.IsHead)
			context.DrawEllipse(null, pen, center, 7, 7);
		context.DrawEllipse(pen.Brush, null, center, 4.5, 4.5);
	}
}
