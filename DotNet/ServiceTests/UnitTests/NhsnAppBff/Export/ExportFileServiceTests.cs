using System.IO.Compression;
using System.Text;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Export;

namespace UnitTests.NhsnAppBff.Export;

[Trait("Category", "UnitTests")]
public class ExportFileServiceTests
{
    private static readonly string[] Headers = ["Id", "Name"];

    private readonly ExportFileService _service = new();

    [Fact]
    public void BuildCsv_WritesAByteOrderMark_TheHeadersAndOneLinePerRow()
    {
        var file = _service.BuildCsv("people.csv", Headers, [Row("1", "Ada"), Row("2", "Bob")]);

        file.ContentType.Should().Be("text/csv");
        file.FileName.Should().Be("people.csv");
        file.Content.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        Text(file.Content).Should().Be("Id,Name\r\n1,Ada\r\n2,Bob\r\n");
    }

    [Fact]
    public void BuildCsv_QuotesAFieldThatHoldsACommaQuoteOrLineBreak()
    {
        var file = _service.BuildCsv("people.csv", Headers, [Row("1", "O\"Neil, Jr"), Row("2", "Line1\nLine2")]);

        Text(file.Content).Should().Contain("1,\"O\"\"Neil, Jr\"\r\n").And.Contain("2,\"Line1\nLine2\"\r\n");
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("+1")]
    [InlineData("-1")]
    [InlineData("@SUM(A1)")]
    public void BuildCsv_PrefixesACellThatCouldRunAsAFormula(string value)
    {
        var file = _service.BuildCsv("people.csv", Headers, [Row("1", value)]);

        Text(file.Content).Should().Contain($"1,'{value}\r\n");
    }

    [Fact]
    public void BuildCsv_ANullCell_IsEmpty()
    {
        var file = _service.BuildCsv("people.csv", Headers, [Row("1", null)]);

        Text(file.Content).Should().Contain("1,\r\n");
    }

    [Fact]
    public void BuildCsv_NoRows_HasOnlyTheHeaders()
    {
        var file = _service.BuildCsv("people.csv", Headers, []);

        Text(file.Content).Should().Be("Id,Name\r\n");
    }

    [Fact]
    public void BuildZip_HoldsEachFileUnderItsOwnNameInTheOrderGiven()
    {
        var first = _service.BuildCsv("b.csv", Headers, [Row("1", "Ada")]);
        var second = _service.BuildCsv("a.csv", Headers, [Row("2", "Bob")]);

        var zip = _service.BuildZip("bundle.zip", [first, second]);

        zip.ContentType.Should().Be("application/zip");
        zip.FileName.Should().Be("bundle.zip");
        using var archive = new ZipArchive(new MemoryStream(zip.Content));
        archive.Entries.Select(entry => entry.FullName).Should().Equal("b.csv", "a.csv");
        new StreamReader(archive.GetEntry("a.csv")!.Open(), Encoding.UTF8).ReadToEnd().Should().Be("Id,Name\r\n2,Bob\r\n");
    }

    [Fact]
    public void BuildZip_WhenCancelled_Throws()
    {
        var file = new ExportFile([1], "text/csv", "a.csv");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var act = () => _service.BuildZip("bundle.zip", [file], cancelled.Token);

        act.Should().Throw<OperationCanceledException>();
    }

    private static IReadOnlyList<string?> Row(params string?[] cells) => cells;

    private static string Text(byte[] content) => new StreamReader(new MemoryStream(content), Encoding.UTF8).ReadToEnd();
}
