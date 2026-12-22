using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace BetterClipboard.Core.Prompts;

/// <summary>
/// Reads values out of the agents' JSON lines as they are, not as .NET would like them: nothing here throws for what a
/// string, a name or a number holds.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> A program that cuts a text to a length may cut an emoji in two. JavaScript writes the half that is left as an
/// escape (<c>\ud83d</c>), which is valid JSON, and reads it back; <see cref="JsonElement.GetString"/> throws
/// <see cref="InvalidOperationException"/> for it, not the <see cref="JsonException"/> of a malformed line. One such prompt
/// used to stop the archive at its line for good (the review of 2026-12-22). Here each such half becomes U+FFFD, the sign
/// for "a character was here", which is also what the store would make of it.
/// </para>
/// <para>
/// Everything .NET can read is read by .NET, so the texts, and the keys made of them, are the ones of earlier versions.
/// </para>
/// </remarks>
internal static class PromptJson
{
    /// <summary>What stands for half a character, and for bytes that are no text.</summary>
    private const char Replacement = '\uFFFD';

    /// <summary>A string property of an object.</summary>
    /// <param name="element">The object; anything else has no properties.</param>
    /// <param name="name">The property.</param>
    /// <returns>The value; <see langword="null"/> when it is missing, not a string, or empty.</returns>
    public static string? StringOf(JsonElement element, string name) =>
        TryGet(element, name, out var value) && value.ValueKind == JsonValueKind.String && TextOf(value) is { Length: > 0 } text
            ? text
            : null;

    /// <summary>Finds a property of an object, also when another property's name cannot be read.</summary>
    /// <param name="element">The object; anything else has no properties.</param>
    /// <param name="name">The property.</param>
    /// <param name="value">Its value; the last one when the name occurs twice, as everywhere in .NET.</param>
    /// <returns>Whether there is one.</returns>
    public static bool TryGet(JsonElement element, string name, out JsonElement value)
    {
        value = default;
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        try
        {
            return element.TryGetProperty(name, out value);
        }
        catch (InvalidOperationException)
        {
            // Looking for one name, .NET decodes the others on its way, and one of them is no text: compared one by one.
            bool found = false;
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(NameOf(property), name, StringComparison.Ordinal))
                {
                    value = property.Value;
                    found = true;
                }
            }

            return found;
        }
    }

    /// <summary>A property's name.</summary>
    /// <param name="property">The property.</param>
    /// <returns>The name; empty when it is no text, which no name anybody looks for is.</returns>
    public static string NameOf(JsonProperty property)
    {
        try
        {
            return property.Name;
        }
        catch (InvalidOperationException)
        {
            return string.Empty;
        }
    }

    /// <summary>A string's text, with U+FFFD for whatever in it is none (see the class remarks).</summary>
    /// <param name="value">An element of the kind <see cref="JsonValueKind.String"/>.</param>
    /// <returns>The text.</returns>
    public static string TextOf(JsonElement value)
    {
        try
        {
            return value.GetString()!;
        }
        catch (InvalidOperationException)
        {
            return Repaired(JsonMarshal.GetRawUtf8Value(value));
        }
    }

    /// <summary>A number without its fraction, however it is written (<c>5</c>, <c>5.0</c>, <c>5e0</c>).</summary>
    /// <param name="value">The element, of any kind.</param>
    /// <param name="number">The number.</param>
    /// <returns><see langword="false"/> for anything that is no number, or one too large to count with.</returns>
    public static bool TryNumber(JsonElement value, out long number)
    {
        number = 0;
        if (value.ValueKind != JsonValueKind.Number)
        {
            return false; // asking an element of another kind for a number throws
        }

        if (value.TryGetInt64(out number))
        {
            return true;
        }

        // Up to 2^53 a double holds every whole number: more than any time in milliseconds.
        if (value.TryGetDouble(out double real) && Math.Abs(real) <= 1L << 53)
        {
            number = (long)real;
            return true;
        }

        return false;
    }

    /// <summary>Decodes a JSON string by hand, putting U+FFFD where .NET gives up.</summary>
    /// <param name="raw">
    /// The string as it stands in the line, quotes included. The parser has passed it, so its escapes are complete.
    /// </param>
    /// <returns>The text; it never holds half a surrogate pair.</returns>
    private static string Repaired(ReadOnlySpan<byte> raw)
    {
        // Bytes that are no UTF-8 become U+FFFD here already.
        string json = Encoding.UTF8.GetString(raw);
        var text = new char[json.Length];
        int length = 0;
        for (int i = 1; i < json.Length - 1; i++)
        {
            char c = json[i];
            if (c == '\\')
            {
                c = json[++i];
                if (c == 'u')
                {
                    c = (char)Convert.ToUInt16(json.Substring(i + 1, 4), 16);
                    i += 4;
                }
                else
                {
                    c = c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', _ => c };
                }
            }

            text[length++] = c;
        }

        for (int i = 0; i < length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < length && char.IsLowSurrogate(text[i + 1]))
            {
                i++; // a whole character
            }
            else if (char.IsSurrogate(text[i]))
            {
                text[i] = Replacement;
            }
        }

        return new string(text, 0, length);
    }
}
