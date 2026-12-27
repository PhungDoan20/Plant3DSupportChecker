using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Plant3DSupportChecker.Core;

public static class CsvFormatter
{
    public static string EscapeField(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        bool mustQuote = value.Contains(',') || value.Contains('"') || value.Contains('\r') || value.Contains('\n');
        if (!mustQuote)
            return value;

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    public static string FormatCsv(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var sb = new StringBuilder();
        AppendRow(sb, headers);
        foreach (IReadOnlyList<string?> row in rows)
        {
            AppendRow(sb, row);
        }
        return sb.ToString();
    }

    public static void WriteUtf8BomCsv(string filePath, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows)
    {
        string content = FormatCsv(headers, rows);
        var utf8WithBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        File.WriteAllText(filePath, content, utf8WithBom);
    }

    private static void AppendRow(StringBuilder sb, IReadOnlyList<string?> fields)
    {
        for (int i = 0; i < fields.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(EscapeField(fields[i]));
        }
        sb.Append("\r\n");
    }
}
