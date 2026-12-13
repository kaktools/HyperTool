using System.Text;

namespace HyperTool.Services;

// Preserve buffered data after LF for subsequent requests on the same connection.
internal sealed class BoundedLineReader(TextReader source, int maxChars)
{
    private readonly char[] _buffer = new char[4096];
    private int _position;
    private int _count;

    public async ValueTask<string?> ReadLineAsync(CancellationToken token)
    {
        StringBuilder? line = null;
        while (true)
        {
            if (_position == _count)
            {
                _count = await source.ReadAsync(_buffer.AsMemory(), token).ConfigureAwait(false);
                _position = 0;
                if (_count == 0)
                    return line?.ToString();
            }

            var end = Array.IndexOf(_buffer, '\n', _position, _count - _position);
            var length = (end < 0 ? _count : end) - _position;
            if (length > maxChars - (line?.Length ?? 0))
                throw new InvalidDataException("Socket-Nachricht zu groß.");

            if (end >= 0)
            {
                var result = line is null
                    ? new string(_buffer, _position, length)
                    : line.Append(_buffer, _position, length).ToString();
                _position = end + 1;
                return result.TrimEnd('\r');
            }

            (line ??= new StringBuilder()).Append(_buffer, _position, length);
            _position = _count;
        }
    }
}
