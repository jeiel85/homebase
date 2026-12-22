using System.Globalization;
using System.Text;

namespace LocalOpsBot.Core.Mobile;

/// <summary>Text from outside made safe to read (DECISIONS M-109): characters that hide, reorder or break lines never pass unseen.</summary>
public static class DisplayText
{
    /// <summary>
    /// <paramref name="text"/> with every invisible character (control, bidirectional, zero-width) spelled out as
    /// <c>\uXXXX</c>, for a command someone decides on. Line breaks and tabs stay.
    /// </summary>
    public static string Reveal(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var rune in text.Replace("\r\n", "\n").EnumerateRunes())
        {
            if (rune.Value is '\n' or '\t' || !IsInvisible(rune)) sb.Append(rune.ToString());
            else sb.Append(rune.IsBmp ? $"\\u{rune.Value:X4}" : $"\\U{rune.Value:X8}");
        }
        return sb.ToString();
    }

    /// <summary>A name on one line: line breaks and other control characters become spaces, invisible ones go (joiners stay, for emoji).</summary>
    public static string OneLine(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (!IsInvisible(rune) || rune.Value is 0x200C or 0x200D) sb.Append(rune.ToString());
            else if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.Format) sb.Append(' ');
        }
        return sb.ToString().Trim();
    }

    private static bool IsInvisible(Rune rune) => Rune.GetUnicodeCategory(rune)
        is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
