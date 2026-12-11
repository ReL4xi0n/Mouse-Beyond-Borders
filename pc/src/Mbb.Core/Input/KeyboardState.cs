using Mbb.Core.Protocol;

namespace Mbb.Core.Input;

/// <summary>
/// Keys currently held for the phone, as a HID boot keyboard sees them: modifier bits plus up to six keys.
/// A seventh simultaneous key is ignored. Windows' auto-repeat downs are not changes (Android repeats on its own).
/// </summary>
public sealed class KeyboardState
{
    private readonly List<byte> _keys = new(KeyboardReport.KeyCount);
    private byte _modifiers;

    /// <summary>Applies a key event. Returns true when the report to send has changed.</summary>
    public bool Apply(ScanCode sc, bool down)
    {
        if (!ScanCodeMap.TryGetUsage(sc, out var usage, out var modifierBit)) return false;

        if (modifierBit != 0)
        {
            var before = _modifiers;
            _modifiers = down ? (byte)(_modifiers | modifierBit) : (byte)(_modifiers & ~modifierBit);
            return _modifiers != before;
        }

        if (down)
        {
            if (_keys.Contains(usage) || _keys.Count == KeyboardReport.KeyCount) return false;
            _keys.Add(usage);
            return true;
        }
        return _keys.Remove(usage);
    }

    public KeyboardReport ToReport()
    {
        var usages = new byte[KeyboardReport.KeyCount];
        _keys.CopyTo(usages);
        return new KeyboardReport(_modifiers, usages);
    }

    public void Clear()
    {
        _keys.Clear();
        _modifiers = 0;
    }
}
