namespace Xertrov.Draw3D.Frame;

/// <summary>Who holds a packet (design 4.2, review round 2 finding 3).</summary>
internal enum PacketState {
    Free = 0,
    /// <summary>The main thread is building it (inside the 0x4000 delegation).</summary>
    Building = 1,
    /// <summary>Its render callback is in the game's command stream; only the render thread may free it.</summary>
    Queued = 2,
}

/// <summary>Frame packets with explicit owners: Free → Building (main) → Queued (command stream) → Free (render
///     callback). A queued packet is never handed out again until its callback ran or it is reclaimed as stale (its
///     command list was dropped). The pool grows when nothing is free and never shrinks.</summary>
internal sealed class PacketPool {
    /// <summary>Frames after which a queued packet whose callback never ran counts as dropped. The render thread
    ///     plays frame N while the main thread records N+1, and <c>syncRender</c> separates frames, so a callback that
    ///     has not run two frames later never will.</summary>
    public const long STALE_FRAMES = 3;

    private readonly object _lock = new();
    private readonly List<Slot> _slots = [];
    private long _serial;

    private sealed class Slot(FramePacket packet) {
        public readonly FramePacket Packet = packet;
        public PacketState State;
        public long QueuedFrame;
    }

    /// <summary>Packets in the pool (any state).</summary>
    public int Count { get { lock (_lock) { return _slots.Count; } } }
    /// <summary>Queued packets reclaimed because their callback never ran.</summary>
    public long Reclaimed { get; private set; }
    /// <summary>Packets the render thread reported that the pool did not consider queued (should stay 0).</summary>
    public long Strays { get; private set; }

    /// <summary>A free packet, reset, now Building (main thread).</summary>
    public FramePacket Rent() {
        lock (_lock) {
            foreach (Slot s in _slots) {
                if (s.State == PacketState.Free) { return Take(s); }
            }
            var slot = new Slot(new FramePacket());
            _slots.Add(slot);
            return Take(slot);
        }
    }

    private FramePacket Take(Slot s) {
        s.State = PacketState.Building;
        s.Packet.Reset();
        s.Packet.Serial = ++_serial;
        return s.Packet;
    }

    /// <summary>The packet's render callback was queued for <paramref name="frame"/>.</summary>
    public void Queued(FramePacket p, long frame) {
        lock (_lock) {
            Slot s = Find(p);
            s.State = PacketState.Queued;
            s.QueuedFrame = frame;
        }
    }

    /// <summary>The packet was built but not queued (empty, or the queue call failed).</summary>
    public void Unused(FramePacket p) {
        lock (_lock) { p.ReleaseResources(); Find(p).State = PacketState.Free; }
    }

    /// <summary>The render callback finished with the packet (render thread).</summary>
    public void Rendered(FramePacket p) {
        lock (_lock) {
            foreach (Slot s in _slots) {
                if (!ReferenceEquals(s.Packet, p)) { continue; }
                if (s.State != PacketState.Queued) { break; }
                s.Packet.ReleaseResources();
                s.State = PacketState.Free;
                return;
            }
            Strays++;
        }
    }

    /// <summary>Frees queued packets older than <see cref="STALE_FRAMES"/> (main thread, once per frame).</summary>
    public void ReclaimStale(long frame) {
        lock (_lock) {
            foreach (Slot s in _slots) {
                if (s.State == PacketState.Queued && frame - s.QueuedFrame >= STALE_FRAMES) {
                    s.Packet.ReleaseResources();
                    s.State = PacketState.Free;
                    Reclaimed++;
                }
            }
        }
    }

    /// <summary>The packet's state (tests and the debug readout).</summary>
    public PacketState StateOf(FramePacket p) { lock (_lock) { return Find(p).State; } }

    private Slot Find(FramePacket p) {
        foreach (Slot s in _slots) { if (ReferenceEquals(s.Packet, p)) { return s; } }
        throw new InvalidOperationException("the packet is not from this pool");
    }
}
