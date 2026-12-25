using System;

namespace GitCommander
{
	public class RemoteState
	{
		public string name {get; internal set;}
		public string url {get; internal set;}

		public RemoteState() {}
		public RemoteState(string name, string url)
		{
			this.name = name;
			this.url = url;
		}

		public override string ToString()
		{
			return name;
		}
	}

	public partial class Repository
	{
		public bool GetRemoteURL(string remote, out string url)
		{
			lock (this)
			{
				url = null;
				// Ask Git for the effective fetch URL, including insteadOf rewrites.
				if (!Git("remote", "get-url", "--", remote) || string.IsNullOrEmpty(lastResult)) return false;
				url = lastResult;
				return true;
			}
		}

		public bool SetRemoteURL(string remote, string url)
		{
			lock (this)
			{
				if (!Git("remote", "set-url", "--", remote, url)) return false;
				if (remote == "origin") repoURL = url;
				return true;
			}
		}

		public bool GetRemoteStates(out RemoteState[] remoteStates)
		{
			lock (this)
			{
				remoteStates = null;
				if (!Git("remote")) return false;
				var names = lastResult.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
				var states = new RemoteState[names.Length];
				for (int i = 0; i < names.Length; ++i)
				{
					// Resolve locally without contacting servers. A fetch-only entry with
					// no URL falls back to its name instead of hiding all other branches.
					if (!Git("ls-remote", "--get-url", "--", names[i])) return false;
					states[i] = new RemoteState(names[i], lastResult);
				}

				remoteStates = states;
				return true;
			}
		}
	}
}
