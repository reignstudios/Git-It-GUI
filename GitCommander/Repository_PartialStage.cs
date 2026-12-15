using System;
using System.Collections.Generic;
using System.IO;

namespace GitCommander;

public partial class Repository
{
	public string PartialIndexId(string path)
	{
		lock (this)
		{
			if (Execute(["--literal-pathspecs", "ls-files", "--stage", "-z", "--", path], raw: true) != 0)
				throw new IOException(lastError);
			string[] fields = lastResult.Split(' ', 3);
			if (fields.Length != 3 || fields[0] is not ("100644" or "100755") || fields[2] != "0\t" + path + '\0')
				throw new NotSupportedException("Partial staging requires a regular, tracked file without conflicts.");
			return fields[1];
		}
	}

	// The viewer reads raw working bytes. Only map edits into Git's clean
	// representation when that mapping is lossless apart from CRLF conversion.
	public string PartialStageSource(string path, string working, string index)
	{
		lock (this)
		{
			if (Execute(["check-attr", "-z", "filter", "working-tree-encoding", "ident", "diff",
				"text", "eol", "crlf", "--", path], raw: true) != 0)
				throw new IOException(lastError);
			string[] fields = lastResult.Split('\0');
			var attrs = new Dictionary<string, string>();
			for (int i = 0; i < fields.Length - 1; i += 3) attrs.Add(fields[i + 1], fields[i + 2]);
			if (attrs["filter"] is not ("unspecified" or "unset") || attrs["working-tree-encoding"] is not ("unspecified" or "unset") ||
				attrs["ident"] is not ("unspecified" or "unset") || attrs["diff"] == "unset")
				throw new NotSupportedException("Partial staging is unavailable for filtered, encoded or binary files.");

			if (!working.Contains("\r\n")) return working;
			// hash-object --stdin has no loaded index. In automatic mode,
			// git add protects existing CRLF blobs from renormalization.
			bool automatic = attrs["text"] == "auto" || (attrs["text"] == "unspecified" &&
				attrs["crlf"] == "unspecified" && attrs["eol"] == "unspecified");
			if (automatic && index.Contains("\r\n")) return working;

			if (Execute(["hash-object", "--stdin", "--path=" + path], input: working) != 0)
				throw new IOException(lastError);
			string clean = lastResult;
			if (Execute(["hash-object", "--stdin"], input: working) != 0) throw new IOException(lastError);
			if (clean == lastResult) return working;
			string lf = working.Replace("\r\n", "\n");
			if (Execute(["hash-object", "--stdin"], input: lf) != 0) throw new IOException(lastError);
			if (clean != lastResult) throw new NotSupportedException("Git transforms this file beyond line ending conversion.");
			return lf;
		}
	}

	public string ApplyPartialIndex(string path, string expectedId, string updated)
	{
		lock (this)
		{
			if (PartialIndexId(path) != expectedId)
				throw new IOException("The index changed. Reopen the comparison.");
			if (Execute(["hash-object", "-w", "--stdin"], input: updated) != 0) throw new IOException(lastError);
			string newId = lastResult;

			// A Git binary diff with both blobs available locally is an exact
			// replacement. Unlike text hunks it requires the full preimage ID
			// under Git's index lock, with no whitespace matching or relocation.
			string name = path.Replace("\\", "\\\\").Replace("\"", "\\\"")
				.Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");
			string patch = $"diff --git \"a/{name}\" \"b/{name}\"\nindex {expectedId}..{newId}\n" +
				$"Binary files \"a/{name}\" and \"b/{name}\" differ\n";
			if (Execute(["apply", "--cached", "--whitespace=nowarn", "-"], input: patch) != 0)
				throw new IOException(lastError);
			return newId;
		}
	}
}
