namespace Xertrov.Draw3D.Frame;

/// <summary>Who holds a packet (design 4.2, review round 2 finding 3).</summary>
internal enum PacketState {
    Free = 0,
    /// <summary>The main thread is building it (inside the 0x4000 delegation).</summary>
    Building = 1,
    /// <summary>Its render callback is in the game's command stream; only the render thread may free it.</summary>
    Queued = 2,
    /// <summary>Its render callback drew the world layers and kept it for the <c>Overlay</c> layer, which draws in the
    ///     same frame's Present (render thread); freed there, or reclaimed as stale.</summary>
    Overlay = 3,
    /// <summary>The Overlay layer is drawing it (render thread, inside Present); never reclaimed.</summary>
    OverlayDrawing = 4,
    /// <summary>Its render callback is drawing it (render thread); never reclaimed.</summary>
    Rendering = 5,
    /// <summary>Its render callback drew the World layer and keeps it for the <c>AfterPost</c> layer, whose callback
    ///     the <c>renderBright</c> hook queued later in the same frame's command list; freed (or handed to the Overlay
    ///     layer) there, or reclaimed as stale when that callback never comes.</summary>
    AfterPost = 6,
    /// <summary>The AfterPost callback is drawing it (render thread); never reclaimed.</summary>
    AfterPostDrawing = 7,
    /// <summary>Its World callback drew the depth-writing World items and keeps it for the World late callback, queued
    ///     after the game's <c>postTransparent</c> water pass in the same frame (task 30); handed on (AfterPost,
    ///     Overlay) or freed there, or reclaimed as stale when that callback never comes.</summary>
    Late = 8,
    /// <summary>The World late callback is drawing it (render thread); never reclaimed.</summary>
    LateDrawing = 9,
}

