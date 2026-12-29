using System.Globalization;
using System.Text;

namespace DiscordEmbedBuilder.Parsing;

public enum SqfValueKind
{
    Null,
    Bool,
    Number,
    String,
    Array
}

public sealed class SqfValue
{
    public static readonly SqfValue Null = new(SqfValueKind.Null, null, 0, false, null);

    public SqfValueKind Kind { get; }
    public string? StringValue { get; }
    public double NumberValue { get; }
    public bool BoolValue { get; }
    public List<SqfValue>? ArrayValue { get; }

    private SqfValue(SqfValueKind kind, string? str, double num, bool b, List<SqfValue>? arr)
    {
        Kind = kind;
        StringValue = str;
        NumberValue = num;
        BoolValue = b;
        ArrayValue = arr;
    }

    public static SqfValue FromString(string s) => new(SqfValueKind.String, s, 0, false, null);
    public static SqfValue FromNumber(double n) => new(SqfValueKind.Number, null, n, false, null);
    public static SqfValue FromBool(bool b) => new(SqfValueKind.Bool, null, 0, b, null);
    public static SqfValue FromArray(List<SqfValue> a) => new(SqfValueKind.Array, null, 0, false, a);

    public string AsString() => Kind switch
    {
        SqfValueKind.String => SanitizeLegacySentinel(StringValue ?? string.Empty),
        SqfValueKind.Number => NumberValue.ToString("G15", CultureInfo.InvariantCulture),
        SqfValueKind.Bool => BoolValue ? "true" : "false",
        _ => string.Empty
    };

    public bool AsBool() => Kind switch
    {
        SqfValueKind.Bool => BoolValue,
        SqfValueKind.Number => Math.Abs(NumberValue) > double.Epsilon,
        SqfValueKind.String => bool.TryParse(StringValue, out bool parsed) && parsed,
        _ => false
    };

    public List<SqfValue> AsArray() => Kind == SqfValueKind.Array && ArrayValue != null
        ? ArrayValue
        : new List<SqfValue>(0);

    internal static string SanitizeLegacySentinel(string input)
    {
        if (input.Length == 1 && input[0] == '\u0001')
        {
            return string.Empty;
        }
        return input;
    }
}

public static class SqfParser
{
    private const int MaxNestingDepth = 32;

    public static SqfValue Parse(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return SqfValue.Null;
        }

        int pos = 0;
        SqfValue value = ParseValue(input, ref pos, 0);
        return value;
    }

    private static SqfValue ParseValue(string s, ref int pos, int depth)
    {
        if (depth > MaxNestingDepth)
        {
            throw new FormatException("SQF array nesting depth limit exceeded.");
        }

        SkipWhitespace(s, ref pos);
        if (pos >= s.Length)
        {
            return SqfValue.Null;
        }

        char c = s[pos];
        if (c == '[')
        {
            return ParseArray(s, ref pos, depth + 1);
        }

        if (c == '"' || c == '\'')
        {
            return SqfValue.FromString(ParseString(s, ref pos, c));
        }

        return ParsePrimitive(s, ref pos);
    }

    private static SqfValue ParseArray(string s, ref int pos, int depth)
    {
        pos++;
        var items = new List<SqfValue>();
        SkipWhitespace(s, ref pos);

        if (pos < s.Length && s[pos] == ']')
        {
            pos++;
            return SqfValue.FromArray(items);
        }

        while (pos < s.Length)
        {
            items.Add(ParseValue(s, ref pos, depth));
            SkipWhitespace(s, ref pos);

            if (pos >= s.Length)
            {
                throw new FormatException("Unterminated SQF array.");
            }

            if (s[pos] == ',')
            {
                pos++;
                SkipWhitespace(s, ref pos);
                if (pos < s.Length && s[pos] == ']')
                {
                    pos++;
                    break;
                }
                continue;
            }

            if (s[pos] == ']')
            {
                pos++;
                break;
            }

            throw new FormatException($"Unexpected character '{s[pos]}' in SQF array at position {pos}.");
        }

        return SqfValue.FromArray(items);
    }

    private static string ParseString(string s, ref int pos, char quote)
    {
        pos++;
        var sb = new StringBuilder();
        while (pos < s.Length)
        {
            char c = s[pos++];
            if (c == quote)
            {
                if (pos < s.Length && s[pos] == quote)
                {
                    sb.Append(quote);
                    pos++;
                    continue;
                }
                return sb.ToString();
            }
            sb.Append(c);
        }

        throw new FormatException("Unterminated SQF string literal.");
    }

    private static SqfValue ParsePrimitive(string s, ref int pos)
    {
        int start = pos;
        while (pos < s.Length)
        {
            char c = s[pos];
            if (c == ',' || c == ']' || char.IsWhiteSpace(c))
            {
                break;
            }
            pos++;
        }

        string token = s.Substring(start, pos - start);
        if (token.Length == 0
            || token.Equals("nil", StringComparison.OrdinalIgnoreCase)
            || token.Equals("null", StringComparison.OrdinalIgnoreCase)
            || token.Equals("objNull", StringComparison.OrdinalIgnoreCase))
        {
            return SqfValue.Null;
        }

        if (token.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return SqfValue.FromBool(true);
        }

        if (token.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            return SqfValue.FromBool(false);
        }

        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
        {
            return SqfValue.FromNumber(num);
        }

        return SqfValue.FromString(token);
    }

    private static void SkipWhitespace(string s, ref int pos)
    {
        while (pos < s.Length && char.IsWhiteSpace(s[pos]))
        {
            pos++;
        }
    }
}
