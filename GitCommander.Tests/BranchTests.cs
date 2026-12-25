using Xunit;

namespace GitCommander.Tests;

public class BranchTests
{
	private static BranchState[] Branches(Repository repo)
	{
		Assert.True(repo.GetBrancheStates(out var branches), repo.lastError);
		return branches;
	}

	private static void AssertSync(Repository repo, BranchInfo upstream, bool expected)
	{
		Assert.True(repo.GetFileStates(out _, out var head, false), repo.lastError);
		string tip = RemoteProbe.ReadTip(repo.repoPath, upstream.remoteState.name, upstream.name);
		Assert.Equal(expected, tip == head.Commit);
	}

	[Fact]
	public void MatchingTrackingWorksBeforeFirstPushAndCanSwitchToTheSelectedBranch()
	{
		using var test = new TestRepo();
		test.Git("commit", "--allow-empty", "-m", "initial");
		test.Git("remote", "add", "team/work", test.Path);
		test.Git("update-ref", "refs/remotes/team/work/main", "HEAD");
		test.Git("checkout", "-b", "feature/nested");
		var repo = test.Open();
		Assert.True(repo.TrackMatchingBranch("team/work", "feature/nested"), repo.lastError);
		var active = Assert.Single(Branches(repo), b => b.isActive);
		Assert.Equal("feature/nested", active.name);
		Assert.Equal("team/work/feature/nested", active.tracking.fullname);
		Assert.Null(active.tracking.objectId);

		Assert.True(repo.SetActiveBranchTracking("refs/remotes/team/work/main"), repo.lastError);
		Assert.False(repo.TrackMatchingBranch("missing", "feature/nested"));
		active = Assert.Single(Branches(repo), b => b.isActive);
		Assert.Equal("feature/nested", active.name);
		Assert.Equal("team/work/main", active.tracking.fullname);
	}

	[Fact]
	public void EditingTrackingRemoteURLPreservesSeparatePushURL()
	{
		using var test = new TestRepo();
		test.Git("commit", "--allow-empty", "-m", "initial");
		test.Git("remote", "add", "origin", test.Path);
		test.Git("remote", "set-url", "--push", "origin", "push-path");
		var repo = test.Open();
		Assert.True(repo.TrackMatchingBranch("origin", "main"), repo.lastError);
		Assert.True(repo.SetRemoteURL("origin", "new path"), repo.lastError);
		Assert.Equal("new path", repo.repoURL);
		Assert.Equal("new path", Assert.Single(Branches(repo), b => b.isActive).tracking.remoteState.url);
		Assert.Equal("push-path", test.Git("remote", "get-url", "--push", "origin"));
	}

	[Fact]
	public void UnbornAndDetachedHeadsRemainLocalEvenWithOtherRefs()
	{
		using var test = new TestRepo();
		var repo = test.Open();
		var initial = Assert.Single(Branches(repo));
		Assert.True(initial.isActive);
		Assert.True(initial.isUnborn);
		Assert.False(initial.isHeadDetached);
		Assert.Equal("main", initial.name);

		test.Git("commit", "--allow-empty", "-m", "initial");
		test.Git("checkout", "--orphan", "new/history");
		var orphan = Assert.Single(Branches(repo), b => b.isActive);
		Assert.True(orphan.isUnborn);
		Assert.Equal("new/history", orphan.fullname);

		test.Git("update-ref", "refs/remotes/origin/topic/nested", "main");
		test.Git("checkout", "--detach", "origin/topic/nested");
		var detached = Assert.Single(Branches(repo), b => b.isActive);
		Assert.Equal("HEAD", detached.fullname);
		Assert.True(detached.isHeadDetached);
		Assert.True(detached.isHead);
		Assert.False(detached.isUnborn);
		Assert.False(detached.isRemote);
		Assert.False(detached.isTracking);
		Assert.Null(detached.remoteState);
		Assert.True(repo.CheckoutBranch("main"), repo.lastError);
		Assert.Equal("main", Assert.Single(Branches(repo), b => b.isActive).name);
	}

