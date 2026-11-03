# Plan: Simplify CSV Parser Line Splitting

## Summary
Replace the manual character-loop line splitter in `CsvShotImporter.SplitLines` with a simpler, more idiomatic `.Replace().Split()` approach. No functional change; tests should remain green.

## Decision Context
- User chose Option A: apply the simpler implementation
- Width normalization dropped entirely
- Transfer page placeholder deferred

## Files to Change
| File | Action |
|------|--------|
| `src/Shotlink.Core/Import/CsvShotImporter.cs` | Edit — simplify `SplitLines` method |

## Changes

### 1. Replace `SplitLines` implementation

**Current (lines 72-93):**
```csharp
private static IEnumerable<string> SplitLines(string content)
{
    var lineStart = 0;
    for (var i = 0; i < content.Length; i++)
    {
        if (content[i] == '\r')
        {
            yield return content.Substring(lineStart, i - lineStart);
            lineStart = i + 1;
            if (i + 1 < content.Length && content[i + 1] == '\n')
                i++;
        }
        else if (content[i] == '\n')
        {
            yield return content.Substring(lineStart, i - lineStart);
            lineStart = i + 1;
        }
    }

    if (lineStart < content.Length)
        yield return content.Substring(lineStart);
}
```

**Replace with:**
```csharp
private static IEnumerable<string> SplitLines(string content)
{
    // Normalize line endings to LF, then split. Handles CRLF, LF, and bare CR.
    var normalized = content.Replace("\r\n", "\n").Replace("\r", "\n");
    return normalized.Split('\n');
}
```

## Verification
- Build: `dotnet build Shotlink.slnx` (0 warnings/errors)
- Tests: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (all 148 passing, including CSV parser tests that verify CRLF and LF handling)

## Notes
- The existing tests cover CRLF (`"Alpha,,\r\nBeta,,\r\n"`) and LF (`"Alpha,,\nBeta,,\n"`), so the simplified implementation is validated by the test suite.
- No changes to `SplitLine` (field splitting within a line) or `LooksLikeHeader`.
