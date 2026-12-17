using System.Text;

namespace MonsterCore.Networking.Tcp;

// A new token identifies a new capture policy. Ordinary loggers never receive payloads.
public interface IMessageLog
{
    object? Capture { get; }
    void Write(object capture, string client, string message);
}

internal sealed class MessageReader(IMessageLog log, string client)
{
    private const int MaxBytes = 2048;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private object? _capture;
    private byte[]? _buffer;
    private int _length;
    private bool _partial, _skip, _oversize;

    public void Read(ReadOnlySpan<byte> data)
    {
        var capture = log.Capture;
        if (capture != _capture)
        {
            _capture = capture;
            _buffer = null;
            _length = 0;
            _oversize = false;
            _skip = _partial;
        }
        if (data.IsEmpty) return;
        _partial = data[^1] != (byte)'\n';
        if (capture == null) return;
        while (!data.IsEmpty)
        {
            var end = data.IndexOf((byte)'\n');
            var piece = end < 0 ? data : data[..end];
            if (!_skip && !_oversize)
            {
                if (_length + piece.Length > MaxBytes + 1) _oversize = true;
                else
                {
                    _buffer ??= new byte[MaxBytes + 1];
                    piece.CopyTo(_buffer.AsSpan(_length));
                    _length += piece.Length;
                }
            }
            if (end < 0) break;
            Complete();
            data = data[(end + 1)..];
        }
    }

    public void Complete()
    {
        if (!_skip && _capture != null)
        {
            if (_length > 0 && _buffer![_length - 1] == '\r') _length--;
            if (_oversize || _length > MaxBytes) log.Write(_capture, client, "[message over 2048 bytes omitted]");
            else if (_length > 0)
            {
                var bytes = _buffer!.AsSpan(0, _length);
                if (bytes.IndexOf((byte)0) >= 0 || !System.Text.Unicode.Utf8.IsValid(bytes))
                    log.Write(_capture, client, "[binary data omitted]");
                else
                {
                    var text = Utf8.GetString(bytes);
                    // Keep embedded controls and direction overrides out of log lines.
                    var safe = new StringBuilder(text.Length);
                    foreach (var c in text)
                    {
                        if (char.IsControl(c) || c is '\u2028' or '\u2029' ||
                            char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)
                            safe.Append($"\\u{(int)c:X4}");
                        else safe.Append(c);
                    }
                    log.Write(_capture, client, safe.ToString());
                }
            }
        }
        _length = 0;
        _skip = _oversize = false;
    }
}