	[Fact]
	public void NestedRefsAndSymbolicHeadIgnoreSubjectsAndAmbiguousShortNames()
	{
		using var test = new TestRepo();
		test.Git("commit", "--allow-empty", "-m", "[origin/fake] remotes/wrong/HEAD -> wrong/fake");
		test.Git("config", "color.branch", "always");
		test.Git("remote", "add", "team-mirror", test.Path);
		test.Git("remote", "add", "team/work", test.Path);
		test.Git("remote", "set-url", "--push", "team/work", Path.Combine(test.Path, "different URL"));
		const string name = "feature/東京/fix.1";
		const string full = "team/work/" + name;
		test.Git("branch", full);
		test.Git("branch", "remotes/" + full);
		test.Git("update-ref", "refs/remotes/" + full, "HEAD");
		test.Git("symbolic-ref", "refs/remotes/team/work/HEAD", "refs/remotes/" + full);

		var repo = test.Open();
		Assert.True(repo.GetBrancheStates(out var states, out var remotes), repo.lastError);
		var remote = Assert.Single(remotes, r => r.name == "team/work");
		Assert.Equal(test.Path, Path.GetFullPath(remote.url));
		Assert.All(states, b => Assert.False(b.isTracking));
		Assert.Contains(states, b => !b.isRemote && b.name == full);
		Assert.Contains(states, b => !b.isRemote && b.name == "remotes/" + full);
		var branch = Assert.Single(states, b => b.isRemote && !b.isHead);
		Assert.Equal(full, branch.fullname);
		Assert.Equal(name, branch.name);
		Assert.Same(remote, branch.remoteState);
		var head = Assert.Single(states, b => b.isHead);
		Assert.Equal("team/work/HEAD", head.fullname);
		Assert.Equal(name, head.headPtr.name);
		Assert.Equal(full, head.headPtr.fullname);
		Assert.Same(remote, head.headPtr.remoteState);
		Assert.True(repo.SetActiveBranchTracking("refs/remotes/" + full), repo.lastError);
		var active = Assert.Single(Branches(repo), b => b.isActive);
		Assert.Equal(name, active.tracking.name);
		Assert.Equal("team/work", active.tracking.remoteState.name);
	}

	[Fact]
	public void CheckoutOfANestedRemoteBranchCreatesALocalTrackingBranch()
	{
		using var test = new TestRepo();
		test.Git("commit", "--allow-empty", "-m", "initial");
		test.Git("remote", "add", "origin", test.Path);
		test.Git("update-ref", "refs/remotes/origin/new/topic", "HEAD");
		var repo = test.Open();
		Assert.True(repo.CheckoutBranch("new/topic"), repo.lastError);
		var active = Assert.Single(Branches(repo), b => b.isActive);
		Assert.Equal("new/topic", active.name);
		Assert.Equal("origin/new/topic", active.tracking.fullname);
	}

	[Fact]
	public void CustomRefspecUsesMappedDisplayNameAndRealSourceForSync()
	{
		using var test = new TestRepo();
		test.Git("commit", "--allow-empty", "-m", "initial");
		test.Git("branch", "topic/one");
		test.Git("remote", "add", "origin", test.Path);
		test.Git("config", "remote.origin.fetch", "+refs/heads/*:refs/remotes/origin/cache/*");
		test.Git("config", "remote.unrelated.fetch", "+refs/heads/*:refs/remotes/unrelated/*");
		test.Git("update-ref", "refs/remotes/origin/cache/topic/one", "HEAD");
		var repo = test.Open();
		Assert.True(repo.SetActiveBranchTracking("refs/remotes/origin/cache/topic/one"), repo.lastError);
		var active = Assert.Single(Branches(repo), b => b.isActive);
		Assert.Equal("origin/cache/topic/one", active.tracking.fullname);
		Assert.Equal("topic/one", active.tracking.name);
		AssertSync(repo, active.tracking, true);
	}

