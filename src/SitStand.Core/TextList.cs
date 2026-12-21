using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SitStand.Core;

/// <summary>
/// An immutable list of strings that compares by contents, so <see cref="TrackerSettings"/> keeps the value
/// equality a record promises (two settings loaded from the same file are equal). Serialised as a plain JSON array.
/// </summary>
[JsonConverter(typeof(TextListJsonConverter))]
public sealed class TextList : IReadOnlyList<string>, IEquatable<TextList>
{
    private readonly string[] _items;

    public TextList(IEnumerable<string> items) => _items = items.ToArray();

    public static TextList Empty { get; } = new([]);

    public string this[int index] => _items[index];
    public int Count => _items.Length;

    public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)_items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Equals(TextList? other) =>
        other is not null && _items.AsSpan().SequenceEqual(other._items);

    public override bool Equals(object? obj) => Equals(obj as TextList);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in _items) hash.Add(item);
        return hash.ToHashCode();
    }

    public override string ToString() => $"[{string.Join(", ", _items)}]";
}

internal sealed class TextListJsonConverter : JsonConverter<TextList>
{
    public override TextList Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(JsonSerializer.Deserialize<string[]>(ref reader, options) ?? []);

    public override void Write(Utf8JsonWriter writer, TextList value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value.ToArray(), options);
}
