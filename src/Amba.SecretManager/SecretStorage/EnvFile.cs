using System.Text;
using System.Text.RegularExpressions;

namespace Amba.SecretManager.SecretStorage;

internal sealed partial class EnvFile
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly string _text;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly record struct Entry(int Start, int Length, string Value, char Quote);

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_.-]*\z")]
    public static partial Regex KeyPattern();

    [GeneratedRegex(@"^[ \t]*(?:export[ \t]+)?(?<key>[A-Za-z_][A-Za-z0-9_.-]*)[ \t]*=[ \t]*")]
    private static partial Regex Assignment();

    public EnvFile(byte[] bytes)
    {
        try
        {
            _text = Utf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException("Expected a UTF-8 env file.");
        }
        if (_text.Contains('\0'))
            throw new InvalidDataException("Invalid env file.");

        var offset = _text.StartsWith('\uFEFF') ? 1 : 0;
        while (offset < _text.Length)
        {
            var end = _text.IndexOfAny(['\r', '\n'], offset);
            if (end < 0)
                end = _text.Length;
            var line = _text[offset..end];
            var trimmed = line.TrimStart();
            if (trimmed.Length > 0 && !trimmed.StartsWith('#'))
            {
                var match = Assignment().Match(line);
                if (!match.Success)
                    throw InvalidLine();
                _entries[match.Groups["key"].Value] = ParseValue(line[match.Length..], offset + match.Length);
            }

            offset = end + 1;
            if (offset < _text.Length && _text[end] == '\r' && _text[offset] == '\n')
                offset++;
        }
    }

    private static InvalidDataException InvalidLine() =>
        new("Unsupported env syntax. Expected one KEY=value assignment per line.");

    private static Entry ParseValue(string text, int start)
    {
        if (text.Length == 0 || text[0] is not ('\'' or '"'))
        {
            var comment = text.IndexOf('#');
            var raw = (comment < 0 ? text : text[..comment]).TrimEnd();
            return new Entry(start, raw.Length, raw, '\0');
        }

        var quote = text[0];
        var value = new StringBuilder();
        for (var i = 1; i < text.Length; i++)
        {
            if (text[i] == quote)
            {
                var rest = text[(i + 1)..].TrimStart();
                if (rest.Length != 0 && !rest.StartsWith('#'))
                    throw InvalidLine();
                return new Entry(start, i + 1, value.ToString(), quote);
            }
            if (quote == '"' && text[i] == '\\' && i + 1 < text.Length)
            {
                var next = text[++i];
                value.Append(next switch
                {
                    'n' => "\n", 'r' => "\r", 't' => "\t", '"' => "\"", '\\' => "\\", _ => "\\" + next
                });
            }
            else
                value.Append(text[i]);
        }
        throw InvalidLine();
    }

    public IEnumerable<string> Keys => _entries.Keys;

    public string Get(string key) => _entries.TryGetValue(key, out var entry)
        ? entry.Value
        : throw new InvalidOperationException("Key not found.");

    public byte[] Set(string key, string value)
    {
        if (value.IndexOfAny(['\0', '\n', '\r']) >= 0)
            throw new InvalidOperationException("Expected a single-line value.");
        if (_entries.TryGetValue(key, out var entry))
        {
            var encoded = Encode(value, entry.Quote);
            if (entry.Length == 0 && entry.Start < _text.Length && _text[entry.Start] == '#' && encoded.Length > 0)
                encoded += " ";
            return Utf8.GetBytes(_text.Remove(entry.Start, entry.Length).Insert(entry.Start, encoded));
        }

        var newline = _text.Contains("\r\n") ? "\r\n" : _text.Contains('\n') ? "\n" : _text.Contains('\r') ? "\r" : "\n";
        var hasFinalNewline = _text.EndsWith('\n') || _text.EndsWith('\r');
        var isEmpty = _text is "" or "\uFEFF";
        var assignment = key + "=" + Encode(value, '\0');
        return Utf8.GetBytes(isEmpty || hasFinalNewline ? _text + assignment + newline : _text + newline + assignment);
    }

    private static string Encode(string value, char quote)
    {
        if (quote == '\'' && !value.Contains('\''))
            return "'" + value + "'";
        if (quote == '\0' && !value.Any(c => char.IsWhiteSpace(c) || c is '#' or '"' or '\'' or '\\' or '$' or '`'))
            return value;
        if (quote != '"' && !value.Contains('\'') && value.Contains('$'))
            return "'" + value + "'";
        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
