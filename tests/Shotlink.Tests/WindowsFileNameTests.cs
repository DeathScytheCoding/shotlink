using Shotlink.Core.Projects;
using Xunit;

namespace Shotlink.Tests;

public sealed class WindowsFileNameTests
{
    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("LPT1.txt", "_LPT1.txt")]
    [InlineData("..\\..\\escape.mp4", ".._.._escape.mp4")]
    [InlineData("  trailing.  ", "trailing")]
    [InlineData("...", "untitled")]
    public void SanitizesWindowsReservedAndTraversalNames(string input, string expected)
    {
        Assert.Equal(expected, WindowsFileName.Sanitize(input));
    }

    [Fact]
    public void SanitizedNamesHaveBoundedLength()
    {
        Assert.Equal(120, WindowsFileName.Sanitize(new string('a', 300)).Length);
    }
}
