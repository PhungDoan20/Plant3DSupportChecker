using System.IO;
using System.Text;
using Plant3DSupportChecker.Core;
using Xunit;

namespace Plant3DSupportChecker.Tests;

public class CsvFormatterTests
{
    [Fact]
    public void FormatCsv_EscapesCommasQuotesAndVietnameseText()
    {
        string[] headers = { "Trạng thái", "Ghi chú" };
        string?[][] rows =
        {
            new[] { "Thiếu Structure", "Hở 15.0 mm, dầm \"W200x46\" bên dưới" }
        };

        string csv = CsvFormatter.FormatCsv(headers, rows);

        Assert.Contains("Trạng thái,Ghi chú\r\n", csv);
        Assert.Contains("Thiếu Structure,\"Hở 15.0 mm, dầm \"\"W200x46\"\" bên dưới\"\r\n", csv);
    }

    [Fact]
    public void WriteUtf8BomCsv_StartsWithUtf8Bom()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"support_check_test_{Path.GetRandomFileName()}.csv");
        try
        {
            CsvFormatter.WriteUtf8BomCsv(tmp, new[] { "Cột 1" }, new[] { new[] { "Đạt" } });
            byte[] bytes = File.ReadAllBytes(tmp);

            Assert.True(bytes.Length >= 3);
            Assert.Equal(0xEF, bytes[0]);
            Assert.Equal(0xBB, bytes[1]);
            Assert.Equal(0xBF, bytes[2]);

            string decoded = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            Assert.Contains("Đạt", decoded);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