/// <summary>Frame packets with explicit owners: Free → Building (main) → Queued (command stream) → Rendering (World
///     callback) → then, in frame order, each stage only when the packet has items for it: → Late → LateDrawing (the
///     World late callback, after the game's water pass) → AfterPost → AfterPostDrawing (the AfterPost callback) →
///     Overlay → OverlayDrawing (Present) → Free. A held
///     packet (Queued, AfterPost, Overlay) is never handed out again until the render thread freed it or it is
///     reclaimed as stale (its command list was dropped, or the later pass never came); a packet the render thread is
///     drawing is never reclaimed. Both callbacks find their packet by serial, so a late callback never touches a
///     packet rented again. The pool grows when nothing is free and never shrinks.</summary>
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
        if ((uint)++_serial == 0) { ++_serial; }   // a serial's low 32 bits are its callback token: never 0
        s.Packet.Serial = _serial;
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

    /// <summary>The render callback's data word for a packet serial: its low 32 bits (x86 pointer size; never 0, see
    ///     Take). A token repeats only after 2^32 packets.</summary>
    public static nint Token(long serial) => (nint)(int)(uint)serial;

    /// <summary>The serial a callback token names, matched against the low 32 bits of each slot's serial.</summary>
    public static long Serial(nint token) => (long)(uint)(int)token;

    /// <summary>The queue call failed after <see cref="Queued"/>: Queued → Free (main thread).</summary>
    public void Unqueue(FramePacket p) {
        lock (_lock) {
            Slot s = Find(p);
            if (s.State == PacketState.Queued) { Free(s); }
        }
    }

    /// <summary>The packet was built but not queued (empty, or the queue call failed).</summary>
    public void Unused(FramePacket p) {
        lock (_lock) { Free(Find(p)); }
    }

    /// <summary>The render callback for the packet queued with <paramref name="serial"/> starts (render thread):
    ///     Queued → Rendering, which stale reclaim leaves alone. The callback's token is the serial, not the packet, so
    ///     a late callback whose packet was reclaimed and handed out again (a new serial) finds nothing: null, counted
    ///     as a stray, and it must draw nothing (core review r1 finding 2).</summary>
    public FramePacket? TakeForRender(long serial) {
        lock (_lock) {
            foreach (Slot s in _slots) {
                if ((s.Packet.Serial & 0xFFFF_FFFF) != serial) { continue; }
                if (s.State != PacketState.Queued) { break; }
                s.State = PacketState.Rendering;
                return s.Packet;
            }
            Strays++;
            return null;
        }
    }

    /// <summary>The render callback finished with the packet it took (render thread): Rendering → Free.</summary>
    public void Rendered(FramePacket p) {
        lock (_lock) {
            Slot? s = FindOrNull(p);
            if (s != null && s.State == PacketState.Rendering) { Free(s); return; }
            Strays++;
        }
    }

    /// <summary>The render callback drew the world layers and keeps the packet it took for the Overlay layer (render
    ///     thread): Rendering → Overlay. False (and a stray) when it is not the callback's packet.</summary>
    public bool HoldForOverlay(FramePacket p) {
        lock (_lock) {
            Slot? s = FindOrNull(p);
            if (s != null && s.State == PacketState.Rendering) { s.State = PacketState.Overlay; return true; }
            Strays++;
            return false;
        }
    }

    /// <summary>The World callback drew the World layer and keeps the packet it took for the AfterPost callback (render
    ///     thread): Rendering → AfterPost. False (and a stray) when it is not the callback's packet.</summary>
    public bool HoldForAfterPost(FramePacket p) {
        lock (_lock) {
            Slot? s = FindOrNull(p);
            if (s != null && s.State == PacketState.Rendering) { s.State = PacketState.AfterPost; return true; }
            Strays++;
            return false;
        }
    }

    /// <summary>The World callback drew the depth-writing World items and keeps the packet for the World late callback
    ///     (render thread): Rendering → Late. False (and a stray) when it is not the callback's packet.</summary>
    public bool HoldForLate(FramePacket p) {
        lock (_lock) {
            Slot? s = FindOrNull(p);
            if (s != null && s.State == PacketState.Rendering) { s.State = PacketState.Late; return true; }
            Strays++;
            return false;
        }
    }

    /// <summary>The World late callback for the packet queued with <paramref name="serial"/> starts (render thread):
    ///     Late → LateDrawing, which stale reclaim leaves alone. Null (a stray) when no packet with that serial is held
    ///     for it: draw nothing.</summary>
    public FramePacket? TakeForLate(long serial) {
        lock (_lock) {
            foreach (Slot s in _slots) {
                if ((s.Packet.Serial & 0xFFFF_FFFF) != serial) { continue; }
                if (s.State != PacketState.Late) { break; }
                s.State = PacketState.LateDrawing;
                return s.Packet;
            }
            Strays++;
            return null;
        }
    }

    /// <summary>The World late callback is done with the packet it took (render thread): LateDrawing → <paramref
    ///     name="next"/> (AfterPost: its callback follows in this frame; Overlay: this frame's Present; Free). Any other
    ///     state is left alone (a stray). True when the packet is now held for a later pass.</summary>
    public bool LateDone(FramePacket p, PacketState next) {
        if (next is not (PacketState.AfterPost or PacketState.Overlay or PacketState.Free)) {
            throw new ArgumentOutOfRangeException(nameof(next), next, "the late stage hands on to AfterPost, Overlay or Free");
        }
        lock (_lock) {
            Slot? s = FindOrNull(p);
            if (s == null || s.State != PacketState.LateDrawing) { Strays++; return false; }
            if (next == PacketState.Free) { Free(s); return false; }
            s.State = next;
            return true;
        }
    }

    /// <summary>The AfterPost callback for the packet queued with <paramref name="serial"/> starts (render thread):
    ///     AfterPost → AfterPostDrawing, which stale reclaim leaves alone. Null (a stray) when no packet with that serial
    ///     is held for AfterPost (reclaimed and rented again, or its World callback has not run): draw nothing.</summary>
    public FramePacket? TakeForAfterPost(long serial) {
        lock (_lock) {
            foreach (Slot s in _slots) {
                if ((s.Packet.Serial & 0xFFFF_FFFF) != serial) { continue; }
                if (s.State != PacketState.AfterPost) { break; }
                s.State = PacketState.AfterPostDrawing;
                return s.Packet;
            }
            Strays++;
            return null;
        }
    }

    /// <summary>The AfterPost callback is done with the packet it took (render thread): AfterPostDrawing → Overlay when
    ///     <paramref name="keepForOverlay"/> (this frame's Present draws its Overlay items), else → Free. Any other state
    ///     is left alone. True when the packet is now held for the Overlay layer.</summary>
    public bool AfterPostDone(FramePacket p, bool keepForOverlay) {
        lock (_lock) {
            Slot? s = FindOrNull(p);
            if (s == null || s.State != PacketState.AfterPostDrawing) { Strays++; return false; }
            if (keepForOverlay) { s.State = PacketState.Overlay; return true; }
            Free(s);
            return false;
        }
    }

    /// <summary>The Overlay layer starts drawing a held packet (render thread): Overlay → OverlayDrawing, which stale
    ///     reclaim leaves alone. False when it is no longer held (reclaimed meanwhile): do not draw it.</summary>
    public bool BeginOverlay(FramePacket p) {
        lock (_lock) {
            Slot? s = FindOrNull(p);
            if (s == null || s.State != PacketState.Overlay) { return false; }
            s.State = PacketState.OverlayDrawing;
            return true;
        }
    }

    /// <summary>The Overlay layer is done with the packet, drawn or skipped (render thread): Overlay or
    ///     OverlayDrawing → Free. Any other state is left alone (it was reclaimed and may be in use again).</summary>
    public void OverlayDone(FramePacket p) {
        lock (_lock) {
            Slot? s = FindOrNull(p);
            if (s != null && s.State is PacketState.Overlay or PacketState.OverlayDrawing) { Free(s); }
        }
    }

    /// <summary>Frees held packets (queued, held for the late, AfterPost or Overlay pass) older than
    ///     <see cref="STALE_FRAMES"/> (main thread, once per frame).</summary>
    public void ReclaimStale(long frame) {
        lock (_lock) {
            foreach (Slot s in _slots) {
                if (s.State is PacketState.Queued or PacketState.Late or PacketState.AfterPost or PacketState.Overlay
                    && frame - s.QueuedFrame >= STALE_FRAMES) {
                    Free(s);
                    Reclaimed++;
                }
            }
        }
    }

    /// <summary>The packet's state (tests and the debug readout).</summary>
    public PacketState StateOf(FramePacket p) { lock (_lock) { return Find(p).State; } }

    private static void Free(Slot slot) {
        slot.Packet.ReleaseResources();
        slot.State = PacketState.Free;
    }

    private Slot Find(FramePacket p) => FindOrNull(p) ?? throw new InvalidOperationException("the packet is not from this pool");

    private Slot? FindOrNull(FramePacket p) {
        foreach (Slot s in _slots) { if (ReferenceEquals(s.Packet, p)) { return s; } }
        return null;
    }
}
