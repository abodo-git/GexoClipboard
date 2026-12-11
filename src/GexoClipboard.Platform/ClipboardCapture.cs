using System.Threading;
using System.Collections.Generic;
using System.Diagnostics;
using GexoClipboard.Core;
using GexoClipboard.Store;

namespace GexoClipboard.Platform;

/// <summary>One capture, with the timings that matter: from the update to the row.</summary>
public sealed record CaptureTiming(
    uint Sequence,
    CaptureOutcome Outcome,
    ItemRecord? Row,
    double UpdateToRowMs,
    double ReadMs,
    bool OwnWrite);

/// <summary>
/// Turns clipboard updates into captured rows: a quiet period so one copy that
/// arrives as several updates is read once, sequence-number dedupe, own-write
/// suppression, and the timing of each capture so latency is measured rather than
/// guessed (section 7).
/// </summary>
public sealed class ClipboardCapture : IDisposable
{
    private readonly ItemStore _store;
    private readonly CaptureService _service;
    private readonly ClipboardReader _reader = new();
    private readonly int _quietPeriodMs;
    private readonly object _gate = new();
    private readonly AutoResetEvent _signal = new(false);

    private Thread? _thread;
    private bool _stop;
    private bool _pending;
    private uint _pendingSequence;
    private long _pendingTimestamp;
    private uint _lastHandled;
    private bool _haveLastHandled;
    private uint _ownSequence;
    private bool _haveOwnSequence;

    public ClipboardCapture(ItemStore store, CaptureService service, int quietPeriodMs = 120)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _quietPeriodMs = quietPeriodMs;
        Listener = new ClipboardListener();
        Listener.ClipboardUpdated += OnClipboardUpdated;
    }

    public ClipboardListener Listener { get; }

    public event Action<CaptureTiming>? Captured;

    public long Captures { get; private set; }
    public long Skips { get; private set; }
    public long OwnWrites { get; private set; }
    public long Repeated { get; private set; }

    public bool Start(out string? error)
    {
        if (!Listener.Start(out error)) return false;
        lock (_gate)
        {
            _stop = false;
        }
        _thread = new Thread(ThreadMain) { IsBackground = true, Name = "clipboard-capture" };
        _thread.Start();
        return true;
    }

    public void Stop()
    {
        lock (_gate)
        {
            _stop = true;
        }
        _signal.Set();
        _thread?.Join(TimeSpan.FromSeconds(2));
        _thread = null;
        Listener.Stop();
    }

    public void Dispose()
    {
        Stop();
        Listener.Dispose();
        _signal.Dispose();
    }

    /// <summary>Records the sequence number our own paste-back produced, so it is not re-captured.</summary>
    public void NoteOwnWrite(uint sequence)
    {
        lock (_gate)
        {
            _ownSequence = sequence;
            _haveOwnSequence = true;
        }
    }

    private void OnClipboardUpdated(uint sequence, long timestamp)
    {
        lock (_gate)
        {
            _pending = true;
            _pendingSequence = sequence;
            _pendingTimestamp = timestamp;
        }
        _signal.Set();
    }

    private void ThreadMain()
    {
        while (true)
        {
            _signal.WaitOne();

            // Quiet period: every new update restarts it, so a burst is one read.
            while (_signal.WaitOne(_quietPeriodMs))
            {
                // signalled again: keep waiting
            }

            uint sequence;
            long timestamp;
            lock (_gate)
            {
                if (_stop && !_pending) return;
                if (!_pending) continue;
                sequence = _pendingSequence;
                timestamp = _pendingTimestamp;
                _pending = false;

                if (_haveLastHandled && sequence == _lastHandled)
                {
                    Repeated++;
                    continue;
                }
                _lastHandled = sequence;
                _haveLastHandled = true;

                if (_haveOwnSequence && sequence == _ownSequence)
                {
                    OwnWrites++;
                    continue;
                }
            }

            long readStart = Stopwatch.GetTimestamp();
            ClipboardReadResult result;
            try
            {
                result = _reader.ReadInto(_service);
            }
            catch (Exception)
            {
                // A capture that throws must not kill the worker; the next copy still works.
                Skips++;
                continue;
            }
            double readMs = ElapsedMs(readStart);
            double updateToRowMs = ElapsedMs(timestamp);

            if (result.Outcome is null)
            {
                Skips++;
                continue;
            }

            if (result.Outcome.Recorded && result.Outcome.Id is long id)
            {
                Captures++;
                Captured?.Invoke(new CaptureTiming(sequence, result.Outcome, _store.Get(id), updateToRowMs, readMs, false));
            }
            else
            {
                Skips++;
                Captured?.Invoke(new CaptureTiming(sequence, result.Outcome, null, updateToRowMs, readMs, false));
            }
        }
    }

    private static double ElapsedMs(long startTimestamp) =>
        (Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency;
}
