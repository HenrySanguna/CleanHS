using System.Diagnostics;
using CleanHS.Core;

namespace CleanHS.Core.Tests;

public class DeleteSafetyTests
{
    private static void Junction(string link, string target)
    {
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(Directory.Exists(link), "could not create the test junction");
    }

    private static string Outside(TempDir t)
    {
        t.File("OUTSIDE", "outside", "keep.txt");
        t.File("OUTSIDE", "outside", "sub", "keep2.txt");
        t.File("OUTSIDE", "outside", "sub", "deep", "keep3.txt");
        return Path.Combine(t.Root, "outside");
    }

    private static void AssertOutsideIntact(string outside)
    {
        Assert.True(File.Exists(Path.Combine(outside, "keep.txt")));
        Assert.True(File.Exists(Path.Combine(outside, "sub", "keep2.txt")));
        Assert.True(File.Exists(Path.Combine(outside, "sub", "deep", "keep3.txt")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Junction_deep_in_the_root_path_is_refused(bool deleteRoot)
    {
        using var t = new TempDir();
        var outside = Outside(t);
        t.Dir("hop", "a");
        Junction(Path.Combine(t.Root, "hop", "a", "via"), outside);

        var stats = SafeDelete.Run(Path.Combine(t.Root, "hop", "a", "via", "sub", "deep"), deleteRoot, simulate: false);

        AssertOutsideIntact(outside);
        Assert.Equal(1, stats.Redirected);
        Assert.Equal(0, stats.Files);
        Assert.Equal(0, stats.Errors);
    }

    [Fact]
    public void Ancestor_of_the_root_swapped_for_a_junction_before_it_is_opened_is_refused()
    {
        using var t = new TempDir();
        var outside = Outside(t);
        var a = t.Dir("A");
        var root = t.Dir("A", "B", "root");
        t.File("x", "A", "B", "root", "x.txt");
        t.File("PRECIOUS", "outside", "B", "root", "precious.txt");
        var fired = false;
        void Swap(string p)
        {
            if (!PathUtil.AreSame(p, root)) return;
            fired = true;
            Directory.Move(a, a + "_old");
            Junction(a, outside);
        }

        var stats = SafeDelete.RunCore(root, deleteRoot: true, simulate: false, null, null, default, Swap);

        Assert.True(fired);
        Assert.True(File.Exists(Path.Combine(outside, "B", "root", "precious.txt")));
        Assert.Equal(1, stats.Redirected);
    }

    [Fact]
    public void Folders_being_walked_cannot_be_renamed_or_replaced()
    {
        using var t = new TempDir();
        var victim = t.Dir("victim");
        var parent = t.Dir("victim", "parent");
        var child = t.Dir("victim", "parent", "child");
        t.File("x", "victim", "parent", "child", "x.txt");
        var attempts = new List<string>();
        void Attack(string p)
        {
            if (!PathUtil.AreSame(p, child)) return;
            foreach (var (name, action) in new (string, Action)[]
            {
                ("delete parent", () => Directory.Delete(parent, true)),
                ("rename parent", () => Directory.Move(parent, parent + "_moved")),
                ("rename victim", () => Directory.Move(victim, victim + "_moved")),
                ("rename the folder above victim", () => Directory.Move(t.Root, t.Root + "_moved")),
            })
            {
                try { action(); attempts.Add(name + ": succeeded"); }
                catch (IOException) { attempts.Add(name + ": blocked"); }
            }
        }

        var stats = SafeDelete.RunCore(victim, deleteRoot: true, simulate: false, null, null, default, Attack);

        Assert.Equal(4, attempts.Count);
        Assert.All(attempts, a => Assert.EndsWith("blocked", a));
        Assert.False(Directory.Exists(victim));
        Assert.Equal(0, stats.Errors);
    }

    [Fact]
    public void Grandchild_swapped_for_a_junction_before_it_is_opened_is_only_unlinked()
    {
        using var t = new TempDir();
        var outside = Outside(t);
        var victim = t.Dir("victim");
        var grandchild = t.Dir("victim", "c", "gc");
        t.File("x", "victim", "c", "gc", "x.txt");
        var fired = false;
        void Swap(string p)
        {
            if (!PathUtil.AreSame(p, grandchild)) return;
            fired = true;
            Directory.Delete(grandchild, true);
            Junction(grandchild, outside);
        }

        var stats = SafeDelete.RunCore(victim, deleteRoot: true, simulate: false, null, null, default, Swap);

        Assert.True(fired);
        AssertOutsideIntact(outside);
        Assert.Equal(0, stats.Errors);
        Assert.False(Directory.Exists(victim));
    }

    [Fact]
    public void Nested_cyclic_and_dangling_junctions_are_removed_as_links()
    {
        using var t = new TempDir();
        var outside = Outside(t);
        var victim = t.Dir("victim");
        var deepest = t.Dir("victim", "l1", "l2", "l3", "l4");
        t.File("junk", "victim", "l1", "l2", "l3", "l4", "j.txt");
        Junction(Path.Combine(deepest, "link"), outside);
        Junction(Path.Combine(victim, "l1", "loop"), victim);
        var gone = t.Dir("gone");
        Junction(Path.Combine(victim, "dangling"), gone);
        Directory.Delete(gone);

        var stats = SafeDelete.Run(victim, deleteRoot: true, simulate: false);

        AssertOutsideIntact(outside);
        Assert.False(Directory.Exists(victim));
        Assert.Equal(0, stats.Errors);
        Assert.Equal(0, stats.Redirected);
        Assert.Equal(1, stats.Files);
    }

    [Fact]
    public void A_locked_file_is_an_error_and_no_handle_stays_open()
    {
        using var t = new TempDir();
        var victim = t.Dir("victim");
        t.File("x", "victim", "d1", "f.txt");
        var locked = t.File("x", "victim", "d2", "locked.txt");
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var stats = SafeDelete.Run(victim, deleteRoot: true, simulate: false);
            Assert.True(stats.Errors >= 1);
            Assert.True(Directory.Exists(victim));
            Assert.False(File.Exists(Path.Combine(victim, "d1", "f.txt")));
        }

        Directory.Move(victim, victim + "_moved");
        Assert.Equal(0, SafeDelete.Run(victim + "_moved", deleteRoot: true, simulate: false).Errors);
    }

    [Fact]
    public void Cancelling_leaves_no_handle_open()
    {
        using var t = new TempDir();
        var victim = t.Dir("victim");
        for (var i = 0; i < 5; i++) t.File("x", "victim", "d" + i, "f.txt");
        using var cts = new CancellationTokenSource();
        var opened = 0;
        void CancelOnFourth(string p) { if (++opened == 4) cts.Cancel(); }

        Assert.Throws<OperationCanceledException>(() => SafeDelete.RunCore(victim, true, false, null, null, cts.Token, CancelOnFourth));

        Directory.Move(victim, victim + "_moved");
        Assert.Equal(0, SafeDelete.Run(victim + "_moved", deleteRoot: true, simulate: false).Errors);
    }

    [Fact]
    public void Simulation_reports_what_a_real_run_on_an_identical_tree_deletes()
    {
        using var t = new TempDir();
        foreach (var name in new[] { "sim", "real" })
        {
            t.File(new string('a', 100), name, "a.txt");
            t.File(new string('b', 2000), name, "d1", "b.bin");
            t.File(new string('c', 30), name, "d1", "d2", "c.txt");
            File.SetAttributes(Path.Combine(t.Root, name, "a.txt"), FileAttributes.ReadOnly);
        }

        var sim = SafeDelete.Run(Path.Combine(t.Root, "sim"), deleteRoot: true, simulate: true);
        var real = SafeDelete.Run(Path.Combine(t.Root, "real"), deleteRoot: true, simulate: false);

        Assert.True(Directory.Exists(Path.Combine(t.Root, "sim", "d1", "d2")));
        Assert.Equal((real.Bytes, real.Files, real.Errors, real.Skipped), (sim.Bytes, sim.Files, sim.Errors, sim.Skipped));
        Assert.Equal((2130L, 3L), (real.Bytes, real.Files));
    }

    [Fact]
    public void Names_ending_in_a_dot_or_a_space_are_deleted()
    {
        using var t = new TempDir();
        var root = Path.Combine(t.Root, "odd");
        string Raw(params string[] parts) => @"\\?\" + Path.Combine([root, .. parts]);
        foreach (var dir in new[] { Raw("dot."), Raw("space "), Raw("a", "b") }) Directory.CreateDirectory(dir);
        File.WriteAllText(Raw("dot.", "f."), "x");
        File.WriteAllText(Raw("space ", "g "), "x");
        File.WriteAllText(Raw("a", "b", "h.txt"), "x");

        var stats = SafeDelete.Run(root, deleteRoot: true, simulate: false);

        Assert.Equal(0, stats.Errors);
        Assert.Equal(3, stats.Files);
        Assert.False(Directory.Exists(root));
    }
}
