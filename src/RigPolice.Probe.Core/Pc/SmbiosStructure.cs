using System.Text;

namespace RigPolice.Probe.Core.Pc;

internal static class SmbiosStructure
{
    internal static bool TryRead(ref ReadOnlySpan<byte> tables, out ReadOnlySpan<byte> data, out ReadOnlySpan<byte> texts)
    {
        data = texts = default;
        if (tables.Length < 4 || tables[1] < 4 || tables[1] > tables.Length)
            return false;

        data = tables[..tables[1]];
        texts = tables[data.Length..];
        var end = texts.IndexOf("\0\0"u8);
        if (end < 0)
            return false;

        tables = tables[(data.Length + end + 2)..];
        texts = texts[..end];
        return true;
    }

    internal static string Text(ReadOnlySpan<byte> data, int offset, ReadOnlySpan<byte> texts)
    {
        var number = offset < data.Length ? data[offset] : 0;
        for (var i = 1; number > 0; i++)
        {
            var end = texts.IndexOf((byte)0);
            if (i == number)
                return Encoding.ASCII.GetString(end < 0 ? texts : texts[..end]).Trim();
            if (end < 0)
                break;
            texts = texts[(end + 1)..];
        }

        return "";
    }
}
