using GexoClipboard.Core;

namespace GexoClipboard.Store;

public sealed record CaptureOutcome(CaptureDecision Decision, DuplicateAction? Stored, long? Id)
{
    public bool Skipped => CapturePolicy.IsSkip(Decision);
    public bool Recorded => Stored is not null && Id is not null;
}

/// <summary>
/// The only way a copy becomes a row. It asks the policy first, and when the answer
/// is skip it returns without calling the payload reader at all, so the content is
/// never read, never hashed and never written (section 3, points 1 and 2).
/// </summary>
/// <remarks>
/// The Windows layer reads the flags, calls <see cref="Accept"/> with a reader for the
/// payload, and gets back what happened. Nothing else in the program is allowed to
/// call <see cref="ItemStore.Insert"/>, which is what the end-to-end exclusion test
/// in the store suite pins down.
/// </remarks>
public sealed class CaptureService
{
    private readonly ItemStore _store;
    private readonly List<string> _ignoreList;
    private readonly Func<long> _clock;
    private readonly object _burstLock = new();
    private byte[]? _lastHash;
    private long _lastCaptureMs;

    public CaptureService(ItemStore store, IEnumerable<string>? ignoreList = null, Func<long>? clock = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _ignoreList = GexoClipboard.Core.IgnoreList.Normalize(ignoreList ?? GexoClipboard.Core.IgnoreList.Defaults);
        _clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public IReadOnlyList<string> IgnoredPrograms => _ignoreList;

    /// <summary>
    /// Decides, then reads, then stores. <paramref name="readPayload"/> is only
    /// invoked when the decision is to capture.
    /// </summary>
    public CaptureOutcome Accept(ClipboardFacts facts, Func<CapturedItem?> readPayload)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(readPayload);

        var decision = CapturePolicy.Decide(facts, _ignoreList);
        if (CapturePolicy.IsSkip(decision)) return new CaptureOutcome(decision, null, null);

        var item = readPayload();
        if (item is null) return new CaptureOutcome(decision, null, null);

        // Defence in depth: the item carries the source program it came from, and the
        // ignore list is checked again against that, so a caller that reads the payload
        // before deciding still cannot slip an ignored program's copy into the store.
        if (!string.IsNullOrEmpty(item.SourceExe) || !string.IsNullOrEmpty(item.SourcePath))
        {
            var recheck = CapturePolicy.Decide(facts with
            {
                SourceExe = string.IsNullOrEmpty(item.SourceExe) ? facts.SourceExe : item.SourceExe,
                SourcePath = string.IsNullOrEmpty(item.SourcePath) ? facts.SourcePath : item.SourcePath,
            }, _ignoreList);
            if (CapturePolicy.IsSkip(recheck)) return new CaptureOutcome(recheck, null, null);
        }

        long now = _clock();
        byte[] hash = ItemHasher.Hash(item);

        lock (_burstLock)
        {
            if (_lastHash is not null && _lastHash.AsSpan().SequenceEqual(hash) &&
                DuplicatePolicy.Decide(true, now, _lastCaptureMs) == DuplicateAction.IgnoreBurst)
            {
                return new CaptureOutcome(decision, null, null);
            }
            _lastHash = hash;
            _lastCaptureMs = now;
        }

        var outcome = _store.Insert(item, hash, now);
        return new CaptureOutcome(decision, outcome.Action, outcome.Id);
    }
}
