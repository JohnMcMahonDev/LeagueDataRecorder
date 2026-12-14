using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace League_Data_Recorder;

// OP.GG tools return either JSON text or named records with a field declaration header.
internal static class OpGgResponse
{
    internal static JsonElement Data(JsonElement envelope)
    {
        var result = Get(envelope, "result");
        if (Get(result, "isError").ValueKind == JsonValueKind.True)
            throw new InvalidDataException("OP.GG could not complete the lookup.");
        if (Get(result, "structuredContent") is { ValueKind: JsonValueKind.Object } structured)
            return structured;
        var text = Items(Get(result, "content")).Select(c => Text(c, "text")).FirstOrDefault(t => t.Length > 0);
        if (text is null) throw new InvalidDataException("OP.GG returned no statistics.");
        text = text.Trim();
        if (text.StartsWith('{'))
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        }

        int separator = Regex.Match(text, @"\r?\n\r?\n") is { Success: true } match ? match.Index : -1;
        if (separator < 0) throw new InvalidDataException("OP.GG returned an unrecognized response.");
        var fields = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var line in text[..separator].Split('\n'))
        {
            var row = Regex.Match(line.Trim(), @"^class (\w+):\s*(.*)$");
            if (row.Success) fields[row.Groups[1].Value] = row.Groups[2].Value.Split(',', StringSplitOptions.TrimEntries);
        }
        var reader = new CompactReader(text.AsMemory(separator), fields);
        return JsonSerializer.SerializeToElement(reader.Read());
    }

    internal static JsonElement Get(JsonElement json, string key) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(key, out var value) ? value : default;
    internal static IEnumerable<JsonElement> Items(JsonElement json) =>
        json.ValueKind == JsonValueKind.Array ? json.EnumerateArray() : [];
    internal static string Text(JsonElement json, string key) => Get(json, key) is { ValueKind: JsonValueKind.String } value
        ? value.GetString() ?? "" : "";
    internal static int? Count(JsonElement json, string key) => Get(json, key) is { ValueKind: JsonValueKind.Number } value
        && value.TryGetInt32(out int n) && n >= 0 ? n : null;

    private sealed class CompactReader(ReadOnlyMemory<char> input, Dictionary<string, string[]> fields)
    {
        private int position;
        private char Peek => position < input.Length ? input.Span[position] : '\0';
        private void SkipSpace() { while (char.IsWhiteSpace(Peek)) position++; }
        private bool Eat(char c)
        {
            SkipSpace();
            if (Peek != c) return false;
            position++;
            return true;
        }

        internal object? Read(int depth = 0)
        {
            if (depth > 50) throw InvalidResponse();
            SkipSpace();
            int start = position;
            if (Eat('"'))
            {
                while (Peek != '\0' && Peek != '"')
                {
                    if (EatEscape()) continue;
                    position++;
                }
                if (Peek != '"') throw InvalidResponse();
                position++;
                return JsonSerializer.Deserialize<string>(input.Span[start..position].ToString());
            }
            if (Eat('[')) return Sequence(']', depth);
            while (char.IsAsciiLetterOrDigit(Peek) || Peek is '_' or '.' or '-' or '+') position++;
            if (position == start) throw InvalidResponse();
            string word = input.Span[start..position].ToString();
            if (Eat('('))
            {
                if (!fields.TryGetValue(word, out var names)) throw InvalidResponse();
                var values = Sequence(')', depth);
                if (values.Count != names.Length) throw InvalidResponse();
                return names.Zip(values).ToDictionary(item => item.First, item => item.Second);
            }
            return word switch
            {
                "null" => null, "true" => true, "false" => false,
                _ => double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                    && double.IsFinite(value) ? value : throw InvalidResponse()
            };
        }

        private bool EatEscape()
        {
            if (Peek != '\\') return false;
            position += 2;
            return true;
        }

        private List<object?> Sequence(char end, int depth)
        {
            var values = new List<object?>();
            if (Eat(end)) return values;
            do { values.Add(Read(depth + 1)); } while (Eat(','));
            if (!Eat(end)) throw InvalidResponse();
            return values;
        }

        private static InvalidDataException InvalidResponse() => new("OP.GG returned an unsupported statistics format.");
    }
}
