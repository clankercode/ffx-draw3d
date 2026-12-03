using System.Runtime.CompilerServices;
using Xertrov.Draw3D.Interop;

namespace Xertrov.Draw3D.Render;

/// <summary><c>dev.state_check</c> (plan task 17): every pass takes a second snapshot after it restored the context and
///     compares it with the first (<see cref="StateDiff"/>), targets included. The first difference per pass is reported
///     once through <see cref="StateNote"/>; the counts show in the stats line. Off by default (it doubles the Get calls).</summary>
internal sealed unsafe partial class Backend {
    /// <summary>The module's dev.state_check setting (main thread writes, render thread reads).</summary>
    public volatile bool StateCheck;
    /// <summary>A line for the log (render thread sets it, the module logs and clears it).</summary>
    public volatile string? StateNote;
    public long StateChecks { get; private set; }
    public long StateDiffs { get; private set; }
    private readonly bool[] _stateReported = new bool[4];

    /// <summary>Before the restore: a bitwise copy of the saved state and the targets bound now (identity only; the
    ///     copy holds no references of its own beyond the targets').</summary>
    private void CheckBegin(SavedState* saved, SavedState* expect, SavedTargets* targets) {
        *expect = *saved;
        StateGuard.SaveTargets(_ctx, targets);
    }

    /// <summary>After the restore: snapshot again and compare.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CheckEnd(GpuPass pass, SavedState* expect, SavedTargets* targetsBefore) {
        SavedState now;
        SavedTargets targetsNow;
        StateGuard.Save(_ctx, &now);
        StateGuard.SaveTargets(_ctx, &targetsNow);
        try {
            StateChecks++;
            string? diff = StateDiff.First(expect, &now, targetsBefore, &targetsNow);
            if (diff == null) { return; }
            StateDiffs++;
            if (_stateReported[(int)pass]) { return; }
            _stateReported[(int)pass] = true;
            StateNote = $"dev.state_check: the {pass} pass left the {diff} changed";
        } finally {
            StateGuard.Release(&now);
            StateGuard.ReleaseTargets(&targetsNow);
            StateGuard.ReleaseTargets(targetsBefore);
        }
    }
}