	[Fact]
	public void LocalUpstreamUsesTheLocalRepositoryAndPreservesTheWholeBranchName()
	{
		using var test = new TestRepo();
		test.Git("commit", "--allow-empty", "-m", "[not-an-upstream]");
		test.Git("branch", "local/topic/one");
		var repo = test.Open();
		Assert.True(repo.SetActiveBranchTracking("refs/heads/local/topic/one"), repo.lastError);
		var active = Assert.Single(Branches(repo), b => b.isActive);
		Assert.True(active.isTracking);
		Assert.Equal("local/topic/one", active.tracking.name);
		Assert.Equal("local/topic/one", active.tracking.fullname);
		Assert.Equal(".", active.tracking.remoteState.name);
		AssertSync(repo, active.tracking, true);
		test.Git("commit", "--allow-empty", "-m", "ahead");
		AssertSync(repo, active.tracking, false);
		Assert.True(repo.RemoveActiveBranchTracking(), repo.lastError);
		Assert.False(Assert.Single(Branches(repo), b => b.isActive).isTracking);
	}

	[Fact]
	public void TransferProgressDoesNotContaminateResultsOrChangeGarbageCollection()
	{
		using var source = new TestRepo();
		using var local = new TestRepo();
		source.Git("commit", "--allow-empty", "-m", "first");
		local.Git("remote", "add", "origin", source.Path);
		var repo = local.Open();
		var commands = new List<string>();
		var output = new List<string>();
		repo.RunExeDebugLineCallback += commands.Add;
		repo.StdCallback += output.Add;
		Assert.True(repo.Fetch("origin", "main"), repo.lastError);
		Assert.Contains("GitCommander: git fetch --progress -- origin main", commands);
		Assert.NotEmpty(output);
		Assert.Empty(repo.lastResult);
		Assert.Empty(repo.lastError);

		local.Git("checkout", "-B", "main", "--track", "origin/main");
		source.Git("commit", "--allow-empty", "-m", "next");
		Assert.True(repo.Pull(), repo.lastError);
		Assert.Equal(source.Git("rev-parse", "HEAD"), local.Git("rev-parse", "HEAD"));
		Assert.True(repo.GarbageCollect(), repo.lastError);
		Assert.Equal("GitCommander: git gc", commands.Last());
	}

	[Fact]
	public void SyncComparesHeadToLiveUpstreamEvenWhenTrackingRefIsStaleOrGone()
	{
		using var source = new TestRepo();
		using var local = new TestRepo();
		const string name = "feature/team/fix+one";
		source.Git("commit", "--allow-empty", "-m", "first");
		source.Git("branch", name);
		local.Git("remote", "add", "origin", source.Path);
		local.Git("fetch", "origin");
		local.Git("checkout", "-b", "local/alias", "--track", "origin/" + name);
		var repo = local.Open();
		var active = Assert.Single(Branches(repo), b => b.isActive);
		Assert.Equal("local/alias", active.name);
		Assert.True(active.isTracking);
		Assert.Equal(name, active.tracking.name);
		Assert.Equal("origin/" + name, active.tracking.fullname);
		Assert.Equal("origin", active.tracking.remoteState.name);
		Assert.Equal(local.Git("rev-parse", "HEAD"), active.tracking.objectId);
		AssertSync(repo, active.tracking, true);

		source.Git("commit", "--allow-empty", "-m", "remote moved");
		source.Git("branch", "-f", name, "main");
		AssertSync(repo, active.tracking, false);
		Assert.Equal(local.Git("rev-parse", "HEAD"), local.Git("rev-parse", "@{upstream}"));

		// ls-remote also returns names matching the pattern after a slash.
		source.Git("branch", "other/refs/heads/" + name, "main~1");
		source.Git("branch", "-D", name);
		AssertSync(repo, active.tracking, false);
		Assert.Empty(RemoteProbe.ReadTip(local.Path, "origin", name));
		Assert.True(repo.GetRemotePrunableBrancheNames(out var stale), repo.lastError);
		Assert.Equal("origin/" + name, Assert.Single(stale));
		local.Git("update-ref", "-d", "refs/remotes/origin/" + name);
		var gone = Assert.Single(Branches(repo), b => b.isActive);
		Assert.True(gone.isTracking);
		Assert.Equal("origin/" + name, gone.tracking.fullname);
		Assert.Null(gone.tracking.objectId);
		AssertSync(repo, gone.tracking, false);

		local.Git("remote", "set-url", "origin", Path.Combine(local.Path, "no such repository"));
		var error = Assert.Throws<IOException>(() => RemoteProbe.ReadTip(local.Path, "origin", name));
		Assert.NotEmpty(error.Message);
	}
}
