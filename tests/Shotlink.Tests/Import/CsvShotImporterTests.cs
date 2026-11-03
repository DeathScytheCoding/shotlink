using Shotlink.Core.Import;
using Xunit;

namespace Shotlink.Tests.Import;

/// <summary>
/// Unit tests for the RFC 4180 CSV parser used by the shot-page import feature.
/// </summary>
public class CsvShotImporterTests
{
    [Fact]
    public void ParsesSimpleThreeColumnRows()
    {
        var (rows, error) = CsvShotImporter.Parse("Alpha,notes,3\nBeta,,\n");

        Assert.Null(error);
        Assert.Equal(2, rows.Count);
        Assert.Equal("Alpha", rows[0].Name);
        Assert.Equal("notes", rows[0].Notes);
        Assert.Equal("3", rows[0].RawMinimum);
        Assert.Equal("Beta", rows[1].Name);
        Assert.Null(rows[1].Notes);
        Assert.Null(rows[1].RawMinimum);
    }

    [Fact]
    public void HeaderRowIsDroppedWhenPresent()
    {
        var (rows, error) = CsvShotImporter.Parse("shot name,notes,minimum clips\nAlpha,,\n");

        Assert.Null(error);
        Assert.Single(rows);
        Assert.Equal("Alpha", rows[0].Name);
    }

    [Fact]
    public void NoHeader_FirstRowIsImportedAsData()
    {
        var (rows, error) = CsvShotImporter.Parse("Alpha,notes,3\nBeta,,\n");

        Assert.Null(error);
        Assert.Equal(2, rows.Count);
        Assert.Equal("Alpha", rows[0].Name);
    }

    [Fact]
    public void QuotedFieldsWithCommasAndEscapesParseCorrectly()
    {
        var csv = "\"Wid, comma\",\"notes, with comma\",\"5\"";

        var (rows, error) = CsvShotImporter.Parse(csv);

        Assert.Null(error);
        Assert.Single(rows);
        Assert.Equal("Wid, comma", rows[0].Name);
        Assert.Equal("notes, with comma", rows[0].Notes);
        Assert.Equal("5", rows[0].RawMinimum);
    }

    [Fact]
    public void DoubleQuoteEscapeIsUnescaped()
    {
        var csv = "\"She said \"\"hi\"\"\",,2";

        var (rows, error) = CsvShotImporter.Parse(csv);

        Assert.Null(error);
        Assert.Equal("She said \"hi\"", rows[0].Name);
    }

    [Fact]
    public void SurroundingWhitespaceIsTrimmed()
    {
        var (rows, error) = CsvShotImporter.Parse("  Alpha  ,  notes  ,  3  \n");

        Assert.Null(error);
        Assert.Equal("Alpha", rows[0].Name);
        Assert.Equal("notes", rows[0].Notes);
        Assert.Equal("3", rows[0].RawMinimum);
    }

    [Fact]
    public void EmptyNameReturnsError()
    {
        var (rows, error) = CsvShotImporter.Parse("   ,notes,3\n");

        Assert.Empty(rows);
        Assert.NotNull(error);
    }

    [Fact]
    public void WrongFieldCountReturnsError()
    {
        var (fewerRows, fewerError) = CsvShotImporter.Parse("Alpha,notes\n");
        Assert.Empty(fewerRows);
        Assert.NotNull(fewerError);

        var (moreRows, moreError) = CsvShotImporter.Parse("Alpha,notes,3,extra\n");
        Assert.Empty(moreRows);
        Assert.NotNull(moreError);
    }

    [Fact]
    public void CrlfAndLfLineEndingsBothHandled()
    {
        var crlfRows = CsvShotImporter.Parse("Alpha,,\r\nBeta,,\r\n").Rows;
        var lfRows = CsvShotImporter.Parse("Alpha,,\nBeta,,\n").Rows;

        Assert.Equal(2, crlfRows.Count);
        Assert.Equal(2, lfRows.Count);
    }

    [Fact]
    public void BlankLinesAreSkipped()
    {
        var (rows, error) = CsvShotImporter.Parse("\n\nAlpha,,\n\nBeta,,\n");

        Assert.Null(error);
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public void NotesWithCommaInQuotesPreserved()
    {
        var (rows, error) = CsvShotImporter.Parse("Alpha,\"a, b, c\",");

        Assert.Null(error);
        Assert.Equal("a, b, c", rows[0].Notes);
    }

    [Fact]
    public void EmbeddedNewlineInQuotedFieldIsPreserved()
    {
        // RFC 4180 allows newlines inside quoted fields; the record must not be split on them.
        var (rows, error) = CsvShotImporter.Parse("\"Multi\nline name\",notes,3\n");

        Assert.Null(error);
        Assert.Single(rows);
        Assert.Equal("Multi\nline name", rows[0].Name);
        Assert.Equal("notes", rows[0].Notes);
        Assert.Equal("3", rows[0].RawMinimum);
    }

    [Fact]
    public void EmbeddedNewlineAcrossMultipleRowsStillSplitsRecords()
    {
        var (rows, error) = CsvShotImporter.Parse("\"Line1\nLine2\",notes,3\nBeta,,\n");

        Assert.Null(error);
        Assert.Equal(2, rows.Count);
        Assert.Equal("Line1\nLine2", rows[0].Name);
        Assert.Equal("Beta", rows[1].Name);
    }

    [Fact]
    public void EmbeddedNewlineInQuotedFieldWithHeaderIsPreserved()
    {
        var (rows, error) = CsvShotImporter.Parse("shot name,notes,minimum\n\"Line1\nLine2\",notes,3\n");

        Assert.Null(error);
        Assert.Single(rows);
        Assert.Equal("Line1\nLine2", rows[0].Name);
    }

    [Fact]
    public void NonNumericMinimumReturnsError()
    {
        var (rows, error) = CsvShotImporter.Parse("Alpha,bar,abc\n");

        Assert.Empty(rows);
        Assert.NotNull(error);
    }

    [Fact]
    public void NegativeMinimumReturnsError()
    {
        var (rows, error) = CsvShotImporter.Parse("Alpha,bar,-2\n");

        Assert.Empty(rows);
        Assert.NotNull(error);
    }

    [Fact]
    public void OverflowingMinimumReturnsError()
    {
        var (rows, error) = CsvShotImporter.Parse("Alpha,bar,99999999999999\n");

        Assert.Empty(rows);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("3.5")]
    [InlineData("3a")]
    public void InvalidMinimumReturnsError(string minimum)
    {
        var (rows, error) = CsvShotImporter.Parse($"Alpha,bar,{minimum}\n");

        Assert.Empty(rows);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("100")]
    public void ValidMinimumImports(string minimum)
    {
        var (rows, error) = CsvShotImporter.Parse($"Alpha,bar,{minimum}\n");

        Assert.Null(error);
        Assert.Single(rows);
        Assert.Equal(minimum, rows[0].RawMinimum);
    }
}
